package com.zunico.invoicepos.excel

import com.zunico.invoicepos.data.InvoiceEntity
import com.zunico.invoicepos.data.InvoiceLineEntity
import com.zunico.invoicepos.data.ProductEntity
import com.zunico.invoicepos.domain.Matching
import com.zunico.invoicepos.domain.Pricing

enum class MrpMode { SAME_AS_SRATE, ZERO }

data class ExportOptions(
    val mrpMode: MrpMode = MrpMode.SAME_AS_SRATE,
    /** If true, SRATE stored on products is VAT-inclusive and exported as such. */
    val saleIncludesVat: Boolean = false,
    val defaultUnit: String = "PC",
    val defaultManufacturer: String = "<NONE>",
    /** Empty SRATE (and MRP when it follows SRATE) instead of 0 when no selling price is set. */
    val blankSaleWhenMissing: Boolean = false,
    val sheetName: String = "Sheet1",
    /** Exact 16 header texts from the user's verified POS file; null = built-in headers. */
    val headers: List<String?>? = null,
)

/** Builders for the five workbooks. Product_Import follows the exact ZUNICO 16-column layout. */
object PosWorkbooks {

    val PRODUCT_IMPORT_HEADERS = listOf(
        "CATEGORY", "ITEMCODE", "ITEMNAME", "MRP", "SRATE", "PRATE", "VAT", "CST", "PTAX",
        "BARCODE", "MANFACTURE", "LLANG", "QTY", null, null, "UNIT",
    )

    private fun t(s: String?): Cell? = s?.takeIf { it.isNotEmpty() }?.let { Cell.Text(it) }
    private fun n(d: Double?) = Cell.Num(d ?: 0.0)

    fun itemName(p: ProductEntity) = Matching.displayName(p.nameEn?.takeIf { it.isNotBlank() } ?: p.nameAr, p.size)
    fun arabicName(p: ProductEntity) = p.nameAr?.takeIf { it.isNotBlank() }?.let { Matching.displayName(it, p.size) } ?: ""

    fun productImport(products: List<ProductEntity>, o: ExportOptions): XlsxSheet {
        val rows = ArrayList<List<Cell?>>(products.size + 1)
        val headers = o.headers?.takeIf { it.size == 16 } ?: PRODUCT_IMPORT_HEADERS
        rows += headers.map { h -> h?.takeIf { it.isNotEmpty() }?.let { Cell.Text(it) } }
        for (p in products) {
            val srateCell: Cell? = p.saleRate?.let { Cell.Num(it) } ?: if (o.blankSaleWhenMissing) null else Cell.Num(0.0)
            val mrpCell: Cell? = p.mrp?.let { Cell.Num(it) } ?: when (o.mrpMode) {
                MrpMode.SAME_AS_SRATE -> srateCell
                MrpMode.ZERO -> Cell.Num(0.0)
            }
            rows += listOf(
                t(p.category), t(p.itemCode), t(itemName(p)), mrpCell, srateCell, n(p.purchaseRate),
                n(p.vatPercent), n(p.cst), n(p.ptax), t(p.barcode),
                t(p.manufacturer.ifBlank { o.defaultManufacturer }), t(arabicName(p)), n(p.initialQty),
                null, null, t(p.unit.ifBlank { o.defaultUnit }),
            )
        }
        return XlsxSheet(o.sheetName.ifBlank { "Sheet1" }, rows)
    }

    fun purchaseRateUpdate(products: List<ProductEntity>): XlsxSheet =
        XlsxSheet("Sheet1", listOf(listOf<Cell?>(Cell.Text("ITEMCODE"), Cell.Text("PRATE"))) +
            products.map { listOf(t(it.itemCode), n(it.purchaseRate)) })

    fun saleRateUpdate(products: List<ProductEntity>): XlsxSheet =
        XlsxSheet("Sheet1", listOf(listOf<Cell?>(Cell.Text("ITEMCODE"), Cell.Text("SRATE"))) +
            products.map { listOf(t(it.itemCode), n(it.saleRate)) })

