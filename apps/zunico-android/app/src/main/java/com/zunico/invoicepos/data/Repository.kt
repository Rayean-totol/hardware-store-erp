package com.zunico.invoicepos.data

import android.content.Context
import android.net.Uri
import androidx.room.withTransaction
import com.zunico.invoicepos.ai.AiException
import com.zunico.invoicepos.ai.AiResult
import com.zunico.invoicepos.ai.ClaudeInvoiceExtractor
import com.zunico.invoicepos.ai.PageInput
import com.zunico.invoicepos.domain.ExtractedInvoice
import com.zunico.invoicepos.domain.ExtractedLine
import com.zunico.invoicepos.domain.Gtin
import com.zunico.invoicepos.domain.InvoiceValidator
import com.zunico.invoicepos.domain.Matching
import com.zunico.invoicepos.domain.Money
import com.zunico.invoicepos.domain.Pricing
import com.zunico.invoicepos.excel.PosWorkbooks
import com.zunico.invoicepos.excel.TableReader
import com.zunico.invoicepos.excel.TemplateCheck
import com.zunico.invoicepos.excel.XlsxSheet
import com.zunico.invoicepos.excel.XlsxWriter
import com.zunico.invoicepos.util.Files
import kotlinx.coroutines.Dispatchers
import kotlinx.coroutines.sync.withLock
import kotlinx.coroutines.withContext
import java.io.File
import java.math.BigDecimal
import java.math.RoundingMode

/** A page the user added but which is not stored yet. */
data class PendingPage(val uri: Uri, val mime: String, val rotation: Int = 0, val label: String? = null, val newInvoice: Boolean = false)

data class StoredPage(val file: File, val mime: String)

data class AnalyzeOutcome(val invoiceId: Long, val error: AiException?, val prep: Repository.PrepResult? = null)

data class MatchResult(val product: ProductEntity?, val pos: PosProductEntity?, val reason: Matching.Reason)

class ValidationException(val code: String, val arg: String? = null) : Exception(code)

enum class ExportKind(val fileName: String) {
    PRODUCT_IMPORT("Product_Import.xlsx"),
    PURCHASE_RATE("Purchase_Rate_Update.xlsx"),
    SALE_RATE("Sale_Rate_Update.xlsx"),
    INVOICE_RECORD("Invoice_Record.xlsx"),
    PHOTO_REVIEW("Product_Photo_Review.xlsx"),
}

data class GeneratedBatch(val batchId: String, val files: Map<ExportKind, File>, val rowCounts: Map<ExportKind, Int>, val productIds: List<Long>, val invoiceId: Long?)

data class DuplicateReport(
    val barcodeConflicts: List<String>,
    val codeConflicts: List<String>,
    val nameMatches: List<String>,
    val invoiceDuplicates: List<String>,
)

class Repository(private val ctx: Context, val db: AppDatabase, val settings: SettingsStore) {

    private val invoices = db.invoices()
    private val products = db.products()
    private val barcodes = db.barcodes()
    private val catalog = db.catalog()

    /** SQLite limits bound parameters (999 on older Android): query ids in chunks. */
    private suspend fun byIds(ids: Collection<Long>): List<ProductEntity> =
        ids.distinct().chunked(500).flatMap { products.byIds(it) }.sortedBy { it.id }

    // ====================== invoice capture & AI ======================

    suspend fun storePages(pages: List<PendingPage>): List<StoredPage> = withContext(Dispatchers.IO) {
        val dir = File(Files.dir(ctx, "invoices"), Files.stamp()).apply { mkdirs() }
        pages.mapIndexed { i, p ->
            val bytes = Files.readBytes(ctx, p.uri)
            if (p.mime == "application/pdf") {
                val f = File(dir, "page_${i + 1}.pdf"); f.writeBytes(bytes); StoredPage(f, "application/pdf")
            } else {
                val f = File(dir, "page_${i + 1}.jpg"); f.writeBytes(Files.prepareImage(bytes, p.rotation)); StoredPage(f, "image/jpeg")
            }
        }
    }

    private fun pageCount(pages: List<StoredPage>) =
        pages.sumOf { if (it.mime == "application/pdf") maxOf(1, Files.pdfPageCount(it.file)) else 1 }

    /**
     * Saves the new pages on the invoice record first (a new record if needed), then sends every
     * page of the invoice to the AI. On failure the record is kept with status Failed (new
     * invoices) and the error message, so nothing is lost.
     */
    /** One AI run at a time, so a double tap or a retry cannot create a second record or run twice. */
    private val aiMutex = kotlinx.coroutines.sync.Mutex()

    /**
     * Reads an invoice with AI. With [existingInvoiceId] the same record is reused (retry or
     * added pages): its saved pages are sent again, no new invoice record is created, and rows
     * already linked to products or skipped are kept.
     */
    suspend fun analyze(newPages: List<StoredPage>, existingInvoiceId: Long? = null): AnalyzeOutcome = aiMutex.withLock {
        withContext(Dispatchers.IO) { analyzeLocked(newPages, existingInvoiceId) }
    }

    /** Retry AI analysis for a saved (e.g. Failed) invoice using its stored pages. */
    suspend fun retryAnalysis(invoiceId: Long): AnalyzeOutcome = analyze(emptyList(), invoiceId)

    private suspend fun analyzeLocked(newPages: List<StoredPage>, existingInvoiceId: Long?): AnalyzeOutcome {
        val existing = existingInvoiceId?.let { invoices.get(it) }
        require(existingInvoiceId == null || existing != null) { "Invoice $existingInvoiceId not found" }
        val id = existingInvoiceId ?: invoices.insert(InvoiceEntity(status = RecordStatus.DRAFT))
        attachFiles(id, newPages)
        val all = invoices.filesNow(id).map { StoredPage(File(it.path), it.mimeType) }.filter { it.file.exists() }
        invoices.get(id)?.let { invoices.update(it.copy(pagesUploaded = pageCount(all), updatedAt = now())) }
        val s = settings.settings.value
        return try {
            if (all.isEmpty()) throw AiException(AiException.Kind.BAD_REPLY, "No saved pages for this invoice")
            val key = settings.apiKey()
            if (key.isNullOrBlank()) throw AiException(AiException.Kind.NO_KEY, "No API key")
            val inputs = all.map { if (it.mime == "application/pdf") PageInput.Pdf(it.file.readBytes()) else PageInput.Image(it.file.readBytes()) }
            val result = ClaudeInvoiceExtractor(key, s.model).extract(inputs)
            saveExtraction(id, result, all)
            val prep = if (s.autoPrepare) autoPrepare(id) else null
            AnalyzeOutcome(id, null, prep)
        } catch (e: AiException) {
            invoices.get(id)?.let {
                val failed = existingInvoiceId == null || it.status == RecordStatus.FAILED || it.aiRawJson == null
                invoices.update(it.copy(status = if (failed) RecordStatus.FAILED else it.status, errorMessage = "${e.kind}: ${e.message}", updatedAt = now()))
            }
            AnalyzeOutcome(id, e)
        }
    }

