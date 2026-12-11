package com.zunico.invoicepos

import com.fasterxml.jackson.datatype.jdk8.Jdk8Module
import com.fasterxml.jackson.datatype.jsr310.JavaTimeModule
import com.fasterxml.jackson.module.kotlin.jacksonObjectMapper
import com.zunico.invoicepos.ai.ClaudeInvoiceExtractor
import com.zunico.invoicepos.ai.PageInput
import com.zunico.invoicepos.domain.InvoiceValidator
import org.json.JSONObject
import org.junit.Assert.assertEquals
import org.junit.Assert.assertFalse
import org.junit.Assert.assertTrue
import org.junit.Assume.assumeTrue
import org.junit.Test
import java.io.File

class ClaudeRequestTest {

    @Test fun requestBodyCarriesPagesSchemaAndModel() {
        val ex = ClaudeInvoiceExtractor("test-key-not-sent", "claude-opus-5-5")
        val params = ex.buildParams(listOf(PageInput.Image(byteArrayOf(1, 2, 3)), PageInput.Pdf(byteArrayOf(4, 5))))
        val body = JSONObject(jacksonObjectMapper().registerModule(Jdk8Module()).registerModule(JavaTimeModule()).writeValueAsString(params._body()))
        assertEquals("claude-opus-5-5", body.getString("model"))
        val content = body.getJSONArray("messages").getJSONObject(0).getJSONArray("content")
        val types = (0 until content.length()).map { content.getJSONObject(it).getString("type") }
        assertEquals(listOf("text", "image", "text", "document", "text"), types)
        assertEquals("image/jpeg", content.getJSONObject(1).getJSONObject("source").getString("media_type"))
        val fmt = body.getJSONObject("output_config").getJSONObject("format")
        assertEquals("json_schema", fmt.getString("type"))
        val schema = fmt.getJSONObject("schema")
        assertFalse(schema.getBoolean("additionalProperties"))
        assertTrue(schema.getJSONObject("properties").has("lines"))
        // The schema as actually serialized into the request: zero union types, valid.
        assertFalse(schema.toString().contains("anyOf"))
        val report = com.zunico.invoicepos.ai.SchemaValidator.check(schema)
        assertTrue(report.problems.toString(), report.ok)
        assertEquals(0, report.unionCount)
        assertEquals("high", body.getJSONObject("output_config").getString("effort"))
        assertTrue(body.getString("system").contains("supplier_item_ref"))
        // The key travels only as a request header at send time, never inside the body.
        assertFalse(body.toString().contains("test-key-not-sent"))
    }

    /**
     * Live test against the real API. Skipped unless ANTHROPIC_API_KEY and INVOICE_PAGES
     * (comma-separated image/PDF paths) are set. Prints the reading and the validator result.
     */
    @Test fun liveExtraction() {
        val key = System.getenv("ANTHROPIC_API_KEY").orEmpty()
        val pages = System.getenv("INVOICE_PAGES").orEmpty()
        assumeTrue(key.isNotBlank() && pages.isNotBlank())
        val inputs = pages.split(',').map { File(it.trim()) }.map { f ->
            if (f.name.lowercase().endsWith(".pdf")) PageInput.Pdf(f.readBytes())
            else PageInput.Image(f.readBytes(), if (f.name.lowercase().endsWith(".png")) "image/png" else "image/jpeg")
        }
        val r = ClaudeInvoiceExtractor(key, System.getenv("ZUNICO_MODEL") ?: "claude-opus-5-5").extract(inputs)
        println(r.rawJson)
        r.invoice.lines.forEachIndexed { i, l -> println("${i + 1}. qty=${l.quantity} price=${l.unitPrice} total=${l.lineTotal} ${l.nameEn ?: l.nameAr}") }
        val v = InvoiceValidator.validate(r.invoice, inputs.size)
        println("subtotal=${r.invoice.subtotal} vat=${r.invoice.totalVat} total=${r.invoice.grandTotal} issues=${v.allIssues}")
    }
}