    fun invoiceRecord(entries: List<Triple<InvoiceEntity, List<InvoiceLineEntity>, Map<Long, ProductEntity>>>): List<XlsxSheet> {
        val head = ArrayList<List<Cell?>>()
        head += listOf("INVOICE_ID", "SUPPLIER", "SUPPLIER_AR", "SUPPLIER_VAT", "INVOICE_NO", "INVOICE_DATE", "PAGES_UPLOADED",
            "PAGES_ON_INVOICE", "SUBTOTAL", "DISCOUNT", "VAT", "GRAND_TOTAL", "STATUS", "ISSUES").map { Cell.Text(it) }
        val lines = ArrayList<List<Cell?>>()
        lines += listOf("INVOICE_NO", "LINE", "PAGE", "SUPPLIER_ITEM_REF", "INVOICE_BARCODE", "NAME_EN", "NAME_AR", "SIZE", "BRAND",
            "INVOICE_QTY", "UNIT", "PCS_PER_PACK", "UNIT_PRICE", "DISCOUNT", "VAT_%", "LINE_TOTAL", "ITEMCODE", "POS_BARCODE",
            "DECISION", "ISSUES").map { Cell.Text(it) }
        for ((inv, ls, prods) in entries) {
            head += listOf(Cell.Num(inv.id.toDouble()), t(inv.supplierName), t(inv.supplierNameAr), t(inv.supplierVat), t(inv.invoiceNumber),
                t(inv.invoiceDate), Cell.Num(inv.pagesUploaded.toDouble()), inv.totalPagesShown?.let { Cell.Num(it.toDouble()) },
                inv.subtotal?.let { Cell.Num(it) }, inv.discountTotal?.let { Cell.Num(it) }, inv.totalVat?.let { Cell.Num(it) },
                inv.grandTotal?.let { Cell.Num(it) }, t(inv.status.name), t(inv.issuesText))
            for (l in ls) {
                val p = l.productId?.let { prods[it] }
                lines += listOf(t(inv.invoiceNumber), Cell.Num(l.lineNo.toDouble()), l.sourcePage?.let { Cell.Num(it.toDouble()) },
                    t(l.supplierItemRef), t(l.barcode ?: l.barcodeRaw), t(l.nameEn), t(l.nameAr), t(l.size), t(l.brand),
                    l.quantity?.let { Cell.Num(it) }, t(l.unit), l.piecesPerPack?.let { Cell.Num(it.toDouble()) },
                    l.unitPrice?.let { Cell.Num(it) }, l.discount?.let { Cell.Num(it) }, l.vatPercent?.let { Cell.Num(it) },
                    l.lineTotal?.let { Cell.Num(it) }, t(p?.itemCode), t(p?.barcode), t(l.decision.name), t(l.issuesText))
            }
        }
        return listOf(
            XlsxSheet("Invoices", head, boldHeader = true, colWidths = List(14) { 16.0 }),
            XlsxSheet("Lines", lines, boldHeader = true, colWidths = List(20) { 14.0 }),
        )
    }

    /** Review workbook with photos. Not for POS import (the POS does not import pictures). */
    fun photoReview(products: List<ProductEntity>, photo: (ProductEntity) -> Pair<ByteArray, String>?): XlsxSheet {
        val rows = ArrayList<List<Cell?>>()
        rows += listOf("PHOTO", "ITEMCODE", "ITEMNAME", "ARABIC_NAME", "SIZE", "BRAND", "CATEGORY", "BARCODE",
            "PRATE", "SRATE", "MARKUP_%", "UNIT").map { Cell.Text(it) }
        val images = ArrayList<XlsxImage>()
        products.forEachIndexed { i, p ->
            photo(p)?.let { (bytes, ext) -> images += XlsxImage(i + 1, 0, bytes, ext) }
            rows += listOf(if (p.photoPath == null) Cell.Text("NO PHOTO") else null, t(p.itemCode), t(itemName(p)), t(arabicName(p)), t(p.size),
                t(p.brand), t(p.category), t(p.barcode), n(p.purchaseRate), n(p.saleRate),
                Pricing.markupPercent(p.purchaseRate, p.saleRate)?.let { Cell.Num(it) }, t(p.unit))
        }
        return XlsxSheet("Photo Review", rows, colWidths = listOf(16.0, 14.0, 36.0, 30.0, 10.0, 12.0, 14.0, 16.0, 10.0, 10.0, 10.0, 8.0),
            boldHeader = true, images = images, rowHeightPt = 80.0)
    }
}
