package com.zunico.invoicepos.data

import androidx.room.Dao
import androidx.room.Insert
import androidx.room.OnConflictStrategy
import androidx.room.Query
import androidx.room.Update
import kotlinx.coroutines.flow.Flow

data class SupplierSummary(
    val id: Long, val name: String, val nameAr: String?, val vatNumber: String?, val phone: String?,
    val invoiceCount: Int, val totalAmount: Double?, val lastInvoiceAt: Long?,
)

@Dao
interface SupplierDao {
    @Insert suspend fun insert(s: SupplierEntity): Long
    @Update suspend fun update(s: SupplierEntity)
    @Query("SELECT * FROM suppliers WHERE id = :id") suspend fun get(id: Long): SupplierEntity?
    @Query("SELECT * FROM suppliers WHERE normalizedName = :n LIMIT 1") suspend fun byNormalizedName(n: String): SupplierEntity?
    @Query("SELECT * FROM suppliers WHERE vatNumber = :vat LIMIT 1") suspend fun byVat(vat: String): SupplierEntity?
    @Query("""SELECT s.id, s.name, s.nameAr, s.vatNumber, s.phone, COUNT(i.id) AS invoiceCount,
              SUM(i.grandTotal) AS totalAmount, MAX(i.createdAt) AS lastInvoiceAt
              FROM suppliers s LEFT JOIN invoices i ON i.supplierId = s.id
              WHERE (:q = '' OR s.name LIKE '%' || :q || '%' OR IFNULL(s.nameAr,'') LIKE '%' || :q || '%' OR IFNULL(s.vatNumber,'') LIKE '%' || :q || '%')
              GROUP BY s.id ORDER BY s.name COLLATE NOCASE""")
    fun summaries(q: String): Flow<List<SupplierSummary>>
}

@Dao
interface InvoiceDao {
    @Insert suspend fun insert(i: InvoiceEntity): Long
    @Update suspend fun update(i: InvoiceEntity)
    @Query("SELECT * FROM invoices WHERE id = :id") suspend fun get(id: Long): InvoiceEntity?
    @Query("SELECT * FROM invoices WHERE id = :id") fun observe(id: Long): Flow<InvoiceEntity?>
    @Query("""SELECT * FROM invoices WHERE (:status = '' OR status = :status)
              AND (:supplierId = 0 OR supplierId = :supplierId)
              AND (:q = '' OR IFNULL(invoiceNumber,'') LIKE '%' || :q || '%' OR IFNULL(supplierName,'') LIKE '%' || :q || '%'
                   OR IFNULL(supplierNameAr,'') LIKE '%' || :q || '%' OR IFNULL(invoiceDate,'') LIKE '%' || :q || '%')
              ORDER BY createdAt DESC""")
    fun search(q: String, status: String, supplierId: Long): Flow<List<InvoiceEntity>>
    @Query("SELECT * FROM invoices WHERE id != :excludeId AND status != 'FAILED'") suspend fun allExcept(excludeId: Long): List<InvoiceEntity>
    @Query("SELECT COUNT(*) FROM invoices") fun count(): Flow<Int>

    @Insert suspend fun insertFile(f: InvoiceFileEntity): Long
    @Query("SELECT * FROM invoice_files WHERE invoiceId = :id ORDER BY pageIndex") fun files(id: Long): Flow<List<InvoiceFileEntity>>
    @Query("SELECT * FROM invoice_files WHERE invoiceId = :id ORDER BY pageIndex") suspend fun filesNow(id: Long): List<InvoiceFileEntity>

    @Insert suspend fun insertLine(l: InvoiceLineEntity): Long
    @Update suspend fun updateLine(l: InvoiceLineEntity)
    @Query("SELECT * FROM invoice_lines WHERE id = :id") suspend fun line(id: Long): InvoiceLineEntity?
    @Query("SELECT * FROM invoice_lines WHERE invoiceId = :id ORDER BY lineNo") fun lines(id: Long): Flow<List<InvoiceLineEntity>>
    @Query("SELECT * FROM invoice_lines WHERE invoiceId = :id ORDER BY lineNo") suspend fun linesNow(id: Long): List<InvoiceLineEntity>
    @Query("SELECT * FROM invoice_lines WHERE productId = :productId ORDER BY id DESC") suspend fun linesForProduct(productId: Long): List<InvoiceLineEntity>
    @Query("DELETE FROM invoice_lines WHERE id = :id AND productId IS NULL") suspend fun deleteUnlinkedLine(id: Long)

    /** Rows not yet turned into / linked to a product and not skipped, in invoices that were read. */
    @Query("""SELECT l.* FROM invoice_lines l JOIN invoices i ON i.id = l.invoiceId
        WHERE l.productId IS NULL AND l.decision = 'PENDING' AND i.status IN ('DRAFT','READY','HOLD')
        ORDER BY l.invoiceId DESC, l.lineNo""")
    fun pendingLines(): Flow<List<InvoiceLineEntity>>

    @Query("""SELECT DISTINCT l.invoiceId FROM invoice_lines l JOIN invoices i ON i.id = l.invoiceId
        WHERE l.productId IS NULL AND l.decision = 'PENDING' AND i.status IN ('DRAFT','READY')""")
    suspend fun idsWithPendingLines(): List<Long>

    /** Invoices that failed, were never read, or have invoice-level warnings (pages, totals, duplicate). */
    @Query("""SELECT * FROM invoices WHERE status = 'FAILED' OR (aiRawJson IS NULL AND status IN ('DRAFT','READY'))
        OR (issuesText IS NOT NULL AND status IN ('DRAFT','READY','HOLD')) ORDER BY id DESC""")
    fun problemInvoices(): Flow<List<InvoiceEntity>>

