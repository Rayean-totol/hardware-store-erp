package com.zunico.invoicepos

import android.content.Context
import android.net.Uri
import androidx.room.Room
import androidx.test.core.app.ApplicationProvider
import com.zunico.invoicepos.ai.AiException
import com.zunico.invoicepos.ai.AiResult
import com.zunico.invoicepos.data.AppDatabase
import com.zunico.invoicepos.data.ExportKind
import com.zunico.invoicepos.data.InvoiceEntity
import com.zunico.invoicepos.data.LineDecision
import com.zunico.invoicepos.data.ProductEntity
import com.zunico.invoicepos.data.RecordStatus
import com.zunico.invoicepos.data.Repository
import com.zunico.invoicepos.data.SettingsStore
import com.zunico.invoicepos.data.StoredPage
import com.zunico.invoicepos.data.ValidationException
import com.zunico.invoicepos.domain.ExtractedInvoice
import com.zunico.invoicepos.domain.ExtractedLine
import com.zunico.invoicepos.domain.Gtin
import com.zunico.invoicepos.excel.Cell
import com.zunico.invoicepos.excel.TableReader
import com.zunico.invoicepos.excel.XlsxSheet
import com.zunico.invoicepos.excel.XlsxWriter
import kotlinx.coroutines.flow.first
import kotlinx.coroutines.runBlocking
import org.junit.After
import org.junit.Assert.assertEquals
import org.junit.Assert.assertFalse
import org.junit.Assert.assertNotNull
import org.junit.Assert.assertNull
import org.junit.Assert.assertTrue
import org.junit.Assert.fail
import org.junit.Before
import org.junit.Test
import org.junit.runner.RunWith
import org.robolectric.RobolectricTestRunner
import org.robolectric.annotation.Config
import java.io.File

@RunWith(RobolectricTestRunner::class)
@Config(sdk = [34], application = android.app.Application::class)
class RepositoryTest {
    private lateinit var ctx: Context
    private lateinit var db: AppDatabase
    private lateinit var repo: Repository
    private lateinit var dbFile: File

    @Before fun setUp() {
        ctx = ApplicationProvider.getApplicationContext()
        dbFile = File(ctx.cacheDir, "test-${System.nanoTime()}.db")
        db = open()
        repo = Repository(ctx, db, SettingsStore(ctx))
    }

    private fun open() = Room.databaseBuilder(ctx, AppDatabase::class.java, dbFile.absolutePath)
        .allowMainThreadQueries().addMigrations(*AppDatabase.MIGRATIONS).build()

    @After fun tearDown() { db.close() }

    private fun line(no: Int, en: String?, size: String?, qty: Double, price: Double, ref: String? = null, barcode: String? = null, ar: String? = null) =
        ExtractedLine(no, 1, ref, barcode, en, ar, size, null, qty, "PCS", null, price, null, 15.0, null, qty * price, false, emptyList())

    /** The owner's expected page-1 values, used as a CORRECT AI reply fixture (not app data). */
    private fun ownerInvoice(number: String = "INV-5501") = ExtractedInvoice(
        "Test Hardware Trading", "مؤسسة اختبار", "300000000000003", number, "2026-12-01", "SAR", 1, 2,
        905.0, null, 135.75, 1040.75, 15.0, false,
        listOf(
            line(1, "PVC ELBOW", "1/2\"", 6.0, 12.0, "A100"), line(2, "BALL VALVE", "1/2\"", 6.0, 22.0, "A101"),
            line(3, "BALL VALVE", "3/4\"", 6.0, 22.0, "A102"), line(4, "SILICONE GUN", null, 5.0, 13.0, "A103"),
            line(5, "PVC TEE", "1\"", 12.0, 8.5, "A104"), line(6, "TEFLON TAPE", null, 12.0, 5.5, "A105"),
            line(7, "ANGLE VALVE", null, 6.0, 16.0, "A106"), line(8, "MIXER TAP", null, 6.0, 22.0, "A107"),
            line(9, "FLEX HOSE", "40cm", 6.0, 18.0, "A108"),
        ), emptyList(), null,
    )

