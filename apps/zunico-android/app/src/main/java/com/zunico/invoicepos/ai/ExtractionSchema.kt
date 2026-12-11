package com.zunico.invoicepos.ai

import com.zunico.invoicepos.domain.ExtractedInvoice
import org.json.JSONArray
import org.json.JSONObject

/**
 * JSON schema sent to the model (structured outputs) and the prompts.
 *
 * The API limits how many parameters may use union types (anyOf / type arrays / nullable).
 * This schema uses none: every value is a required plain string, and an EMPTY STRING means
 * "not printed or not readable". Numbers are returned as their printed digits and converted
 * by [AiResponseMapper]; an empty or unreadable number becomes null, never zero.
 * [SchemaValidator] checks these rules before every request.
 */
object ExtractionSchema {

    const val YES = "yes"
    const val NO = "no"

    private fun str(description: String) = JSONObject().put("type", "string").put("description", description)

    /** Tri-state flag as a plain string enum (not a union): "yes", "no" or "" for unknown. */
    private fun flag(description: String) = JSONObject().put("type", "string")
        .put("enum", JSONArray().put(YES).put(NO).put(""))
        .put("description", description)

    private fun obj(props: LinkedHashMap<String, JSONObject>) = JSONObject()
        .put("type", "object")
        .put("properties", JSONObject().also { o -> props.forEach { (k, v) -> o.put(k, v) } })
        .put("required", JSONArray(props.keys.toList()))
        .put("additionalProperties", false)

    private fun stringList(description: String) = JSONObject()
        .put("type", "array").put("items", JSONObject().put("type", "string")).put("description", description)

    private const val NUM = " Digits only, e.g. 12.50, no currency. Empty string if not printed or unreadable."

    val schema: JSONObject by lazy {
        val line = linkedMapOf(
            "line_no" to str("Row number as printed, else position in the table. Digits."),
            "source_page" to str("1-based uploaded page/image index where this row appears. Digits."),
            "supplier_item_ref" to str("Supplier's own item/part/catalogue code column. NOT a barcode. Empty if none."),
            "barcode" to str("Only a real EAN/UPC barcode (8, 12, 13 or 14 digits) printed for the item. Empty if none."),
            "name_en" to str("Product description in English exactly as printed. Empty if not printed in English."),
            "name_ar" to str("Product description in Arabic exactly as printed. Empty if not printed in Arabic."),
            "size" to str("Size/dimension/capacity printed in the description, e.g. 1/2\", 20mm, 2.5mm², 1L. Empty if none."),
            "brand" to str("Brand only if printed. Empty otherwise."),
            "quantity" to str("Quantity as printed.$NUM"),
            "unit" to str("Unit as printed: PC, PCS, BOX, CTN, ROLL, M, SET, حبة, كرتون ... Empty if none."),
            "pieces_per_pack" to str("Pieces per box/carton ONLY if explicitly printed.$NUM"),
            "unit_price" to str("Unit price before VAT as printed.$NUM"),
            "discount" to str("Discount amount for the row (currency, not percent), if printed.$NUM"),
            "vat_percent" to str("VAT percent for the row if printed.$NUM"),
            "vat_amount" to str("VAT amount for the row if printed.$NUM"),
            "line_total" to str("Row total as printed.$NUM"),
            "line_total_includes_vat" to flag("yes if the printed row total includes VAT, no if it excludes VAT, empty if unclear"),
            "uncertain_fields" to stringList("Names of fields in this row that were hard to read or are empty because unreadable"),
        )
        val root = linkedMapOf(
            "supplier_name" to str("Supplier/seller name in English if printed. Empty otherwise."),
            "supplier_name_ar" to str("Supplier/seller name in Arabic if printed. Empty otherwise."),
            "supplier_vat_number" to str("Supplier VAT registration number (15 digits in KSA). Empty if none."),
            "invoice_number" to str("Invoice number exactly as printed. Empty if unreadable."),
            "invoice_date" to str("Invoice date as YYYY-MM-DD if unambiguous, else as printed. Empty if none."),
            "currency" to str("Currency, normally SAR. Empty if not printed."),
            "page_number_shown" to str("Page number printed on the first uploaded page, e.g. 1 for 'Page 1 of 2'.$NUM"),
            "total_pages_shown" to str("Total pages printed, e.g. 2 for 'Page 1 of 2'.$NUM"),
            "subtotal" to str("Total before VAT as printed.$NUM"),
            "discount_total" to str("Invoice level discount amount if printed.$NUM"),
            "total_vat" to str("Total VAT amount as printed.$NUM"),
            "grand_total" to str("Total including VAT as printed.$NUM"),
            "vat_percent" to str("VAT rate printed, normally 15.$NUM"),
            "totals_are_for_whole_invoice" to flag("yes if the printed totals cover all pages, no if they are page totals, empty if unclear"),
            "lines" to JSONObject().put("type", "array").put("items", obj(line)),
            "uncertain_fields" to stringList("Names of header fields that were hard to read or are empty because unreadable"),
            "notes" to str("Short notes about problems: blur, cut-off rows, handwriting, missing pages. Empty if none."),
        )
        obj(root)
    }

    val SYSTEM_PROMPT = """
You read supplier purchase invoices for a hardware shop in Saudi Arabia (hardware, plumbing,
electrical, lighting, tools, building materials). Invoices may be in Arabic, English or both, and
may be photos (rotated, skewed, poorly lit) or PDFs. Several images are pages of ONE invoice, in order.

Rules:
- Every field is a string. Copy only what is printed. Never invent or "fix" product names, codes,
  quantities or prices. If a value is not printed or not readable, return an empty string "" and,
  if it should have been readable, list the field name in uncertain_fields.
- Never write 0 for an unknown quantity, price or total. Unknown is "", not 0.
- Return every product row of the table, in order, across all pages. Do not merge or drop rows.
  Do not return subtotal/VAT/total rows as products.
- supplier_item_ref is the supplier's item code / part number / ref column. barcode is only an
  EAN/UPC number printed as a barcode for that item. They are different things: never copy the
  item code into barcode. If unsure, put it in supplier_item_ref and leave barcode "".
- Keep the Arabic description in name_ar and the English one in name_en. If only one language
  is printed, leave the other "" (do not translate).
- Extract the size (e.g. 1/2", 3/4", 20mm, 1.5mm, 2.5 مم, 100W) from the description into size,
  but keep the full description in the name fields.
- pieces_per_pack only when the invoice explicitly prints it (e.g. "BOX OF 50"). Otherwise "".
- Numbers: plain decimals with a dot (12.5, not "12,50"), no currency, no thousands separators;
  convert Arabic-Indic digits (٠١٢٣٤٥٦٧٨٩) to Latin digits.
- If the page shows "Page 1 of 2" or similar, fill page_number_shown and total_pages_shown.
- If totals printed are only for this page, set totals_are_for_whole_invoice to "no".
""".trimIndent()

    val USER_PROMPT = "Extract this invoice into the JSON schema. Pages are in upload order."

    /** Parses the model's JSON into the domain model via the separate response DTO. */
    fun parse(json: String): ExtractedInvoice = AiResponseMapper.toDomain(AiInvoiceResponse.parse(json))

    /** Converts org.json values to plain Maps/Lists for the SDK's JsonValue. */
    fun toPlain(v: Any?): Any? = when (v) {
        is JSONObject -> LinkedHashMap<String, Any?>().also { m -> v.keys().forEach { k -> m[k] = toPlain(v.get(k)) } }
        is JSONArray -> (0 until v.length()).map { toPlain(v.get(it)) }
        JSONObject.NULL -> null
        else -> v
    }
}
