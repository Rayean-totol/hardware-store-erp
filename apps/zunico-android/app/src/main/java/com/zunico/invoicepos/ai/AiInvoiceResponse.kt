package com.zunico.invoicepos.ai

import com.zunico.invoicepos.domain.ExtractedInvoice
import com.zunico.invoicepos.domain.ExtractedLine
import com.zunico.invoicepos.domain.Money
import org.json.JSONException
import org.json.JSONObject

/**
 * The AI reply exactly as received: every value a string, "" meaning unknown. Kept separate
 * from the domain model ([ExtractedInvoice]) and from the Room entities.
 */
data class AiInvoiceResponse(val fields: Map<String, String>, val lines: List<AiLineResponse>, val uncertainFields: List<String>) {
    companion object {
        /**
         * Parses the reply. Throws [IllegalArgumentException] when the JSON is missing,
         * incomplete (e.g. cut off) or not the expected shape. Missing keys read as "".
         */
        fun parse(json: String): AiInvoiceResponse {
            val start = json.indexOf('{')
            require(start >= 0) { "AI reply contained no JSON object" }
            val o = try {
                JSONObject(json.substring(start))
            } catch (e: JSONException) {
                throw IllegalArgumentException("AI reply JSON is incomplete or invalid (${e.message})", e)
            }
            require(o.has("lines") && o.optJSONArray("lines") != null) { "AI reply has no 'lines' array" }
            val arr = o.getJSONArray("lines")
            val lines = (0 until arr.length()).map { i ->
                val l = arr.optJSONObject(i) ?: throw IllegalArgumentException("Row ${i + 1} is not an object")
                AiLineResponse(l.strings(), l.list("uncertain_fields"))
            }
            return AiInvoiceResponse(o.strings(), lines, o.list("uncertain_fields"))
        }

        private fun JSONObject.strings(): Map<String, String> = keys().asSequence()
            .filter { k -> opt(k).let { it !is org.json.JSONArray && it !is JSONObject } }
            .associateWith { k -> if (isNull(k)) "" else opt(k).toString().trim() }

        private fun JSONObject.list(k: String): List<String> {
            val a = optJSONArray(k) ?: return emptyList()
            return (0 until a.length()).mapNotNull { a.optString(it).trim().takeIf { s -> s.isNotEmpty() } }
        }
    }
}

data class AiLineResponse(val fields: Map<String, String>, val uncertainFields: List<String>)

/**
 * Safe mapping from the string-only reply to the domain model. Empty → null. A number that is
 * present but cannot be read becomes null AND is added to uncertain fields so the row is
 * flagged for review. Unknown prices and quantities are never turned into zero.
 */
object AiResponseMapper {

    fun toDomain(r: AiInvoiceResponse): ExtractedInvoice {
        val headerBad = mutableListOf<String>()
        val h = Reader(r.fields, headerBad)
        val lines = r.lines.map { lr ->
            val bad = mutableListOf<String>()
            val l = Reader(lr.fields, bad)
            ExtractedLine(
                lineNo = l.int("line_no"), sourcePage = l.int("source_page"),
                supplierItemRef = l.text("supplier_item_ref"), barcode = l.text("barcode")?.filter { !it.isWhitespace() }?.ifEmpty { null },
                nameEn = l.text("name_en"), nameAr = l.text("name_ar"), size = l.text("size"), brand = l.text("brand"),
                quantity = l.num("quantity"), unit = l.text("unit"), piecesPerPack = l.int("pieces_per_pack"),
                unitPrice = l.num("unit_price"), discount = l.num("discount"), vatPercent = l.num("vat_percent"),
                vatAmount = l.num("vat_amount"), lineTotal = l.num("line_total"),
                lineTotalIncludesVat = l.flag("line_total_includes_vat"),
                uncertainFields = (lr.uncertainFields + bad).distinct(),
            )
        }
        return ExtractedInvoice(
            supplierName = h.text("supplier_name"), supplierNameAr = h.text("supplier_name_ar"),
            supplierVatNumber = h.text("supplier_vat_number"), invoiceNumber = h.text("invoice_number"),
            invoiceDate = h.text("invoice_date"), currency = h.text("currency"),
            pageNumberShown = h.int("page_number_shown"), totalPagesShown = h.int("total_pages_shown"),
            subtotal = h.num("subtotal"), discountTotal = h.num("discount_total"), totalVat = h.num("total_vat"),
            grandTotal = h.num("grand_total"), vatPercent = h.num("vat_percent"),
            totalsAreForWholeInvoice = h.flag("totals_are_for_whole_invoice"),
            lines = lines, uncertainFields = (r.uncertainFields + headerBad).distinct(), notes = h.text("notes"),
        )
    }

    private val NULL_WORDS = setOf("null", "none", "n/a", "na", "-", "--", "—", "unknown", "?")

    private class Reader(val m: Map<String, String>, val bad: MutableList<String>) {
        fun text(k: String): String? = m[k]?.trim()?.takeIf { it.isNotEmpty() && it.lowercase() !in NULL_WORDS }

        fun num(k: String): Double? {
            val raw = text(k) ?: return null
            val v = parseNumber(raw)
            if (v == null) bad += k
            return v
        }

        fun int(k: String): Int? {
            val d = num(k) ?: return null
            return if (d == Math.floor(d) && d >= 0 && d < Int.MAX_VALUE) d.toInt() else { bad += k; null }
        }

        fun flag(k: String): Boolean? = when (text(k)?.lowercase()) {
            "yes", "true", "y", "نعم" -> true
            "no", "false", "n", "لا" -> false
            else -> null
        }
    }

    /** Strips currency words and percent signs, then parses (Arabic-Indic and Bengali digits allowed). */
    fun parseNumber(raw: String): Double? {
        val cleaned = raw
            .replace(Regex("(?i)\\bSAR\\b|\\bSR\\b|ر\\.?\\s?س\\.?|ريال|%"), "")
            .trim()
        if (cleaned.isEmpty()) return null
        // A comma used as a decimal separator ("12,50") is ambiguous with thousands; treat it as unreadable.
        if (Regex("^\\d+,\\d{1,2}$").matches(cleaned)) return null
        return Money.parse(cleaned)
    }
}