    private suspend fun attachFiles(invoiceId: Long, pages: List<StoredPage>) {
        val start = invoices.filesNow(invoiceId).size
        pages.forEachIndexed { i, p -> invoices.insertFile(InvoiceFileEntity(invoiceId = invoiceId, path = p.file.absolutePath, mimeType = p.mime, pageIndex = start + i)) }
    }

    private fun now() = System.currentTimeMillis()

    internal suspend fun saveExtraction(id: Long, result: AiResult, allPages: List<StoredPage>) = db.withTransaction {
        val x = result.invoice
        val s = settings.settings.value
        val base = invoices.get(id)!!
        val supplierId = findOrCreateSupplier(x.supplierName, x.supplierNameAr, x.supplierVatNumber)
        invoices.update(base.copy(
            supplierId = supplierId, supplierName = x.supplierName, supplierNameAr = x.supplierNameAr,
            supplierVat = x.supplierVatNumber, invoiceNumber = x.invoiceNumber, invoiceDate = x.invoiceDate, currency = x.currency ?: "SAR",
            subtotal = x.subtotal, discountTotal = x.discountTotal, totalVat = x.totalVat, grandTotal = x.grandTotal,
            vatPercent = x.vatPercent ?: s.defaultVat, pagesUploaded = pageCount(allPages), totalPagesShown = x.totalPagesShown,
            totalsForWholeInvoice = x.totalsAreForWholeInvoice,
            status = if (base.status == RecordStatus.FAILED) RecordStatus.DRAFT else base.status,
            aiModel = result.model, aiRawJson = result.rawJson, aiNotes = x.notes, errorMessage = null, updatedAt = now(),
        ))
        // Re-analysis replaces only rows that have not been linked to a product or skipped.
        val kept = invoices.linesNow(id)
        kept.filter { it.productId == null && it.decision != LineDecision.SKIPPED }.forEach { invoices.deleteUnlinkedLine(it.id) }
        val keptNos = kept.filter { it.productId != null || it.decision == LineDecision.SKIPPED }.map { it.lineNo }.toSet()
        x.lines.forEachIndexed { i, l ->
            val e = lineEntity(id, i, l)
            if (e.lineNo !in keptNos) invoices.insertLine(e)
        }
        revalidate(id)
    }

    private fun lineEntity(invoiceId: Long, index: Int, l: ExtractedLine) = InvoiceLineEntity(
        invoiceId = invoiceId, lineNo = l.lineNo ?: (index + 1), sourcePage = l.sourcePage, supplierItemRef = l.supplierItemRef,
        barcode = null, barcodeRaw = l.barcode, nameEn = l.nameEn, nameAr = l.nameAr, size = l.size, brand = l.brand,
        quantity = l.quantity, unit = l.unit, piecesPerPack = l.piecesPerPack, unitPrice = l.unitPrice, discount = l.discount,
        vatPercent = l.vatPercent, vatAmount = l.vatAmount, lineTotal = l.lineTotal, lineTotalIncludesVat = l.lineTotalIncludesVat,
        issuesText = if (l.uncertainFields.isEmpty()) null else "AI_UNCERTAIN: " + l.uncertainFields.joinToString(),
    )

    private fun InvoiceLineEntity.toExtracted(): ExtractedLine = ExtractedLine(
        lineNo, sourcePage, supplierItemRef, barcodeRaw, nameEn, nameAr, size, brand, quantity, unit, piecesPerPack,
        unitPrice, discount, vatPercent, vatAmount, lineTotal, lineTotalIncludesVat,
        issuesText?.takeIf { it.startsWith("AI_UNCERTAIN: ") }?.lineSequence()?.first()?.removePrefix("AI_UNCERTAIN: ")
            ?.split(", ")?.filter { it.isNotBlank() } ?: emptyList(),
    )

    /** Re-runs all arithmetic checks after an edit and stores the issues on the invoice and rows. */
    suspend fun revalidate(invoiceId: Long) {
        val inv = invoices.get(invoiceId) ?: return
        val lines = invoices.linesNow(invoiceId)
        val ex = ExtractedInvoice(inv.supplierName, inv.supplierNameAr, inv.supplierVat, inv.invoiceNumber, inv.invoiceDate, inv.currency,
            null, inv.totalPagesShown, inv.subtotal, inv.discountTotal, inv.totalVat, inv.grandTotal, inv.vatPercent,
            inv.totalsForWholeInvoice, lines.map { if (it.reviewed) it.toExtracted().copy(uncertainFields = emptyList()) else it.toExtracted() },
            emptyList(), inv.aiNotes)
        val r = InvoiceValidator.validate(ex, inv.pagesUploaded, inv.vatPercent ?: settings.settings.value.defaultVat)
        lines.forEachIndexed { i, l ->
            val c = r.lineChecks[i]
            val uncertain = l.toExtracted().uncertainFields
            val text = buildList {
                if (uncertain.isNotEmpty()) add("AI_UNCERTAIN: " + uncertain.joinToString(", "))
                c.issues.filter { it.code != InvoiceValidator.Code.AI_UNCERTAIN }.forEach { add("${it.code}: ${it.detail}") }
            }.joinToString("\n").ifBlank { null }
            invoices.updateLine(l.copy(barcode = c.barcodeAccepted, issuesText = text, needsReview = !l.reviewed && c.issues.isNotEmpty()))
        }
        val dupes = findDuplicateInvoices(inv)
        val headerText = (r.headerIssues.map { "${it.code}: ${it.detail}" } +
            dupes.map { "DUPLICATE: #${it.id} ${it.supplierName ?: ""} ${it.invoiceNumber ?: ""} ${it.invoiceDate ?: ""}".trim() })
            .joinToString("\n").ifBlank { null }
        invoices.update(inv.copy(issuesText = headerText, updatedAt = now()))
    }

    private suspend fun findOrCreateSupplier(name: String?, nameAr: String?, vat: String?): Long? {
        val display = name?.takeIf { it.isNotBlank() } ?: nameAr?.takeIf { it.isNotBlank() } ?: return null
        val vatClean = vat?.filter { it.isDigit() }?.takeIf { it.length >= 10 }
        vatClean?.let { v -> db.suppliers().byVat(v)?.let { return it.id } }
        val norm = Matching.normalize(display)
        db.suppliers().byNormalizedName(norm)?.let { existing ->
            if (existing.vatNumber == null && vatClean != null) db.suppliers().update(existing.copy(vatNumber = vatClean, updatedAt = now()))
            return existing.id
        }
        return db.suppliers().insert(SupplierEntity(name = display, nameAr = nameAr, normalizedName = norm, vatNumber = vatClean))
    }

