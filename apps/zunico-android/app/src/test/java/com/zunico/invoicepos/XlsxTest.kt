package com.zunico.invoicepos

import com.zunico.invoicepos.data.ProductEntity
import com.zunico.invoicepos.excel.ExportOptions
import com.zunico.invoicepos.excel.PosWorkbooks
import com.zunico.invoicepos.excel.TableReader
import com.zunico.invoicepos.excel.XlsxWriter
import org.junit.Assert.assertEquals
import org.junit.Assert.assertTrue
import org.junit.Test
import java.io.ByteArrayOutputStream
import java.io.File

class XlsxTest {
    private val products = listOf(
        ProductEntity(id = 1, itemCode = "ZN000001", nameEn = "PVC Elbow", nameAr = "كوع بي في سي", size = "1/2\"",
            category = "PLUMBING", barcode = "0012345678905", purchaseRate = 12.0, saleRate = 15.6),
        ProductEntity(id = 2, itemCode = "00789", nameEn = "Cable <2.5mm> & co", nameAr = null, size = null,
            category = "ELECTRICAL", barcode = "2000000000015", purchaseRate = 8.5, saleRate = null, unit = "ROLL"),
    )

    private val outDir = File(System.getProperty("xlsxOut") ?: "build/test-xlsx").apply { mkdirs() }

    @Test fun productImportHasExact16ColumnLayout() {
        val bytes = ByteArrayOutputStream().also { XlsxWriter.write(it, listOf(PosWorkbooks.productImport(products, ExportOptions()))) }.toByteArray()
        File(outDir, "Product_Import.xlsx").writeBytes(bytes)
        val rows = TableReader.readXlsx(bytes.inputStream())
        assertEquals(listOf("CATEGORY", "ITEMCODE", "ITEMNAME", "MRP", "SRATE", "PRATE", "VAT", "CST", "PTAX", "BARCODE",
            "MANFACTURE", "LLANG", "QTY", "", "", "UNIT"), rows[0])
        assertEquals(listOf("PLUMBING", "ZN000001", "PVC Elbow 1/2\"", "15.6", "15.6", "12", "15", "0", "0", "0012345678905",
            "<NONE>", "كوع بي في سي 1/2\"", "0", "", "", "PC"), rows[1])
        // Leading zeros of item codes and barcodes survive because they are text cells.
        assertEquals("00789", rows[2][1]); assertEquals("Cable <2.5mm> & co", rows[2][2]); assertEquals("ROLL", rows[2][15])
        assertEquals(3, rows.size)
    }

    @Test fun rateUpdateFiles() {
        val p = ByteArrayOutputStream().also { XlsxWriter.write(it, listOf(PosWorkbooks.purchaseRateUpdate(products))) }.toByteArray()
        val s = ByteArrayOutputStream().also { XlsxWriter.write(it, listOf(PosWorkbooks.saleRateUpdate(products))) }.toByteArray()
        File(outDir, "Purchase_Rate_Update.xlsx").writeBytes(p); File(outDir, "Sale_Rate_Update.xlsx").writeBytes(s)
        assertEquals(listOf(listOf("ITEMCODE", "PRATE"), listOf("ZN000001", "12"), listOf("00789", "8.5")), TableReader.readXlsx(p.inputStream()))
        assertEquals(listOf("00789", "0"), TableReader.readXlsx(s.inputStream())[2])
    }

    @Test fun photoReviewEmbedsImages() {
        // 1x1 PNG
        val png = java.util.Base64.getDecoder().decode("iVBORw0KGgoAAAANSUhEUgAAAAEAAAABCAYAAAAfFcSJAAAADUlEQVR42mP8z8BQDwAEhQGAhKmMIQAAAABJRU5ErkJggg==")
        val list = products.map { it.copy(photoPath = if (it.id == 1L) "x.png" else null) }
        val sheet = PosWorkbooks.photoReview(list) { if (it.photoPath != null) png to "png" else null }
        val bytes = ByteArrayOutputStream().also { XlsxWriter.write(it, listOf(sheet)) }.toByteArray()
        File(outDir, "Product_Photo_Review.xlsx").writeBytes(bytes)
        assertEquals("NO PHOTO", TableReader.readXlsx(bytes.inputStream())[2][0])
    }

