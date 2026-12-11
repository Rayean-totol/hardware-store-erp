package com.zunico.invoicepos.ai

import com.zunico.invoicepos.domain.ExtractedInvoice
import com.zunico.invoicepos.domain.ExtractedLine
import org.json.JSONArray
import org.json.JSONObject

/** JSON schema sent to the model (structured outputs) and the strict parser for its reply. */
object ExtractionSchema {

    private fun nullable(type: String, description: String) = JSONObject()
        .put("anyOf", JSONArray().put(JSONObject().put("type", type)).put(JSONObject().put("type", "null")))
        .put("description", description)

    private fun obj(props: LinkedHashMap<String, JSONObject>) = JSONObject()
        .put("type", "object")
        .put("properties", JSONObject().also { o -> props.forEach { (k, v) -> o.put(k, v) } })
        .put("required", JSONArray(props.keys.toList()))
        .put("additionalProperties", false)

    private fun stringList(description: String) = JSONObject()
        .put("type", "array").put("items", JSONObject().put("type", "string")).put("description", description)

    val schema: JSONObject by lazy {
        val line = linkedMapOf(
            "line_no" to nullable("integer", "Row number as printed, or position in the table"),
            "source_page" to nullable("integer", "1-based page/image index where this row appears"),
            "supplier_item_ref" to nullable("string", "Supplier's own item/part/catalogue code column. NOT a barcode."),
            "barcode" to nullable("string", "Only a real EAN/UPC barcode (8, 12, 13 or 14 digits) printed for the item. Null if none."),
            "name_en" to nullable("string", "Product description in English exactly as printed"),
            "name_ar" to nullable("string", "Product description in Arabic exactly as printed"),
            "size" to nullable("string", "Size/dimension/capacity printed in the description, e.g. 1/2\", 20mm, 2.5mm², 1L"),
            "brand" to nullable("string", "Brand only if printed"),
            "quantity" to nullable("number", "Quantity as printed"),
            "unit" to nullable("string", "Unit as printed: PC, PCS, BOX, CTN, ROLL, M, SET, حبة, كرتون ..."),
            "pieces_per_pack" to nullable("integer", "Pieces per box/carton ONLY if explicitly printed on the invoice"),
            "unit_price" to nullable("number", "Unit price before VAT as printed"),
            "discount" to nullable("number", "Discount amount for the row (currency, not percent), if printed"),
            "vat_percent" to nullable("number", "VAT percent for the row if printed"),
            "vat_amount" to nullable("number", "VAT amount for the row if printed"),
            "line_total" to nullable("number", "Row total as printed"),
            "line_total_includes_vat" to nullable("boolean", "True if the printed row total includes VAT"),
            "uncertain_fields" to stringList("Names of fields in this row that were hard to read or guessed"),
        )
        val root = linkedMapOf(
            "supplier_name" to nullable("string", "Supplier/seller name (English if printed)"),
            "supplier_name_ar" to nullable("string", "Supplier/seller name in Arabic if printed"),
            "supplier_vat_number" to nullable("string", "Supplier VAT registration number (15 digits in KSA)"),
            "invoice_number" to nullable("string", "Invoice number exactly as printed"),
            "invoice_date" to nullable("string", "Invoice date as YYYY-MM-DD if unambiguous, else as printed"),
            "currency" to nullable("string", "Currency, normally SAR"),
            "page_number_shown" to nullable("integer", "Page number printed on the first uploaded page, e.g. 1 for 'Page 1 of 2'"),
            "total_pages_shown" to nullable("integer", "Total pages printed, e.g. 2 for 'Page 1 of 2'"),
            "subtotal" to nullable("number", "Total before VAT as printed"),
            "discount_total" to nullable("number", "Invoice level discount amount if printed"),
            "total_vat" to nullable("number", "Total VAT amount as printed"),
            "grand_total" to nullable("number", "Total including VAT as printed"),
            "vat_percent" to nullable("number", "VAT rate printed, normally 15"),
            "totals_are_for_whole_invoice" to nullable("boolean", "True if the printed totals cover all pages, false if they are page totals, null if unclear"),
            "lines" to JSONObject().put("type", "array").put("items", obj(line)),
            "uncertain_fields" to stringList("Names of header fields that were hard to read or guessed"),
            "notes" to nullable("string", "Short notes about problems: blur, cut-off rows, handwriting, missing pages"),
        )
        obj(root)
    }

