package com.zunico.invoicepos

import com.zunico.invoicepos.ai.ExtractionSchema
import com.zunico.invoicepos.domain.ExtractedInvoice
import com.zunico.invoicepos.domain.ExtractedLine
import com.zunico.invoicepos.domain.Gtin
import com.zunico.invoicepos.domain.InvoiceValidator
import com.zunico.invoicepos.domain.InvoiceValidator.Code
import com.zunico.invoicepos.domain.Matching
import com.zunico.invoicepos.domain.Money
import com.zunico.invoicepos.domain.Pricing
import org.junit.Assert.assertEquals
import org.junit.Assert.assertFalse
import org.junit.Assert.assertNull
import org.junit.Assert.assertTrue
import org.junit.Test

class DomainTest {

    private fun line(qty: Double?, price: Double?, total: Double?, ref: String? = null, barcode: String? = null, name: String = "Item") =
        ExtractedLine(null, 1, ref, barcode, name, null, null, null, qty, "PC", null, price, null, 15.0, null, total, false, emptyList())

    /**
     * Expected values supplied by the shop owner for page 1 of their real supplier invoice.
     * This is a fixture that represents a CORRECT reading, used to test the validator only.
     */
    private val ownerExpectedPage1 = listOf(
        6.0 to 12.0, 6.0 to 22.0, 6.0 to 22.0, 5.0 to 13.0, 12.0 to 8.5,
        12.0 to 5.5, 6.0 to 16.0, 6.0 to 22.0, 6.0 to 18.0,
    )

    private fun invoice(lines: List<ExtractedLine>, sub: Double?, vat: Double?, grand: Double?, totalPages: Int? = 2) =
        ExtractedInvoice("Supplier", null, null, "INV-1", "2026-12-01", "SAR", 1, totalPages, sub, null, vat, grand, 15.0,
            false, lines, emptyList(), null)

    @Test fun ownerInvoicePage1_arithmeticIsConsistent() {
        val lines = ownerExpectedPage1.map { (q, p) -> line(q, p, Money.round2(q * p)) }
        val r = InvoiceValidator.validate(invoice(lines, 905.0, 135.75, 1040.75), pagesUploaded = 1)
        assertEquals(905.0, r.linesNetSum, 0.001)
        assertEquals(135.75, r.computedVat!!, 0.001)
        assertEquals(1040.75, r.computedGrand!!, 0.001)
        assertTrue(r.lineChecks.all { it.ok })
        // Only one page of two uploaded: must be reported, never assumed empty.
        assertEquals(listOf(Code.PAGES_MISSING), r.headerIssues.map { it.code })
        val both = InvoiceValidator.validate(invoice(lines, 905.0, 135.75, 1040.75), pagesUploaded = 2)
        assertTrue(both.isClean)
    }

    @Test fun misreadPriceIsFlagged() {
        val lines = ownerExpectedPage1.map { (q, p) -> line(q, p, Money.round2(q * p)) }.toMutableList()
        lines[4] = line(12.0, 6.5, 102.0) // AI misread 8.50 as 6.50
        val r = InvoiceValidator.validate(invoice(lines, 905.0, 135.75, 1040.75, totalPages = 1), 1)
        assertEquals(Code.LINE_TOTAL_MISMATCH, r.lineChecks[4].issues.single().code)
        assertFalse(r.isClean)
    }

    @Test fun subtotalAndVatMismatchFlagged() {
        val lines = ownerExpectedPage1.map { (q, p) -> line(q, p, Money.round2(q * p)) }.dropLast(1)
        val r = InvoiceValidator.validate(invoice(lines, 905.0, 140.0, 1040.75, 1), 1)
        val codes = r.headerIssues.map { it.code }
        assertTrue(Code.SUBTOTAL_MISMATCH in codes)
        assertTrue(Code.VAT_MISMATCH in codes)
    }

    @Test fun supplierCodeIsNeverAcceptedAsBarcode() {
        val a = InvoiceValidator.checkLine(0, line(1.0, 1.0, 1.0, ref = "10234", barcode = "10234"), 15.0)
        assertNull(a.barcodeAccepted)
        assertEquals(Code.BARCODE_EQUALS_ITEM_REF, a.issues.single().code)
        val b = InvoiceValidator.checkLine(0, line(1.0, 1.0, 1.0, ref = "A-1", barcode = "6281234567891"), 15.0)
        assertNull(b.barcodeAccepted) // wrong check digit
        val valid = "628123456789" + Gtin.checkDigit("628123456789")
        val c = InvoiceValidator.checkLine(0, line(1.0, 1.0, 1.0, ref = "A-1", barcode = valid), 15.0)
        assertEquals(valid, c.barcodeAccepted)
    }

