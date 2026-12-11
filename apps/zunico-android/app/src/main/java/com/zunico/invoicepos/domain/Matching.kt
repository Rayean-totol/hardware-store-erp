package com.zunico.invoicepos.domain

import java.text.Normalizer

/** Text normalization and product-match rules used for duplicate detection. */
object Matching {

    /** Lowercase, Latin digits, Arabic letter variants unified, punctuation removed, spaces collapsed. */
    fun normalize(s: String?): String {
        if (s.isNullOrBlank()) return ""
        val base = Normalizer.normalize(s, Normalizer.Form.NFKC).lowercase()
        val sb = StringBuilder()
        for (c in base) {
            val m = when (c) {
                in '٠'..'٩' -> '0' + (c - '٠')
                in '۰'..'۹' -> '0' + (c - '۰')
                'أ', 'إ', 'آ', 'ٱ' -> 'ا'
                'ى' -> 'ي'
                'ة' -> 'ه'
                'ؤ' -> 'و'
                'ئ' -> 'ي'
                'ـ' -> null // tatweel
                in 'ً'..'ْ' -> null // harakat
                else -> c
            }
            if (m == null) continue
            sb.append(if (m.isLetterOrDigit() || m == '.' || m == '/') m else ' ')
        }
        return sb.toString().trim().replace(Regex("\\s+"), " ")
    }

    /** Normalized size: "1/2 inch", "1/2\"" and "½”" compare equal; "20 MM" == "20mm". */
    fun normalizeSize(s: String?): String {
        if (s.isNullOrBlank()) return ""
        var t = Normalizer.normalize(s, Normalizer.Form.NFKC).lowercase()
            .replace("½", "1/2").replace("¼", "1/4").replace("¾", "3/4")
            .replace("⁄", "/")
            .replace(Regex("(inch|inches|in\\b|\"|”|“|''|انش|إنش|بوصة|بوصه)"), "in")
            .replace(Regex("(millimeter|millimetre|مم|ملم)"), "mm")
            .replace(Regex("(sq\\.?\\s*mm|mm2|mm²)"), "mm2")
        t = t.replace(Regex("[\\s\\-_]"), "")
        return t
    }

    enum class Reason { SAME_BARCODE, SAME_NAME_SIZE_BRAND, SAME_SUPPLIER_REF, SAME_NAME_DIFFERENT_SIZE, SAME_ITEM_CODE }

    data class Candidate(
        val barcode: String?, val nameEn: String?, val nameAr: String?, val size: String?, val brand: String?,
        val supplierItemRef: String? = null, val supplierId: Long? = null, val itemCode: String? = null,
    )

    /**
     * Returns why [a] and [b] look like the same product, or null. A different size is reported as
     * SAME_NAME_DIFFERENT_SIZE, which callers must treat as a separate product.
     */
    fun compare(a: Candidate, b: Candidate): Reason? {
        if (!a.barcode.isNullOrBlank() && a.barcode == b.barcode) return Reason.SAME_BARCODE
        if (!a.itemCode.isNullOrBlank() && a.itemCode == b.itemCode) return Reason.SAME_ITEM_CODE
        val sizeA = normalizeSize(a.size); val sizeB = normalizeSize(b.size)
        if (!a.supplierItemRef.isNullOrBlank() && a.supplierItemRef == b.supplierItemRef &&
            a.supplierId != null && a.supplierId == b.supplierId && sizeA == sizeB
        ) return Reason.SAME_SUPPLIER_REF
        val nameMatch = sameName(normalize(a.nameEn), normalize(b.nameEn)) || sameName(normalize(a.nameAr), normalize(b.nameAr))
        if (!nameMatch) return null
        if (sizeA != sizeB) return Reason.SAME_NAME_DIFFERENT_SIZE
        val brandA = normalize(a.brand); val brandB = normalize(b.brand)
        if (brandA.isNotEmpty() && brandB.isNotEmpty() && brandA != brandB) return null
        return Reason.SAME_NAME_SIZE_BRAND
    }

    private fun sameName(x: String, y: String) = x.isNotEmpty() && x == y

    /** Name for the POS ITEMNAME column: name plus size when the size is not already in the name. */
    fun displayName(name: String?, size: String?): String {
        val n = name?.trim().orEmpty()
        val sz = size?.trim().orEmpty()
        if (sz.isEmpty()) return n
        if (normalizeSize(n).contains(normalizeSize(sz))) return n
        return if (n.isEmpty()) sz else "$n $sz"
    }
}