    /** Same supplier + same invoice number, or same supplier + date + grand total. */
    suspend fun findDuplicateInvoices(inv: InvoiceEntity): List<InvoiceEntity> {
        val num = Matching.normalize(inv.invoiceNumber).replace(" ", "")
        val sup = Matching.normalize(inv.supplierName ?: inv.supplierNameAr)
        return invoices.allExcept(inv.id).filter { o ->
            val sameSupplier = (inv.supplierId != null && inv.supplierId == o.supplierId) ||
                (sup.isNotEmpty() && sup == Matching.normalize(o.supplierName ?: o.supplierNameAr))
            val oNum = Matching.normalize(o.invoiceNumber).replace(" ", "")
            (sameSupplier && num.isNotEmpty() && num == oNum) ||
                (sameSupplier && inv.invoiceDate != null && inv.invoiceDate == o.invoiceDate && Money.close(inv.grandTotal, o.grandTotal, BigDecimal("0.01"))) ||
                (num.isNotEmpty() && num == oNum && Money.close(inv.grandTotal, o.grandTotal, BigDecimal("0.01")))
        }
    }

    suspend fun updateInvoiceHeader(inv: InvoiceEntity) {
        val supplierId = findOrCreateSupplier(inv.supplierName, inv.supplierNameAr, inv.supplierVat)
        invoices.update(inv.copy(supplierId = supplierId, updatedAt = now()))
        revalidate(inv.id)
    }

    suspend fun updateLine(line: InvoiceLineEntity) {
        invoices.updateLine(line)
        revalidate(line.invoiceId)
    }

    suspend fun addLine(invoiceId: Long) {
        val next = (invoices.linesNow(invoiceId).maxOfOrNull { it.lineNo } ?: 0) + 1
        invoices.insertLine(InvoiceLineEntity(invoiceId = invoiceId, lineNo = next, needsReview = true))
        revalidate(invoiceId)
    }

    suspend fun setInvoiceStatus(id: Long, status: RecordStatus) = db.withTransaction {
        val inv = invoices.get(id) ?: return@withTransaction
        invoices.update(inv.copy(status = status, updatedAt = now()))
        val linked = products.forInvoice(id)
        when (status) {
            RecordStatus.READY -> linked.filter { it.status == RecordStatus.DRAFT }.forEach { products.update(it.copy(status = RecordStatus.READY, updatedAt = now())) }
            RecordStatus.IMPORTED_CONFIRMED -> linked.filter { it.status == RecordStatus.EXPORTED }
                .forEach { products.update(it.copy(status = RecordStatus.IMPORTED_CONFIRMED, updatedAt = now())) }
            else -> {}
        }
    }

    // ====================== matching & product creation ======================

    private fun ProductEntity.candidate() = Matching.Candidate(barcode, nameEn, nameAr, size, brand, supplierItemRef, supplierId, itemCode)

    suspend fun matchesForLine(line: InvoiceLineEntity): List<MatchResult> {
        val inv = invoices.get(line.invoiceId)
        val c = Matching.Candidate(line.barcode, line.nameEn, line.nameAr, line.size, line.brand, line.supplierItemRef, inv?.supplierId)
        val out = ArrayList<MatchResult>()
        for (p in products.all()) {
            if (p.id == line.productId) continue
            Matching.compare(c, p.candidate())?.let { out += MatchResult(p, null, it) }
        }
        for (p in catalog.allPos()) {
            val r = Matching.compare(c, Matching.Candidate(p.barcode, p.name, p.name, null, null)) ?: continue
            // POS names usually contain the size; compare the full display name instead.
            val reason = if (r == Matching.Reason.SAME_NAME_DIFFERENT_SIZE) {
                if (Matching.normalize(Matching.displayName(line.nameEn, line.size)) == p.normalizedName) Matching.Reason.SAME_NAME_SIZE_BRAND else null
            } else r
            if (reason != null) out += MatchResult(null, p, reason)
        }
        // Also catch POS names that include the size: "PVC ELBOW 1/2"" vs line name+size.
        val full = Matching.normalize(Matching.displayName(line.nameEn, line.size))
        if (full.isNotEmpty()) catalog.posByName(full).forEach { p -> if (out.none { it.pos?.id == p.id }) out += MatchResult(null, p, Matching.Reason.SAME_NAME_SIZE_BRAND) }
        return out.sortedBy { it.reason.ordinal }
    }

    private fun normalizeUnit(u: String?): String {
        val t = u?.trim()?.uppercase().orEmpty()
        return when (t) {
            "", "PC", "PCS", "PIECE", "PIECES", "EA", "EACH", "NOS", "NO", "حبة", "حبه", "قطعة", "قطعه" -> settings.settings.value.defaultUnit
            "كرتون", "CARTON", "CTN" -> "CTN"
            "علبة", "علبه", "BOX", "BX" -> "BOX"
            "متر", "M", "MTR", "METER" -> "M"
            "لفة", "لفه", "ROLL", "RL" -> "ROLL"
            else -> t
        }
    }

    /** Effective purchase price per invoice unit (after row discount). Null if not readable. */
    fun purchaseRateOf(l: InvoiceLineEntity): Double? {
        val price = l.unitPrice ?: return null
        val qty = l.quantity
        val disc = l.discount ?: 0.0
        if (disc <= 0.0 || qty == null || qty <= 0.0) return price
        return BigDecimal.valueOf(qty).multiply(BigDecimal.valueOf(price)).subtract(BigDecimal.valueOf(disc))
            .divide(BigDecimal.valueOf(qty), 4, RoundingMode.HALF_UP).toDouble()
    }

    /** Is this barcode free to assign to [productId]? Checks products, barcode history and the POS list. */
    suspend fun barcodeConflict(barcode: String, productId: Long?, allowPosItemCode: String? = null): String? {
        products.byBarcode(barcode)?.let { if (it.id != productId) return "PRODUCT:" + (it.itemCode ?: it.nameEn ?: it.nameAr ?: "#${it.id}") }
        barcodes.get(barcode)?.let { h -> if (h.productId != null && h.productId != productId) return "HISTORY" }
        catalog.posByBarcode(barcode).firstOrNull { allowPosItemCode == null || it.itemCode != allowPosItemCode }?.let {
            return "POS:" + (it.itemCode ?: it.name ?: "")
        }
        return null
    }

