package com.zunico.invoicepos.ai

import org.json.JSONArray
import org.json.JSONObject

/**
 * Checks a structured-output schema before it is sent, so a schema mistake is caught on the
 * phone instead of as an HTTP 400. Rules: no union types at all (anyOf, oneOf, allOf, type
 * arrays, "null" type), every object has additionalProperties=false and lists all of its
 * properties as required, no keywords the API does not support.
 */
object SchemaValidator {

    private val UNSUPPORTED = setOf(
        "minimum", "maximum", "exclusiveMinimum", "exclusiveMaximum", "multipleOf",
        "minLength", "maxLength", "pattern", "minItems", "maxItems", "uniqueItems", "\$ref", "\$defs", "definitions",
    )
    private val UNION = setOf("anyOf", "oneOf", "allOf")
    private val TYPES = setOf("object", "array", "string", "number", "integer", "boolean")

    data class Report(val problems: List<String>, val unionCount: Int, val propertyCount: Int) {
        val ok get() = problems.isEmpty()
    }

    fun check(schema: JSONObject): Report {
        val problems = mutableListOf<String>()
        var unions = 0
        var props = 0
        fun walk(node: JSONObject, path: String) {
            node.keys().forEach { k ->
                if (k in UNION) { unions++; problems += "$path: '$k' is a union type" }
                if (k in UNSUPPORTED) problems += "$path: unsupported keyword '$k'"
            }
            val type = node.opt("type")
            when {
                type is JSONArray -> { unions++; problems += "$path: type array is a union type" }
                type == null -> problems += "$path: missing 'type'"
                type !is String || type !in TYPES -> problems += "$path: type '$type' not allowed"
            }
            if (node.has("enum")) {
                val e = node.getJSONArray("enum")
                for (i in 0 until e.length()) if (e.isNull(i)) { unions++; problems += "$path: enum contains null" }
            }
            when (type) {
                "object" -> {
                    if (node.opt("additionalProperties") != false) problems += "$path: additionalProperties must be false"
                    val p = node.optJSONObject("properties") ?: JSONObject().also { problems += "$path: object without properties" }
                    val req = node.optJSONArray("required") ?: JSONArray()
                    val reqSet = (0 until req.length()).map { req.getString(it) }.toSet()
                    p.keys().forEach { name ->
                        props++
                        if (name !in reqSet) problems += "$path.$name: not required (optional parameters are not used)"
                        walk(p.getJSONObject(name), "$path.$name")
                    }
                    (reqSet - p.keys().asSequence().toSet()).forEach { problems += "$path: required '$it' has no property" }
                }
                "array" -> node.optJSONObject("items")?.let { walk(it, "$path[]") } ?: run { problems += "$path: array without items" }
            }
        }
        walk(schema, "$")
        return Report(problems, unions, props)
    }

    /** Throws if the schema breaks any rule. */
    fun requireValid(schema: JSONObject) {
        val r = check(schema)
        if (!r.ok) throw AiException(AiException.Kind.BAD_SCHEMA, "Invalid AI schema: " + r.problems.take(5).joinToString("; "))
    }
}
