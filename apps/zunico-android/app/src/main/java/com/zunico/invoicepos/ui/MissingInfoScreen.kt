package com.zunico.invoicepos.ui

import androidx.compose.foundation.clickable
import androidx.compose.foundation.layout.Arrangement
import androidx.compose.foundation.layout.Column
import androidx.compose.foundation.layout.ExperimentalLayoutApi
import androidx.compose.foundation.layout.FlowRow
import androidx.compose.foundation.layout.PaddingValues
import androidx.compose.foundation.layout.Row
import androidx.compose.foundation.layout.fillMaxSize
import androidx.compose.foundation.layout.fillMaxWidth
import androidx.compose.foundation.layout.padding
import androidx.compose.foundation.lazy.LazyColumn
import androidx.compose.foundation.lazy.items
import androidx.compose.material3.Button
import androidx.compose.material3.Card
import androidx.compose.material3.CardDefaults
import androidx.compose.material3.Checkbox
import androidx.compose.material3.CircularProgressIndicator
import androidx.compose.material3.MaterialTheme
import androidx.compose.material3.OutlinedButton
import androidx.compose.material3.SnackbarHostState
import androidx.compose.material3.Text
import androidx.compose.material3.TextButton
import androidx.compose.runtime.Composable
import androidx.compose.runtime.collectAsState
import androidx.compose.runtime.getValue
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
import androidx.compose.ui.unit.dp
import com.zunico.invoicepos.R
import com.zunico.invoicepos.ZunicoApp
import com.zunico.invoicepos.data.InvoiceLineEntity
import com.zunico.invoicepos.data.ProductEntity
import com.zunico.invoicepos.data.Readiness
import com.zunico.invoicepos.data.RecordStatus
import com.zunico.invoicepos.domain.Matching
import com.zunico.invoicepos.domain.Money
import kotlinx.coroutines.Dispatchers
import kotlinx.coroutines.launch
import kotlinx.coroutines.withContext

/**
 * One compact list of everything that stops products from going into the POS Excel file:
 * failed/duplicate/incomplete invoices, invoice rows that could not be prepared automatically,
 * and products missing required information or conflicting with existing products.
 * Optional information (selling price, category, barcode) is shown separately and never blocks.
 */
