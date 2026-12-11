package com.zunico.invoicepos.data

import com.zunico.invoicepos.domain.Matching

/**
 * Which products can go into Product_Import.xlsx, and why the others cannot.
 *
 * Required for the POS import (blocking): ITEMCODE, ITEMNAME, PRATE, and no conflict with the
 * POS or another product (item code / barcode / likely duplicate). Optional fields (category,
 * barcode, selling price, Arabic name, ...) never block; they are only counted.
 */
object Readiness {

    enum class Missing { ITEMCODE, ITEMNAME, PRATE }

    enum class Conflict { CODE_IN_POS, BARCODE_IN_POS, BARCODE_REPEATED, SAME_AS_POS_PRODUCT, SAME_AS_LIBRARY_PRODUCT }

    data class Result(
        /** Products that will be written to Product_Import.xlsx. */
        val ready: List<ProductEntity>,
        val missing: Map<Long, List<Missing>>,
        val conflicts: Map<Long, List<Conflict>>,
        val candidates: Int,
        val noSalePrice: Int,
        val noCategory: Int,
        val noBarcode: Int,
    ) {
        val missingCount get() = missing.size
        val duplicateCount get() = conflicts.size
    }

    /** New (not in POS) products waiting for export: Draft/Ready, plus Exported when re-exporting. */
    fun isCandidate(p: ProductEntity, includeExported: Boolean) = !p.existsInPos &&
        (p.status == RecordStatus.DRAFT || p.status == RecordStatus.READY || (includeExported && p.status == RecordStatus.EXPORTED))

    fun missingOf(p: ProductEntity): List<Missing> = buildList {
        if (p.itemCode.isNullOrBlank()) add(Missing.ITEMCODE)
        if (p.nameEn.isNullOrBlank() && p.nameAr.isNullOrBlank()) add(Missing.ITEMNAME)
        if (p.purchaseRate == null) add(Missing.PRATE)
    }

    /** Status a Draft/Ready product should have after an edit. Other statuses are not changed. */
    fun statusFor(p: ProductEntity): RecordStatus =
        if (p.status != RecordStatus.DRAFT && p.status != RecordStatus.READY) p.status
        else if (!p.existsInPos && missingOf(p).isEmpty()) RecordStatus.READY else RecordStatus.DRAFT

    private fun nameKey(p: ProductEntity) =
        Matching.normalize(Matching.displayName(p.nameEn?.takeIf { it.isNotBlank() } ?: p.nameAr, p.size)) + "|" + Matching.normalize(p.brand)

    /**
     * @param all every product in the library (to detect duplicates against older products)
     * @param pos the imported POS product list
     * @param scope only these product ids (null = whole library)
     */
    fun compute(all: List<ProductEntity>, pos: List<PosProductEntity>, scope: Set<Long>? = null, includeExported: Boolean = false): Result {
        val candidates = all.filter { isCandidate(it, includeExported) && (scope == null || it.id in scope) }
        val posCodes = pos.mapNotNull { it.itemCode?.trim()?.takeIf { c -> c.isNotEmpty() } }.toHashSet()
        val posBarcodes = pos.mapNotNull { it.barcode?.trim()?.takeIf { c -> c.isNotEmpty() } }.toHashSet()
        val posNames = pos.map { it.normalizedName }.filter { it.isNotEmpty() }.toHashSet()
        // Oldest product per name key: a newer product with the same name/size/brand is a likely duplicate.
        val firstByKey = HashMap<String, Long>()
        all.sortedBy { it.id }.forEach { p ->
            val k = nameKey(p)
            if (k.length > 1) firstByKey.putIfAbsent(k, p.id)
        }
        val barcodeCount = candidates.mapNotNull { it.barcode }.groupingBy { it }.eachCount()

        val missing = LinkedHashMap<Long, List<Missing>>()
        val conflicts = LinkedHashMap<Long, List<Conflict>>()
        val ready = ArrayList<ProductEntity>(candidates.size)
        for (p in candidates) {
            val m = missingOf(p)
            val c = buildList {
                if (p.itemCode != null && p.itemCode in posCodes) add(Conflict.CODE_IN_POS)
                if (p.barcode != null && p.barcode in posBarcodes) add(Conflict.BARCODE_IN_POS)
                if (p.barcode != null && (barcodeCount[p.barcode] ?: 0) > 1) add(Conflict.BARCODE_REPEATED)
                if (!p.duplicateOk) {
                    val full = Matching.normalize(Matching.displayName(p.nameEn?.takeIf { it.isNotBlank() } ?: p.nameAr, p.size))
                    if (full.isNotEmpty() && full in posNames) add(Conflict.SAME_AS_POS_PRODUCT)
                    val k = nameKey(p)
                    if (k.length > 1 && firstByKey[k] != p.id) add(Conflict.SAME_AS_LIBRARY_PRODUCT)
                }
            }
            if (m.isNotEmpty()) missing[p.id] = m
            if (c.isNotEmpty()) conflicts[p.id] = c
            if (m.isEmpty() && c.isEmpty()) ready += p
        }
        return Result(
            ready = ready, missing = missing, conflicts = conflicts, candidates = candidates.size,
            noSalePrice = ready.count { it.saleRate == null },
            noCategory = ready.count { it.category.isNullOrBlank() },
            noBarcode = ready.count { it.barcode.isNullOrBlank() },
        )
    }
}
