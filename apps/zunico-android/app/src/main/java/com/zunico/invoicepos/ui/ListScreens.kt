package com.zunico.invoicepos.ui

import android.content.ActivityNotFoundException
import androidx.compose.foundation.horizontalScroll
import androidx.compose.foundation.layout.Arrangement
import androidx.compose.foundation.layout.Column
import androidx.compose.foundation.layout.PaddingValues
import androidx.compose.foundation.layout.Row
import androidx.compose.foundation.layout.fillMaxSize
import androidx.compose.foundation.layout.fillMaxWidth
import androidx.compose.foundation.layout.padding
import androidx.compose.foundation.lazy.LazyColumn
import androidx.compose.foundation.lazy.items
import androidx.compose.foundation.rememberScrollState
import androidx.compose.material3.AlertDialog
import androidx.compose.material3.Button
import androidx.compose.material3.Card
import androidx.compose.material3.FilterChip
import androidx.compose.material3.MaterialTheme
import androidx.compose.material3.OutlinedButton
import androidx.compose.material3.Text
import androidx.compose.material3.TextButton
import androidx.compose.runtime.Composable
import androidx.compose.material3.SnackbarHostState
import androidx.compose.runtime.collectAsState
import androidx.compose.runtime.getValue
import androidx.compose.runtime.mutableStateOf
import androidx.compose.runtime.remember
import androidx.compose.runtime.rememberCoroutineScope
import androidx.compose.runtime.setValue
import androidx.compose.ui.Alignment
import androidx.compose.ui.Modifier
import androidx.compose.ui.platform.LocalContext
import androidx.compose.ui.res.stringResource
import androidx.compose.ui.text.font.FontWeight
import androidx.compose.ui.unit.dp
import com.zunico.invoicepos.R
import com.zunico.invoicepos.ZunicoApp
import com.zunico.invoicepos.data.RecordStatus
import com.zunico.invoicepos.data.SupplierEntity
import com.zunico.invoicepos.data.SupplierSummary
import com.zunico.invoicepos.domain.Matching
import com.zunico.invoicepos.domain.Money
import com.zunico.invoicepos.util.Files
import kotlinx.coroutines.launch
import java.io.File
import java.text.DateFormat
import java.util.Date

fun fmtDate(t: Long?): String = t?.let { DateFormat.getDateTimeInstance(DateFormat.MEDIUM, DateFormat.SHORT).format(Date(it)) } ?: "—"

@Composable
fun StatusFilter(selected: RecordStatus?, onSelect: (RecordStatus?) -> Unit) {
    Row(Modifier.horizontalScroll(rememberScrollState()), horizontalArrangement = Arrangement.spacedBy(6.dp)) {
        FilterChip(selected == null, { onSelect(null) }, { Text(stringResource(R.string.all)) })
        RecordStatus.entries.forEach { s -> FilterChip(selected == s, { onSelect(s) }, { Text(statusLabel(s)) }) }
    }
}

@Composable
fun InvoiceListScreen(app: ZunicoApp, supplierId: Long, onBack: () -> Unit, open: (Long) -> Unit) {
    var q by remember { mutableStateOf("") }
    var status by remember { mutableStateOf<RecordStatus?>(null) }
    val list by remember(q, status, supplierId) { app.repo.db.invoices().search(q.trim(), status?.name ?: "", supplierId) }.collectAsState(emptyList())
    AppScaffold(stringResource(R.string.home_invoices), onBack) { pad ->
        Column(Modifier.fillMaxSize().padding(pad).padding(horizontal = 12.dp)) {
            Field(stringResource(R.string.search), q, { q = it }, Modifier.padding(top = 8.dp))
            StatusFilter(status) { status = it }
            if (list.isEmpty()) Text(stringResource(R.string.inv_empty), Modifier.padding(16.dp))
            LazyColumn(verticalArrangement = Arrangement.spacedBy(8.dp), contentPadding = PaddingValues(vertical = 8.dp)) {
                items(list, key = { it.id }) { i ->
                    Card(onClick = { open(i.id) }, modifier = Modifier.fillMaxWidth()) {
                        Column(Modifier.padding(12.dp)) {
                            Row(verticalAlignment = Alignment.CenterVertically) {
                                Text(i.supplierName ?: i.supplierNameAr ?: "—", fontWeight = FontWeight.SemiBold, modifier = Modifier.weight(1f))
                                StatusChip(i.status)
                            }
                            Text("${stringResource(R.string.inv_number)}: ${i.invoiceNumber ?: "—"} · ${i.invoiceDate ?: ""}")
                            Text("${stringResource(R.string.inv_grand_total)}: SAR ${Money.format(i.grandTotal)}")
                            Text(fmtDate(i.createdAt), style = MaterialTheme.typography.bodySmall)
                            if (!i.issuesText.isNullOrBlank()) Text("⚠ " + stringResource(R.string.inv_needs_review), color = MaterialTheme.colorScheme.error, style = MaterialTheme.typography.bodySmall)
                        }
                    }
                }
            }
        }
    }
}

