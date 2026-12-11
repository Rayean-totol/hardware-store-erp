package com.zunico.invoicepos.excel

import org.xml.sax.Attributes
import org.xml.sax.helpers.DefaultHandler
import java.io.InputStream
import java.util.zip.ZipInputStream
import javax.xml.parsers.SAXParserFactory

/** Reads the first worksheet of an .xlsx, or a .csv, into rows of strings (for POS product lists). */
object TableReader {

    fun readXlsx(input: InputStream): List<List<String>> = readFirstSheet(input).second

    /** Returns the first worksheet's name (as shown in Excel) and its rows. */
    fun readFirstSheet(input: InputStream): Pair<String?, List<List<String>>> {
        val parts = HashMap<String, ByteArray>()
        ZipInputStream(input).use { z ->
            while (true) {
                val e = z.nextEntry ?: break
                val n = e.name.trimStart('/')
                if (n.endsWith(".xml") || n.endsWith(".rels")) parts[n] = z.readBytes()
            }
        }
        val shared = parts["xl/sharedStrings.xml"]?.let { parseShared(it) } ?: emptyList()
        val sheetPath = firstSheetPath(parts) ?: throw IllegalArgumentException("No worksheet found")
        val bytes = parts[sheetPath] ?: throw IllegalArgumentException("Worksheet $sheetPath missing")
        return firstSheetName(parts) to parseSheet(bytes, shared)
    }

    private fun firstSheetName(parts: Map<String, ByteArray>): String? {
        val wb = parts["xl/workbook.xml"] ?: return null
        var name: String? = null
        sax().parse(wb.inputStream(), object : DefaultHandler() {
            override fun startElement(u: String?, l: String?, q: String, a: Attributes) {
                if (name == null && local(q) == "sheet") name = a.getValue("name")
            }
        })
        return name
    }

    private fun sax() = SAXParserFactory.newInstance().apply { isNamespaceAware = false }.newSAXParser()

    private fun local(q: String) = q.substringAfter(':')

    private fun firstSheetPath(parts: Map<String, ByteArray>): String? {
        val wb = parts["xl/workbook.xml"] ?: return parts.keys.filter { it.startsWith("xl/worksheets/sheet") }.minOrNull()
        var rid: String? = null
        sax().parse(wb.inputStream(), object : DefaultHandler() {
            override fun startElement(u: String?, l: String?, q: String, a: Attributes) {
                if (rid == null && local(q) == "sheet") {
                    for (i in 0 until a.length) if (local(a.getQName(i)) == "id") rid = a.getValue(i)
                }
            }
        })
        val rels = parts["xl/_rels/workbook.xml.rels"] ?: return null
        var target: String? = null
        sax().parse(rels.inputStream(), object : DefaultHandler() {
            override fun startElement(u: String?, l: String?, q: String, a: Attributes) {
                if (local(q) == "Relationship" && a.getValue("Id") == rid) target = a.getValue("Target")
            }
        })
        val t = target ?: return null
        return if (t.startsWith("/")) t.trimStart('/') else "xl/" + t.removePrefix("./")
    }

    private fun parseShared(bytes: ByteArray): List<String> {
        val out = ArrayList<String>()
        sax().parse(bytes.inputStream(), object : DefaultHandler() {
            val sb = StringBuilder(); var inT = false; var inRph = false
            override fun startElement(u: String?, l: String?, q: String, a: Attributes) {
                when (local(q)) { "si" -> sb.setLength(0); "t" -> inT = true; "rPh" -> inRph = true }
            }
            override fun endElement(u: String?, l: String?, q: String) {
                when (local(q)) { "si" -> out += sb.toString(); "t" -> inT = false; "rPh" -> inRph = false }
            }
            override fun characters(ch: CharArray, s: Int, len: Int) { if (inT && !inRph) sb.appendRange(ch, s, s + len) }
        })
        return out
    }

    fun colIndex(ref: String): Int {
        var n = 0
        for (c in ref) { if (!c.isLetter()) break; n = n * 26 + (c.uppercaseChar() - 'A' + 1) }
        return n - 1
    }

    private fun parseSheet(bytes: ByteArray, shared: List<String>): List<List<String>> {
        val rows = ArrayList<List<String>>()
        sax().parse(bytes.inputStream(), object : DefaultHandler() {
            var row = ArrayList<String>(); var col = 0; var type: String? = null
            val v = StringBuilder(); var inV = false; var nextCol = 0
            override fun startElement(u: String?, l: String?, q: String, a: Attributes) {
                when (local(q)) {
                    "row" -> { row = ArrayList(); nextCol = 0 }
                    "c" -> {
                        val r = a.getValue("r"); col = if (r != null) colIndex(r) else nextCol
                        type = a.getValue("t"); v.setLength(0)
                    }
                    "v", "t" -> inV = true
                }
            }
            override fun endElement(u: String?, l: String?, q: String) {
                when (local(q)) {
                    "v", "t" -> inV = false
                    "c" -> {
                        val raw = v.toString()
                        val value = when (type) {
                            "s" -> raw.trim().toIntOrNull()?.let { shared.getOrNull(it) } ?: ""
                            "b" -> if (raw == "1") "TRUE" else "FALSE"
                            else -> normalizeNumber(raw)
                        }
                        while (row.size < col) row.add("")
                        if (row.size == col) row.add(value) else row[col] = value
                        nextCol = col + 1
                    }
                    "row" -> rows += row
                }
            }
            override fun characters(ch: CharArray, s: Int, len: Int) { if (inV) v.appendRange(ch, s, s + len) }
        })
        return rows
    }

    /** "6290000000017" may be stored as 6.29E+12 or "12.0" in numeric cells; render plainly. */
    private fun normalizeNumber(raw: String): String {
        val t = raw.trim()
        if (t.isEmpty()) return t
        val bd = t.toBigDecimalOrNull() ?: return t
        val s = bd.stripTrailingZeros()
        return if (s.scale() <= 0) s.toBigInteger().toString() else s.toPlainString()
    }

    fun readCsv(input: InputStream): List<List<String>> {
        val text = input.readBytes().toString(Charsets.UTF_8).removePrefix("﻿")
        val delim = if (text.lineSequence().firstOrNull()?.count { it == ';' } ?: 0 >
            (text.lineSequence().firstOrNull()?.count { it == ',' } ?: 0)) ';' else ','
        val rows = ArrayList<List<String>>()
        var row = ArrayList<String>(); val f = StringBuilder(); var q = false; var i = 0
        while (i < text.length) {
            val c = text[i]
            if (q) {
                if (c == '"') { if (i + 1 < text.length && text[i + 1] == '"') { f.append('"'); i++ } else q = false }
                else f.append(c)
            } else when (c) {
                '"' -> q = true
                delim -> { row.add(f.toString()); f.setLength(0) }
                '\n' -> { row.add(f.toString()); f.setLength(0); rows += row; row = ArrayList() }
                '\r' -> {}
                else -> f.append(c)
            }
            i++
        }
        if (f.isNotEmpty() || row.isNotEmpty()) { row.add(f.toString()); rows += row }
        return rows
    }
}