    @Query("SELECT * FROM invoices ORDER BY id DESC") fun observeAll(): Flow<List<InvoiceEntity>>
}

@Dao
interface ProductDao {
    @Insert(onConflict = OnConflictStrategy.ABORT) suspend fun insert(p: ProductEntity): Long
    @Update(onConflict = OnConflictStrategy.ABORT) suspend fun update(p: ProductEntity)
    @Query("SELECT * FROM products WHERE id = :id") suspend fun get(id: Long): ProductEntity?
    @Query("SELECT * FROM products WHERE id = :id") fun observe(id: Long): Flow<ProductEntity?>
    @Query("SELECT * FROM products WHERE id IN (:ids) ORDER BY id") suspend fun byIds(ids: List<Long>): List<ProductEntity>
    @Query("SELECT * FROM products WHERE barcode = :b LIMIT 1") suspend fun byBarcode(b: String): ProductEntity?
    @Query("SELECT * FROM products WHERE itemCode = :c LIMIT 1") suspend fun byItemCode(c: String): ProductEntity?
    @Query("SELECT * FROM products WHERE normalizedName = :n") suspend fun byNormalizedName(n: String): List<ProductEntity>
    @Query("SELECT * FROM products WHERE supplierItemRef = :ref") suspend fun bySupplierRef(ref: String): List<ProductEntity>
    @Query("SELECT * FROM products ORDER BY id") suspend fun all(): List<ProductEntity>
    @Query("SELECT * FROM products ORDER BY id") fun observeAll(): Flow<List<ProductEntity>>
    @Query("SELECT * FROM products WHERE sourceInvoiceId = :invoiceId OR id IN (SELECT productId FROM invoice_lines WHERE invoiceId = :invoiceId AND productId IS NOT NULL) ORDER BY id")
    suspend fun forInvoice(invoiceId: Long): List<ProductEntity>
    @Query("""SELECT * FROM products WHERE (:status = '' OR status = :status)
              AND (:category = '' OR IFNULL(category,'') = :category)
              AND (:q = '' OR IFNULL(nameEn,'') LIKE '%' || :q || '%' OR IFNULL(nameAr,'') LIKE '%' || :q || '%'
                   OR IFNULL(itemCode,'') LIKE '%' || :q || '%' OR IFNULL(barcode,'') LIKE '%' || :q || '%'
                   OR IFNULL(brand,'') LIKE '%' || :q || '%' OR IFNULL(size,'') LIKE '%' || :q || '%'
                   OR IFNULL(supplierItemRef,'') LIKE '%' || :q || '%')
              ORDER BY updatedAt DESC""")
    fun search(q: String, status: String, category: String): Flow<List<ProductEntity>>
    @Query("SELECT COUNT(*) FROM products") fun count(): Flow<Int>

    @Insert suspend fun insertPrice(p: PriceHistoryEntity): Long
    @Query("SELECT * FROM price_history WHERE productId = :id ORDER BY createdAt DESC") fun priceHistory(id: Long): Flow<List<PriceHistoryEntity>>
}

@Dao
interface BarcodeDao {
    @Insert(onConflict = OnConflictStrategy.IGNORE) suspend fun insert(b: BarcodeHistoryEntity): Long
    @Query("SELECT * FROM barcode_history WHERE barcode = :b") suspend fun get(b: String): BarcodeHistoryEntity?
    @Query("UPDATE barcode_history SET productId = :productId WHERE barcode = :b AND productId IS NULL") suspend fun attach(b: String, productId: Long)
    @Query("SELECT * FROM barcode_history ORDER BY createdAt DESC") fun all(): Flow<List<BarcodeHistoryEntity>>
    @Query("SELECT * FROM barcode_history WHERE productId = :id ORDER BY createdAt DESC") fun forProduct(id: Long): Flow<List<BarcodeHistoryEntity>>
}

@Dao
interface ExportDao {
    @Insert suspend fun insert(e: ExportEntity): Long
    @Query("SELECT * FROM exports ORDER BY createdAt DESC, id") fun all(): Flow<List<ExportEntity>>
    @Query("SELECT * FROM exports WHERE id = :id") suspend fun get(id: Long): ExportEntity?
}

@Dao
interface CatalogDao {
    @Insert(onConflict = OnConflictStrategy.IGNORE) suspend fun insertCategory(c: CategoryEntity): Long
    @Query("DELETE FROM categories WHERE name = :name") suspend fun deleteCategory(name: String)
    @Query("SELECT * FROM categories ORDER BY name COLLATE NOCASE") fun categories(): Flow<List<CategoryEntity>>

    @Insert suspend fun insertPos(list: List<PosProductEntity>)
    @Query("DELETE FROM pos_products") suspend fun clearPos()
    @Query("SELECT COUNT(*) FROM pos_products") fun posCount(): Flow<Int>
    @Query("SELECT * FROM pos_products WHERE barcode = :b") suspend fun posByBarcode(b: String): List<PosProductEntity>
    @Query("SELECT * FROM pos_products WHERE itemCode = :c") suspend fun posByItemCode(c: String): List<PosProductEntity>
    @Query("SELECT * FROM pos_products WHERE normalizedName = :n") suspend fun posByName(n: String): List<PosProductEntity>
    @Query("SELECT * FROM pos_products") suspend fun allPos(): List<PosProductEntity>

    @Query("SELECT value FROM counters WHERE name = :name") suspend fun counter(name: String): Long?
    @Insert(onConflict = OnConflictStrategy.REPLACE) suspend fun setCounter(c: CounterEntity)
}
