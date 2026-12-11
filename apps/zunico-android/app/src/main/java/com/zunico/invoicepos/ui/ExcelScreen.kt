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
import androidx.compose.foundation.layout.padding
import androidx.compose.foundation.rememberScrollState
import androidx.compose.foundation.verticalScroll
import androidx.compose.material3.Button
import androidx.compose.material3.CircularProgressIndicator
import androidx.compose.material3.FilterChip
import androidx.compose.material3.MaterialTheme
import androidx.compose.material3.OutlinedButton
import androidx.compose.material3.SnackbarHostState
import androidx.compose.material3.Text
import androidx.compose.runtime.Composable
import androidx.compose.runtime.LaunchedEffect
import androidx.compose.runtime.collectAsState
import androidx.compose.runtime.getValue
import androidx.compose.runtime.mutableStateMapOf
import androidx.compose.runtime.mutableStateOf
import androidx.compose.runtime.remember
import androidx.compose.runtime.rememberCoroutineScope
import androidx.compose.runtime.setValue
import androidx.compose.ui.Modifier
import androidx.compose.ui.platform.LocalContext
import androidx.compose.ui.res.stringResource
import androidx.compose.ui.text.font.FontWeight
import androidx.compose.ui.unit.dp
import androidx.core.content.ContextCompat
import com.zunico.invoicepos.R
import com.zunico.invoicepos.ZunicoApp
import com.zunico.invoicepos.data.ExportKind
import com.zunico.invoicepos.data.GeneratedBatch
import com.zunico.invoicepos.data.ProductEntity
import com.zunico.invoicepos.data.RecordStatus
import com.zunico.invoicepos.util.Files
import kotlinx.coroutines.launch

private enum class Scope { INVOICE, READY, SELECTED, UNEXPORTED }