@Composable
fun SupplierScreen(app: ZunicoApp, onBack: () -> Unit, showInvoices: (Long) -> Unit) {
    var q by remember { mutableStateOf("") }
    val list by remember(q) { app.repo.db.suppliers().summaries(q.trim()) }.collectAsState(emptyList())
    var edit by remember { mutableStateOf<SupplierEntity?>(null) }
    val scope = rememberCoroutineScope()
    AppScaffold(stringResource(R.string.sup_title), onBack) { pad ->
        Column(Modifier.fillMaxSize().padding(pad).padding(horizontal = 12.dp)) {
            Field(stringResource(R.string.search), q, { q = it }, Modifier.padding(top = 8.dp))
            if (list.isEmpty()) Text(stringResource(R.string.sup_empty), Modifier.padding(16.dp))
            LazyColumn(verticalArrangement = Arrangement.spacedBy(8.dp), contentPadding = PaddingValues(vertical = 8.dp)) {
                items(list, key = { it.id }) { s: SupplierSummary ->
                    Card(Modifier.fillMaxWidth()) {
                        Column(Modifier.padding(12.dp)) {
                            Text(s.name, fontWeight = FontWeight.SemiBold)
                            s.nameAr?.let { Text(it) }
                            s.vatNumber?.let { Text("${stringResource(R.string.inv_vat_no)}: $it", style = MaterialTheme.typography.bodySmall) }
                            s.phone?.let { Text("${stringResource(R.string.sup_phone)}: $it", style = MaterialTheme.typography.bodySmall) }
                            Text(stringResource(R.string.sup_invoices, s.invoiceCount, Money.format(s.totalAmount ?: 0.0)))
                            Row(horizontalArrangement = Arrangement.spacedBy(8.dp)) {
                                OutlinedButton(onClick = { showInvoices(s.id) }) { Text(stringResource(R.string.sup_show_invoices)) }
                                OutlinedButton(onClick = { scope.launch { edit = app.repo.db.suppliers().get(s.id) } }) { Text(stringResource(R.string.edit)) }
                            }
                        }
                    }
                }
            }
        }
    }
    edit?.let { s0 ->
        var s by remember(s0.id) { mutableStateOf(s0) }
        AlertDialog(
            onDismissRequest = { edit = null }, title = { Text(stringResource(R.string.sup_edit)) },
            confirmButton = {
                Button(onClick = {
                    val toSave = s.copy(normalizedName = Matching.normalize(s.name), updatedAt = System.currentTimeMillis())
                    scope.launch { app.repo.db.suppliers().update(toSave) }; edit = null
                }, enabled = s.name.isNotBlank()) { Text(stringResource(R.string.save)) }
            },
            dismissButton = { TextButton(onClick = { edit = null }) { Text(stringResource(R.string.cancel)) } },
            text = {
                Column(verticalArrangement = Arrangement.spacedBy(6.dp)) {
                    Field(stringResource(R.string.sup_name), s.name, { s = s.copy(name = it) })
                    Field(stringResource(R.string.inv_supplier_ar), s.nameAr, { s = s.copy(nameAr = it.ifBlank { null }) })
                    Field(stringResource(R.string.inv_vat_no), s.vatNumber, { s = s.copy(vatNumber = it.ifBlank { null }) })
                    Field(stringResource(R.string.sup_phone), s.phone, { s = s.copy(phone = it.ifBlank { null }) })
                    Field(stringResource(R.string.inv_notes), s.notes, { s = s.copy(notes = it.ifBlank { null }) }, singleLine = false)
                }
            },
        )
    }
}

