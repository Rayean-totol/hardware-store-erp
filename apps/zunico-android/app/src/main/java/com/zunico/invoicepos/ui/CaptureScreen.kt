package com.zunico.invoicepos.ui

import android.app.Activity
import android.net.Uri
import androidx.activity.compose.rememberLauncherForActivityResult
import androidx.activity.result.IntentSenderRequest
import androidx.activity.result.contract.ActivityResultContracts
import androidx.compose.foundation.layout.Arrangement
import androidx.compose.foundation.layout.Box
import androidx.compose.foundation.layout.Column
import androidx.compose.foundation.layout.Row
import androidx.compose.foundation.layout.Spacer
import androidx.compose.foundation.layout.fillMaxSize
import androidx.compose.foundation.layout.fillMaxWidth
import androidx.compose.foundation.layout.height
import androidx.compose.foundation.layout.padding
import androidx.compose.foundation.layout.size
import androidx.compose.foundation.layout.width
import androidx.compose.foundation.lazy.LazyColumn
import androidx.compose.foundation.lazy.itemsIndexed
import androidx.compose.material.icons.Icons
import androidx.compose.material.icons.filled.ArrowUpward
import androidx.compose.material.icons.filled.Close
import androidx.compose.material.icons.filled.PictureAsPdf
import androidx.compose.material.icons.filled.RotateRight
import androidx.compose.material3.AlertDialog
import androidx.compose.material3.Card
import androidx.compose.material3.CircularProgressIndicator
import androidx.compose.material3.Icon
import androidx.compose.material3.IconButton
import androidx.compose.material3.MaterialTheme
import androidx.compose.material3.SnackbarHostState
import androidx.compose.material3.Text
import androidx.compose.material3.TextButton
import androidx.compose.runtime.Composable
import androidx.compose.runtime.LaunchedEffect
import androidx.compose.runtime.collectAsState
import androidx.compose.runtime.getValue
import androidx.compose.runtime.mutableStateOf
import androidx.compose.runtime.remember
import androidx.compose.runtime.rememberCoroutineScope
import androidx.compose.runtime.saveable.rememberSaveable
import androidx.compose.runtime.setValue
import androidx.compose.ui.Alignment
import androidx.compose.ui.Modifier
import androidx.compose.ui.draw.rotate
import androidx.compose.ui.layout.ContentScale
import androidx.compose.ui.platform.LocalContext
import androidx.compose.ui.res.stringResource
import androidx.compose.ui.unit.dp
import androidx.core.content.FileProvider
import androidx.lifecycle.ViewModel
import androidx.lifecycle.viewModelScope
import androidx.lifecycle.viewmodel.compose.viewModel
import coil.compose.AsyncImage
import com.google.mlkit.vision.documentscanner.GmsDocumentScannerOptions
import com.google.mlkit.vision.documentscanner.GmsDocumentScanning
import com.google.mlkit.vision.documentscanner.GmsDocumentScanningResult
import com.zunico.invoicepos.R
import com.zunico.invoicepos.ZunicoApp
import com.zunico.invoicepos.data.AnalyzeOutcome
import com.zunico.invoicepos.data.PendingPage
import com.zunico.invoicepos.data.Repository
import com.zunico.invoicepos.util.Files
import kotlinx.coroutines.flow.MutableStateFlow
import kotlinx.coroutines.launch
import java.io.File

class CaptureViewModel(private val repo: Repository) : ViewModel() {
    val pages = MutableStateFlow<List<PendingPage>>(emptyList())
    val busy = MutableStateFlow(false)
    val outcome = MutableStateFlow<AnalyzeOutcome?>(null)
    val error = MutableStateFlow<Throwable?>(null)

    fun add(list: List<PendingPage>) { pages.value = pages.value + list }
    fun remove(i: Int) { pages.value = pages.value.toMutableList().also { it.removeAt(i) } }
    fun moveUp(i: Int) { if (i > 0) pages.value = pages.value.toMutableList().also { val p = it.removeAt(i); it.add(i - 1, p) } }
    fun rotate(i: Int) { pages.value = pages.value.toMutableList().also { it[i] = it[i].copy(rotation = (it[i].rotation + 90) % 360) } }

