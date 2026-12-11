package com.zunico.invoicepos.excel

/**
 * Compares the user's real, previously successful ZUNICO import file with the built-in
 * Product_Import layout. The real file is the source of truth: if every column means the same
 * thing in the same position, its exact header texts and sheet name can be adopted for export.
 */
object TemplateCheck {

    /** Meaning of each of the 16 positions (null = intentionally blank column N/O). */
    val EXPECTED: List<String?> = PosWorkbooks.PRODUCT_IMPORT_HEADERS

    private val ALIASES = mapOf(
        "CATEGORY" to setOf("CATEGORY", "CATEGORYNAME", "GROUP"),
        "ITEMCODE" to setOf("ITEMCODE", "CODE", "ITEMNO"),
        "ITEMNAME" to setOf("ITEMNAME", "NAME", "DESCRIPTION"),
        "MRP" to setOf("MRP"),
        "SRATE" to setOf("SRATE", "SALERATE", "SALESRATE", "SELLINGPRICE"),
        "PRATE" to setOf("PRATE", "PURCHASERATE", "PURCHASEPRICE"),
        "VAT" to setOf("VAT", "VATPERCENT", "TAX"),
        "CST" to setOf("CST"),
        "PTAX" to setOf("PTAX"),
        "BARCODE" to setOf("BARCODE", "EAN"),
        "MANFACTURE" to setOf("MANFACTURE", "MANUFACTURE", "MANUFACTURER", "MANFACTURER", "BRAND"),
        "LLANG" to setOf("LLANG", "LOCALNAME", "ARABICNAME"),
        "QTY" to setOf("QTY", "QUANTITY", "OPENINGQTY", "STOCK"),
        "UNIT" to setOf("UNIT", "UOM"),
    )

    fun meaning(header: String?): String? {
        val k = header?.uppercase()?.filter { it.isLetterOrDigit() }.orEmpty()
        if (k.isEmpty()) return null
        return ALIASES.entries.firstOrNull { k in it.value }?.key ?: "?$header"
    }

    enum class Status { SAME, DIFFERENT_TEXT, WRONG_COLUMN, MISSING, EXTRA }

    data class Column(val index: Int, val letter: String, val expected: String?, val found: String?, val status: Status)

    data class Report(
        val sheetName: String?,
        val columns: List<Column>,
        val dataRows: Int,
        /** Every position has the same meaning: the file's exact headers can be used. */
        val compatible: Boolean,
        /** Headers and sheet name are exactly the built-in ones. */
        val identical: Boolean,
        val foundHeaders: List<String?>,
    )

    fun check(sheetName: String?, rows: List<List<String>>): Report {
        val header = rows.firstOrNull().orEmpty()
        val width = maxOf(16, header.indexOfLast { it.isNotBlank() } + 1)
        val cols = (0 until width).map { i ->
            val exp = EXPECTED.getOrNull(i)
            val found = header.getOrNull(i)?.trim()?.takeIf { it.isNotEmpty() }
            val status = when {
                i >= 16 -> Status.EXTRA
                exp == null && found == null -> Status.SAME
                exp == null -> if (meaning(found)?.startsWith("?") == true) Status.DIFFERENT_TEXT else Status.WRONG_COLUMN
                found == null -> Status.MISSING
                found == exp -> Status.SAME
                meaning(found) == exp -> Status.DIFFERENT_TEXT
                else -> Status.WRONG_COLUMN
            }
            Column(i, XlsxWriter.colName(i), exp, found, status)
        }
        val compatible = cols.none { it.status == Status.WRONG_COLUMN || it.status == Status.MISSING || it.status == Status.EXTRA }
        val identical = compatible && cols.all { it.status == Status.SAME } && sheetName == "Sheet1"
        val found16 = (0 until 16).map { header.getOrNull(it)?.trim()?.takeIf { s -> s.isNotEmpty() } }
        val dataRows = rows.drop(1).count { r -> r.any { it.isNotBlank() } }
        return Report(sheetName, cols, dataRows, compatible, identical, found16)
    }
}