    /**
     * Creates a library product from an invoice row: invoice name, size, brand, purchase rate
     * and VAT; a new internal item code; the printed barcode only if it is valid and free (else
     * an in-store barcode when that setting is on). Selling price is never invented.
     */
    suspend fun createProductFromLine(lineId: Long, category: String?): Long = db.withTransaction {
        val l = invoices.line(lineId) ?: throw ValidationException("missing_line")
        if (l.productId != null) return@withTransaction l.productId
        if (l.nameEn.isNullOrBlank() && l.nameAr.isNullOrBlank()) throw ValidationException("prod_err_name")
        val inv = invoices.get(l.invoiceId)
        val s = settings.settings.value
        val printed = l.barcode?.takeIf { barcodeConflict(it, null) == null }
        val generated = if (printed == null && s.autoBarcode) generateBarcode(null) else null
        val barcode = printed ?: generated
        val rate = purchaseRateOf(l)
        val p0 = ProductEntity(
            itemCode = generateItemCode(),
            nameEn = l.nameEn, nameAr = l.nameAr, normalizedName = Matching.normalize(l.nameEn ?: l.nameAr), size = l.size, brand = l.brand,
            category = (category ?: s.defaultCategory).takeIf { it.isNotBlank() }, barcode = barcode,
            barcodeSource = when { printed != null -> BarcodeSource.INVOICE.name; generated != null -> BarcodeSource.GENERATED.name; else -> null },
            supplierItemRef = l.supplierItemRef, supplierId = inv?.supplierId, unit = normalizeUnit(l.unit), purchaseRate = rate,
            vatPercent = l.vatPercent ?: inv?.vatPercent ?: s.defaultVat, manufacturer = s.defaultManufacturer,
            piecesPerBox = l.piecesPerPack, status = RecordStatus.DRAFT, sourceInvoiceId = l.invoiceId,
            notes = if (l.barcode != null && printed == null) "Invoice barcode ${l.barcode} already in use; not assigned." else null,
        )
        val p = p0.copy(status = Readiness.statusFor(p0))
        val id = products.insert(p)
        printed?.let { barcodes.insert(BarcodeHistoryEntity(it, id, BarcodeSource.INVOICE.name, "Invoice #${l.invoiceId}")) }
        generated?.let { barcodes.attach(it, id) }
        if (rate != null) products.insertPrice(PriceHistoryEntity(productId = id, kind = "PURCHASE", oldValue = null, newValue = rate, source = "INVOICE", invoiceId = l.invoiceId))
        invoices.updateLine(l.copy(productId = id, decision = LineDecision.NEW_PRODUCT))
        id
    }

    /** Links a row to an existing product. The product is NOT changed; the invoice price is only recorded. */
    suspend fun linkLine(lineId: Long, productId: Long) = db.withTransaction {
        val l = invoices.line(lineId) ?: return@withTransaction
        val p = products.get(productId) ?: return@withTransaction
        invoices.updateLine(l.copy(productId = productId, decision = LineDecision.LINKED))
        purchaseRateOf(l)?.let { rate ->
            products.insertPrice(PriceHistoryEntity(productId = productId, kind = "INVOICE_PRICE", oldValue = p.purchaseRate, newValue = rate, source = "INVOICE", invoiceId = l.invoiceId))
        }
    }

    /** Creates a library record for a product that already exists in the POS (for rate update files only). */
    suspend fun linkLineToPos(lineId: Long, pos: PosProductEntity, category: String?): Long = db.withTransaction {
        val l = invoices.line(lineId) ?: throw ValidationException("missing_line")
        val existing = pos.itemCode?.let { products.byItemCode(it) } ?: pos.barcode?.let { products.byBarcode(it) }
        if (existing != null) { linkLine(lineId, existing.id); return@withTransaction existing.id }
        val inv = invoices.get(l.invoiceId)
        val s = settings.settings.value
        val barcode = pos.barcode?.takeIf { it.isNotBlank() && products.byBarcode(it) == null }
        val p = ProductEntity(
            itemCode = pos.itemCode, nameEn = l.nameEn ?: pos.name, nameAr = l.nameAr, normalizedName = Matching.normalize(l.nameEn ?: pos.name),
            size = l.size, brand = l.brand, category = pos.category ?: category, barcode = barcode, barcodeSource = barcode?.let { BarcodeSource.POS_IMPORT.name },
            supplierItemRef = l.supplierItemRef, supplierId = inv?.supplierId, unit = normalizeUnit(l.unit), purchaseRate = purchaseRateOf(l),
            vatPercent = l.vatPercent ?: inv?.vatPercent ?: s.defaultVat, manufacturer = s.defaultManufacturer, piecesPerBox = l.piecesPerPack,
            status = RecordStatus.IMPORTED_CONFIRMED, existsInPos = true, sourceInvoiceId = l.invoiceId,
        )
        val id = products.insert(p)
        barcode?.let { barcodes.insert(BarcodeHistoryEntity(it, id, BarcodeSource.POS_IMPORT.name, "POS list")) }
        p.purchaseRate?.let { products.insertPrice(PriceHistoryEntity(productId = id, kind = "PURCHASE", oldValue = null, newValue = it, source = "INVOICE", invoiceId = l.invoiceId)) }
        invoices.updateLine(l.copy(productId = id, decision = LineDecision.LINKED))
        id
    }

    suspend fun skipLine(lineId: Long) {
        invoices.line(lineId)?.let { invoices.updateLine(it.copy(decision = LineDecision.SKIPPED)) }
    }

    /** Creates products for rows with no possible match; rows with a possible match wait for a decision. */
    suspend fun createAllUnmatched(invoiceId: Long, category: String?): Pair<Int, Int> {
        var created = 0; var waiting = 0
        for (l in invoices.linesNow(invoiceId)) {
            if (l.productId != null || l.decision == LineDecision.SKIPPED) continue
            if (l.nameEn.isNullOrBlank() && l.nameAr.isNullOrBlank()) { waiting++; continue }
            val m = matchesForLine(l).filter { it.reason != Matching.Reason.SAME_NAME_DIFFERENT_SIZE }
            if (m.isNotEmpty()) { waiting++; continue }
            createProductFromLine(l.id, category); created++
        }
        return created to waiting
    }

    // ====================== products ======================

