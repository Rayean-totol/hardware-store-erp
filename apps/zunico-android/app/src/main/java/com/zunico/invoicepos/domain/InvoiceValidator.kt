package com.zunico.invoicepos.domain

import java.math.BigDecimal

/**
 * Checks the AI's reading against the arithmetic printed on the invoice. It never changes a
 * value: it only reports problems so that a person reviews them.
 */
object InvoiceValidator {

    enum class Code {
        MISSING_QTY, MISSING_PRICE, MISSING_NAME, MISSING_LINE_TOTAL, LINE_TOTAL_MISMATCH,
        BARCODE_INVALID, BARCODE_EQUALS_ITEM_REF, AI_UNCERTAIN,
        SUBTOTAL_MISMATCH, VAT_MISMATCH, GRAND_TOTAL_MISMATCH, MISSING_TOTALS,
        PAGES_MISSING, NO_LINES, MISSING_INVOICE_NUMBER, MISSING_SUPPLIER, MISSING_DATE,
    }

    data class Issue(val code: Code, val line: Int?, val detail: String)

    data class LineCheck(
        val computedNet: Double?,
        val ok: Boolean,
        val barcodeAccepted: String?,
        val issues: List<Issue>,
    )

    data class Result(
        val lineChecks: List<LineCheck>,
        val headerIssues: List<Issue>,
        val linesNetSum: Double,
        val computedVat: Double?,
        val computedGrand: Double?,
    ) {
        val allIssues: List<Issue> get() = headerIssues + lineChecks.flatMap { it.issues }
        val isClean: Boolean get() = allIssues.isEmpty()
    }

    private fun d(v: Double) = BigDecimal.valueOf(v)

    fun checkLine(index: Int, l: ExtractedLine, defaultVat: Double): LineCheck {
        val n = index + 1
        val issues = mutableListOf<Issue>()
        if (l.nameEn.isNullOrBlank() && l.nameAr.isNullOrBlank()) issues += Issue(Code.MISSING_NAME, n, "No product name read")
        if (l.quantity == null) issues += Issue(Code.MISSING_QTY, n, "Quantity not readable")
        if (l.unitPrice == null) issues += Issue(Code.MISSING_PRICE, n, "Unit price not readable")

        var computed: Double? = null
        if (l.quantity != null && l.unitPrice != null) {
            val net = d(l.quantity).multiply(d(l.unitPrice)).subtract(d(l.discount ?: 0.0))
            computed = Money.round2(net).toDouble()
            if (l.lineTotal == null) {
                issues += Issue(Code.MISSING_LINE_TOTAL, n, "Line total not readable; computed ${Money.format(computed)}")
            } else {
                val vat = l.vatPercent ?: defaultVat
                val gross = Money.round2(net.multiply(BigDecimal.ONE + d(vat).divide(BigDecimal(100)))).toDouble()
                val matches = if (l.lineTotalIncludesVat == true) Money.close(gross, l.lineTotal)
                else Money.close(computed, l.lineTotal) || Money.close(gross, l.lineTotal)
                if (!matches) issues += Issue(
                    Code.LINE_TOTAL_MISMATCH, n,
                    "qty × price − discount = ${Money.format(computed)} but invoice shows ${Money.format(l.lineTotal)}",
                )
            }
        }

        var barcode = l.barcode?.trim()?.takeIf { it.isNotEmpty() }
        if (barcode != null) {
            if (l.supplierItemRef != null && barcode == l.supplierItemRef.trim()) {
                issues += Issue(Code.BARCODE_EQUALS_ITEM_REF, n, "Value $barcode is the supplier item code, not a barcode")
                barcode = null
            } else if (!Gtin.isValid(barcode)) {
                issues += Issue(Code.BARCODE_INVALID, n, "\"$barcode\" is not a valid EAN/UPC barcode (check digit)")
                barcode = null
            }
        }
        if (l.uncertainFields.isNotEmpty()) issues += Issue(Code.AI_UNCERTAIN, n, "AI unsure about: " + l.uncertainFields.joinToString())
        return LineCheck(computed, issues.isEmpty(), barcode, issues)
    }

    fun validate(inv: ExtractedInvoice, pagesUploaded: Int, defaultVat: Double = 15.0): Result {
        val header = mutableListOf<Issue>()
        val checks = inv.lines.mapIndexed { i, l -> checkLine(i, l, defaultVat) }
        if (inv.lines.isEmpty()) header += Issue(Code.NO_LINES, null, "No product rows were read")
        if (inv.invoiceNumber.isNullOrBlank()) header += Issue(Code.MISSING_INVOICE_NUMBER, null, "Invoice number not readable")
        if (inv.supplierName.isNullOrBlank() && inv.supplierNameAr.isNullOrBlank()) header += Issue(Code.MISSING_SUPPLIER, null, "Supplier name not readable")
        if (inv.invoiceDate.isNullOrBlank()) header += Issue(Code.MISSING_DATE, null, "Invoice date not readable")

        // Sum of printed line totals (net). When a line has no printed total, the computed one is used.
        var sum = BigDecimal.ZERO
        inv.lines.forEachIndexed { i, l ->
            val v = if (l.lineTotalIncludesVat == true) checks[i].computedNet else (l.lineTotal ?: checks[i].computedNet)
            if (v != null) sum = sum.add(d(v))
        }
        val linesSum = Money.round2(sum).toDouble()

        val vatPct = inv.vatPercent ?: defaultVat
        var computedVat: Double? = null
        var computedGrand: Double? = null
        if (inv.subtotal == null && inv.grandTotal == null) {
            header += Issue(Code.MISSING_TOTALS, null, "Invoice totals not readable")
        }
        if (inv.subtotal != null) {
            if (!Money.close(linesSum, inv.subtotal)) {
                header += Issue(
                    Code.SUBTOTAL_MISMATCH, null,
                    "Sum of rows ${Money.format(linesSum)} ≠ printed subtotal ${Money.format(inv.subtotal)}",
                )
            }
            val taxable = d(inv.subtotal).subtract(d(inv.discountTotal ?: 0.0))
            computedVat = Money.round2(taxable.multiply(d(vatPct)).divide(BigDecimal(100))).toDouble()
            if (inv.totalVat != null && !Money.close(computedVat, inv.totalVat, BigDecimal("0.10"))) {
                header += Issue(Code.VAT_MISMATCH, null, "VAT ${vatPct}% of taxable = ${Money.format(computedVat)} but invoice shows ${Money.format(inv.totalVat)}")
            }
            val vatForGrand = inv.totalVat ?: computedVat
            computedGrand = Money.round2(taxable.add(d(vatForGrand))).toDouble()
            if (inv.grandTotal != null && !Money.close(computedGrand, inv.grandTotal)) {
                header += Issue(Code.GRAND_TOTAL_MISMATCH, null, "Subtotal − discount + VAT = ${Money.format(computedGrand)} but invoice shows ${Money.format(inv.grandTotal)}")
            }
        }
        val stated = inv.totalPagesShown
        if (stated != null && stated > pagesUploaded) {
            header += Issue(Code.PAGES_MISSING, null, "Invoice shows $stated pages but only $pagesUploaded uploaded. Items on missing pages are not included.")
        }
        if (inv.uncertainFields.isNotEmpty()) header += Issue(Code.AI_UNCERTAIN, null, "AI unsure about: " + inv.uncertainFields.joinToString())
        return Result(checks, header, linesSum, computedVat, computedGrand)
    }
}