    private suspend fun importInvoice(x: ExtractedInvoice): Long {
        val id = db.invoices().insert(InvoiceEntity())
        val page = File(ctx.cacheDir, "p${System.nanoTime()}.jpg").apply { writeBytes(byteArrayOf(1, 2, 3)) }
        repo.saveExtraction(id, AiResult(x, "{}", "test-fixture"), listOf(StoredPage(page, "image/jpeg")))
        return id
    }

    @Test fun invoiceFlow_validation_products_and_quantities() = runBlocking {
        val id = importInvoice(ownerInvoice())
        val inv = db.invoices().get(id)!!
        val lines = db.invoices().linesNow(id)
        assertEquals(9, lines.size)
        assertEquals(905.0, lines.sumOf { it.lineTotal!! }, 0.001)
        // Only page 1 of 2: flagged, never assumed complete.
        assertTrue(inv.issuesText!!.contains("PAGES_MISSING"))
        assertFalse(inv.issuesText!!.contains("SUBTOTAL_MISMATCH"))
        assertNotNull(inv.supplierId)

        val (created, waiting) = repo.createAllUnmatched(id, "PLUMBING")
        assertEquals(9, created); assertEquals(0, waiting)
        val products = repo.productsForInvoice(id)
        assertEquals(9, products.size)
        // Invoice quantity is kept on the row; opening stock for POS stays 0.
        assertTrue(products.all { it.initialQty == 0.0 })
        assertEquals(listOf(12.0, 22.0, 22.0, 13.0, 8.5, 5.5, 16.0, 22.0, 18.0), db.invoices().linesNow(id).map { l -> products.first { it.id == l.productId }.purchaseRate })
        assertEquals(listOf(6.0, 6.0, 6.0, 5.0, 12.0, 12.0, 6.0, 6.0, 6.0), db.invoices().linesNow(id).map { it.quantity })
        // Different sizes stay separate products.
        assertEquals(2, products.count { it.nameEn == "BALL VALVE" })
        // v1.2: every new product gets a unique item code from the settings counter; barcode is never invented.
        assertTrue(products.all { it.unit == "PC" && it.saleRate == null && it.itemCode != null && it.barcode == null })
        assertEquals(9, products.map { it.itemCode }.toSet().size)
    }

    @Test fun secondImportOfSameInvoice_isFlaggedAndNotAutoMerged() = runBlocking {
        val first = importInvoice(ownerInvoice())
        repo.createAllUnmatched(first, null)
        val second = importInvoice(ownerInvoice())
        assertTrue(db.invoices().get(second)!!.issuesText!!.contains("DUPLICATE: #$first"))
        // Every row now has a possible existing product, so nothing is created automatically.
        val (created, waiting) = repo.createAllUnmatched(second, null)
        assertEquals(0, created); assertEquals(9, waiting)
        val l = db.invoices().linesNow(second).first()
        val matches = repo.matchesForLine(l)
        assertTrue(matches.isNotEmpty())
        // Linking records the invoice price but does not change the existing product.
        val target = matches.first().product!!
        repo.linkLine(l.id, target.id)
        assertEquals(LineDecision.LINKED, db.invoices().line(l.id)!!.decision)
        assertEquals(target, db.products().get(target.id))
        assertEquals(9, db.products().all().size)
    }

