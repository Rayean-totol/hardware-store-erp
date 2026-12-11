package com.zunico.invoicepos.ai

import com.zunico.invoicepos.domain.ExtractedInvoice
import org.json.JSONArray
import org.json.JSONObject

/**
 * Merges per-page readings (used only when one combined request was cut off).
 * Rows are kept in page order and never merged or de-duplicated. Header values come from the
 * first page that prints them; totals from the LAST page that prints a grand total, because
 * invoice totals are normally on the last page. The validator then checks the arithmetic.
 */
object ExtractionMerge {

    fun merge(parts: List<Pair<Int, AiResult>>): AiResult {
        require(parts.isNotEmpty())
        val sorted = parts.sortedBy { it.first }
        val invs = sorted.map { it.second.invoice }
        fun <T> first(f: (ExtractedInvoice) -> T?): T? = invs.firstNotNullOfOrNull(f)
        val totalsFrom = invs.lastOrNull { it.grandTotal != null } ?: invs.lastOrNull { it.subtotal != null }

        var seq = 0
        val lines = sorted.flatMap { (pageIdx, r) ->
            r.invoice.lines.map { l ->
                seq++
                l.copy(sourcePage = l.sourcePage ?: (pageIdx + 1), lineNo = l.lineNo ?: seq)
            }
        }
        val merged = ExtractedInvoice(
            supplierName = first { it.supplierName }, supplierNameAr = first { it.supplierNameAr },
            supplierVatNumber = first { it.supplierVatNumber }, invoiceNumber = first { it.invoiceNumber },
            invoiceDate = first { it.invoiceDate }, currency = first { it.currency },
            pageNumberShown = invs.first().pageNumberShown, totalPagesShown = invs.mapNotNull { it.totalPagesShown }.maxOrNull(),
            subtotal = totalsFrom?.subtotal, discountTotal = totalsFrom?.discountTotal, totalVat = totalsFrom?.totalVat,
            grandTotal = totalsFrom?.grandTotal, vatPercent = totalsFrom?.vatPercent ?: first { it.vatPercent },
            totalsAreForWholeInvoice = totalsFrom?.totalsAreForWholeInvoice,
            lines = lines,
            uncertainFields = invs.flatMap { it.uncertainFields }.distinct(),
            notes = (listOf("Read page by page (combined reply was too long).") + invs.mapNotNull { it.notes }).joinToString(" "),
        )
        val raw = JSONArray().also { a ->
            sorted.forEach { (i, r) -> a.put(JSONObject().put("uploaded_page", i + 1).put("reply", r.rawJson)) }
        }.toString()
        return AiResult(merged, raw, sorted.first().second.model)
    }
}