    /** Bulk exporter: 1 / 100 / 1,000 / 2,000 / 5,000 / 10,000 rows in ONE Product_Import.xlsx. */
    @Test fun productImportScales() {
        val report = StringBuilder("rows\tbytes\twrite_ms\tread_ms\n")
        for (n in listOf(1, 100, 1000, 2000, 5000, 10000)) {
            val list = (1..n).map { i ->
                ProductEntity(id = i.toLong(), itemCode = "ZN" + i.toString().padStart(6, '0'), nameEn = "PIPE FITTING $i",
                    nameAr = "قطعة توصيل $i", size = "${i % 7 + 1}/2\"", category = if (i % 3 == 0) "PLUMBING" else "ELECTRICAL",
                    barcode = if (i % 2 == 0) "00" + (10000000000L + i).toString() else null, purchaseRate = 1.25 + i % 50,
                    saleRate = if (i % 4 == 0) null else 2.5 + i % 50, unit = if (i % 5 == 0) "BOX" else "PC")
            }
            val f = File(outDir, "Product_Import_$n.xlsx")
            val t0 = System.nanoTime()
            f.outputStream().buffered().use { XlsxWriter.write(it, listOf(PosWorkbooks.productImport(list, ExportOptions()))) }
            val t1 = System.nanoTime()
            val (sheet, rows) = f.inputStream().use { TableReader.readFirstSheet(it) }
            val t2 = System.nanoTime()
            assertEquals("Sheet1", sheet)
            assertEquals(n + 1, rows.size)
            assertEquals(PosWorkbooks.PRODUCT_IMPORT_HEADERS.map { it ?: "" }, rows[0])
            val last = rows[n]
            assertEquals("ZN" + n.toString().padStart(6, '0'), last[1])
            assertEquals("قطعة توصيل $n ${n % 7 + 1}/2\"", last[11])
            if (n % 2 == 0) assertEquals("00" + (10000000000L + n), last[9]) else assertEquals("", last[9])
            assertEquals(rows.drop(1).map { it[1] }.toSet().size, n) // no duplicate codes
            assertTrue(rows.drop(1).all { it[12] == "0" && it[13] == "" && it[14] == "" })
            report.append("$n\t${f.length()}\t${(t1 - t0) / 1_000_000}\t${(t2 - t1) / 1_000_000}\n")
        }
        File(outDir, "scale_report.tsv").writeText(report.toString())
        println(report)
    }

    @Test fun blankSaleAndCustomHeaders() {
        val hdr = PosWorkbooks.PRODUCT_IMPORT_HEADERS.toMutableList().also { it[10] = "MANUFACTURER" }
        val bytes = ByteArrayOutputStream().also {
            XlsxWriter.write(it, listOf(PosWorkbooks.productImport(products, ExportOptions(blankSaleWhenMissing = true, sheetName = "Items", headers = hdr))))
        }.toByteArray()
        val (sheet, rows) = TableReader.readFirstSheet(bytes.inputStream())
        assertEquals("Items", sheet); assertEquals("MANUFACTURER", rows[0][10])
        assertEquals("", rows[2][3]); assertEquals("", rows[2][4]) // no sale price → empty MRP/SRATE
        assertEquals("15.6", rows[1][4])
    }

    @Test fun csvReader() {
        val rows = TableReader.readCsv("ITEMCODE,ITEMNAME,BARCODE\n001,\"Pipe, 1\"\"\",6281\r\n".byteInputStream())
        assertEquals(listOf("001", "Pipe, 1\"", "6281"), rows[1])
    }
}
