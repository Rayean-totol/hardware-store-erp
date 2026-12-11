package com.zunico.invoicepos.ui

import android.Manifest
import android.content.pm.PackageManager
import android.os.Build
import androidx.activity.compose.rememberLauncherForActivityResult
import androidx.activity.result.contract.ActivityResultContracts
import androidx.compose.foundation.layout.Arrangement
import androidx.compose.foundation.layout.Column
import androidx.compose.foundation.layout.ExperimentalLayoutApi
import androidx.compose.foundation.layout.FlowRow
import androidx.compose.foundation.layout.Row
import androidx.compose.foundation.layout.fillMaxSize
import androidx.compose.foundation.layout.fillMaxWidth
import androidx.compose.foundation.layout.padding
import androidx.compose.foundation.layout.width
import androidx.compose.foundation.rememberScrollState
import androidx.compose.foundation.verticalScroll
import androidx.compose.material3.Button
import androidx.compose.material3.Card
import androidx.compose.material3.Checkbox
import androidx.compose.material3.CircularProgressIndicator
import androidx.compose.material3.FilterChip
import androidx.compose.material3.MaterialTheme
import androidx.compose.material3.OutlinedButton
import androidx.compose.material3.SnackbarHostState
import androidx.compose.material3.Text
import androidx.compose.material3.TextButton
import androidx.compose.runtime.Composable
import androidx.compose.runtime.collectAsState
import androidx.compose.runtime.getValue
import androidx.compose.runtime.mutableStateMapOf
import androidx.compose.runtime.mutableStateOf
import androidx.compose.runtime.produceState
import androidx.compose.runtime.remember
import androidx.compose.runtime.rememberCoroutineScope
import androidx.compose.runtime.setValue
import androidx.compose.ui.Alignment
import androidx.compose.ui.Modifier
import androidx.compose.ui.platform.LocalContext
import androidx.compose.ui.res.stringResource
import androidx.compose.ui.text.font.FontWeight
import androidx.compose.ui.text.style.TextAlign
import androidx.compose.ui.unit.dp
import androidx.core.content.ContextCompat
import com.zunico.invoicepos.R
import com.zunico.invoicepos.ZunicoApp
import com.zunico.invoicepos.data.ExportKind
import com.zunico.invoicepos.data.GeneratedBatch
import com.zunico.invoicepos.data.Readiness
import com.zunico.invoicepos.util.Files
import kotlinx.coroutines.Dispatchers
import kotlinx.coroutines.launch
import kotlinx.coroutines.withContext

private enum class XScope { ALL, SELECTED, INVOICE }

/**
 * One file for the POS: Product_Import.xlsx with every ready, not yet exported new product
 * (from all invoices, the Product Library selection, or one invoice). Other workbooks are in
 * Advanced Tools. Generating never marks anything as imported.
 */