    @Test fun missingValuesAreFlaggedNotInvented() {
        val r = InvoiceValidator.checkLine(0, line(null, null, 50.0), 15.0)
        val codes = r.issues.map { it.code }
        assertTrue(Code.MISSING_QTY in codes && Code.MISSING_PRICE in codes)
        assertNull(r.computedNet)
    }

    @Test fun gtin() {
        assertTrue(Gtin.isValid("4006381333931"))
        assertTrue(Gtin.isValid("036000291452"))
        assertFalse(Gtin.isValid("4006381333932"))
        val b = Gtin.makeInStoreEan13("20", 1)
        assertEquals("200000000001", b.take(12)); assertTrue(Gtin.isValid(b))
    }

    @Test fun pricing() {
        assertEquals(15.6, Pricing.saleFromMarkup(12.0, 30.0), 0.0001)
        assertEquals(30.0, Pricing.markupPercent(12.0, 15.6)!!, 0.0001)
        assertEquals(13.8, Pricing.addVat(12.0, 15.0), 0.0001)
        assertEquals(12.0, Pricing.removeVat(13.8, 15.0), 0.0001)
        assertEquals(15.75, Pricing.roundUp(15.6, 0.25), 0.0001)
        assertEquals(16.0, Pricing.roundUp(15.01, 1.0), 0.0001)
        val p = Pricing.packs(2.5, 12)
        assertEquals(30.0, p.box!!, 0.0001); assertEquals(15.0, p.halfBox!!, 0.0001)
        val unknown = Pricing.packs(2.5, null)
        assertNull(unknown.box); assertNull(unknown.halfBox)
        assertEquals(0.5, Pricing.perPiece(25.0, 50)!!, 0.0001)
        assertNull(Pricing.perPiece(25.0, null))
        assertEquals(1040.75, Money.parse("1,040.75")!!, 0.0001)
        assertEquals(12.5, Money.parse("١٢٫٥")!!, 0.0001)
    }

    @Test fun matchingKeepsSizesSeparate() {
        val a = Matching.Candidate(null, "PVC Elbow", null, "1/2\"", "Hepworth")
        val b = Matching.Candidate(null, "pvc  elbow", null, "1/2 inch", null)
        val c = Matching.Candidate(null, "PVC Elbow", null, "3/4\"", "Hepworth")
        assertEquals(Matching.Reason.SAME_NAME_SIZE_BRAND, Matching.compare(a, b))
        assertEquals(Matching.Reason.SAME_NAME_DIFFERENT_SIZE, Matching.compare(a, c))
        val d = Matching.Candidate("6281234567890", "x", null, null, null)
        assertEquals(Matching.Reason.SAME_BARCODE, Matching.compare(d, d.copy(nameEn = "y")))
        val e = Matching.Candidate(null, "PVC Elbow", null, "1/2\"", "Other")
        assertNull(Matching.compare(a, e))
        assertEquals("كوع", Matching.normalize("كُوع"))
        assertEquals(Matching.normalize("أنبوب"), Matching.normalize("انبوب"))
        assertEquals("PVC Elbow 1/2\"", Matching.displayName("PVC Elbow", "1/2\""))
        assertEquals("PVC Elbow 1/2\"", Matching.displayName("PVC Elbow 1/2\"", "1/2\""))
    }

    @Test fun parsesStructuredReply() {
        val json = """{"supplier_name":"ABC Trading","supplier_name_ar":"مؤسسة","supplier_vat_number":null,
          "invoice_number":"S-778","invoice_date":"2026-11-30","currency":"SAR","page_number_shown":1,"total_pages_shown":2,
          "subtotal":905,"discount_total":null,"total_vat":135.75,"grand_total":1040.75,"vat_percent":15,
          "totals_are_for_whole_invoice":false,"uncertain_fields":[],"notes":null,
          "lines":[{"line_no":1,"source_page":1,"supplier_item_ref":"PV-12","barcode":null,"name_en":"PVC ELBOW","name_ar":"كوع",
          "size":"1/2\"","brand":null,"quantity":6,"unit":"PC","pieces_per_pack":null,"unit_price":12,"discount":null,
          "vat_percent":15,"vat_amount":10.8,"line_total":72,"line_total_includes_vat":false,"uncertain_fields":["brand"]}]}"""
        val inv = ExtractionSchema.parse(json)
        assertEquals("S-778", inv.invoiceNumber); assertEquals(2, inv.totalPagesShown)
        assertEquals(6.0, inv.lines[0].quantity!!, 0.0); assertEquals("PV-12", inv.lines[0].supplierItemRef)
        assertNull(inv.lines[0].barcode); assertEquals(listOf("brand"), inv.lines[0].uncertainFields)
        // Schema is strict: every object closes additionalProperties.
        val s = ExtractionSchema.schema
        assertFalse(s.getBoolean("additionalProperties"))
        assertTrue(s.getJSONArray("required").length() == s.getJSONObject("properties").length())
    }
}