    suspend fun saveProduct(p0: ProductEntity): Long = db.withTransaction {
        val p = p0.copy(
            itemCode = p0.itemCode?.trim()?.takeIf { it.isNotEmpty() },
            barcode = p0.barcode?.trim()?.takeIf { it.isNotEmpty() },
            category = p0.category?.trim()?.takeIf { it.isNotEmpty() },
            normalizedName = Matching.normalize(p0.nameEn ?: p0.nameAr),
            updatedAt = now(),
        ).let { it.copy(status = Readiness.statusFor(it)) }
        if (p.nameEn.isNullOrBlank() && p.nameAr.isNullOrBlank()) throw ValidationException("prod_err_name")
        val old = if (p.id != 0L) products.get(p.id) else null
        p.barcode?.let { b ->
            if (b.all { it.isDigit() } && b.length in setOf(8, 12, 13, 14) && !Gtin.isValid(b)) throw ValidationException("prod_err_barcode_invalid")
            if (b != old?.barcode) {
                val conflict = barcodeConflict(b, p.id.takeIf { it != 0L }, if (p.existsInPos) p.itemCode else null)
                when {
                    conflict == null -> {}
                    conflict == "HISTORY" -> throw ValidationException("prod_err_barcode_history")
                    else -> throw ValidationException("prod_err_barcode_used", conflict.substringAfter(':'))
                }
            }
        }
        p.itemCode?.let { c ->
            if (c != old?.itemCode) {
                products.byItemCode(c)?.let { if (it.id != p.id) throw ValidationException("prod_err_code_used", it.nameEn ?: it.nameAr) }
                if (!p.existsInPos) catalog.posByItemCode(c).firstOrNull()?.let { throw ValidationException("prod_err_code_used", "POS: " + (it.name ?: c)) }
            }
        }
        val id = if (old == null) products.insert(p.copy(id = 0)) else { products.update(p); p.id }
        if (p.barcode != null && p.barcode != old?.barcode) {
            val src = p.barcodeSource ?: BarcodeSource.MANUAL.name
            barcodes.insert(BarcodeHistoryEntity(p.barcode, id, src, null)); barcodes.attach(p.barcode, id)
        }
        if (old?.purchaseRate != p.purchaseRate && (old != null || p.purchaseRate != null))
            products.insertPrice(PriceHistoryEntity(productId = id, kind = "PURCHASE", oldValue = old?.purchaseRate, newValue = p.purchaseRate, source = "MANUAL"))
        if (old?.saleRate != p.saleRate && (old != null || p.saleRate != null))
            products.insertPrice(PriceHistoryEntity(productId = id, kind = "SALE", oldValue = old?.saleRate, newValue = p.saleRate, source = "MANUAL"))
        id
    }

    private suspend fun counter(name: String, default: Long) = catalog.counter(name) ?: default

    suspend fun nextCounters(): Pair<Long, Long> = counter(C_CODE, 1) to counter(C_BARCODE, 1)

    suspend fun setCounters(code: Long?, barcode: Long?) {
        code?.let { if (it >= counter(C_CODE, 1)) catalog.setCounter(CounterEntity(C_CODE, it)) else throw ValidationException("set_counter_error") }
        barcode?.let { if (it >= counter(C_BARCODE, 1)) catalog.setCounter(CounterEntity(C_BARCODE, it)) else throw ValidationException("set_counter_error") }
    }

    /** Next free internal item code (prefix + zero-padded number), skipping codes in use anywhere. */
    suspend fun generateItemCode(): String = db.withTransaction {
        val s = settings.settings.value
        var n = counter(C_CODE, 1)
        while (true) {
            val code = s.itemCodePrefix + n.toString().padStart(s.itemCodeDigits, '0')
            n++
            if (products.byItemCode(code) == null && catalog.posByItemCode(code).isEmpty()) {
                catalog.setCounter(CounterEntity(C_CODE, n)); return@withTransaction code
            }
        }
        @Suppress("UNREACHABLE_CODE") ""
    }

    /** Next free in-store EAN-13, recorded permanently in barcode history at once. */
    suspend fun generateBarcode(productId: Long?): String = db.withTransaction {
        val prefix = settings.settings.value.barcodePrefix.takeIf { it.length == 2 && it[0] == '2' && it[1].isDigit() } ?: "20"
        var n = counter(C_BARCODE, 1)
        while (true) {
            val b = Gtin.makeInStoreEan13(prefix, n)
            n++
            if (barcodes.get(b) == null && products.byBarcode(b) == null && catalog.posByBarcode(b).isEmpty()) {
                barcodes.insert(BarcodeHistoryEntity(b, productId, BarcodeSource.GENERATED.name, null))
                catalog.setCounter(CounterEntity(C_BARCODE, n))
                return@withTransaction b
            }
        }
        @Suppress("UNREACHABLE_CODE") ""
    }

    suspend fun generateMissing(ids: List<Long>): Pair<Int, Int> {
        var codes = 0; var bcs = 0
        for (p in byIds(ids)) {
            if (p.existsInPos) continue
            var q = p
            if (q.itemCode == null) { q = q.copy(itemCode = generateItemCode()); codes++ }
            if (q.barcode == null) { q = q.copy(barcode = generateBarcode(q.id), barcodeSource = BarcodeSource.GENERATED.name); bcs++ }
            if (q != p) saveProduct(q)
        }
        return codes to bcs
    }

    data class BulkEdit(
        val markup: Double? = null, val sale: Double? = null, val roundStep: Double? = null, val category: String? = null,
        val status: RecordStatus? = null, val unit: String? = null, val vat: Double? = null,
        val generateCodes: Boolean = false, val generateBarcodes: Boolean = false, val duplicateOk: Boolean? = null,
    )

    suspend fun bulkEdit(ids: List<Long>, e: BulkEdit): Int {
        var n = 0
        val s = settings.settings.value
        for (p in byIds(ids)) {
            var q = p
            if (e.markup != null && p.purchaseRate != null) {
                var sale = Pricing.saleFromMarkup(p.purchaseRate, e.markup)
                if (s.saleIncludesVat) sale = Pricing.addVat(sale, p.vatPercent)
                q = q.copy(saleRate = e.roundStep?.let { Pricing.roundUp(sale, it) } ?: sale)
            }
            if (e.sale != null) q = q.copy(saleRate = e.roundStep?.let { Pricing.roundUp(e.sale, it) } ?: e.sale)
            if (e.category != null) q = q.copy(category = e.category.trim().ifEmpty { null })
            if (e.unit != null && e.unit.isNotBlank()) q = q.copy(unit = e.unit.trim().uppercase())
            if (e.vat != null) q = q.copy(vatPercent = e.vat)
            if (e.duplicateOk != null) q = q.copy(duplicateOk = e.duplicateOk)
            if (!p.existsInPos && e.generateCodes && q.itemCode == null) q = q.copy(itemCode = generateItemCode())
            if (!p.existsInPos && e.generateBarcodes && q.barcode == null) q = q.copy(barcode = generateBarcode(q.id), barcodeSource = BarcodeSource.GENERATED.name)
            if (e.status != null && e.status != RecordStatus.IMPORTED_CONFIRMED) q = q.copy(status = e.status)
            if (q != p) { saveProduct(q); n++ }
        }
        return n
    }

    suspend fun savePhoto(productId: Long, uri: Uri) = withContext(Dispatchers.IO) {
        val p = products.get(productId) ?: return@withContext
        val f = File(Files.dir(ctx, "product_photos"), "p${productId}_${now()}.jpg")
        f.writeBytes(Files.prepareImage(Files.readBytes(ctx, uri), maxEdge = 900, enhance = false))
        products.update(p.copy(photoPath = f.absolutePath, updatedAt = now()))
    }

    suspend fun removePhoto(productId: Long) {
        val p = products.get(productId) ?: return
        products.update(p.copy(photoPath = null, updatedAt = now()))
    }

    // ====================== exports ======================

