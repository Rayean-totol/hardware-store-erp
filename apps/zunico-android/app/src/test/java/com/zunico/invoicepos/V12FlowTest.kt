package com.zunico.invoicepos

import android.content.Context
import android.database.sqlite.SQLiteDatabase
import android.net.Uri
import androidx.room.Room
import androidx.test.core.app.ApplicationProvider
import com.zunico.invoicepos.ai.AiResult
import com.zunico.invoicepos.data.AppDatabase
import com.zunico.invoicepos.data.ExportKind
import com.zunico.invoicepos.data.InvoiceEntity
import com.zunico.invoicepos.data.LineDecision
import com.zunico.invoicepos.data.ProductEntity
import com.zunico.invoicepos.data.Readiness
import com.zunico.invoicepos.data.RecordStatus
import com.zunico.invoicepos.data.Repository
import com.zunico.invoicepos.data.SettingsStore
import com.zunico.invoicepos.data.StoredPage
import com.zunico.invoicepos.data.ValidationException
import com.zunico.invoicepos.domain.ExtractedInvoice
import com.zunico.invoicepos.domain.ExtractedLine
import com.zunico.invoicepos.excel.Cell
import com.zunico.invoicepos.excel.PosWorkbooks
import com.zunico.invoicepos.excel.TableReader
import com.zunico.invoicepos.excel.XlsxSheet
import com.zunico.invoicepos.excel.XlsxWriter
import kotlinx.coroutines.runBlocking
import org.json.JSONObject
import org.junit.After
import org.junit.Assert.assertEquals
import org.junit.Assert.assertFalse
import org.junit.Assert.assertTrue
import org.junit.Assert.fail
import org.junit.Before
import org.junit.Test
import org.junit.runner.RunWith
import org.robolectric.RobolectricTestRunner
import org.robolectric.annotation.Config
import java.io.File

/** V1.2: automatic preparation, readiness, single Product_Import export, confirmation, template check, DB migration. */
@RunWith(RobolectricTestRunner::class)
@Config(sdk = [34], application = android.app.Application::class)
class V12FlowTest {
    private lateinit var ctx: Context
    private lateinit var db: AppDatabase
    private lateinit var repo: Repository
    private lateinit var store: SettingsStore
    private lateinit var dbFile: File

    @Before fun setUp() {
        ctx = ApplicationProvider.getApplicationContext()
        dbFile = File(ctx.cacheDir, "v12-${System.nanoTime()}.db")
        db = open()
        store = SettingsStore(ctx)
        store.update(store.settings.value.copy(autoPrepare = true, autoBarcode = false, defaultCategory = "", blankSaleWhenMissing = false, templateSheet = null, templateHeaders = null))
        repo = Repository(ctx, db, store)
    }

    @After fun tearDown() { db.close() }

    private fun open() = Room.databaseBuilder(ctx, AppDatabase::class.java, dbFile.absolutePath)
        .allowMainThreadQueries().addMigrations(*AppDatabase.MIGRATIONS).build()

    private fun line(no: Int, en: String?, size: String?, qty: Double?, price: Double?, ref: String? = null, total: Double? = null) =
        ExtractedLine(no, 1, ref, null, en, null, size, null, qty, "PCS", null, price, null, 15.0, null,
            total ?: if (qty != null && price != null) qty * price else null, false, emptyList())

