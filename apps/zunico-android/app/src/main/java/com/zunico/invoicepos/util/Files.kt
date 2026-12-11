package com.zunico.invoicepos.util

import android.content.ContentValues
import android.content.Context
import android.content.Intent
import android.graphics.Bitmap
import android.graphics.BitmapFactory
import android.graphics.ColorMatrix
import android.graphics.ColorMatrixColorFilter
import android.graphics.Matrix
import android.graphics.Paint
import android.graphics.pdf.PdfRenderer
import android.net.Uri
import android.os.Build
import android.os.Environment
import android.os.ParcelFileDescriptor
import android.provider.MediaStore
import android.provider.OpenableColumns
import androidx.core.content.FileProvider
import androidx.exifinterface.media.ExifInterface
import java.io.ByteArrayOutputStream
import java.io.File
import java.text.SimpleDateFormat
import java.util.Date
import java.util.Locale

object Files {
    const val XLSX_MIME = "application/vnd.openxmlformats-officedocument.spreadsheetml.sheet"

    fun authority(ctx: Context) = ctx.packageName + ".files"

    fun dir(ctx: Context, name: String) = File(ctx.filesDir, name).apply { mkdirs() }

    fun displayName(ctx: Context, uri: Uri): String? = runCatching {
        ctx.contentResolver.query(uri, arrayOf(OpenableColumns.DISPLAY_NAME), null, null, null)?.use { c ->
            if (c.moveToFirst()) c.getString(0) else null
        }
    }.getOrNull()

    fun mime(ctx: Context, uri: Uri): String? = ctx.contentResolver.getType(uri)

    fun readBytes(ctx: Context, uri: Uri): ByteArray =
        ctx.contentResolver.openInputStream(uri)?.use { it.readBytes() } ?: error("Cannot open $uri")

    fun stamp(): String = SimpleDateFormat("yyyy-MM-dd_HHmmss", Locale.US).format(Date())

    // ---------- images ----------

    private fun exifRotation(bytes: ByteArray): Int = runCatching {
        when (ExifInterface(bytes.inputStream()).getAttributeInt(ExifInterface.TAG_ORIENTATION, ExifInterface.ORIENTATION_NORMAL)) {
            ExifInterface.ORIENTATION_ROTATE_90 -> 90
            ExifInterface.ORIENTATION_ROTATE_180 -> 180
            ExifInterface.ORIENTATION_ROTATE_270 -> 270
            else -> 0
        }
    }.getOrDefault(0)

    /**
     * Decodes an image, applies EXIF rotation plus any extra rotation, limits the long edge,
     * gently stretches contrast when the page is dull or dark, and returns JPEG bytes.
     */
    fun prepareImage(bytes: ByteArray, extraRotation: Int = 0, maxEdge: Int = 2200, enhance: Boolean = true): ByteArray {
        val bounds = BitmapFactory.Options().apply { inJustDecodeBounds = true }
        BitmapFactory.decodeByteArray(bytes, 0, bytes.size, bounds)
        require(bounds.outWidth > 0) { "Not an image" }
        var sample = 1
        while (maxOf(bounds.outWidth, bounds.outHeight) / (sample * 2) >= maxEdge) sample *= 2
        var bmp = BitmapFactory.decodeByteArray(bytes, 0, bytes.size, BitmapFactory.Options().apply { inSampleSize = sample })
            ?: error("Cannot decode image")
        val rotation = (exifRotation(bytes) + extraRotation) % 360
        val scale = minOf(1f, maxEdge.toFloat() / maxOf(bmp.width, bmp.height))
        if (rotation != 0 || scale < 1f) {
            val m = Matrix().apply { postScale(scale, scale); postRotate(rotation.toFloat()) }
            val r = Bitmap.createBitmap(bmp, 0, 0, bmp.width, bmp.height, m, true)
            if (r != bmp) bmp.recycle()
            bmp = r
        }
        if (enhance) bmp = autoLevels(bmp)
        var quality = 90
        var out: ByteArray
        do {
            out = ByteArrayOutputStream().also { bmp.compress(Bitmap.CompressFormat.JPEG, quality, it) }.toByteArray()
            quality -= 10
        } while (out.size > 4_500_000 && quality >= 50) // API limit is 5 MB per image
        bmp.recycle()
        return out
    }

