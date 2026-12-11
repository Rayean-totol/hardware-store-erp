package com.zunico.invoicepos.excel

import java.io.OutputStream
import java.util.zip.ZipEntry
import java.util.zip.ZipOutputStream

/** A cell value. Text is written as a shared string with the Text (@) number format. */
sealed class Cell {
    data class Text(val value: String) : Cell()
    data class Num(val value: Double) : Cell()
}

data class XlsxImage(val row: Int, val col: Int, val bytes: ByteArray, val ext: String /* jpeg|png */)

data class XlsxSheet(
    val name: String,
    val rows: List<List<Cell?>>,
    val colWidths: List<Double> = emptyList(),
    val boldHeader: Boolean = false,
    val images: List<XlsxImage> = emptyList(),
    val rowHeightPt: Double? = null,
)

/**
 * Minimal, dependency-free XLSX (Office Open XML) writer: literal values only, no formulas.
 * Produces one workbook with the given sheets; images are anchored with a DrawingML drawing.
 */
object XlsxWriter {

    fun colName(index: Int): String {
        var i = index
        val sb = StringBuilder()
        do {
            sb.insert(0, ('A' + i % 26))
            i = i / 26 - 1
        } while (i >= 0)
        return sb.toString()
    }

    fun esc(s: String): String {
        val sb = StringBuilder(s.length + 16)
        for (c in s) {
            when {
                c == '&' -> sb.append("&amp;")
                c == '<' -> sb.append("&lt;")
                c == '>' -> sb.append("&gt;")
                c == '"' -> sb.append("&quot;")
                c == '\t' || c == '\n' || c == '\r' -> sb.append(c)
                c < ' ' || c == '￾' || c == '￿' -> {} // invalid in XML 1.0
                else -> sb.append(c)
            }
        }
        return sb.toString()
    }

    private fun num(d: Double): String {
        if (d.isNaN() || d.isInfinite()) return "0"
        val bd = java.math.BigDecimal.valueOf(d).stripTrailingZeros()
        return if (bd.scale() < 0) bd.setScale(0).toPlainString() else bd.toPlainString()
    }

