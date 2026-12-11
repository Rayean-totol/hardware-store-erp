package com.zunico.invoicepos.domain

/** Invoice data as read by the AI. Every field is nullable: missing means "not readable / not printed". */
data class ExtractedInvoice(
    val supplierName: String?,
    val supplierNameAr: String?,
    val supplierVatNumber: String?,
    val invoiceNumber: String?,
    val invoiceDate: String?,
    val currency: String?,
    val pageNumberShown: Int?,
    val totalPagesShown: Int?,
    val subtotal: Double?,
    val discountTotal: Double?,
    val totalVat: Double?,
    val grandTotal: Double?,
    val vatPercent: Double?,
    val totalsAreForWholeInvoice: Boolean?,
    val lines: List<ExtractedLine>,
    val uncertainFields: List<String>,
    val notes: String?,
)

data class ExtractedLine(
    val lineNo: Int?,
    val sourcePage: Int?,
    val supplierItemRef: String?,
    val barcode: String?,
    val nameEn: String?,
    val nameAr: String?,
    val size: String?,
    val brand: String?,
    val quantity: Double?,
    val unit: String?,
    val piecesPerPack: Int?,
    val unitPrice: Double?,
    val discount: Double?,
    val vatPercent: Double?,
    val vatAmount: Double?,
    val lineTotal: Double?,
    val lineTotalIncludesVat: Boolean?,
    val uncertainFields: List<String>,
)