    data class ExportCheck(
        val total: Int, val exportable: List<ProductEntity>, val posExisting: Int, val missingCode: Int, val missingSale: Int,
        val missingPurchase: Int, val missingBarcode: Int, val missingCategory: Int, val duplicateBarcodes: Int,
    )

    fun check(list: List<ProductEntity>): ExportCheck {
        val dupBarcodes = list.mapNotNull { it.barcode }.groupingBy { it }.eachCount().count { it.value > 1 }
        val newOnes = list.filter { !it.existsInPos }
        return ExportCheck(
            total = list.size,
            exportable = newOnes.filter { it.itemCode != null && (!it.nameEn.isNullOrBlank() || !it.nameAr.isNullOrBlank()) },
            posExisting = list.size - newOnes.size,
            missingCode = list.count { it.itemCode == null },
            missingSale = list.count { it.saleRate == null },
            missingPurchase = list.count { it.purchaseRate == null },
            missingBarcode = newOnes.count { it.barcode == null },
            missingCategory = newOnes.count { it.category.isNullOrBlank() },
            duplicateBarcodes = dupBarcodes,
        )
    }

    suspend fun productsForIds(ids: List<Long>) = byIds(ids)
    suspend fun productsForInvoice(invoiceId: Long) = products.forInvoice(invoiceId)
    suspend fun allProducts() = products.all()

    /** Builds the five workbooks into app storage. Nothing is marked exported until saved or shared. */
    suspend fun generate(list: List<ProductEntity>, invoiceId: Long?): GeneratedBatch = withContext(Dispatchers.IO) {
        val c = check(list)
        if (c.duplicateBarcodes > 0) throw ValidationException("xl_dup_barcodes", c.duplicateBarcodes.toString())
        val s = settings.settings.value
        val batch = Files.stamp()
        val dir = File(Files.dir(ctx, "exports"), batch).apply { mkdirs() }
        val withCode = list.filter { it.itemCode != null }
        val invoiceIds = (listOfNotNull(invoiceId) + list.mapNotNull { it.sourceInvoiceId }).distinct()
        val invEntries = invoiceIds.mapNotNull { id ->
            invoices.get(id)?.let { inv ->
                val ls = invoices.linesNow(id)
                Triple(inv, ls, byIds(ls.mapNotNull { it.productId }).associateBy { it.id })
            }
        }
        val sheets: Map<ExportKind, List<XlsxSheet>> = mapOf(
            ExportKind.PRODUCT_IMPORT to listOf(PosWorkbooks.productImport(c.exportable, s.exportOptions())),
            ExportKind.PURCHASE_RATE to listOf(PosWorkbooks.purchaseRateUpdate(withCode.filter { it.purchaseRate != null })),
            ExportKind.SALE_RATE to listOf(PosWorkbooks.saleRateUpdate(withCode.filter { it.saleRate != null })),
            ExportKind.INVOICE_RECORD to PosWorkbooks.invoiceRecord(invEntries),
            ExportKind.PHOTO_REVIEW to listOf(PosWorkbooks.photoReview(list) { p ->
                p.photoPath?.let { path -> File(path).takeIf { it.exists() }?.readBytes()?.let { it to "jpeg" } }
            }),
        )
        val files = sheets.mapValues { (k, sh) -> File(dir, k.fileName).also { f -> f.outputStream().use { XlsxWriter.write(it, sh) } } }
        val counts = sheets.mapValues { (_, sh) -> (sh.first().rows.size - 1).coerceAtLeast(0) }
        GeneratedBatch(batch, files, counts, list.map { it.id }, invoiceId)
    }

    /** Records an export (saved to Downloads or shared). Product_Import marks products Exported, never Imported. */
    suspend fun recordExport(batch: GeneratedBatch, kind: ExportKind, downloadsUri: String?) = db.withTransaction {
        val file = batch.files[kind] ?: return@withTransaction
        db.exports().insert(ExportEntity(batchId = batch.batchId, fileName = kind.fileName, kind = kind.name, downloadsUri = downloadsUri,
            localPath = file.absolutePath, invoiceId = batch.invoiceId, rowCount = batch.rowCounts[kind] ?: 0, productIds = batch.productIds.joinToString(",")))
        if (kind == ExportKind.PRODUCT_IMPORT) {
            byIds(batch.productIds).filter { !it.existsInPos && it.itemCode != null && it.status in setOf(RecordStatus.DRAFT, RecordStatus.READY, RecordStatus.HOLD, RecordStatus.FAILED) }
                .forEach { products.update(it.copy(status = RecordStatus.EXPORTED, updatedAt = now())) }
            val invIds = (listOfNotNull(batch.invoiceId) + byIds(batch.productIds).mapNotNull { it.sourceInvoiceId }).distinct()
            invIds.forEach { id -> invoices.get(id)?.let { if (it.status == RecordStatus.DRAFT || it.status == RecordStatus.READY) invoices.update(it.copy(status = RecordStatus.EXPORTED, updatedAt = now())) } }
        }
    }

    suspend fun saveToDownloads(batch: GeneratedBatch, kind: ExportKind): String = withContext(Dispatchers.IO) {
        val f = batch.files[kind] ?: error("missing file")
        val (uri, path) = Files.saveToDownloads(ctx, f, batch.batchId)
        recordExport(batch, kind, uri?.toString())
        path
    }

    // ====================== POS list & duplicate report ======================

    data class PosImport(val count: Int, val categories: Int, val columns: String)

    suspend fun importPosList(uri: Uri): PosImport = withContext(Dispatchers.IO) {
        val name = Files.displayName(ctx, uri) ?: "file"
        val rows = ctx.contentResolver.openInputStream(uri)?.use { input ->
            if (name.lowercase().endsWith(".csv") || Files.mime(ctx, uri)?.contains("csv") == true) TableReader.readCsv(input) else TableReader.readXlsx(input)
        } ?: error("Cannot open file")
        val headerIdx = rows.indexOfFirst { r -> r.any { h -> h.trim().uppercase() in setOf("ITEMCODE", "ITEMNAME", "BARCODE", "ITEM CODE", "ITEM NAME") } }
        if (headerIdx < 0) throw ValidationException("dup_no_columns")
        val header = rows[headerIdx].map { it.trim().uppercase().replace("_", " ") }
        fun col(vararg names: String) = header.indexOfFirst { it in names }
        val ci = col("ITEMCODE", "ITEM CODE", "CODE", "ITEM NO", "ITEMNO")
        val ni = col("ITEMNAME", "ITEM NAME", "NAME", "DESCRIPTION", "PRODUCT")
        val bi = col("BARCODE", "BAR CODE", "EAN")
        val ki = col("CATEGORY", "GROUP", "CATEGORY NAME")
        if (ci < 0 && ni < 0 && bi < 0) throw ValidationException("dup_no_columns")
        fun cell(r: List<String>, i: Int) = if (i < 0) null else r.getOrNull(i)?.trim()?.takeIf { it.isNotEmpty() }
        val list = rows.drop(headerIdx + 1).mapNotNull { r ->
            val code = cell(r, ci); val nm = cell(r, ni); val bc = cell(r, bi)
            if (code == null && nm == null && bc == null) null
            else PosProductEntity(itemCode = code, name = nm, normalizedName = Matching.normalize(nm), barcode = bc, category = cell(r, ki), sourceFile = name)
        }
        var cats = 0
        db.withTransaction {
            catalog.clearPos()
            list.chunked(500).forEach { catalog.insertPos(it) }
            list.mapNotNull { it.category }.distinct().forEach { if (catalog.insertCategory(CategoryEntity(it, "POS")) != -1L) cats++ }
            list.mapNotNull { it.barcode }.distinct().forEach { barcodes.insert(BarcodeHistoryEntity(it, null, BarcodeSource.POS_IMPORT.name, name)) }
        }
        val cols = listOf("ITEMCODE" to ci, "ITEMNAME" to ni, "BARCODE" to bi, "CATEGORY" to ki).filter { it.second >= 0 }.joinToString { it.first }
        PosImport(list.size, cats, cols)
    }

