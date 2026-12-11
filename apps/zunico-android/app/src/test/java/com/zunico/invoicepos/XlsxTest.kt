package com.zunico.invoicepos

import com.zunico.invoicepos.data.ProductEntity
import com.zunico.invoicepos.excel.ExportOptions
import com.zunico.invoicepos.excel.PosWorkbooks
import com.zunico.invoicepos.excel.TableReader
import com.zunico.invoicepos.excel.XlsxWriter
import org.junit.Assert.assertEquals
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

    @Test fun csvReader() {
        val rows = TableReader.readCsv("ITEMCODE,ITEMNAME,BARCODE\n001,\"Pipe, 1\"\"\",6281\r\n".byteInputStream())
        assertEquals(listOf("001", "Pipe, 1\"", "6281"), rows[1])
    }
}
