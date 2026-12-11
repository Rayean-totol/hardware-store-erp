package com.zunico.invoicepos.domain

import java.math.BigDecimal
import java.math.RoundingMode

/**
 * Price calculations. Purchase rates on Saudi invoices are normally VAT-exclusive; sale price
 * entry may be VAT-inclusive or exclusive, as configured.
 */
object Pricing {
    private fun d(v: Double) = BigDecimal.valueOf(v)

    fun saleFromMarkup(purchase: Double, markupPercent: Double): Double =
        Money.round2(d(purchase).multiply(BigDecimal.ONE + d(markupPercent).divide(BigDecimal(100)))).toDouble()

    /** Markup percentage on cost. Returns null when the purchase price is zero or unknown. */
    fun markupPercent(purchase: Double?, sale: Double?): Double? {
        if (purchase == null || sale == null || purchase <= 0.0) return null
        return d(sale).subtract(d(purchase)).multiply(BigDecimal(100))
            .divide(d(purchase), 2, RoundingMode.HALF_UP).toDouble()
    }

    fun addVat(exclusive: Double, vatPercent: Double): Double =
        Money.round2(d(exclusive).multiply(BigDecimal.ONE + d(vatPercent).divide(BigDecimal(100)))).toDouble()

    fun removeVat(inclusive: Double, vatPercent: Double): Double =
        d(inclusive).divide(BigDecimal.ONE + d(vatPercent).divide(BigDecimal(100)), 2, RoundingMode.HALF_UP).toDouble()

    /** Rounds a price up to the next multiple of [step] (e.g. 0.05, 0.25, 0.5, 1). step <= 0 means 2 decimals. */
    fun roundUp(value: Double, step: Double): Double {
        if (step <= 0.0) return Money.round2(value)
        val s = d(step)
        return d(value).divide(s, 0, RoundingMode.CEILING).multiply(s).setScale(2, RoundingMode.HALF_UP).toDouble()
    }

    data class Packs(val piece: Double, val halfBox: Double?, val box: Double?)

    /** Box/half-box prices only when the pieces-per-box count is actually known. */
    fun packs(piecePrice: Double, piecesPerBox: Int?): Packs {
        if (piecesPerBox == null || piecesPerBox <= 0) return Packs(piecePrice, null, null)
        val box = Money.round2(d(piecePrice).multiply(BigDecimal(piecesPerBox)))
        val half = if (piecesPerBox % 2 == 0)
            Money.round2(d(piecePrice).multiply(BigDecimal(piecesPerBox / 2))).toDouble() else null
        return Packs(piecePrice, half, box.toDouble())
    }

    /** Converts a per-box purchase rate to a per-piece rate when pieces-per-box is known. */
    fun perPiece(boxRate: Double, piecesPerBox: Int?): Double? {
        if (piecesPerBox == null || piecesPerBox <= 0) return null
        return d(boxRate).divide(BigDecimal(piecesPerBox), 4, RoundingMode.HALF_UP).toDouble()
    }
}