    suspend fun duplicateReport(): DuplicateReport = withContext(Dispatchers.IO) {
        val prods = products.all()
        val pos = catalog.allPos()
        val posByBarcode = pos.filter { it.barcode != null }.groupBy { it.barcode!! }
        val posByCode = pos.filter { it.itemCode != null }.groupBy { it.itemCode!! }
        fun label(p: ProductEntity) = listOfNotNull(p.itemCode, Matching.displayName(p.nameEn ?: p.nameAr, p.size)).joinToString(" · ")
        val bc = ArrayList<String>(); val cc = ArrayList<String>(); val nm = ArrayList<String>(); val inv = ArrayList<String>()
        for (p in prods) {
            if (p.existsInPos) continue
            p.barcode?.let { b -> posByBarcode[b]?.forEach { q -> bc += "${label(p)}  ⇄  POS ${q.itemCode ?: ""} ${q.name ?: ""} [$b]" } }
            p.itemCode?.let { c -> posByCode[c]?.forEach { q -> cc += "${label(p)}  ⇄  POS ${q.name ?: ""} [$c]" } }
            val full = Matching.normalize(Matching.displayName(p.nameEn, p.size))
            pos.filter { it.normalizedName.isNotEmpty() && it.normalizedName == full && it.barcode != p.barcode }
                .forEach { q -> nm += "${label(p)}  ≈  POS ${q.itemCode ?: ""} ${q.name ?: ""}" }
        }
        for (i in prods.indices) for (j in i + 1 until prods.size) {
            val r = Matching.compare(prods[i].candidate(), prods[j].candidate())
            if (r != null && r != Matching.Reason.SAME_NAME_DIFFERENT_SIZE) nm += "${label(prods[i])}  ≈  ${label(prods[j])}"
        }
        val all = invoices.allExcept(-1)
        val seen = HashSet<Long>()
        for (a in all) {
            for (b in findDuplicateInvoices(a)) {
                if (b.id in seen || a.id == b.id) continue
                inv += "#${a.id} ${a.supplierName ?: ""} ${a.invoiceNumber ?: ""}  ⇄  #${b.id} ${b.invoiceNumber ?: ""} ${b.invoiceDate ?: ""}"
            }
            seen += a.id
        }
        DuplicateReport(bc, cc, nm, inv)
    }


    // ====================== v1.2 automatic preparation ======================

    data class PrepResult(val created: Int, val linked: Int, val attention: Int, val duplicateInvoice: Boolean)

    private val prepMutex = kotlinx.coroutines.sync.Mutex()

    private fun ProductEntity.isSameAsPos(pos: PosProductEntity) = existsInPos && itemCode != null && itemCode == pos.itemCode

    /** Possible existing products for an invoice row (library and POS list); different sizes are not matches. */
    private fun matchTargets(line: InvoiceLineEntity, supplierId: Long?, lib: List<ProductEntity>, pos: List<PosProductEntity>): List<MatchResult> {
        val c = Matching.Candidate(line.barcode, line.nameEn, line.nameAr, line.size, line.brand, line.supplierItemRef, supplierId)
        val out = ArrayList<MatchResult>()
        for (p in lib) {
            if (p.status == RecordStatus.FAILED) continue
            val r = Matching.compare(c, p.candidate()) ?: continue
            if (r != Matching.Reason.SAME_NAME_DIFFERENT_SIZE) out += MatchResult(p, null, r)
        }
        val full = Matching.normalize(Matching.displayName(line.nameEn, line.size))
        for (p in pos) {
            val r = Matching.compare(c, Matching.Candidate(p.barcode, p.name, p.name, null, null))
            val reason = when {
                r == null || r == Matching.Reason.SAME_NAME_DIFFERENT_SIZE ->
                    if (full.isNotEmpty() && p.normalizedName == full) Matching.Reason.SAME_NAME_SIZE_BRAND else null
                else -> r
            } ?: continue
            if (out.none { it.product?.isSameAsPos(p) == true }) out += MatchResult(null, p, reason)
        }
        return out.distinctBy { it.product?.let { p -> "p${p.id}" } ?: "pos${it.pos!!.id}" }
    }

    /**
     * Problems that stop a row from becoming a product automatically: missing name, quantity or
     * price, a row total that does not match, an invalid barcode, or the AI being unsure about
     * one of those values (until the row is edited/confirmed by the user).
     */
    fun lineProblems(l: InvoiceLineEntity): List<String> {
        if (l.decision != LineDecision.PENDING || l.productId != null) return emptyList()
        val out = ArrayList<String>()
        l.issuesText?.lineSequence()?.forEach { row ->
            val code = row.substringBefore(':').trim()
            when (code) {
                InvoiceValidator.Code.AI_UNCERTAIN.name -> if (!l.reviewed) {
                    val fields = row.substringAfter(':').split(',').map { it.trim() }
                    if (fields.any { it in CRITICAL_FIELDS }) out += code
                }
                in BLOCKING_CODES -> out += code
            }
        }
        return out.distinct()
    }