    /** Invoice record created by this screen; later taps reuse it instead of making a duplicate. */
    var savedInvoiceId: Long? = null

    fun analyze(existingInvoiceId: Long?) {
        if (busy.value) return
        busy.value = true
        viewModelScope.launch {
            try {
                val stored = repo.storePages(pages.value)
                // Pages are now saved with the invoice; clear them so they are never attached twice.
                pages.value = emptyList()
                val o = repo.analyze(stored, existingInvoiceId ?: savedInvoiceId)
                savedInvoiceId = o.invoiceId
                outcome.value = o
            } catch (e: Exception) {
                error.value = e
            } finally {
                busy.value = false
            }
        }
    }

    /** Retry AI with the pages already saved for the failed invoice (no new upload, same record). */
    fun retry() {
        val id = savedInvoiceId ?: return
        if (busy.value) return
        busy.value = true
        outcome.value = null
        viewModelScope.launch {
            try {
                outcome.value = repo.retryAnalysis(id)
            } catch (e: Exception) {
                error.value = e
            } finally {
                busy.value = false
            }
        }
    }
}

@Composable
fun CaptureScreen(app: ZunicoApp, mode: String, invoiceId: Long, onBack: () -> Unit, onDone: (Long) -> Unit) {
    val vm: CaptureViewModel = viewModel { CaptureViewModel(app.repo) }
    val ctx = LocalContext.current
    val pages by vm.pages.collectAsState()
    val busy by vm.busy.collectAsState()
    val outcome by vm.outcome.collectAsState()
    val error by vm.error.collectAsState()
    val snackbar = remember { SnackbarHostState() }
    val scope = rememberCoroutineScope()
    var cameraFile by rememberSaveable { mutableStateOf<String?>(null) }
    val unavailable = stringResource(R.string.capture_scanner_unavailable)

    val scanner = rememberLauncherForActivityResult(ActivityResultContracts.StartIntentSenderForResult()) { res ->
        if (res.resultCode == Activity.RESULT_OK) {
            GmsDocumentScanningResult.fromActivityResultIntent(res.data)?.pages?.let { list -> vm.add(list.map { PendingPage(it.imageUri, "image/jpeg") }) }
        }
    }
    fun launchScanner() {
        val activity = ctx as? Activity ?: return
        val opts = GmsDocumentScannerOptions.Builder()
            .setGalleryImportAllowed(true).setPageLimit(20)
            .setResultFormats(GmsDocumentScannerOptions.RESULT_FORMAT_JPEG)
            .setScannerMode(GmsDocumentScannerOptions.SCANNER_MODE_FULL).build()
        GmsDocumentScanning.getClient(opts).getStartScanIntent(activity)
            .addOnSuccessListener { scanner.launch(IntentSenderRequest.Builder(it).build()) }
            .addOnFailureListener { scope.launch { snackbar.showSnackbar(unavailable) } }
    }
    val camera = rememberLauncherForActivityResult(ActivityResultContracts.TakePicture()) { ok ->
        val f = cameraFile?.let { File(it) }
        if (ok && f != null && f.length() > 0) vm.add(listOf(PendingPage(Uri.fromFile(f), "image/jpeg")))
    }
    fun takePhoto() {
        val f = File(File(ctx.cacheDir, "camera").apply { mkdirs() }, "inv_${System.currentTimeMillis()}.jpg")
        cameraFile = f.absolutePath
        runCatching { camera.launch(FileProvider.getUriForFile(ctx, Files.authority(ctx), f)) }
            .onFailure { scope.launch { snackbar.showSnackbar(ctx.getString(R.string.err_camera)) } }
    }
    val gallery = rememberLauncherForActivityResult(ActivityResultContracts.GetMultipleContents()) { uris ->
        vm.add(uris.map { PendingPage(it, Files.mime(ctx, it) ?: "image/jpeg") })
    }
    val pdf = rememberLauncherForActivityResult(ActivityResultContracts.OpenDocument()) { uri ->
        if (uri != null) vm.add(listOf(PendingPage(uri, "application/pdf", label = Files.displayName(ctx, uri))))
    }

    LaunchedEffect(Unit) { if (mode == "scan" && pages.isEmpty()) launchScanner() }
    LaunchedEffect(outcome) {
        val o = outcome ?: return@LaunchedEffect
        if (o.error == null) onDone(o.invoiceId)
    }

    AppScaffold(stringResource(R.string.capture_title), onBack, snackbar) { pad ->
        Column(Modifier.fillMaxSize().padding(pad).padding(14.dp), verticalArrangement = Arrangement.spacedBy(10.dp)) {
            Text(stringResource(R.string.capture_hint), style = MaterialTheme.typography.bodyMedium)
            Row(horizontalArrangement = Arrangement.spacedBy(8.dp)) {
                BigButton(stringResource(R.string.capture_scan_camera), ::launchScanner, Modifier.weight(1f))
                BigButton(stringResource(R.string.capture_take_photo), ::takePhoto, Modifier.weight(1f), outlined = true)
            }
            Row(horizontalArrangement = Arrangement.spacedBy(8.dp)) {
                BigButton(stringResource(R.string.capture_gallery), { gallery.launch("image/*") }, Modifier.weight(1f), outlined = true)
                BigButton(stringResource(R.string.capture_pdf), { pdf.launch(arrayOf("application/pdf")) }, Modifier.weight(1f), outlined = true)
            }
            Text(stringResource(R.string.capture_pages_count, pages.size), style = MaterialTheme.typography.titleSmall)
            LazyColumn(Modifier.weight(1f), verticalArrangement = Arrangement.spacedBy(8.dp)) {
                itemsIndexed(pages) { i, p ->
                    Card(Modifier.fillMaxWidth()) {
                        Row(Modifier.padding(8.dp), verticalAlignment = Alignment.CenterVertically) {
                            Text("${i + 1}", style = MaterialTheme.typography.titleLarge, modifier = Modifier.width(32.dp))
                            if (p.mime == "application/pdf") {
                                Icon(Icons.Default.PictureAsPdf, null, Modifier.size(72.dp))
                                Text(p.label ?: "PDF", Modifier.weight(1f).padding(horizontal = 8.dp))
                            } else {
                                AsyncImage(model = p.uri, contentDescription = null, contentScale = ContentScale.Fit,
                                    modifier = Modifier.size(96.dp).rotate(p.rotation.toFloat()))
                                Spacer(Modifier.weight(1f))
                                IconButton(onClick = { vm.rotate(i) }) { Icon(Icons.Default.RotateRight, stringResource(R.string.capture_rotate)) }
                            }
                            IconButton(onClick = { vm.moveUp(i) }, enabled = i > 0) { Icon(Icons.Default.ArrowUpward, stringResource(R.string.capture_move_up)) }
                            IconButton(onClick = { vm.remove(i) }) { Icon(Icons.Default.Close, stringResource(R.string.capture_remove)) }
                        }
                    }
                }
            }
            if (busy) {
                Row(verticalAlignment = Alignment.CenterVertically, horizontalArrangement = Arrangement.spacedBy(12.dp)) {
                    CircularProgressIndicator(Modifier.size(32.dp)); Text(stringResource(R.string.capture_analyzing))
                }
            }
            BigButton(
                stringResource(if (invoiceId > 0) R.string.inv_add_pages else R.string.capture_analyze),
                { vm.analyze(invoiceId.takeIf { it > 0 }) }, enabled = pages.isNotEmpty() && !busy,
            )
            Spacer(Modifier.height(4.dp))
        }
    }

    val failed = outcome?.takeIf { it.error != null }
    if (failed != null) {
        AlertDialog(
            onDismissRequest = {},
            text = { Text(stringResource(R.string.capture_failed_saved, errorText(failed.error!!))) },
            confirmButton = { TextButton(onClick = { vm.retry() }) { Text(stringResource(R.string.inv_retry_ai)) } },
            dismissButton = { TextButton(onClick = { onDone(failed.invoiceId) }) { Text(stringResource(R.string.open)) } },
        )
    }
    error?.let { e ->
        AlertDialog(onDismissRequest = { vm.error.value = null }, text = { Text(errorText(e)) },
            confirmButton = { TextButton(onClick = { vm.error.value = null }) { Text(stringResource(R.string.ok)) } })
    }
}