    /** Linear contrast stretch between the 1st and 99th luminance percentile (lighting correction). */
    private fun autoLevels(src: Bitmap): Bitmap {
        val w = src.width; val h = src.height
        val step = maxOf(1, (w * h) / 200_000)
        val hist = IntArray(256)
        val px = IntArray(w)
        var count = 0
        var y = 0
        while (y < h) {
            src.getPixels(px, 0, w, 0, y, w, 1)
            var x = 0
            while (x < w) {
                val c = px[x]
                val l = ((c shr 16 and 0xff) * 299 + (c shr 8 and 0xff) * 587 + (c and 0xff) * 114) / 1000
                hist[l]++; count++
                x += step
            }
            y += step
        }
        var lo = 0; var hi = 255; var acc = 0
        while (lo < 255 && acc + hist[lo] < count / 100) { acc += hist[lo]; lo++ }
        acc = 0
        while (hi > 0 && acc + hist[hi] < count / 100) { acc += hist[hi]; hi-- }
        if (hi - lo < 40 || (lo < 12 && hi > 243)) return src // already good, or nearly blank
        val scale = 255f / (hi - lo)
        val cm = ColorMatrix(floatArrayOf(
            scale, 0f, 0f, 0f, -lo * scale,
            0f, scale, 0f, 0f, -lo * scale,
            0f, 0f, scale, 0f, -lo * scale,
            0f, 0f, 0f, 1f, 0f,
        ))
        val out = Bitmap.createBitmap(w, h, Bitmap.Config.ARGB_8888)
        android.graphics.Canvas(out).drawBitmap(src, 0f, 0f, Paint().apply { colorFilter = ColorMatrixColorFilter(cm) })
        src.recycle()
        return out
    }

    fun pdfPageCount(file: File): Int = runCatching {
        ParcelFileDescriptor.open(file, ParcelFileDescriptor.MODE_READ_ONLY).use { fd -> PdfRenderer(fd).use { it.pageCount } }
    }.getOrDefault(0)

    /** Renders one PDF page to a bitmap for preview. */
    fun renderPdfPage(file: File, page: Int, width: Int = 1000): Bitmap? = runCatching {
        ParcelFileDescriptor.open(file, ParcelFileDescriptor.MODE_READ_ONLY).use { fd ->
            PdfRenderer(fd).use { r ->
                r.openPage(page).use { p ->
                    val h = (width.toFloat() * p.height / p.width).toInt()
                    Bitmap.createBitmap(width, h, Bitmap.Config.ARGB_8888).also { b ->
                        b.eraseColor(android.graphics.Color.WHITE)
                        p.render(b, null, null, PdfRenderer.Page.RENDER_MODE_FOR_DISPLAY)
                    }
                }
            }
        }
    }.getOrNull()

    // ---------- Downloads ----------

    /**
     * Copies [file] into the public Downloads folder under ZUNICO/<subfolder>. Uses MediaStore on
     * Android 10+ (no permission needed); on Android 8–9 writes the file directly (needs storage permission).
     */
    fun saveToDownloads(ctx: Context, file: File, subfolder: String, mime: String = XLSX_MIME): Pair<Uri?, String> {
        val rel = "ZUNICO/$subfolder"
        if (Build.VERSION.SDK_INT >= Build.VERSION_CODES.Q) {
            val values = ContentValues().apply {
                put(MediaStore.Downloads.DISPLAY_NAME, file.name)
                put(MediaStore.Downloads.MIME_TYPE, mime)
                put(MediaStore.Downloads.RELATIVE_PATH, Environment.DIRECTORY_DOWNLOADS + "/" + rel)
                put(MediaStore.Downloads.IS_PENDING, 1)
            }
            val resolver = ctx.contentResolver
            val uri = resolver.insert(MediaStore.Downloads.EXTERNAL_CONTENT_URI, values) ?: error("MediaStore insert failed")
            try {
                resolver.openOutputStream(uri)?.use { out -> file.inputStream().use { it.copyTo(out) } } ?: error("Cannot write")
                resolver.update(uri, ContentValues().apply { put(MediaStore.Downloads.IS_PENDING, 0) }, null, null)
            } catch (e: Exception) {
                resolver.delete(uri, null, null); throw e
            }
            return uri to "Download/$rel/${file.name}"
        } else {
            @Suppress("DEPRECATION")
            val dir = File(Environment.getExternalStoragePublicDirectory(Environment.DIRECTORY_DOWNLOADS), rel).apply { mkdirs() }
            val target = File(dir, file.name)
            file.copyTo(target, overwrite = true)
            return Uri.fromFile(target) to "Download/$rel/${file.name}"
        }
    }

    fun shareIntent(ctx: Context, files: List<File>, mime: String = XLSX_MIME, whatsapp: Boolean): Intent {
        val uris = ArrayList(files.map { FileProvider.getUriForFile(ctx, authority(ctx), it) })
        val send = if (uris.size == 1) Intent(Intent.ACTION_SEND).apply { putExtra(Intent.EXTRA_STREAM, uris[0]) }
        else Intent(Intent.ACTION_SEND_MULTIPLE).apply { putParcelableArrayListExtra(Intent.EXTRA_STREAM, uris) }
        send.type = mime
        send.addFlags(Intent.FLAG_GRANT_READ_URI_PERMISSION)
        if (whatsapp) {
            val pm = ctx.packageManager
            val pkg = listOf("com.whatsapp", "com.whatsapp.w4b").firstOrNull {
                runCatching { pm.getPackageInfo(it, 0) }.isSuccess
            }
            if (pkg != null) { send.setPackage(pkg); return send }
        }
        return Intent.createChooser(send, null)
    }
}