    fun write(out: OutputStream, sheets: List<XlsxSheet>) {
        require(sheets.isNotEmpty())
        val strings = LinkedHashMap<String, Int>()
        fun sid(s: String) = strings.getOrPut(s) { strings.size }

        val sheetXml = sheets.mapIndexed { si, sh -> buildSheet(sh, si, ::sid) }

        ZipOutputStream(out).use { z ->
            fun put(name: String, content: String) {
                z.putNextEntry(ZipEntry(name)); z.write(content.toByteArray(Charsets.UTF_8)); z.closeEntry()
            }
            val hasJpeg = sheets.any { s -> s.images.any { it.ext == "jpeg" } }
            val hasPng = sheets.any { s -> s.images.any { it.ext == "png" } }
            put("[Content_Types].xml", buildString {
                append("""<?xml version="1.0" encoding="UTF-8" standalone="yes"?>""")
                append("""<Types xmlns="http://schemas.openxmlformats.org/package/2006/content-types">""")
                append("""<Default Extension="rels" ContentType="application/vnd.openxmlformats-package.relationships+xml"/>""")
                append("""<Default Extension="xml" ContentType="application/xml"/>""")
                if (hasJpeg) append("""<Default Extension="jpeg" ContentType="image/jpeg"/>""")
                if (hasPng) append("""<Default Extension="png" ContentType="image/png"/>""")
                append("""<Override PartName="/xl/workbook.xml" ContentType="application/vnd.openxmlformats-officedocument.spreadsheetml.sheet.main+xml"/>""")
                sheets.forEachIndexed { i, s ->
                    append("""<Override PartName="/xl/worksheets/sheet${i + 1}.xml" ContentType="application/vnd.openxmlformats-officedocument.spreadsheetml.worksheet+xml"/>""")
                    if (s.images.isNotEmpty()) append("""<Override PartName="/xl/drawings/drawing${i + 1}.xml" ContentType="application/vnd.openxmlformats-officedocument.drawing+xml"/>""")
                }
                append("""<Override PartName="/xl/styles.xml" ContentType="application/vnd.openxmlformats-officedocument.spreadsheetml.styles+xml"/>""")
                append("""<Override PartName="/xl/sharedStrings.xml" ContentType="application/vnd.openxmlformats-officedocument.spreadsheetml.sharedStrings+xml"/>""")
                append("""<Override PartName="/docProps/core.xml" ContentType="application/vnd.openxmlformats-package.core-properties+xml"/>""")
                append("""<Override PartName="/docProps/app.xml" ContentType="application/vnd.openxmlformats-officedocument.extended-properties+xml"/>""")
                append("</Types>")
            })
            put("_rels/.rels", """<?xml version="1.0" encoding="UTF-8" standalone="yes"?><Relationships xmlns="http://schemas.openxmlformats.org/package/2006/relationships"><Relationship Id="rId1" Type="http://schemas.openxmlformats.org/officeDocument/2006/relationships/officeDocument" Target="xl/workbook.xml"/><Relationship Id="rId2" Type="http://schemas.openxmlformats.org/package/2006/relationships/metadata/core-properties" Target="docProps/core.xml"/><Relationship Id="rId3" Type="http://schemas.openxmlformats.org/officeDocument/2006/relationships/extended-properties" Target="docProps/app.xml"/></Relationships>""")
            put("docProps/core.xml", """<?xml version="1.0" encoding="UTF-8" standalone="yes"?><cp:coreProperties xmlns:cp="http://schemas.openxmlformats.org/package/2006/metadata/core-properties" xmlns:dc="http://purl.org/dc/elements/1.1/" xmlns:dcterms="http://purl.org/dc/terms/" xmlns:xsi="http://www.w3.org/2001/XMLSchema-instance"><dc:creator>ZUNICO AI Invoice to POS Pro</dc:creator></cp:coreProperties>""")
            put("docProps/app.xml", """<?xml version="1.0" encoding="UTF-8" standalone="yes"?><Properties xmlns="http://schemas.openxmlformats.org/officeDocument/2006/extended-properties"><Application>Microsoft Excel</Application></Properties>""")
            put("xl/workbook.xml", buildString {
                append("""<?xml version="1.0" encoding="UTF-8" standalone="yes"?>""")
                append("""<workbook xmlns="http://schemas.openxmlformats.org/spreadsheetml/2006/main" xmlns:r="http://schemas.openxmlformats.org/officeDocument/2006/relationships"><sheets>""")
                sheets.forEachIndexed { i, s -> append("""<sheet name="${esc(s.name)}" sheetId="${i + 1}" r:id="rId${i + 1}"/>""") }
                append("</sheets></workbook>")
            })
            put("xl/_rels/workbook.xml.rels", buildString {
                append("""<?xml version="1.0" encoding="UTF-8" standalone="yes"?><Relationships xmlns="http://schemas.openxmlformats.org/package/2006/relationships">""")
                sheets.indices.forEach { i -> append("""<Relationship Id="rId${i + 1}" Type="http://schemas.openxmlformats.org/officeDocument/2006/relationships/worksheet" Target="worksheets/sheet${i + 1}.xml"/>""") }
                val n = sheets.size
                append("""<Relationship Id="rId${n + 1}" Type="http://schemas.openxmlformats.org/officeDocument/2006/relationships/styles" Target="styles.xml"/>""")
                append("""<Relationship Id="rId${n + 2}" Type="http://schemas.openxmlformats.org/officeDocument/2006/relationships/sharedStrings" Target="sharedStrings.xml"/>""")
                append("</Relationships>")
            })
            // Styles: 0 = General, 1 = Text (@), 2 = bold General, 3 = bold Text
            put("xl/styles.xml", """<?xml version="1.0" encoding="UTF-8" standalone="yes"?><styleSheet xmlns="http://schemas.openxmlformats.org/spreadsheetml/2006/main"><fonts count="2"><font><sz val="11"/><name val="Calibri"/></font><font><b/><sz val="11"/><name val="Calibri"/></font></fonts><fills count="2"><fill><patternFill patternType="none"/></fill><fill><patternFill patternType="gray125"/></fill></fills><borders count="1"><border><left/><right/><top/><bottom/><diagonal/></border></borders><cellStyleXfs count="1"><xf numFmtId="0" fontId="0" fillId="0" borderId="0"/></cellStyleXfs><cellXfs count="4"><xf numFmtId="0" fontId="0" fillId="0" borderId="0" xfId="0"/><xf numFmtId="49" fontId="0" fillId="0" borderId="0" xfId="0" applyNumberFormat="1"/><xf numFmtId="0" fontId="1" fillId="0" borderId="0" xfId="0" applyFont="1"/><xf numFmtId="49" fontId="1" fillId="0" borderId="0" xfId="0" applyFont="1" applyNumberFormat="1"/></cellXfs><cellStyles count="1"><cellStyle name="Normal" xfId="0" builtinId="0"/></cellStyles></styleSheet>""")
            sheetXml.forEachIndexed { i, x -> put("xl/worksheets/sheet${i + 1}.xml", x) }

            var imageNo = 0
            sheets.forEachIndexed { i, s ->
                if (s.images.isEmpty()) return@forEachIndexed
                put("xl/worksheets/_rels/sheet${i + 1}.xml.rels", """<?xml version="1.0" encoding="UTF-8" standalone="yes"?><Relationships xmlns="http://schemas.openxmlformats.org/package/2006/relationships"><Relationship Id="rId1" Type="http://schemas.openxmlformats.org/officeDocument/2006/relationships/drawing" Target="../drawings/drawing${i + 1}.xml"/></Relationships>""")
                val rels = StringBuilder("""<?xml version="1.0" encoding="UTF-8" standalone="yes"?><Relationships xmlns="http://schemas.openxmlformats.org/package/2006/relationships">""")
                val dr = StringBuilder("""<?xml version="1.0" encoding="UTF-8" standalone="yes"?><xdr:wsDr xmlns:xdr="http://schemas.openxmlformats.org/drawingml/2006/spreadsheetDrawing" xmlns:a="http://schemas.openxmlformats.org/drawingml/2006/main" xmlns:r="http://schemas.openxmlformats.org/officeDocument/2006/relationships">""")
                s.images.forEachIndexed { k, img ->
                    imageNo++
                    val media = "image$imageNo.${img.ext}"
                    z.putNextEntry(ZipEntry("xl/media/$media")); z.write(img.bytes); z.closeEntry()
                    rels.append("""<Relationship Id="rId${k + 1}" Type="http://schemas.openxmlformats.org/officeDocument/2006/relationships/image" Target="../media/$media"/>""")
                    dr.append("""<xdr:twoCellAnchor editAs="oneCell"><xdr:from><xdr:col>${img.col}</xdr:col><xdr:colOff>19050</xdr:colOff><xdr:row>${img.row}</xdr:row><xdr:rowOff>19050</xdr:rowOff></xdr:from><xdr:to><xdr:col>${img.col + 1}</xdr:col><xdr:colOff>0</xdr:colOff><xdr:row>${img.row + 1}</xdr:row><xdr:rowOff>0</xdr:rowOff></xdr:to><xdr:pic><xdr:nvPicPr><xdr:cNvPr id="${k + 2}" name="Picture ${k + 1}"/><xdr:cNvPicPr><a:picLocks noChangeAspect="1"/></xdr:cNvPicPr></xdr:nvPicPr><xdr:blipFill><a:blip r:embed="rId${k + 1}"/><a:stretch><a:fillRect/></a:stretch></xdr:blipFill><xdr:spPr><a:prstGeom prst="rect"><a:avLst/></a:prstGeom></xdr:spPr></xdr:pic><xdr:clientData/></xdr:twoCellAnchor>""")
                }
                rels.append("</Relationships>"); dr.append("</xdr:wsDr>")
                put("xl/drawings/_rels/drawing${i + 1}.xml.rels", rels.toString())
                put("xl/drawings/drawing${i + 1}.xml", dr.toString())
            }

            put("xl/sharedStrings.xml", buildString {
                append("""<?xml version="1.0" encoding="UTF-8" standalone="yes"?>""")
                append("""<sst xmlns="http://schemas.openxmlformats.org/spreadsheetml/2006/main" count="${strings.size}" uniqueCount="${strings.size}">""")
                strings.keys.forEach { s ->
                    val preserve = s.isNotEmpty() && (s.first().isWhitespace() || s.last().isWhitespace())
                    append(if (preserve) """<si><t xml:space="preserve">""" else "<si><t>").append(esc(s)).append("</t></si>")
                }
                append("</sst>")
            })
        }
    }

