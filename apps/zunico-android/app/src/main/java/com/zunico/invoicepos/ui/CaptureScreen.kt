package com.zunico.invoicepos.ui

import android.app.Activity
import android.net.Uri
import androidx.activity.compose.rememberLauncherForActivityResult
import androidx.activity.result.IntentSenderRequest
import androidx.activity.result.contract.ActivityResultContracts
import androidx.compose.foundation.layout.Arrangement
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
import androidx.compose.material3.CardDefaults
import androidx.compose.material3.Checkbox
import androidx.compose.material3.CircularProgressIndicator
import androidx.compose.material3.Icon
import androidx.compose.material3.IconButton
import androidx.compose.material3.LinearProgressIndicator
import androidx.compose.material3.MaterialTheme
import androidx.compose.material3.OutlinedButton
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
import androidx.compose.ui.text.font.FontWeight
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
import com.zunico.invoicepos.data.BulkProcessor
import com.zunico.invoicepos.data.PendingPage
import com.zunico.invoicepos.data.Repository
import com.zunico.invoicepos.util.Files
import kotlinx.coroutines.flow.MutableStateFlow
import kotlinx.coroutines.launch
import java.io.File

class CaptureViewModel(private val repo: Repository, private val bulk: BulkProcessor) : ViewModel() {
    val pages = MutableStateFlow<List<PendingPage>>(emptyList())
    val busy = MutableStateFlow(false)
    val outcome = MutableStateFlow<AnalyzeOutcome?>(null)
    val error = MutableStateFlow<Throwable?>(null)

    /** New files: each PDF starts a new invoice; photos continue the current invoice. */
    fun add(list: List<PendingPage>) {
        val start = pages.value.size
        pages.value = pages.value + list.mapIndexed { i, p -> p.copy(newInvoice = start + i > 0 && p.mime == "application/pdf") }
    }
    fun remove(i: Int) { pages.value = pages.value.toMutableList().also { it.removeAt(i) } }
    fun moveUp(i: Int) { if (i > 0) pages.value = pages.value.toMutableList().also { val p = it.removeAt(i); it.add(i - 1, p) } }
    fun rotate(i: Int) { pages.value = pages.value.toMutableList().also { it[i] = it[i].copy(rotation = (it[i].rotation + 90) % 360) } }
    fun toggleNew(i: Int) { pages.value = pages.value.toMutableList().also { it[i] = it[i].copy(newInvoice = !it[i].newInvoice) } }
    fun allOneInvoice() { pages.value = pages.value.map { it.copy(newInvoice = false) } }
    fun eachSeparate() { pages.value = pages.value.mapIndexed { i, p -> p.copy(newInvoice = i > 0) } }

    /** Pages split into invoices at every "new invoice starts here" mark. */
    fun groups(list: List<PendingPage> = pages.value): List<List<PendingPage>> {
        val out = ArrayList<MutableList<PendingPage>>()
        list.forEachIndexed { i, p -> if (i == 0 || p.newInvoice) out += mutableListOf(p) else out.last() += p }
        return out
    }

    /** Adds pages to an existing invoice and reads it again (same record). */
    fun addToExisting(invoiceId: Long) {
        if (busy.value) return
        busy.value = true
        viewModelScope.launch {
            try {
                val stored = repo.storePages(pages.value)
                pages.value = emptyList()
                outcome.value = repo.analyze(stored, invoiceId)
            } catch (e: Exception) { error.value = e } finally { busy.value = false }
        }
    }

    /** Saves all pages, then reads every invoice in the background. */
    fun startBulk() {
        if (busy.value || bulk.state.value.running) return
        busy.value = true
        viewModelScope.launch {
            try {
                val stored = groups().map { repo.storePages(it) }
                pages.value = emptyList()
                bulk.start(stored)
            } catch (e: Exception) { error.value = e } finally { busy.value = false }
        }
    }
}

