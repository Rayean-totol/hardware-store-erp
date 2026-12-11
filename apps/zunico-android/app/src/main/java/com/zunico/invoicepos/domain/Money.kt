package com.zunico.invoicepos.domain

import java.math.BigDecimal
import java.math.RoundingMode

/** Decimal helpers. All money math uses BigDecimal to avoid floating point drift. */
object Money {
    fun bd(v: Double?): BigDecimal? = v?.let { BigDecimal.valueOf(it) }
    fun round2(v: BigDecimal): BigDecimal = v.setScale(2, RoundingMode.HALF_UP)
    fun round2(v: Double): Double = round2(BigDecimal.valueOf(v)).toDouble()

    /** Absolute tolerance used when comparing a computed amount with a printed one. */
    val TOLERANCE: BigDecimal = BigDecimal("0.05")

    fun close(a: Double?, b: Double?, tol: BigDecimal = TOLERANCE): Boolean {
        if (a == null || b == null) return false
        return BigDecimal.valueOf(a).subtract(BigDecimal.valueOf(b)).abs() <= tol
    }

    fun format(v: Double?): String = v?.let { round2(BigDecimal.valueOf(it)).toPlainString() } ?: "—"

    /** Parses user input such as "1,040.75" or Arabic-Indic digits "١٢٫٥٠". Returns null if not a number. */
    fun parse(input: String?): Double? {
        if (input == null) return null
        val sb = StringBuilder()
        for (c in input.trim()) {
            when (c) {
                in '٠'..'٩' -> sb.append('0' + (c - '٠'))
                in '۰'..'۹' -> sb.append('0' + (c - '۰'))
                in '০'..'৯' -> sb.append('0' + (c - '০'))
                '٫' -> sb.append('.')
                ',', '٬', ' ' -> {}
                else -> sb.append(c)
            }
        }
        val s = sb.toString()
        if (s.isEmpty()) return null
        return s.toBigDecimalOrNull()?.toDouble()
    }
}