    /**
     * Prepares every pending row of an invoice without user clicks: a row with exactly one
     * matching existing product is linked to it (the product is not changed), a row with no
     * match becomes a new product, and rows with problems or several possible matches wait in
     * Missing Information. Rows of a probable duplicate invoice are not turned into products
     * unless [allowDuplicateInvoice].
     */
    suspend fun autoPrepare(invoiceId: Long, allowDuplicateInvoice: Boolean = false): PrepResult = prepMutex.withLock {
        withContext(Dispatchers.IO) {
            val inv = invoices.get(invoiceId) ?: return@withContext PrepResult(0, 0, 0, false)
            val pending = invoices.linesNow(invoiceId).filter { it.productId == null && it.decision == LineDecision.PENDING }
            val dup = inv.issuesText?.lineSequence()?.any { it.startsWith("DUPLICATE") } == true
            if (dup && !allowDuplicateInvoice) return@withContext PrepResult(0, 0, pending.size, true)
            val lib = products.all().toMutableList()
            val pos = catalog.allPos()
            var created = 0; var linked = 0; var attention = 0
            for (l in pending) {
                if (lineProblems(l).isNotEmpty()) { attention++; continue }
                val targets = matchTargets(l, inv.supplierId, lib, pos)
                when {
                    targets.isEmpty() -> {
                        val id = createProductFromLine(l.id, null)
                        products.get(id)?.let { lib += it }
                        created++
                    }
                    targets.size == 1 -> {
                        val t = targets.first()
                        if (t.product != null) linkLine(l.id, t.product.id)
                        else { val id = linkLineToPos(l.id, t.pos!!, null); products.get(id)?.let { lib += it } }
                        linked++
                    }
                    else -> attention++
                }
            }
            invoices.get(invoiceId)?.let {
                if (attention == 0 && it.status == RecordStatus.DRAFT) invoices.update(it.copy(status = RecordStatus.READY, updatedAt = now()))
            }
            PrepResult(created, linked, attention, dup)
        }
    }

    /** Runs [autoPrepare] on every invoice that still has pending rows (e.g. records from older versions). */
    suspend fun autoPrepareAll(): PrepResult {
        var c = 0; var l = 0; var a = 0; var d = false
        for (id in invoices.idsWithPendingLines()) {
            val r = autoPrepare(id)
            c += r.created; l += r.linked; a += r.attention; d = d || r.duplicateInvoice
        }
        return PrepResult(c, l, a, d)
    }

    /** User corrected/confirmed a row: save it as reviewed, re-check, and prepare it automatically if it is now valid. */
    suspend fun fixLine(line: InvoiceLineEntity) {
        updateLine(line.copy(reviewed = true))
        if (settings.settings.value.autoPrepare) autoPrepare(line.invoiceId)
    }

    /** Several possible matches for a pending row (shown in Missing Information). */
    suspend fun matchCount(l: InvoiceLineEntity): Int {
        val inv = invoices.get(l.invoiceId)
        return matchTargets(l, inv?.supplierId, products.all(), catalog.allPos()).size
    }

    // ====================== v1.2 readiness, single export, confirmation ======================

    suspend fun readiness(scope: Set<Long>? = null, includeExported: Boolean = false): Readiness.Result = withContext(Dispatchers.IO) {
        Readiness.compute(products.all(), catalog.allPos(), scope, includeExported)
    }

    /** Builds only Product_Import.xlsx with the given (ready) products. Nothing is marked yet. */
    suspend fun generateProductImport(list: List<ProductEntity>): GeneratedBatch = withContext(Dispatchers.IO) {
        if (list.isEmpty()) throw ValidationException("xl_none")
        val dupBarcodes = list.mapNotNull { it.barcode }.groupingBy { it }.eachCount().count { it.value > 1 }
        if (dupBarcodes > 0) throw ValidationException("xl_dup_barcodes", dupBarcodes.toString())
        val dupCodes = list.mapNotNull { it.itemCode }.groupingBy { it }.eachCount().count { it.value > 1 }
        if (dupCodes > 0) throw ValidationException("xl_dup_codes", dupCodes.toString())
        val batch = Files.stamp()
        val dir = File(Files.dir(ctx, "exports"), batch).apply { mkdirs() }
        val f = File(dir, ExportKind.PRODUCT_IMPORT.fileName)
        f.outputStream().buffered().use { XlsxWriter.write(it, listOf(PosWorkbooks.productImport(list, settings.settings.value.exportOptions()))) }
        GeneratedBatch(batch, mapOf(ExportKind.PRODUCT_IMPORT to f), mapOf(ExportKind.PRODUCT_IMPORT to list.size), list.map { it.id }, null)
    }

    /** After the user checked the import in ZUNICO POS: Exported → Imported (manually confirmed). */
    suspend fun confirmImported(productIds: Collection<Long>): Int = db.withTransaction {
        var n = 0
        val touchedInvoices = HashSet<Long>()
        for (p in byIds(productIds)) {
            if (p.status != RecordStatus.EXPORTED) continue
            products.update(p.copy(status = RecordStatus.IMPORTED_CONFIRMED, updatedAt = now())); n++
            p.sourceInvoiceId?.let { touchedInvoices += it }
        }
        for (id in touchedInvoices) {
            val inv = invoices.get(id) ?: continue
            val newOnes = invoices.linesNow(id).filter { it.decision == LineDecision.NEW_PRODUCT }.mapNotNull { it.productId }
            if (inv.status == RecordStatus.EXPORTED && byIds(newOnes).all { it.status == RecordStatus.IMPORTED_CONFIRMED })
                invoices.update(inv.copy(status = RecordStatus.IMPORTED_CONFIRMED, updatedAt = now()))
        }
        n
    }

    suspend fun exportProductIds(e: ExportEntity): List<Long> = e.productIds.split(',').mapNotNull { it.trim().toLongOrNull() }

    /** Products of one Product_Import export: how many are still waiting for confirmation. */
    suspend fun exportState(e: ExportEntity): Pair<Int, Int> {
        val ps = byIds(exportProductIds(e))
        return ps.count { it.status == RecordStatus.EXPORTED } to ps.count { it.status == RecordStatus.IMPORTED_CONFIRMED }
    }

    // ====================== v1.2 POS template check ======================

    suspend fun checkTemplate(uri: Uri): TemplateCheck.Report = withContext(Dispatchers.IO) {
        val (sheet, rows) = ctx.contentResolver.openInputStream(uri)?.use { TableReader.readFirstSheet(it) } ?: error("Cannot open file")
        TemplateCheck.check(sheet, rows)
    }

    /** Use the real file's exact header texts and sheet name for Product_Import (only if compatible). */
    fun applyTemplate(r: TemplateCheck.Report) {
        require(r.compatible)
        settings.update(settings.settings.value.copy(templateSheet = r.sheetName ?: "Sheet1", templateHeaders = r.foundHeaders))
    }

    fun resetTemplate() = settings.update(settings.settings.value.copy(templateSheet = null, templateHeaders = null))

    companion object {
        private val BLOCKING_CODES = setOf(
            InvoiceValidator.Code.MISSING_NAME.name, InvoiceValidator.Code.MISSING_QTY.name, InvoiceValidator.Code.MISSING_PRICE.name,
            InvoiceValidator.Code.LINE_TOTAL_MISMATCH.name, InvoiceValidator.Code.BARCODE_INVALID.name,
        )
        private val CRITICAL_FIELDS = setOf("name_en", "name_ar", "quantity", "unit_price", "line_total", "discount", "barcode")
        private const val C_CODE = "itemcode"
        private const val C_BARCODE = "barcode"
    }
}