@Composable
fun CaptureScreen(app: ZunicoApp, mode: String, invoiceId: Long, onBack: () -> Unit, go: (String) -> Unit, onDone: (Long) -> Unit) {
    val vm: CaptureViewModel = viewModel { CaptureViewModel(app.repo, app.bulk) }
    val ctx = LocalContext.current
    val pages by vm.pages.collectAsState()
    val busy by vm.busy.collectAsState()
    val outcome by vm.outcome.collectAsState()
    val error by vm.error.collectAsState()
    val bulk by app.bulk.state.collectAsState()
    val snackbar = remember { SnackbarHostState() }
    val scope = rememberCoroutineScope()
    var cameraFile by rememberSaveable { mutableStateOf<String?>(null) }
    val unavailable = stringResource(R.string.capture_scanner_unavailable)
    val addingToExisting = invoiceId > 0

    val scanner = rememberLauncherForActivityResult(ActivityResultContracts.StartIntentSenderForResult()) { res ->
        if (res.resultCode == Activity.RESULT_OK) {
            GmsDocumentScanningResult.fromActivityResultIntent(res.data)?.pages?.let { list -> vm.add(list.map { PendingPage(it.imageUri, "image/jpeg") }) }
        }
    }
    fun launchScanner() {
        val activity = ctx as? Activity ?: return
        val opts = GmsDocumentScannerOptions.Builder()
            .setGalleryImportAllowed(true).setPageLimit(50)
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
    // Several PDFs and/or images at once.
    val files = rememberLauncherForActivityResult(ActivityResultContracts.OpenMultipleDocuments()) { uris ->
        vm.add(uris.map { u ->
            val mime = Files.mime(ctx, u) ?: "application/pdf"
            PendingPage(u, if (mime.contains("pdf")) "application/pdf" else mime, label = Files.displayName(ctx, u))
        })
    }

    LaunchedEffect(Unit) { if (mode == "scan" && pages.isEmpty() && !bulk.running) launchScanner() }
    LaunchedEffect(outcome) {
        val o = outcome ?: return@LaunchedEffect
        if (o.error == null) onDone(o.invoiceId)
    }

    val groups = vm.groups(pages)
    AppScaffold(stringResource(if (addingToExisting) R.string.inv_add_pages else R.string.capture_title), onBack, snackbar) { pad ->
        Column(Modifier.fillMaxSize().padding(pad).padding(14.dp), verticalArrangement = Arrangement.spacedBy(10.dp)) {
            if (bulk.running || bulk.finished) {
                BulkProgressCard(bulk, go, onRetry = { app.bulk.retry(it) }, onDismiss = { app.bulk.dismiss() }, onOpen = onDone)
            }
            if (!bulk.running) {
                Text(stringResource(if (addingToExisting) R.string.capture_hint else R.string.capture_bulk_hint), style = MaterialTheme.typography.bodyMedium)
                Row(horizontalArrangement = Arrangement.spacedBy(8.dp)) {
                    BigButton(stringResource(R.string.capture_scan_camera), ::launchScanner, Modifier.weight(1f))
                    BigButton(stringResource(R.string.capture_take_photo), ::takePhoto, Modifier.weight(1f), outlined = true)
                }
                Row(horizontalArrangement = Arrangement.spacedBy(8.dp)) {
                    BigButton(stringResource(R.string.capture_gallery), { gallery.launch("image/*") }, Modifier.weight(1f), outlined = true)
                    BigButton(stringResource(R.string.capture_files), { files.launch(arrayOf("application/pdf", "image/*")) }, Modifier.weight(1f), outlined = true)
                }
                if (pages.isNotEmpty() && !addingToExisting) {
                    Text(stringResource(R.string.capture_summary, pages.size, groups.size), fontWeight = FontWeight.SemiBold)
                    Row(horizontalArrangement = Arrangement.spacedBy(8.dp)) {
                        OutlinedButton(onClick = vm::eachSeparate, modifier = Modifier.weight(1f)) { Text(stringResource(R.string.capture_each_separate)) }
                        OutlinedButton(onClick = vm::allOneInvoice, modifier = Modifier.weight(1f)) { Text(stringResource(R.string.capture_all_one)) }
                    }
                }
            }
            val invoiceNos = remember(pages) {
                var n = 0
                pages.mapIndexed { i, p -> if (i == 0 || p.newInvoice) n++; n }
            }
            LazyColumn(Modifier.weight(1f), verticalArrangement = Arrangement.spacedBy(6.dp)) {
                itemsIndexed(pages) { i, p ->
                    val starts = i == 0 || p.newInvoice
                    val no = invoiceNos.getOrElse(i) { 1 }
                    Card(
                        Modifier.fillMaxWidth(),
                        colors = if (starts && !addingToExisting) CardDefaults.cardColors(containerColor = MaterialTheme.colorScheme.secondaryContainer) else CardDefaults.cardColors(),
                    ) {
                        Column(Modifier.padding(8.dp)) {
                            if (!addingToExisting) Row(verticalAlignment = Alignment.CenterVertically) {
                                Checkbox(checked = starts, onCheckedChange = { vm.toggleNew(i) }, enabled = i > 0)
                                Text(if (starts) stringResource(R.string.capture_invoice_n, no) else stringResource(R.string.capture_same_invoice, no),
                                    style = MaterialTheme.typography.labelLarge)
                            }
                            Row(verticalAlignment = Alignment.CenterVertically) {
                                Text("${i + 1}", style = MaterialTheme.typography.titleLarge, modifier = Modifier.width(32.dp))
                                if (p.mime == "application/pdf") {
                                    Icon(Icons.Default.PictureAsPdf, null, Modifier.size(56.dp))
                                    Text(p.label ?: "PDF", Modifier.weight(1f).padding(horizontal = 8.dp))
                                } else {
                                    AsyncImage(model = p.uri, contentDescription = null, contentScale = ContentScale.Fit,
                                        modifier = Modifier.size(80.dp).rotate(p.rotation.toFloat()))
                                    Spacer(Modifier.weight(1f))
                                    IconButton(onClick = { vm.rotate(i) }) { Icon(Icons.Default.RotateRight, stringResource(R.string.capture_rotate)) }
                                }
                                IconButton(onClick = { vm.moveUp(i) }, enabled = i > 0) { Icon(Icons.Default.ArrowUpward, stringResource(R.string.capture_move_up)) }
                                IconButton(onClick = { vm.remove(i) }) { Icon(Icons.Default.Close, stringResource(R.string.capture_remove)) }
                            }
                        }
                    }
                }
            }
            if (busy) Row(verticalAlignment = Alignment.CenterVertically, horizontalArrangement = Arrangement.spacedBy(12.dp)) {
                CircularProgressIndicator(Modifier.size(28.dp)); Text(stringResource(R.string.capture_analyzing))
            }
            if (!bulk.running) BigButton(
                if (addingToExisting) stringResource(R.string.inv_add_pages) else stringResource(R.string.capture_read_n, groups.size),
                { if (addingToExisting) vm.addToExisting(invoiceId) else vm.startBulk() },
                enabled = pages.isNotEmpty() && !busy,
            )
            Spacer(Modifier.height(4.dp))
        }
    }

    val failed = outcome?.takeIf { it.error != null }
    if (failed != null) {
        AlertDialog(
            onDismissRequest = {},
            text = { Text(stringResource(R.string.capture_failed_saved, errorText(failed.error!!))) },
            confirmButton = { TextButton(onClick = { onDone(failed.invoiceId) }) { Text(stringResource(R.string.open)) } },
        )
    }
    error?.let { e ->
        AlertDialog(onDismissRequest = { vm.error.value = null }, text = { Text(errorText(e)) },
            confirmButton = { TextButton(onClick = { vm.error.value = null }) { Text(stringResource(R.string.ok)) } })
    }
}

/** Progress and result of a bulk reading run; shown on the capture screen and on Home. */
@Composable
fun BulkProgressCard(s: BulkProcessor.State, go: (String) -> Unit, onRetry: (Long) -> Unit, onDismiss: () -> Unit, onOpen: (Long) -> Unit) {
    SectionCard(stringResource(if (s.running) R.string.bulk_running_title else R.string.bulk_done_title)) {
        if (s.running) {
            Text(stringResource(R.string.bulk_progress, s.done, s.total))
            LinearProgressIndicator(progress = { if (s.total == 0) 0f else s.done.toFloat() / s.total }, modifier = Modifier.fillMaxWidth())
            Text(stringResource(R.string.bulk_background_hint), style = MaterialTheme.typography.bodySmall)
        }
        Text(stringResource(R.string.bulk_counts, s.done - s.failed, s.failed, s.created, s.linked, s.attention))
        if (s.duplicateInvoices > 0) Text("⚠ " + stringResource(R.string.bulk_duplicates, s.duplicateInvoices), color = MaterialTheme.colorScheme.error)
        s.lastError?.let { if (s.failed > 0) Text(errorText(it), color = MaterialTheme.colorScheme.error, style = MaterialTheme.typography.bodySmall) }
        if (s.finished) {
            if (s.total == 1 && s.failed == 1 && s.invoiceIds.size == 1) {
                BigButton(stringResource(R.string.inv_retry_ai), { onRetry(s.invoiceIds.first()) })
            }
            if (s.total == 1 && s.invoiceIds.size == 1) OutlinedButton(onClick = { onOpen(s.invoiceIds.first()) }, modifier = Modifier.fillMaxWidth()) { Text(stringResource(R.string.open)) }
            if (s.attention > 0 || s.failed > 0 || s.duplicateInvoices > 0) BigButton(stringResource(R.string.missing_title), { go(Routes.MISSING) }, outlined = true)
            BigButton(stringResource(R.string.xl_generate_pos), { go(Routes.excel(0)) })
            TextButton(onClick = onDismiss) { Text(stringResource(R.string.ok)) }
        }
    }
}