@OptIn(ExperimentalLayoutApi::class)
@Composable
fun ExcelScreen(app: ZunicoApp, arg: Long, onBack: () -> Unit, go: (String) -> Unit) {
    val repo = app.repo
    val ctx = LocalContext.current
    val scope = rememberCoroutineScope()
    val snackbar = remember { SnackbarHostState() }
    var sc by remember { mutableStateOf(when { arg > 0 -> XScope.INVOICE; arg < 0 -> XScope.SELECTED; else -> XScope.ALL }) }
    var includeExported by remember { mutableStateOf(false) }
    val selected by app.selectedProducts.collectAsState()
    val invoiceCount by remember { repo.db.invoices().count() }.collectAsState(0)
    val all by remember { repo.db.products().observeAll() }.collectAsState(emptyList())
    val posCount by remember { repo.db.catalog().posCount() }.collectAsState(0)
    val pos by produceState(emptyList(), posCount) { value = repo.db.catalog().allPos() }
    val invoiceIds by produceState<Set<Long>?>(null, arg, all) { value = if (arg > 0) repo.productsForInvoice(arg).map { it.id }.toSet() else null }
    val scopeIds: Set<Long>? = when (sc) { XScope.ALL -> null; XScope.SELECTED -> selected; XScope.INVOICE -> invoiceIds ?: emptySet() }
    val r by produceState<Readiness.Result?>(null, all, pos, scopeIds, includeExported) {
        value = withContext(Dispatchers.Default) { Readiness.compute(all, pos, scopeIds, includeExported) }
    }
    var batch by remember { mutableStateOf<GeneratedBatch?>(null) }
    var savedPath by remember { mutableStateOf<String?>(null) }
    var busy by remember { mutableStateOf(false) }
    var confirm by remember { mutableStateOf(false) }
    var advanced by remember { mutableStateOf(false) }
    var advBatch by remember { mutableStateOf<GeneratedBatch?>(null) }
    val advSaved = remember { mutableStateMapOf<ExportKind, String>() }

    var pending by remember { mutableStateOf<(() -> Unit)?>(null) }
    val permission = rememberLauncherForActivityResult(ActivityResultContracts.RequestPermission()) { ok -> if (ok) pending?.invoke(); pending = null }
    fun withStorage(block: () -> Unit) {
        if (Build.VERSION.SDK_INT < Build.VERSION_CODES.Q &&
            ContextCompat.checkSelfPermission(ctx, Manifest.permission.WRITE_EXTERNAL_STORAGE) != PackageManager.PERMISSION_GRANTED
        ) { pending = block; permission.launch(Manifest.permission.WRITE_EXTERNAL_STORAGE) } else block()
    }
    fun save(b: GeneratedBatch, k: ExportKind, done: (String) -> Unit) = withStorage {
        scope.launch {
            try {
                val path = repo.saveToDownloads(b, k)
                done(path)
                snackbar.showSnackbar(ctx.getString(R.string.xl_saved, path))
            } catch (e: Exception) { snackbar.showSnackbar(ctx.getString(R.string.err_storage, e.message ?: "")) }
        }
    }
    fun share(b: GeneratedBatch, k: ExportKind) {
        val f = b.files[k] ?: return
        scope.launch { repo.recordExport(b, k, null) }
        runCatching { ctx.startActivity(Files.shareIntent(ctx, listOf(f), whatsapp = false)) }
    }

    AppScaffold(stringResource(R.string.xl_title), onBack, snackbar) { pad ->
        Column(Modifier.fillMaxSize().padding(pad).verticalScroll(rememberScrollState()).padding(12.dp), verticalArrangement = Arrangement.spacedBy(10.dp)) {
            // Counts
            FlowRow(horizontalArrangement = Arrangement.spacedBy(8.dp), verticalArrangement = Arrangement.spacedBy(8.dp)) {
                StatTile(stringResource(R.string.xl_stat_invoices), invoiceCount.toString())
                StatTile(stringResource(R.string.xl_stat_products), all.size.toString())
                StatTile(stringResource(R.string.xl_stat_ready), r?.ready?.size?.toString() ?: "…", good = true)
                StatTile(stringResource(R.string.xl_stat_missing), r?.missingCount?.toString() ?: "…", bad = (r?.missingCount ?: 0) > 0)
                StatTile(stringResource(R.string.xl_stat_duplicates), r?.duplicateCount?.toString() ?: "…", bad = (r?.duplicateCount ?: 0) > 0)
            }
            FlowRow(horizontalArrangement = Arrangement.spacedBy(6.dp)) {
                FilterChip(sc == XScope.ALL, { sc = XScope.ALL; batch = null }, { Text(stringResource(R.string.xl_scope_all)) })
                FilterChip(sc == XScope.SELECTED, { sc = XScope.SELECTED; batch = null }, { Text(stringResource(R.string.xl_scope_selected) + " (${selected.size})") })
                if (arg > 0) FilterChip(sc == XScope.INVOICE, { sc = XScope.INVOICE; batch = null }, { Text(stringResource(R.string.xl_scope_invoice_n, arg)) })
            }
            Row(verticalAlignment = Alignment.CenterVertically) {
                Checkbox(includeExported, { includeExported = it; batch = null })
                Text(stringResource(R.string.xl_include_exported), style = MaterialTheme.typography.bodyMedium)
            }
            if ((r?.missingCount ?: 0) > 0 || (r?.duplicateCount ?: 0) > 0) {
                Text(stringResource(R.string.xl_excluded_hint), style = MaterialTheme.typography.bodySmall)
                OutlinedButton(onClick = { go(Routes.MISSING) }) { Text(stringResource(R.string.missing_title)) }
            }
            r?.let { if (it.noSalePrice > 0) Text("ℹ " + stringResource(if (repo.settings.settings.value.blankSaleWhenMissing) R.string.xl_no_sale_blank else R.string.xl_no_sale_zero, it.noSalePrice), style = MaterialTheme.typography.bodySmall) }

            BigButton(stringResource(R.string.xl_generate_pos), {
                val list = r?.ready ?: return@BigButton
                busy = true; savedPath = null
                scope.launch {
                    try { batch = repo.generateProductImport(list) } catch (e: Exception) { snackbar.showSnackbar(errorMessage(ctx, e)) } finally { busy = false }
                }
            }, enabled = !busy && (r?.ready?.isNotEmpty() == true))
            if (busy) CircularProgressIndicator()

            batch?.let { b ->
                SectionCard {
                    Text("${ExportKind.PRODUCT_IMPORT.fileName} · " + stringResource(R.string.exp_rows, b.rowCounts[ExportKind.PRODUCT_IMPORT] ?: 0), fontWeight = FontWeight.SemiBold)
                    Row(horizontalArrangement = Arrangement.spacedBy(8.dp)) {
                        Button(onClick = { save(b, ExportKind.PRODUCT_IMPORT) { savedPath = it } }, modifier = Modifier.weight(1f)) { Text(stringResource(R.string.xl_download)) }
                        OutlinedButton(onClick = { share(b, ExportKind.PRODUCT_IMPORT) }, modifier = Modifier.weight(1f)) { Text(stringResource(R.string.xl_share)) }
                    }
                    savedPath?.let { Text("✔ " + stringResource(R.string.xl_saved, it), color = MaterialTheme.colorScheme.primary, style = MaterialTheme.typography.bodySmall) }
                    Text(stringResource(R.string.xl_import_steps), style = MaterialTheme.typography.bodyMedium)
                    Text(stringResource(R.string.xl_qty_note), style = MaterialTheme.typography.bodySmall)
                    Text(stringResource(R.string.xl_generated), style = MaterialTheme.typography.bodySmall)
                    OutlinedButton(onClick = { confirm = true }, modifier = Modifier.fillMaxWidth()) { Text(stringResource(R.string.xl_confirm_imported)) }
                }
            }

            // Advanced tools
            TextButton(onClick = { advanced = !advanced }) { Text((if (advanced) "▾ " else "▸ ") + stringResource(R.string.xl_advanced)) }
            if (advanced) SectionCard {
                Text(stringResource(R.string.xl_advanced_hint), style = MaterialTheme.typography.bodySmall)
                OutlinedButton(onClick = {
                    busy = true; advSaved.clear()
                    scope.launch {
                        try {
                            val list = if (scopeIds == null) repo.allProducts() else repo.productsForIds(scopeIds.toList())
                            advBatch = repo.generate(list, if (sc == XScope.INVOICE) arg else null)
                        } catch (e: Exception) { snackbar.showSnackbar(errorMessage(ctx, e)) } finally { busy = false }
                    }
                }, enabled = !busy) { Text(stringResource(R.string.xl_advanced_generate)) }
                advBatch?.let { b ->
                    listOf(ExportKind.PURCHASE_RATE, ExportKind.SALE_RATE, ExportKind.INVOICE_RECORD, ExportKind.PHOTO_REVIEW).forEach { k ->
                        Column(verticalArrangement = Arrangement.spacedBy(2.dp)) {
                            Text("${k.fileName} · ${stringResource(R.string.exp_rows, b.rowCounts[k] ?: 0)}", fontWeight = FontWeight.SemiBold)
                            when (k) {
                                ExportKind.PURCHASE_RATE -> Text(stringResource(R.string.xl_prate_note), color = MaterialTheme.colorScheme.error, style = MaterialTheme.typography.bodySmall)
                                ExportKind.SALE_RATE -> Text(stringResource(R.string.xl_srate_note), style = MaterialTheme.typography.bodySmall)
                                ExportKind.PHOTO_REVIEW -> Text(stringResource(R.string.xl_photo_note), style = MaterialTheme.typography.bodySmall)
                                else -> {}
                            }
                            advSaved[k]?.let { Text("✔ " + stringResource(R.string.xl_saved, it), color = MaterialTheme.colorScheme.primary, style = MaterialTheme.typography.bodySmall) }
                            Row(horizontalArrangement = Arrangement.spacedBy(6.dp)) {
                                OutlinedButton(onClick = { save(b, k) { p -> advSaved[k] = p } }) { Text(stringResource(R.string.xl_download)) }
                                OutlinedButton(onClick = { share(b, k) }) { Text(stringResource(R.string.xl_share)) }
                            }
                        }
                    }
                }
            }
        }
    }
    if (confirm) batch?.let { b ->
        ConfirmDialog(stringResource(R.string.xl_confirm_imported_msg, b.productIds.size), {
            confirm = false
            scope.launch {
                val n = repo.confirmImported(b.productIds)
                snackbar.showSnackbar(ctx.getString(R.string.xl_confirmed_n, n))
            }
        }) { confirm = false }
    }
}

@Composable
fun StatTile(label: String, value: String, good: Boolean = false, bad: Boolean = false) {
    Card(Modifier.width(104.dp)) {
        Column(Modifier.padding(8.dp).fillMaxWidth(), horizontalAlignment = Alignment.CenterHorizontally) {
            Text(value, style = MaterialTheme.typography.headlineSmall, fontWeight = FontWeight.Bold,
                color = when { bad -> MaterialTheme.colorScheme.error; good -> MaterialTheme.colorScheme.primary; else -> MaterialTheme.colorScheme.onSurface })
            Text(label, style = MaterialTheme.typography.labelSmall, textAlign = TextAlign.Center)
        }
    }
}