    /** The owner's page-1 values, used as a correct AI reply fixture (test data only). */
    private fun ownerInvoice(number: String = "INV-5501", first: ExtractedLine? = null) = ExtractedInvoice(
        "Test Hardware Trading", "مؤسسة اختبار", "300000000000003", number, "2026-12-01", "SAR", 1, 1,
        905.0, null, 135.75, 1040.75, 15.0, true,
        listOf(
            first ?: line(1, "PVC ELBOW", "1/2\"", 6.0, 12.0, "A100"), line(2, "BALL VALVE", "1/2\"", 6.0, 22.0, "A101"),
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

    @Test fun autoPrepare_createsReadyProducts_withoutAnyClicks() = runBlocking {
        val id = importInvoice(ownerInvoice())
        val r = repo.autoPrepare(id)
        assertEquals(9, r.created); assertEquals(0, r.linked); assertEquals(0, r.attention); assertFalse(r.duplicateInvoice)
        assertEquals(RecordStatus.READY, db.invoices().get(id)!!.status)
        val products = repo.productsForInvoice(id)
        assertTrue(products.all { it.status == RecordStatus.READY })
        assertEquals(9, products.mapNotNull { it.itemCode }.toSet().size)
        // Never invented: no barcode, no selling price; no opening stock.
        assertTrue(products.all { it.barcode == null && it.saleRate == null && it.initialQty == 0.0 })
        val ready = repo.readiness()
        assertEquals(9, ready.ready.size); assertEquals(0, ready.missingCount); assertEquals(0, ready.duplicateCount)
        assertEquals(9, ready.noSalePrice); assertEquals(9, ready.noCategory); assertEquals(9, ready.noBarcode)
        // Running again does nothing new.
        assertEquals(0, repo.autoPrepare(id).created)
        assertEquals(9, db.products().all().size)
    }

    @Test fun duplicateInvoice_isNotPrepared_untilUserSaysItIsNot() = runBlocking {
        val a = importInvoice(ownerInvoice()); repo.autoPrepare(a)
        val b = importInvoice(ownerInvoice())
        val r = repo.autoPrepare(b)
        assertTrue(r.duplicateInvoice); assertEquals(0, r.created); assertEquals(9, r.attention)
        assertEquals(9, db.products().all().size)
        // User: "not a duplicate" → each row has exactly one existing match, so it is linked, never created twice.
        val r2 = repo.autoPrepare(b, allowDuplicateInvoice = true)
        assertEquals(0, r2.created); assertEquals(9, r2.linked)
        assertEquals(9, db.products().all().size)
        assertTrue(db.invoices().linesNow(b).all { it.decision == LineDecision.LINKED })
    }

    @Test fun problemRow_waitsInMissingInfo_andIsCreatedAfterFix() = runBlocking {
        val id = importInvoice(ownerInvoice(first = line(1, "PVC ELBOW", "1/2\"", 6.0, null, "A100", total = null)))
        val r = repo.autoPrepare(id)
        assertEquals(8, r.created); assertEquals(1, r.attention)
        assertEquals(RecordStatus.DRAFT, db.invoices().get(id)!!.status)
        val bad = db.invoices().linesNow(id).first { it.lineNo == 1 }
        assertTrue(repo.lineProblems(bad).contains("MISSING_PRICE"))
        // The user types the price from the photo.
        repo.fixLine(bad.copy(unitPrice = 12.0, lineTotal = 72.0))
        val fixed = db.invoices().line(bad.id)!!
        assertEquals(LineDecision.NEW_PRODUCT, fixed.decision)
        assertEquals(12.0, db.products().get(fixed.productId!!)!!.purchaseRate!!, 0.0)
        assertEquals(RecordStatus.READY, db.invoices().get(id)!!.status)
    }

    @Test fun generatePosExcel_onlyProductImport_noAutoImported_andNoDoubleExport() = runBlocking {
        val a = importInvoice(ownerInvoice("A-1")); repo.autoPrepare(a)
        val b = importInvoice(ExtractedInvoice("Other Supplier", null, "300000000000011", "B-7", "2026-12-02", "SAR", 1, 1,
            30.0, null, 4.5, 34.5, 15.0, true, listOf(line(1, "WALL PLUG", "8mm", 10.0, 3.0, "W1")), emptyList(), null))
        repo.autoPrepare(b)
        val ready = repo.readiness().ready
        assertEquals(10, ready.size) // two invoices combined in one file
        val batch = repo.generateProductImport(ready)
        assertEquals(setOf(ExportKind.PRODUCT_IMPORT), batch.files.keys)
        val (sheet, rows) = TableReader.readFirstSheet(batch.files[ExportKind.PRODUCT_IMPORT]!!.inputStream())
        assertEquals("Sheet1", sheet); assertEquals(11, rows.size)
        assertEquals(PosWorkbooks.PRODUCT_IMPORT_HEADERS.map { it ?: "" }, rows[0])
        assertTrue(rows.drop(1).all { it[12] == "0" && it[4] == "0" && it[13] == "" && it[14] == "" })
        // Generating changes nothing.
        assertTrue(db.products().all().all { it.status == RecordStatus.READY })
        repo.recordExport(batch, ExportKind.PRODUCT_IMPORT, null)
        assertTrue(db.products().all().all { it.status == RecordStatus.EXPORTED })
        // Already exported products are not offered again unless re-export is chosen.
        assertEquals(0, repo.readiness().ready.size)
        assertEquals(10, repo.readiness(includeExported = true).ready.size)
        // Shared ≠ imported: only the explicit confirmation marks them.
        assertTrue(db.products().all().none { it.status == RecordStatus.IMPORTED_CONFIRMED })
        assertEquals(10, repo.confirmImported(batch.productIds))
        assertTrue(db.products().all().all { it.status == RecordStatus.IMPORTED_CONFIRMED })
        assertEquals(RecordStatus.IMPORTED_CONFIRMED, db.invoices().get(a)!!.status)
        assertEquals(0, repo.confirmImported(batch.productIds)) // idempotent
        try { repo.generateProductImport(emptyList()); fail() } catch (e: ValidationException) { assertEquals("xl_none", e.code) }
    }

    @Test fun readiness_conflicts_and_duplicateOk() = runBlocking {
        val id = importInvoice(ownerInvoice()); repo.autoPrepare(id)
        // A manual product with the same name and size as an invoice product → possible duplicate, kept out of the file.
        val dup = repo.saveProduct(ProductEntity(itemCode = "MAN-1", nameEn = "PVC ELBOW", size = "1/2\"", purchaseRate = 11.0))
        var r = repo.readiness()
        assertEquals(listOf(Readiness.Conflict.SAME_AS_LIBRARY_PRODUCT), r.conflicts[dup])
        assertTrue(r.ready.none { it.id == dup })
        repo.bulkEdit(listOf(dup), Repository.BulkEdit(duplicateOk = true))
        r = repo.readiness()
        assertTrue(r.ready.any { it.id == dup })
        // Same barcode on two products is never exported.
        val ids = repo.productsForInvoice(id).map { it.id }
        try { repo.generateProductImport(listOf(db.products().get(ids[0])!!.copy(barcode = "2000000000015"), db.products().get(ids[1])!!.copy(barcode = "2000000000015"))); fail() }
        catch (e: ValidationException) { assertEquals("xl_dup_barcodes", e.code) }
        // Missing purchase price blocks; missing selling price / category / barcode do not.
        val noPrice = repo.saveProduct(ProductEntity(itemCode = "MAN-2", nameEn = "HACKSAW"))
        assertEquals(listOf(Readiness.Missing.PRATE), repo.readiness().missing[noPrice])
    }

    @Test fun blankSaleOption_andAutoBarcode_andDefaultCategory() = runBlocking {
        store.update(store.settings.value.copy(blankSaleWhenMissing = true, autoBarcode = true, defaultCategory = "PLUMBING"))
        val id = importInvoice(ownerInvoice()); repo.autoPrepare(id)
        val ps = repo.productsForInvoice(id)
        assertTrue(ps.all { it.category == "PLUMBING" && it.barcode != null })
        assertEquals(9, ps.mapNotNull { it.barcode }.toSet().size)
        val rows = TableReader.readXlsx(repo.generateProductImport(repo.readiness().ready).files[ExportKind.PRODUCT_IMPORT]!!.inputStream())
        assertTrue(rows.drop(1).all { it[3] == "" && it[4] == "" && it[0] == "PLUMBING" && it[9].length == 13 })
    }

    @Test fun templateCheck_andCustomHeaders() = runBlocking {
        val exact = PosWorkbooks.PRODUCT_IMPORT_HEADERS.map { it.orEmpty() }
        fun write(sheet: String, header: List<String>): Uri {
            val f = File(ctx.cacheDir, "tpl${System.nanoTime()}.xlsx")
            f.outputStream().use { XlsxWriter.write(it, listOf(XlsxSheet(sheet, listOf(header.map { h -> h.takeIf { it.isNotEmpty() }?.let { Cell.Text(it) } },
                listOf(Cell.Text("X"), Cell.Text("ZN1"), Cell.Text("NAME")))))) }
            return Uri.fromFile(f)
        }
        val same = repo.checkTemplate(write("Sheet1", exact))
        assertTrue(same.identical && same.compatible); assertEquals(1, same.dataRows)
        val renamed = exact.toMutableList().also { it[10] = "MANUFACTURER"; it[15] = "Unit" }
        val r = repo.checkTemplate(write("Products", renamed))
        assertTrue(r.compatible); assertFalse(r.identical); assertEquals("Products", r.sheetName)
        repo.applyTemplate(r)
        val id = importInvoice(ownerInvoice()); repo.autoPrepare(id)
        val (sheet, rows) = TableReader.readFirstSheet(repo.generateProductImport(repo.readiness().ready).files[ExportKind.PRODUCT_IMPORT]!!.inputStream())
        assertEquals("Products", sheet); assertEquals("MANUFACTURER", rows[0][10]); assertEquals("Unit", rows[0][15])
        // Swapped columns are rejected and cannot be applied.
        val swapped = exact.toMutableList().also { it[1] = "ITEMNAME"; it[2] = "ITEMCODE" }
        val bad = repo.checkTemplate(write("Sheet1", swapped))
        assertFalse(bad.compatible)
        try { repo.applyTemplate(bad); fail() } catch (_: IllegalArgumentException) {}
        repo.resetTemplate()
        assertEquals(null, store.settings.value.templateHeaders)
    }

    @Test fun migration_1_to_2_keepsAllData() = runBlocking {
        db.close()
        val f = File(ctx.cacheDir, "v1-${System.nanoTime()}.db")
        val schema = JSONObject(File(listOf("schemas", "app/schemas").first { File(it).exists() }, "com.zunico.invoicepos.data.AppDatabase/1.json").readText()).getJSONObject("database")
        SQLiteDatabase.openOrCreateDatabase(f, null).use { s ->
            val ents = schema.getJSONArray("entities")
            for (i in 0 until ents.length()) {
                val e = ents.getJSONObject(i); val t = e.getString("tableName")
                s.execSQL(e.getString("createSql").replace("\${TABLE_NAME}", t))
                e.optJSONArray("indices")?.let { ix -> for (j in 0 until ix.length()) s.execSQL(ix.getJSONObject(j).getString("createSql").replace("\${TABLE_NAME}", t)) }
            }
            val q = schema.getJSONArray("setupQueries"); for (i in 0 until q.length()) s.execSQL(q.getString(i))
            s.execSQL("INSERT INTO products (itemCode,nameEn,normalizedName,unit,purchaseRate,vatPercent,cst,ptax,manufacturer,initialQty,status,existsInPos,createdAt,updatedAt) " +
                "VALUES ('ZN000777','OLD PRODUCT','old product','PC',5.5,15,0,0,'<NONE>',0,'EXPORTED',0,1,1)")
            s.version = 1
        }
        db = Room.databaseBuilder(ctx, AppDatabase::class.java, f.absolutePath).allowMainThreadQueries().addMigrations(*AppDatabase.MIGRATIONS).build()
        val all = db.products().all()
        assertEquals(1, all.size)
        assertEquals("ZN000777", all[0].itemCode); assertEquals(5.5, all[0].purchaseRate!!, 0.0)
        assertEquals(RecordStatus.EXPORTED, all[0].status); assertFalse(all[0].duplicateOk)
    }
}