    val SYSTEM_PROMPT = """
You read supplier purchase invoices for a hardware shop in Saudi Arabia (hardware, plumbing,
electrical, lighting, tools, building materials). Invoices may be in Arabic, English or both, and
may be photos (rotated, skewed, poorly lit) or PDFs. Several images are pages of ONE invoice, in order.

Rules:
- Copy only what is printed. Never invent or "fix" product names, codes, quantities or prices.
  If a value is not printed or not readable, return null and list the field in uncertain_fields.
- Return every product row of the table, in order, across all pages. Do not merge or drop rows.
  Do not return subtotal/VAT/total rows as products.
- supplier_item_ref is the supplier's item code / part number / ref column. barcode is only an
  EAN/UPC number printed as a barcode for that item. They are different things: never copy the
  item code into barcode. If unsure, put it in supplier_item_ref and leave barcode null.
- Keep the Arabic description in name_ar and the English one in name_en. If only one language
  is printed, leave the other null (do not translate).
- Extract the size (e.g. 1/2", 3/4", 20mm, 1.5mm, 2.5 مم, 100W) from the description into size,
  but keep the full description in the name fields.
- pieces_per_pack only when the invoice explicitly prints it (e.g. "BOX OF 50"). Otherwise null.
- Numbers: use plain decimals (12.5, not "12,50"); convert Arabic-Indic digits to Latin digits.
- If the page shows "Page 1 of 2" or similar, fill page_number_shown and total_pages_shown.
- If totals printed are only for this page, set totals_are_for_whole_invoice false.
""".trimIndent()

    val USER_PROMPT = "Extract this invoice into the JSON schema. Pages are in upload order."

    // ---------- parsing ----------
    private fun JSONObject.str(k: String): String? =
        if (!has(k) || isNull(k)) null else optString(k).trim().takeIf { it.isNotEmpty() && it.lowercase() != "null" }

    private fun JSONObject.num(k: String): Double? {
        if (!has(k) || isNull(k)) return null
        val v = opt(k)
        return when (v) {
            is Number -> v.toDouble()
            is String -> com.zunico.invoicepos.domain.Money.parse(v)
            else -> null
        }
    }

    private fun JSONObject.int(k: String): Int? = num(k)?.toInt()
    private fun JSONObject.bool(k: String): Boolean? = if (!has(k) || isNull(k)) null else optBoolean(k)
    private fun JSONObject.list(k: String): List<String> {
        val a = optJSONArray(k) ?: return emptyList()
        return (0 until a.length()).mapNotNull { a.optString(it).takeIf { s -> s.isNotBlank() } }
    }

    /** Parses the model's JSON. Throws IllegalArgumentException if the reply is not the expected shape. */
    fun parse(json: String): ExtractedInvoice {
        val start = json.indexOf('{')
        val end = json.lastIndexOf('}')
        require(start >= 0 && end > start) { "AI reply contained no JSON object" }
        val o = JSONObject(json.substring(start, end + 1))
        require(o.has("lines")) { "AI reply has no 'lines' array" }
        val arr = o.getJSONArray("lines")
        val lines = (0 until arr.length()).map { i ->
            val l = arr.getJSONObject(i)
            ExtractedLine(
                lineNo = l.int("line_no"), sourcePage = l.int("source_page"),
                supplierItemRef = l.str("supplier_item_ref"), barcode = l.str("barcode")?.filter { !it.isWhitespace() },
                nameEn = l.str("name_en"), nameAr = l.str("name_ar"), size = l.str("size"), brand = l.str("brand"),
                quantity = l.num("quantity"), unit = l.str("unit"), piecesPerPack = l.int("pieces_per_pack"),
                unitPrice = l.num("unit_price"), discount = l.num("discount"), vatPercent = l.num("vat_percent"),
                vatAmount = l.num("vat_amount"), lineTotal = l.num("line_total"),
                lineTotalIncludesVat = l.bool("line_total_includes_vat"), uncertainFields = l.list("uncertain_fields"),
            )
        }
        return ExtractedInvoice(
            supplierName = o.str("supplier_name"), supplierNameAr = o.str("supplier_name_ar"),
            supplierVatNumber = o.str("supplier_vat_number"), invoiceNumber = o.str("invoice_number"),
            invoiceDate = o.str("invoice_date"), currency = o.str("currency"),
            pageNumberShown = o.int("page_number_shown"), totalPagesShown = o.int("total_pages_shown"),
            subtotal = o.num("subtotal"), discountTotal = o.num("discount_total"), totalVat = o.num("total_vat"),
            grandTotal = o.num("grand_total"), vatPercent = o.num("vat_percent"),
            totalsAreForWholeInvoice = o.bool("totals_are_for_whole_invoice"),
            lines = lines, uncertainFields = o.list("uncertain_fields"), notes = o.str("notes"),
        )
    }

    /** Converts org.json values to plain Maps/Lists for the SDK's JsonValue. */
    fun toPlain(v: Any?): Any? = when (v) {
        is JSONObject -> LinkedHashMap<String, Any?>().also { m -> v.keys().forEach { k -> m[k] = toPlain(v.get(k)) } }
        is JSONArray -> (0 until v.length()).map { toPlain(v.get(it)) }
        JSONObject.NULL -> null
        else -> v
    }
}