@Composable
fun ExportsScreen(app: ZunicoApp, onBack: () -> Unit) {
    val list by remember { app.repo.db.exports().all() }.collectAsState(emptyList())
    val products by remember { app.repo.db.products().observeAll() }.collectAsState(emptyList())
    val statusById = remember(products) { products.associate { it.id to it.status } }
    val ctx = LocalContext.current
    val scope = rememberCoroutineScope()
    val snackbar = remember { SnackbarHostState() }
    var confirm by remember { mutableStateOf<com.zunico.invoicepos.data.ExportEntity?>(null) }
    AppScaffold(stringResource(R.string.exp_title), onBack, snackbar) { pad ->
        if (list.isEmpty()) Text(stringResource(R.string.exp_empty), Modifier.padding(pad).padding(16.dp))
        LazyColumn(Modifier.fillMaxSize().padding(pad), contentPadding = PaddingValues(12.dp), verticalArrangement = Arrangement.spacedBy(8.dp)) {
            item { Text(stringResource(R.string.exp_hint), style = MaterialTheme.typography.bodySmall) }
            items(list, key = { it.id }) { e ->
                val ids = remember(e.id) { e.productIds.split(',').mapNotNull { it.trim().toLongOrNull() } }
                val isImport = e.kind == com.zunico.invoicepos.data.ExportKind.PRODUCT_IMPORT.name
                val waiting = if (isImport) ids.count { statusById[it] == RecordStatus.EXPORTED } else 0
                val confirmed = if (isImport) ids.count { statusById[it] == RecordStatus.IMPORTED_CONFIRMED } else 0
                Card(Modifier.fillMaxWidth()) {
                    Column(Modifier.padding(12.dp), verticalArrangement = Arrangement.spacedBy(2.dp)) {
                        Text(e.fileName, fontWeight = FontWeight.SemiBold)
                        Text("${fmtDate(e.createdAt)} · ${stringResource(R.string.exp_rows, e.rowCount)}", style = MaterialTheme.typography.bodySmall)
                        Text(if (e.downloadsUri != null) "Download/ZUNICO/${e.batchId}" else stringResource(R.string.share), style = MaterialTheme.typography.bodySmall)
                        if (isImport) Text(
                            if (waiting == 0 && confirmed > 0) "✔ " + stringResource(R.string.exp_all_confirmed, confirmed)
                            else stringResource(R.string.exp_waiting, waiting, confirmed),
                            color = if (waiting == 0 && confirmed > 0) MaterialTheme.colorScheme.primary else MaterialTheme.colorScheme.tertiary,
                            style = MaterialTheme.typography.bodyMedium,
                        )
                        val f = File(e.localPath)
                        Row(horizontalArrangement = Arrangement.spacedBy(8.dp)) {
                            if (f.exists()) OutlinedButton(onClick = {
                                try { ctx.startActivity(Files.shareIntent(ctx, listOf(f), whatsapp = false)) } catch (_: ActivityNotFoundException) {}
                            }) { Text(stringResource(R.string.xl_share)) }
                            if (isImport && waiting > 0) Button(onClick = { confirm = e }) { Text(stringResource(R.string.xl_confirm_imported)) }
                        }
                    }
                }
            }
        }
    }
    confirm?.let { e ->
        val ids = e.productIds.split(',').mapNotNull { it.trim().toLongOrNull() }
        ConfirmDialog(stringResource(R.string.xl_confirm_imported_msg, ids.size), {
            confirm = null
            scope.launch { snackbar.showSnackbar(ctx.getString(R.string.xl_confirmed_n, app.repo.confirmImported(ids))) }
        }) { confirm = null }
    }
}
