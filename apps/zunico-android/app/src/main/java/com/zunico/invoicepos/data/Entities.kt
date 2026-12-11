package com.zunico.invoicepos.data

import androidx.room.Entity
import androidx.room.Index
import androidx.room.PrimaryKey
import androidx.room.TypeConverter

enum class RecordStatus { DRAFT, READY, EXPORTED, IMPORTED_CONFIRMED, FAILED, HOLD }

enum class BarcodeSource { INVOICE, GENERATED, MANUAL, POS_IMPORT }

enum class LineDecision { PENDING, NEW_PRODUCT, LINKED, SKIPPED }

class Converters {
    @TypeConverter fun statusToString(s: RecordStatus?): String? = s?.name
    @TypeConverter fun stringToStatus(s: String?): RecordStatus? = s?.let { runCatching { RecordStatus.valueOf(it) }.getOrDefault(RecordStatus.DRAFT) }
    @TypeConverter fun decisionToString(s: LineDecision?): String? = s?.name
    @TypeConverter fun stringToDecision(s: String?): LineDecision? = s?.let { runCatching { LineDecision.valueOf(it) }.getOrDefault(LineDecision.PENDING) }
}

@Entity(tableName = "suppliers", indices = [Index("normalizedName")])
data class SupplierEntity(
    @PrimaryKey(autoGenerate = true) val id: Long = 0,
    val name: String,
    val nameAr: String? = null,
    val normalizedName: String,
    val vatNumber: String? = null,
    val phone: String? = null,
    val notes: String? = null,
    val createdAt: Long = System.currentTimeMillis(),
    val updatedAt: Long = System.currentTimeMillis(),
)

@Entity(tableName = "invoices", indices = [Index("supplierId"), Index("invoiceNumber"), Index("status")])
data class InvoiceEntity(
    @PrimaryKey(autoGenerate = true) val id: Long = 0,
    val supplierId: Long? = null,
    val supplierName: String? = null,
    val supplierNameAr: String? = null,
    val supplierVat: String? = null,
    val invoiceNumber: String? = null,
    val invoiceDate: String? = null,
    val currency: String? = "SAR",
    val subtotal: Double? = null,
    val discountTotal: Double? = null,
    val totalVat: Double? = null,
    val grandTotal: Double? = null,
    val vatPercent: Double? = null,
    val pagesUploaded: Int = 0,
    val totalPagesShown: Int? = null,
    val totalsForWholeInvoice: Boolean? = null,
    val status: RecordStatus = RecordStatus.DRAFT,
    val aiModel: String? = null,
    val aiRawJson: String? = null,
    val issuesText: String? = null,
    val aiNotes: String? = null,
    val notes: String? = null,
    val errorMessage: String? = null,
    val createdAt: Long = System.currentTimeMillis(),
    val updatedAt: Long = System.currentTimeMillis(),
)

@Entity(tableName = "invoice_files", indices = [Index("invoiceId")])
data class InvoiceFileEntity(
    @PrimaryKey(autoGenerate = true) val id: Long = 0,
    val invoiceId: Long,
    val path: String,
    val mimeType: String,
    val pageIndex: Int,
    val createdAt: Long = System.currentTimeMillis(),
)

@Entity(tableName = "invoice_lines", indices = [Index("invoiceId"), Index("productId")])
data class InvoiceLineEntity(
    @PrimaryKey(autoGenerate = true) val id: Long = 0,
    val invoiceId: Long,
    val lineNo: Int,
    val sourcePage: Int? = null,
    val supplierItemRef: String? = null,
    /** Barcode accepted after validation (valid GTIN, not the supplier code). */
    val barcode: String? = null,
    /** Barcode value exactly as read by the AI, kept for review. */
    val barcodeRaw: String? = null,
    val nameEn: String? = null,
    val nameAr: String? = null,
    val size: String? = null,
    val brand: String? = null,
    /** Quantity on the invoice. Never used as POS opening stock. */
    val quantity: Double? = null,
    val unit: String? = null,
    val piecesPerPack: Int? = null,
    val unitPrice: Double? = null,
    val discount: Double? = null,
    val vatPercent: Double? = null,
    val vatAmount: Double? = null,
    val lineTotal: Double? = null,
    val lineTotalIncludesVat: Boolean? = null,
    val issuesText: String? = null,
    val needsReview: Boolean = false,
    /** Set when a person has checked the row against the original invoice. */
    val reviewed: Boolean = false,
    val productId: Long? = null,
    val decision: LineDecision = LineDecision.PENDING,
)