    @Test fun barcodes_areUnique_andNeverReused() = runBlocking {
        val b1 = repo.generateBarcode(null)
        val b2 = repo.generateBarcode(null)
        assertTrue(Gtin.isValid(b1) && Gtin.isValid(b2) && b1 != b2 && b1.startsWith("20"))
        val a = repo.saveProduct(ProductEntity(nameEn = "Hammer", barcode = b1))
        try { repo.saveProduct(ProductEntity(nameEn = "Saw", barcode = b1)); fail() } catch (e: ValidationException) { assertEquals("prod_err_barcode_used", e.code) }
        // Change A's barcode: the old one stays in permanent history and cannot be given to another product.
        repo.saveProduct(db.products().get(a)!!.copy(barcode = b2))
        try { repo.saveProduct(ProductEntity(nameEn = "Saw", barcode = b1)); fail() } catch (e: ValidationException) { assertEquals("prod_err_barcode_history", e.code) }
        try { repo.saveProduct(ProductEntity(nameEn = "Saw", barcode = "6281234567891")); fail() } catch (e: ValidationException) { assertEquals("prod_err_barcode_invalid", e.code) }
        val b3 = repo.generateBarcode(null)
        assertFalse(b3 == b1 || b3 == b2)
        try { repo.setCounters(null, 1); fail() } catch (e: ValidationException) { assertEquals("set_counter_error", e.code) }
        assertEquals(3, db.barcodes().all().first().size)
    }

    @Test fun posList_import_blocksCodes_andFindsDuplicates() = runBlocking {
        val pos = File(ctx.cacheDir, "pos.xlsx")
        val next = Gtin.makeInStoreEan13("20", 1)
        pos.outputStream().use {
            XlsxWriter.write(it, listOf(XlsxSheet("Sheet1", listOf(
                listOf(Cell.Text("CATEGORY"), Cell.Text("ITEMCODE"), Cell.Text("ITEMNAME"), Cell.Text("BARCODE")),
                listOf(Cell.Text("PLUMBING"), Cell.Text("ZN000001"), Cell.Text("PVC ELBOW 1/2\""), Cell.Text(next)),
            ))))
        }
        val r = repo.importPosList(Uri.fromFile(pos))
        assertEquals(1, r.count); assertEquals(1, r.categories)
        // Generated codes skip anything already in the POS.
        assertEquals("ZN000002", repo.generateItemCode())
        assertFalse(repo.generateBarcode(null) == next)
        // An invoice row matching a POS product is offered as a match, not created.
        val id = importInvoice(ownerInvoice("X-1"))
        val elbow = db.invoices().linesNow(id).first()
        assertTrue(repo.matchesForLine(elbow).any { it.pos?.itemCode == "ZN000001" })
        val (created, waiting) = repo.createAllUnmatched(id, null)
        assertEquals(8, created); assertEquals(1, waiting)
        // Linking to the POS product creates a record used only for rate updates.
        val pid = repo.linkLineToPos(elbow.id, repo.matchesForLine(elbow).first { it.pos != null }.pos!!, null)
        val p = db.products().get(pid)!!
        assertTrue(p.existsInPos); assertEquals("ZN000001", p.itemCode); assertEquals(12.0, p.purchaseRate!!, 0.0)
        val check = repo.check(repo.productsForInvoice(id))
        assertTrue(check.exportable.none { it.existsInPos })
    }