@OptIn(ExperimentalLayoutApi::class)
@Composable
fun MissingInfoScreen(app: ZunicoApp, onBack: () -> Unit, go: (String) -> Unit) {
    val repo = app.repo
    val badInvoices by remember { repo.db.invoices().problemInvoices() }.collectAsState(emptyList())
    val pendingLines by remember { repo.db.invoices().pendingLines() }.collectAsState(emptyList())
    val all by remember { repo.db.products().observeAll() }.collectAsState(emptyList())
    val cats by remember { repo.db.catalog().categories() }.collectAsState(emptyList())
    val posCount by remember { repo.db.catalog().posCount() }.collectAsState(0)
    val pos by produceState(emptyList(), posCount) { value = repo.db.catalog().allPos() }
    val r by produceState<Readiness.Result?>(null, all, pos) { value = withContext(Dispatchers.Default) { Readiness.compute(all, pos) } }
    val byId = remember(all) { all.associateBy { it.id } }
    var selected by remember { mutableStateOf(setOf<Long>()) }
    var bulkIds by remember { mutableStateOf<List<Long>?>(null) }
    var editLine by remember { mutableStateOf<InvoiceLineEntity?>(null) }
    var linkLine by remember { mutableStateOf<InvoiceLineEntity?>(null) }
    var busy by remember { mutableStateOf(false) }
    val snackbar = remember { SnackbarHostState() }
    val scope = rememberCoroutineScope()
    val ctx = LocalContext.current
    fun act(block: suspend () -> Unit) {
        busy = true
        scope.launch {
            try { block() } catch (e: Exception) { snackbar.showSnackbar(errorMessage(ctx, e)) } finally { busy = false }
        }
    }

    val problemProducts = r?.let { rr -> (rr.missing.keys + rr.conflicts.keys).distinct().mapNotNull { byId[it] } }.orEmpty()
    val optionalIds = r?.ready?.filter { it.saleRate == null || it.category.isNullOrBlank() }?.map { it.id }.orEmpty()

    AppScaffold(stringResource(R.string.missing_title), onBack, snackbar) { pad ->
        LazyColumn(Modifier.fillMaxSize().padding(pad), contentPadding = PaddingValues(12.dp), verticalArrangement = Arrangement.spacedBy(8.dp)) {
            item {
                SectionCard {
                    Text(stringResource(R.string.missing_summary, badInvoices.size, pendingLines.size, problemProducts.size), fontWeight = FontWeight.SemiBold)
                    r?.let { Text(stringResource(R.string.missing_ready_now, it.ready.size), color = MaterialTheme.colorScheme.primary) }
                    if (busy) CircularProgressIndicator()
                    if (pendingLines.isNotEmpty()) OutlinedButton(onClick = {
                        act {
                            val p = repo.autoPrepareAll()
                            snackbar.showSnackbar(ctx.getString(R.string.prep_done, p.created, p.linked, p.attention))
                        }
                    }, enabled = !busy) { Text(stringResource(R.string.prep_all)) }
                    if (badInvoices.isEmpty() && pendingLines.isEmpty() && problemProducts.isEmpty())
                        Text("✔ " + stringResource(R.string.missing_none), color = MaterialTheme.colorScheme.primary)
                }
            }

            // ---- invoices ----
            if (badInvoices.isNotEmpty()) item { Text(stringResource(R.string.missing_invoices), style = MaterialTheme.typography.titleMedium) }
            items(badInvoices, key = { "i${it.id}" }) { inv ->
                Card(Modifier.fillMaxWidth(), colors = CardDefaults.cardColors(containerColor = MaterialTheme.colorScheme.errorContainer.copy(alpha = 0.35f))) {
                    Column(Modifier.padding(10.dp), verticalArrangement = Arrangement.spacedBy(4.dp)) {
                        Row(verticalAlignment = Alignment.CenterVertically) {
                            StatusChip(inv.status)
                            Text("  #${inv.id} " + listOfNotNull(inv.supplierName ?: inv.supplierNameAr, inv.invoiceNumber).joinToString(" · "), fontWeight = FontWeight.SemiBold)
                        }
                        inv.errorMessage?.let { Text(it, color = MaterialTheme.colorScheme.error, style = MaterialTheme.typography.bodySmall) }
                        IssueList(inv.issuesText)
                        FlowRow(horizontalArrangement = Arrangement.spacedBy(6.dp)) {
                            if (inv.status == RecordStatus.FAILED || inv.aiRawJson == null)
                                Button(onClick = { act { repo.retryAnalysis(inv.id).error?.let { throw it } } }, enabled = !busy) { Text(stringResource(R.string.inv_retry_ai)) }
                            if (inv.issuesText?.contains("DUPLICATE") == true)
                                OutlinedButton(onClick = {
                                    act {
                                        val p = repo.autoPrepare(inv.id, allowDuplicateInvoice = true)
                                        snackbar.showSnackbar(ctx.getString(R.string.prep_done, p.created, p.linked, p.attention))
                                    }
                                }, enabled = !busy) { Text(stringResource(R.string.missing_not_duplicate_invoice)) }
                            TextButton(onClick = { go(Routes.invoice(inv.id)) }) { Text(stringResource(R.string.open)) }
                        }
                    }
                }
            }

            // ---- rows ----
            if (pendingLines.isNotEmpty()) item {
                Text(stringResource(R.string.missing_rows, pendingLines.size), style = MaterialTheme.typography.titleMedium)
                Text(stringResource(R.string.missing_rows_hint), style = MaterialTheme.typography.bodySmall)
            }
            items(pendingLines, key = { "l${it.id}" }) { l ->
                PendingRowCard(app, l, busy,
                    onEdit = { editLine = l },
                    onCreate = { act { repo.createProductFromLine(l.id, null) } },
                    onLink = { linkLine = l },
                    onSkip = { act { repo.skipLine(l.id) } },
                    onOpenInvoice = { go(Routes.invoice(l.invoiceId)) },
                )
            }

            // ---- products ----
            if (problemProducts.isNotEmpty()) item {
                Row(verticalAlignment = Alignment.CenterVertically) {
                    Text(stringResource(R.string.missing_products, problemProducts.size), style = MaterialTheme.typography.titleMedium, modifier = Modifier.weight(1f))
                    TextButton(onClick = { selected = if (selected.isEmpty()) problemProducts.map { it.id }.toSet() else emptySet() }) { Text(stringResource(R.string.select_all)) }
                }
                if (selected.isNotEmpty()) FlowRow(horizontalArrangement = Arrangement.spacedBy(6.dp)) {
                    Button(onClick = { bulkIds = selected.toList() }) { Text(stringResource(R.string.bulk_edit) + " (${selected.size})") }
                    OutlinedButton(onClick = {
                        act { repo.bulkEdit(selected.toList(), com.zunico.invoicepos.data.Repository.BulkEdit(duplicateOk = true)); selected = emptySet() }
                    }) { Text(stringResource(R.string.missing_not_duplicate)) }
                }
            }
            items(problemProducts, key = { "p${it.id}" }) { p ->
                ProblemProductRow(p, r?.missing?.get(p.id).orEmpty(), r?.conflicts?.get(p.id).orEmpty(), p.id in selected,
                    onToggle = { selected = if (p.id in selected) selected - p.id else selected + p.id },
                    onOpen = { go(Routes.product(p.id)) })
            }

            // ---- optional ----
            if (optionalIds.isNotEmpty()) item {
                SectionCard(stringResource(R.string.missing_optional)) {
                    r?.let {
                        if (it.noSalePrice > 0) Text("ℹ " + stringResource(R.string.missing_no_sale, it.noSalePrice))
                        if (it.noCategory > 0) Text("ℹ " + stringResource(R.string.missing_no_category, it.noCategory))
                        if (it.noBarcode > 0) Text("ℹ " + stringResource(R.string.missing_no_barcode, it.noBarcode))
                    }
                    Text(stringResource(R.string.missing_optional_hint), style = MaterialTheme.typography.bodySmall)
                    Button(onClick = { bulkIds = r?.ready?.map { it.id } }) { Text(stringResource(R.string.missing_bulk_ready, r?.ready?.size ?: 0)) }
                }
            }
        }
    }

    bulkIds?.let { ids ->
        BulkEditDialog(repo, ids, cats.map { it.name }, onDismiss = { bulkIds = null }) { n ->
            bulkIds = null; selected = emptySet()
            scope.launch { snackbar.showSnackbar(ctx.getString(R.string.saved) + " ($n)") }
        }
    }
    editLine?.let { l -> LineDialog(l, onDismiss = { editLine = null }) { e -> editLine = null; act { repo.fixLine(e) } } }
    linkLine?.let { l -> LinkDialog(app, l, null, onDismiss = { linkLine = null }) { action -> linkLine = null; act { action() } } }
}