@Entity(
    tableName = "products",
    indices = [Index(value = ["barcode"], unique = true), Index(value = ["itemCode"], unique = true), Index("normalizedName"), Index("status")],
)
data class ProductEntity(
    @PrimaryKey(autoGenerate = true) val id: Long = 0,
    val itemCode: String? = null,
    val nameEn: String? = null,
    val nameAr: String? = null,
    val normalizedName: String = "",
    val size: String? = null,
    val brand: String? = null,
    val category: String? = null,
    val barcode: String? = null,
    val barcodeSource: String? = null,
    val supplierItemRef: String? = null,
    val supplierId: Long? = null,
    val unit: String = "PC",
    val purchaseRate: Double? = null,
    val saleRate: Double? = null,
    val mrp: Double? = null,
    val vatPercent: Double = 15.0,
    val cst: Double = 0.0,
    val ptax: Double = 0.0,
    val manufacturer: String = "<NONE>",
    /** Opening stock to send to POS (QTY). Defaults to 0, separate from invoice quantity. */
    val initialQty: Double = 0.0,
    val piecesPerBox: Int? = null,
    val photoPath: String? = null,
    val status: RecordStatus = RecordStatus.DRAFT,
    /** True when this product already exists in the POS (linked from the POS list): never re-inserted. */
    val existsInPos: Boolean = false,
    /** User confirmed this is NOT a duplicate of a similar product (v2). */
    @androidx.room.ColumnInfo(defaultValue = "0") val duplicateOk: Boolean = false,
    val sourceInvoiceId: Long? = null,
    val notes: String? = null,
    val createdAt: Long = System.currentTimeMillis(),
    val updatedAt: Long = System.currentTimeMillis(),
)

/** Permanent record of every barcode ever used or generated. Rows are never deleted. */
@Entity(tableName = "barcode_history")
data class BarcodeHistoryEntity(
    @PrimaryKey val barcode: String,
    val productId: Long? = null,
    val source: String,
    val note: String? = null,
    val createdAt: Long = System.currentTimeMillis(),
)

@Entity(tableName = "price_history", indices = [Index("productId")])
data class PriceHistoryEntity(
    @PrimaryKey(autoGenerate = true) val id: Long = 0,
    val productId: Long,
    val kind: String, // PURCHASE or SALE
    val oldValue: Double?,
    val newValue: Double?,
    val source: String,
    val invoiceId: Long? = null,
    val createdAt: Long = System.currentTimeMillis(),
)

@Entity(tableName = "exports", indices = [Index("batchId")])
data class ExportEntity(
    @PrimaryKey(autoGenerate = true) val id: Long = 0,
    val batchId: String,
    val fileName: String,
    val kind: String,
    val downloadsUri: String?,
    val localPath: String,
    val invoiceId: Long? = null,
    val rowCount: Int,
    val productIds: String,
    val createdAt: Long = System.currentTimeMillis(),
)

@Entity(tableName = "categories")
data class CategoryEntity(
    @PrimaryKey val name: String,
    val source: String = "MANUAL",
    val createdAt: Long = System.currentTimeMillis(),
)

/** Products already in the Windows POS, imported from its product list for duplicate checking. */
@Entity(tableName = "pos_products", indices = [Index("barcode"), Index("itemCode"), Index("normalizedName")])
data class PosProductEntity(
    @PrimaryKey(autoGenerate = true) val id: Long = 0,
    val itemCode: String?,
    val name: String?,
    val normalizedName: String,
    val barcode: String?,
    val category: String?,
    val sourceFile: String?,
    val importedAt: Long = System.currentTimeMillis(),
)

@Entity(tableName = "counters")
data class CounterEntity(@PrimaryKey val name: String, val value: Long)
