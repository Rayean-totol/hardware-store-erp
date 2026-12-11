package com.zunico.invoicepos

import com.zunico.invoicepos.ai.ExtractionSchema
import com.zunico.invoicepos.ai.SchemaValidator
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
import org.junit.Assert.fail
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
        val json = """{"supplier_name":"ABC Trading","supplier_name_ar":"مؤسسة","supplier_vat_number":"",
          "invoice_number":"S-778","invoice_date":"2026-11-30","currency":"SAR","page_number_shown":"1","total_pages_shown":"2",
          "subtotal":"905.00","discount_total":"","total_vat":"135.75","grand_total":"1,040.75","vat_percent":"15",
          "totals_are_for_whole_invoice":"no","uncertain_fields":[],"notes":"",
          "lines":[{"line_no":"1","source_page":"1","supplier_item_ref":"PV-12","barcode":"","name_en":"PVC ELBOW","name_ar":"كوع",
          "size":"1/2\"","brand":"","quantity":"6","unit":"PC","pieces_per_pack":"","unit_price":"12.00","discount":"",
          "vat_percent":"15","vat_amount":"10.80","line_total":"72.00","line_total_includes_vat":"no","uncertain_fields":["brand"]}]}"""
        val inv = ExtractionSchema.parse(json)
        assertEquals("S-778", inv.invoiceNumber); assertEquals(2, inv.totalPagesShown)
        assertEquals(1040.75, inv.grandTotal!!, 0.0); assertEquals(false, inv.totalsAreForWholeInvoice)
        assertNull(inv.supplierVatNumber); assertNull(inv.discountTotal); assertNull(inv.notes)
        assertEquals(6.0, inv.lines[0].quantity!!, 0.0); assertEquals("PV-12", inv.lines[0].supplierItemRef)
        assertNull(inv.lines[0].barcode); assertNull(inv.lines[0].brand); assertNull(inv.lines[0].piecesPerPack)
        assertEquals(false, inv.lines[0].lineTotalIncludesVat)
        assertEquals(listOf("brand"), inv.lines[0].uncertainFields)
    }

    @Test fun schemaHasNoUnionTypes_andPassesValidator() {
        val r = SchemaValidator.check(ExtractionSchema.schema)
        assertTrue(r.problems.toString(), r.ok)
        assertEquals(0, r.unionCount)
        val text = ExtractionSchema.schema.toString()
        assertFalse(text.contains("anyOf")); assertFalse(text.contains("\"null\""))
        // 17 header + 18 row properties, all required, all objects closed.
        assertEquals(35, r.propertyCount)
    }

    @Test fun validatorRejectsTheOldNullableStyle() {
        val bad = org.json.JSONObject("""{"type":"object","additionalProperties":false,"required":["a","b"],"properties":{
            "a":{"anyOf":[{"type":"number"},{"type":"null"}]},"b":{"type":["string","null"]}}}""")
        val r = SchemaValidator.check(bad)
        assertFalse(r.ok); assertEquals(2, r.unionCount)
        val open = org.json.JSONObject("""{"type":"object","required":[],"properties":{"a":{"type":"string"}}}""")
        assertFalse(SchemaValidator.check(open).ok)
        try { SchemaValidator.requireValid(bad); fail() } catch (e: com.zunico.invoicepos.ai.AiException) {
            assertEquals(com.zunico.invoicepos.ai.AiException.Kind.BAD_SCHEMA, e.kind)
        }
    }

    @Test fun unknownValuesBecomeNull_neverZero() {
        val json = """{"supplier_name":"","invoice_number":"","subtotal":"","total_vat":"n/a","grand_total":"SAR 1,040.75",
          "uncertain_fields":["invoice_number"],
          "lines":[{"name_en":"BALL VALVE","quantity":"","unit_price":"","line_total":"12,50","vat_percent":"15%","uncertain_fields":["quantity"]},
                   {"name_en":"TAPE","quantity":"0","unit_price":"5.5 ر.س","line_total":"abc"}]}"""
        val inv = ExtractionSchema.parse(json)
        assertNull(inv.supplierName); assertNull(inv.invoiceNumber); assertNull(inv.subtotal); assertNull(inv.totalVat)
        assertEquals(1040.75, inv.grandTotal!!, 0.0)
        val a = inv.lines[0]
        assertNull(a.quantity); assertNull(a.unitPrice); assertNull(a.lineTotal); assertEquals(15.0, a.vatPercent!!, 0.0)
        assertTrue(a.uncertainFields.containsAll(listOf("quantity", "line_total")))
        val b = inv.lines[1]
        assertEquals(0.0, b.quantity!!, 0.0) // a printed 0 stays 0
        assertEquals(5.5, b.unitPrice!!, 0.0); assertNull(b.lineTotal); assertTrue("line_total" in b.uncertainFields)
        // The validator flags the missing values for review.
        val v = InvoiceValidator.validate(inv, 1)
        assertTrue(v.lineChecks[0].issues.map { it.code }.containsAll(listOf(Code.MISSING_QTY, Code.MISSING_PRICE)))
    }

    @Test fun arabicAndEnglishReplies() {
        val arabicOnly = """{"supplier_name":"","supplier_name_ar":"مؤسسة الأدوات الصحية","invoice_number":"١٢٣٤","invoice_date":"2026-12-01",
          "subtotal":"٩٠٥٫٠٠","total_vat":"١٣٥٫٧٥","grand_total":"١٠٤٠٫٧٥","totals_are_for_whole_invoice":"نعم",
          "lines":[{"line_no":"١","name_en":"","name_ar":"محبس كروي ١/٢ بوصة","size":"1/2\"","quantity":"٦","unit":"حبة","unit_price":"٢٢٫٠٠","line_total":"١٣٢٫٠٠"}]}"""
        val ar = ExtractionSchema.parse(arabicOnly)
        assertNull(ar.supplierName); assertEquals("مؤسسة الأدوات الصحية", ar.supplierNameAr)
        assertEquals("١٢٣٤", ar.invoiceNumber) // copied as printed
        assertEquals(905.0, ar.subtotal!!, 0.0); assertEquals(1040.75, ar.grandTotal!!, 0.0); assertEquals(true, ar.totalsAreForWholeInvoice)
        val l = ar.lines[0]
        assertNull(l.nameEn); assertEquals("محبس كروي ١/٢ بوصة", l.nameAr); assertEquals(1, l.lineNo)
        assertEquals(6.0, l.quantity!!, 0.0); assertEquals(22.0, l.unitPrice!!, 0.0); assertEquals(132.0, l.lineTotal!!, 0.0)
        assertEquals("حبة", l.unit)

        val english = """{"supplier_name":"Gulf Tools Co.","invoice_number":"GT-88","lines":[{"name_en":"HAMMER 500G","name_ar":"",
          "supplier_item_ref":"HM-500","barcode":"6 281234 567892","quantity":"2","unit_price":"35","line_total":"70"}]}"""
        val en = ExtractionSchema.parse(english).lines[0]
        assertEquals("HAMMER 500G", en.nameEn); assertNull(en.nameAr); assertEquals("6281234567892", en.barcode); assertEquals("HM-500", en.supplierItemRef)
    }

    @Test fun incompleteJsonIsRejected() {
        val cut = """{"supplier_name":"ABC","lines":[{"name_en":"PVC ELBOW","quantity":"6","unit_pri"""
        try { ExtractionSchema.parse(cut); fail("cut-off JSON must not be accepted") } catch (e: IllegalArgumentException) {
            assertTrue(e.message!!.contains("incomplete"))
        }
        try { ExtractionSchema.parse("no json here"); fail() } catch (e: IllegalArgumentException) {}
        try { ExtractionSchema.parse("""{"supplier_name":"x"}"""); fail() } catch (e: IllegalArgumentException) {}
    }

    @Test fun pageByPageResultsMergeWithoutLosingRows() {
        fun page(json: String) = com.zunico.invoicepos.ai.AiResult(ExtractionSchema.parse(json), json, "m")
        val p1 = page("""{"supplier_name":"ABC","invoice_number":"S-1","total_pages_shown":"2","grand_total":"",
            "lines":[{"name_en":"A","quantity":"1"},{"name_en":"B","quantity":"2"}]}""")
        val p2 = page("""{"supplier_name":"","invoice_number":"S-1","subtotal":"100","total_vat":"15","grand_total":"115",
            "lines":[{"name_en":"C","quantity":"3"}]}""")
        val m = com.zunico.invoicepos.ai.ExtractionMerge.merge(listOf(1 to p2, 0 to p1))
        assertEquals(listOf("A", "B", "C"), m.invoice.lines.map { it.nameEn })
        assertEquals(listOf(1, 1, 2), m.invoice.lines.map { it.sourcePage })
        assertEquals(listOf(1, 2, 3), m.invoice.lines.map { it.lineNo })
        assertEquals("ABC", m.invoice.supplierName); assertEquals(115.0, m.invoice.grandTotal!!, 0.0); assertEquals(2, m.invoice.totalPagesShown)
        assertTrue(org.json.JSONArray(m.rawJson).length() == 2)
    }
}