@OptIn(ExperimentalLayoutApi::class)
@Composable
fun ExcelScreen(app: ZunicoApp, invoiceArg: Long, onBack: () -> Unit) {
    val repo = app.repo
    val ctx = LocalContext.current
    val scope = rememberCoroutineScope()
    val snackbar = remember { SnackbarHostState() }
    var sc by remember { mutableStateOf(when { invoiceArg > 0 -> Scope.INVOICE; invoiceArg < 0 -> Scope.SELECTED; else -> Scope.READY }) }
    var invoiceId by remember { mutableStateOf(invoiceArg.takeIf { it > 0 }) }
    val invoices by remember { repo.db.invoices().search("", "", 0) }.collectAsState(emptyList())
    val selected by app.selectedProducts.collectAsState()
    var products by remember { mutableStateOf<List<ProductEntity>>(emptyList()) }
    var reload by remember { mutableStateOf(0) }
    var batch by remember { mutableStateOf<GeneratedBatch?>(null) }
    var busy by remember { mutableStateOf(false) }
    val savedPaths = remember { mutableStateMapOf<ExportKind, String>() }

    LaunchedEffect(sc, invoiceId, selected, reload) {
        batch = null; savedPaths.clear()
        products = when (sc) {
            Scope.INVOICE -> invoiceId?.let { repo.productsForInvoice(it) } ?: emptyList()
            Scope.READY -> repo.allProducts().filter { it.status == RecordStatus.READY }
            Scope.SELECTED -> repo.productsForIds(selected.toList())
            Scope.UNEXPORTED -> repo.allProducts().filter { it.status in setOf(RecordStatus.DRAFT, RecordStatus.READY) }
        }
    }
    val check = remember(products) { repo.check(products) }

    var pending by remember { mutableStateOf<(() -> Unit)?>(null) }
    val permission = rememberLauncherForActivityResult(ActivityResultContracts.RequestPermission()) { ok -> if (ok) pending?.invoke(); pending = null }
    fun withStorage(block: () -> Unit) {
        if (Build.VERSION.SDK_INT < Build.VERSION_CODES.Q &&
            ContextCompat.checkSelfPermission(ctx, Manifest.permission.WRITE_EXTERNAL_STORAGE) != PackageManager.PERMISSION_GRANTED
        ) { pending = block; permission.launch(Manifest.permission.WRITE_EXTERNAL_STORAGE) } else block()
    }
    fun save(kinds: List<ExportKind>) = withStorage {
        val b = batch ?: return@withStorage
        scope.launch {
            try {
                kinds.forEach { k -> savedPaths[k] = repo.saveToDownloads(b, k) }
                snackbar.showSnackbar(ctx.getString(R.string.xl_saved, "Download/ZUNICO/${b.batchId}"))
            } catch (e: Exception) { snackbar.showSnackbar(ctx.getString(R.string.err_storage, e.message ?: "")) }
        }
    }
    fun share(k: ExportKind, whatsapp: Boolean) {
        val b = batch ?: return
        val f = b.files[k] ?: return
        scope.launch { repo.recordExport(b, k, null) }
        runCatching { ctx.startActivity(Files.shareIntent(ctx, listOf(f), whatsapp = whatsapp)) }
    }

    AppScaffold(stringResource(R.string.xl_title), onBack, snackbar) { pad ->
        Column(Modifier.fillMaxSize().padding(pad).verticalScroll(rememberScrollState()).padding(12.dp), verticalArrangement = Arrangement.spacedBy(10.dp)) {
            SectionCard(stringResource(R.string.xl_scope)) {
                FlowRow(horizontalArrangement = Arrangement.spacedBy(6.dp)) {
                    FilterChip(sc == Scope.INVOICE, { sc = Scope.INVOICE }, { Text(stringResource(R.string.xl_scope_invoice)) })
                    FilterChip(sc == Scope.READY, { sc = Scope.READY }, { Text(stringResource(R.string.xl_scope_ready)) })
                    FilterChip(sc == Scope.SELECTED, { sc = Scope.SELECTED }, { Text(stringResource(R.string.xl_scope_selected) + " (${selected.size})") })
                    FilterChip(sc == Scope.UNEXPORTED, { sc = Scope.UNEXPORTED }, { Text(stringResource(R.string.xl_scope_unexported)) })
                }
                if (sc == Scope.INVOICE) Dropdown(stringResource(R.string.xl_select_invoice), invoices.map { it.id }, invoiceId,
                    { id -> invoices.firstOrNull { it.id == id }?.let { "#${it.id} ${it.supplierName ?: ""} ${it.invoiceNumber ?: ""}" } ?: "#$id" }, { invoiceId = it })
                Text(stringResource(R.string.xl_count, products.size), fontWeight = FontWeight.SemiBold)
            }
            if (products.isEmpty()) Text(stringResource(R.string.xl_none))
            else SectionCard(stringResource(R.string.xl_warnings)) {
                val err = MaterialTheme.colorScheme.error
                if (check.missingCode > 0) Text("⛔ " + stringResource(R.string.xl_missing_code, check.missingCode), color = err)
                if (check.duplicateBarcodes > 0) Text("⛔ " + stringResource(R.string.xl_dup_barcodes, check.duplicateBarcodes), color = err)
                if (check.missingSale > 0) Text("⚠ " + stringResource(R.string.xl_missing_sale, check.missingSale))
                if (check.missingPurchase > 0) Text("⚠ " + stringResource(R.string.xl_missing_purchase, check.missingPurchase))
                if (check.missingBarcode > 0) Text("⚠ " + stringResource(R.string.xl_missing_barcode, check.missingBarcode))
                if (check.missingCategory > 0) Text("⚠ " + stringResource(R.string.xl_missing_category, check.missingCategory))
                if (check.posExisting > 0) Text("ℹ ${check.posExisting} · " + stringResource(R.string.prod_pos_existing))
                if (check.missingCode > 0 || check.missingBarcode > 0) OutlinedButton(onClick = {
                    scope.launch {
                        try {
                            val (c, b) = repo.generateMissing(products.map { it.id })
                            snackbar.showSnackbar(ctx.getString(R.string.prod_gen_missing_done, c, b)); reload++
                        } catch (e: Exception) { snackbar.showSnackbar(errorMessage(ctx, e)) }
                    }
                }) { Text(stringResource(R.string.prod_gen_missing)) }
            }
            Text(stringResource(R.string.xl_import_steps), style = MaterialTheme.typography.bodyMedium)
            BigButton(stringResource(R.string.xl_generate), {
                busy = true
                scope.launch {
                    try { batch = repo.generate(products, if (sc == Scope.INVOICE) invoiceId else null); savedPaths.clear() }
                    catch (e: Exception) { snackbar.showSnackbar(errorMessage(ctx, e)) }
                    finally { busy = false }
                }
            }, enabled = products.isNotEmpty() && check.duplicateBarcodes == 0 && !busy)
            if (busy) CircularProgressIndicator()
            batch?.let { b ->
                SectionCard(stringResource(R.string.xl_files)) {
                    ExportKind.entries.forEach { k ->
                        Column(verticalArrangement = Arrangement.spacedBy(4.dp)) {
                            Text("${k.fileName} · ${stringResource(R.string.exp_rows, b.rowCounts[k] ?: 0)}", fontWeight = FontWeight.SemiBold)
                            when (k) {
                                ExportKind.PURCHASE_RATE -> Text(stringResource(R.string.xl_prate_note), color = MaterialTheme.colorScheme.error, style = MaterialTheme.typography.bodySmall)
                                ExportKind.PHOTO_REVIEW -> Text(stringResource(R.string.xl_photo_note), style = MaterialTheme.typography.bodySmall)
                                else -> {}
                            }
                            savedPaths[k]?.let { Text("✔ " + stringResource(R.string.xl_saved, it), color = MaterialTheme.colorScheme.primary, style = MaterialTheme.typography.bodySmall) }
                            Row(horizontalArrangement = Arrangement.spacedBy(6.dp)) {
                                Button(onClick = { save(listOf(k)) }) { Text(stringResource(R.string.xl_save_downloads)) }
                                OutlinedButton(onClick = { share(k, true) }) { Text(stringResource(R.string.xl_share_whatsapp)) }
                                OutlinedButton(onClick = { share(k, false) }) { Text(stringResource(R.string.share)) }
                            }
                        }
                    }
                    Text(stringResource(R.string.xl_generated), style = MaterialTheme.typography.bodySmall)
                }
            }
        }
    }
}
