package com.zunico.invoicepos.domain

/** GTIN (EAN-8, UPC-A, EAN-13, GTIN-14) check-digit logic. */
object Gtin {
    private val LENGTHS = setOf(8, 12, 13, 14)

    fun checkDigit(body: String): Int {
        require(body.all { it.isDigit() })
        var sum = 0
        // Weights 3,1,3,1... starting from the rightmost digit of the body.
        body.reversed().forEachIndexed { i, c -> sum += (c - '0') * if (i % 2 == 0) 3 else 1 }
        return (10 - sum % 10) % 10
    }

    fun isValid(code: String?): Boolean {
        if (code == null) return false
        val c = code.trim()
        if (c.length !in LENGTHS || !c.all { it.isDigit() }) return false
        return checkDigit(c.dropLast(1)) == c.last() - '0'
    }

    /** In-store EAN-13 (prefix 20–29 is reserved for internal use, never issued to manufacturers). */
    fun makeInStoreEan13(prefix2: String, sequence: Long): String {
        require(prefix2.length == 2 && prefix2[0] == '2' && prefix2.all { it.isDigit() })
        val body = prefix2 + sequence.toString().padStart(10, '0')
        require(body.length == 12) { "Barcode sequence exhausted" }
        return body + checkDigit(body)
    }
}