@OptIn(ExperimentalLayoutApi::class)
@Composable
private fun PendingRowCard(
    app: ZunicoApp, l: InvoiceLineEntity, busy: Boolean,
    onEdit: () -> Unit, onCreate: () -> Unit, onLink: () -> Unit, onSkip: () -> Unit, onOpenInvoice: () -> Unit,
) {
    val problems = remember(l) { app.repo.lineProblems(l) }
    val matches by produceState(-1, l) { value = if (problems.isEmpty()) app.repo.matchCount(l) else 0 }
    Card(Modifier.fillMaxWidth()) {
        Column(Modifier.padding(10.dp), verticalArrangement = Arrangement.spacedBy(3.dp)) {
            Text(stringResource(R.string.missing_row_ref, l.invoiceId, l.lineNo), style = MaterialTheme.typography.labelMedium,
                modifier = Modifier.clickable(onClick = onOpenInvoice))
            Text(listOfNotNull(l.nameEn, l.nameAr).joinToString(" / ").ifBlank { "—" } + (l.size?.let { "  $it" } ?: ""), fontWeight = FontWeight.SemiBold)
            Text("${l.quantity?.let { Money.format(it).removeSuffix(".00") } ?: "?"} ${l.unit ?: ""} × ${Money.format(l.unitPrice)}" +
                (l.discount?.let { " − ${Money.format(it)}" } ?: "") + " = ${Money.format(l.lineTotal)}")
            problems.forEach { Text("⚠ " + issueTitle(it), color = MaterialTheme.colorScheme.error, style = MaterialTheme.typography.bodySmall) }
            if (problems.isEmpty() && matches > 1) Text("⚠ " + stringResource(R.string.missing_several_matches, matches), color = MaterialTheme.colorScheme.error, style = MaterialTheme.typography.bodySmall)
            if (problems.isEmpty() && matches in 0..1) Text(stringResource(R.string.missing_waiting), style = MaterialTheme.typography.bodySmall)
            FlowRow(horizontalArrangement = Arrangement.spacedBy(6.dp)) {
                Button(onClick = onEdit, enabled = !busy) { Text(stringResource(R.string.missing_fix)) }
                OutlinedButton(onClick = onLink, enabled = !busy) { Text(stringResource(R.string.inv_line_link)) }
                OutlinedButton(onClick = onCreate, enabled = !busy && (l.nameEn != null || l.nameAr != null)) { Text(stringResource(R.string.inv_line_new)) }
                TextButton(onClick = onSkip, enabled = !busy) { Text(stringResource(R.string.inv_line_skip)) }
            }
        }
    }
}