    @Test fun export_marksExportedNotImported_andWritesFiles() = runBlocking {
        val id = importInvoice(ownerInvoice())
        repo.createAllUnmatched(id, "PLUMBING")
        val ids = repo.productsForInvoice(id).map { it.id }
        val (codes, bcs) = repo.generateMissing(ids)
        assertEquals(0, codes); assertEquals(9, bcs) // codes were already given at creation
        assertEquals(9, repo.bulkEdit(ids, Repository.BulkEdit(markup = 30.0, roundStep = 0.25)))
        val products = repo.productsForInvoice(id)
        assertEquals(15.75, products.first { it.purchaseRate == 12.0 }.saleRate!!, 0.0) // 12 × 1.30 = 15.60 → 15.75
        repo.setInvoiceStatus(id, RecordStatus.READY)
        assertTrue(repo.productsForInvoice(id).all { it.status == RecordStatus.READY })

        val batch = repo.generate(repo.productsForInvoice(id), id)
        val rows = TableReader.readXlsx(batch.files[ExportKind.PRODUCT_IMPORT]!!.inputStream())
        assertEquals(10, rows.size)
        assertEquals("CATEGORY", rows[0][0]); assertEquals("UNIT", rows[0][15])
        assertTrue(rows.drop(1).all { it[12] == "0" }) // QTY defaults to 0, not invoice quantity
        val record = TableReader.readXlsx(batch.files[ExportKind.INVOICE_RECORD]!!.inputStream())
        assertEquals("INVOICE_ID", record[0][0])
        // Generating alone changes nothing.
        assertTrue(repo.productsForInvoice(id).all { it.status == RecordStatus.READY })
        repo.recordExport(batch, ExportKind.PRODUCT_IMPORT, null)
        assertTrue(repo.productsForInvoice(id).all { it.status == RecordStatus.EXPORTED })
        assertEquals(RecordStatus.EXPORTED, db.invoices().get(id)!!.status)
        repo.setInvoiceStatus(id, RecordStatus.IMPORTED_CONFIRMED)
        assertTrue(repo.productsForInvoice(id).all { it.status == RecordStatus.IMPORTED_CONFIRMED })
        assertEquals(1, db.exports().all().first().size)
    }

    @Test fun analyzeWithoutKey_keepsPagesAsFailedRecord() = runBlocking {
        val page = File(ctx.cacheDir, "page.jpg").apply { writeBytes(byteArrayOf(9, 9, 9)) }
        val out = repo.analyze(listOf(StoredPage(page, "image/jpeg")))
        assertEquals(AiException.Kind.NO_KEY, out.error!!.kind)
        val inv = db.invoices().get(out.invoiceId)!!
        assertEquals(RecordStatus.FAILED, inv.status)
        assertEquals(1, db.invoices().filesNow(inv.id).size)
        assertNull(inv.aiRawJson)
    }

    @Test fun retryFailedInvoice_reusesRecordAndPages_noDuplicates() = runBlocking {
        val page = File(ctx.cacheDir, "retry.jpg").apply { writeBytes(byteArrayOf(7, 7, 7)) }
        val first = repo.analyze(listOf(StoredPage(page, "image/jpeg")))
        assertEquals(RecordStatus.FAILED, db.invoices().get(first.invoiceId)!!.status)
        val countBefore = db.invoices().count().first()
        // Two retries (e.g. double tap): still one record, still one page, original file kept.
        val r1 = repo.retryAnalysis(first.invoiceId)
        val r2 = repo.retryAnalysis(first.invoiceId)
        assertEquals(first.invoiceId, r1.invoiceId); assertEquals(first.invoiceId, r2.invoiceId)
        assertEquals(countBefore, db.invoices().count().first())
        assertEquals(1, db.invoices().filesNow(first.invoiceId).size)
        assertTrue(page.exists())
        val inv = db.invoices().get(first.invoiceId)!!
        assertEquals(RecordStatus.FAILED, inv.status)
        assertTrue(inv.errorMessage!!.startsWith("NO_KEY"))
        // A successful reading later turns the same record into a Draft with its rows.
        repo.saveExtraction(first.invoiceId, AiResult(ownerInvoice(), "{}", "test-fixture"), listOf(StoredPage(page, "image/jpeg")))
        assertEquals(RecordStatus.DRAFT, db.invoices().get(first.invoiceId)!!.status)
        assertEquals(9, db.invoices().linesNow(first.invoiceId).size)
        assertEquals(countBefore, db.invoices().count().first())
    }

    @Test fun dataSurvivesReopeningTheDatabase() = runBlocking {
        val id = importInvoice(ownerInvoice())
        repo.createAllUnmatched(id, null)
        db.close()
        db = open(); repo = Repository(ctx, db, SettingsStore(ctx))
        assertEquals(9, db.products().all().size)
        assertEquals(9, db.invoices().linesNow(id).size)
        assertEquals(9, db.products().all().count { p -> db.products().priceHistory(p.id).first().isNotEmpty() })
    }
}