    private fun buildSheet(sh: XlsxSheet, index: Int, sid: (String) -> Int): String = buildString {
        append("""<?xml version="1.0" encoding="UTF-8" standalone="yes"?>""")
        append("""<worksheet xmlns="http://schemas.openxmlformats.org/spreadsheetml/2006/main" xmlns:r="http://schemas.openxmlformats.org/officeDocument/2006/relationships">""")
        val maxCols = sh.rows.maxOfOrNull { it.size } ?: 0
        if (sh.rows.isNotEmpty() && maxCols > 0) append("""<dimension ref="A1:${colName(maxCols - 1)}${sh.rows.size}"/>""")
        if (index == 0) append("""<sheetViews><sheetView workbookViewId="0"/></sheetViews>""")
        append("""<sheetFormatPr defaultRowHeight="15"/>""")
        if (sh.colWidths.isNotEmpty()) {
            append("<cols>")
            sh.colWidths.forEachIndexed { i, w -> append("""<col min="${i + 1}" max="${i + 1}" width="$w" customWidth="1"/>""") }
            append("</cols>")
        }
        append("<sheetData>")
        sh.rows.forEachIndexed { r, row ->
            val ht = if (r > 0 && sh.rowHeightPt != null) """ ht="${sh.rowHeightPt}" customHeight="1"""" else ""
            append("""<row r="${r + 1}"$ht>""")
            row.forEachIndexed { c, cell ->
                val ref = colName(c) + (r + 1)
                val bold = sh.boldHeader && r == 0
                when (cell) {
                    null -> {}
                    is Cell.Text -> append("""<c r="$ref" s="${if (bold) 3 else 1}" t="s"><v>${sid(cell.value)}</v></c>""")
                    is Cell.Num -> append("""<c r="$ref"${if (bold) " s=\"2\"" else ""}><v>${num(cell.value)}</v></c>""")
                }
            }
            append("</row>")
        }
        append("</sheetData>")
        append("""<pageMargins left="0.7" right="0.7" top="0.75" bottom="0.75" header="0.3" footer="0.3"/>""")
        if (sh.images.isNotEmpty()) append("""<drawing r:id="rId1"/>""")
        append("</worksheet>")
    }
}