@Composable
private fun ProblemProductRow(
    p: ProductEntity, missing: List<Readiness.Missing>, conflicts: List<Readiness.Conflict>, selected: Boolean,
    onToggle: () -> Unit, onOpen: () -> Unit,
) {
    Card(
        Modifier.fillMaxWidth().clickable(onClick = onOpen),
        colors = CardDefaults.cardColors(containerColor = if (selected) MaterialTheme.colorScheme.primaryContainer else MaterialTheme.colorScheme.surfaceVariant.copy(alpha = 0.5f)),
    ) {
        Row(Modifier.padding(6.dp), verticalAlignment = Alignment.CenterVertically) {
            Checkbox(selected, { onToggle() })
            Column(Modifier.weight(1f)) {
                Text(listOfNotNull(p.itemCode, Matching.displayName(p.nameEn ?: p.nameAr, p.size)).joinToString(" · ").ifBlank { "#${p.id}" }, fontWeight = FontWeight.SemiBold)
                if (missing.isNotEmpty()) Text(stringResource(R.string.missing_fields, missing.joinToString { it.name }), color = MaterialTheme.colorScheme.error, style = MaterialTheme.typography.bodySmall)
                conflicts.forEach { c -> Text("⚠ " + conflictText(c), color = MaterialTheme.colorScheme.error, style = MaterialTheme.typography.bodySmall) }
            }
        }
    }
}

@Composable
fun conflictText(c: Readiness.Conflict): String = stringResource(
    when (c) {
        Readiness.Conflict.CODE_IN_POS -> R.string.conflict_code_in_pos
        Readiness.Conflict.BARCODE_IN_POS -> R.string.conflict_barcode_in_pos
        Readiness.Conflict.BARCODE_REPEATED -> R.string.conflict_barcode_repeated
        Readiness.Conflict.SAME_AS_POS_PRODUCT -> R.string.conflict_same_pos
        Readiness.Conflict.SAME_AS_LIBRARY_PRODUCT -> R.string.conflict_same_library
    },
)
