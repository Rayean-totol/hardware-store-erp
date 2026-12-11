package com.zunico.invoicepos.ui

import android.graphics.Bitmap
import androidx.compose.foundation.Image
import androidx.compose.foundation.clickable
import androidx.compose.foundation.horizontalScroll
import androidx.compose.foundation.layout.Arrangement
import androidx.compose.foundation.layout.Column
import androidx.compose.foundation.layout.ExperimentalLayoutApi
import androidx.compose.foundation.layout.FlowRow
import androidx.compose.foundation.layout.Row
import androidx.compose.foundation.layout.fillMaxSize
import androidx.compose.foundation.layout.fillMaxWidth
import androidx.compose.foundation.layout.heightIn
import androidx.compose.foundation.layout.padding
import androidx.compose.foundation.layout.size
import androidx.compose.foundation.lazy.LazyColumn
import androidx.compose.foundation.lazy.items
import androidx.compose.foundation.rememberScrollState
import androidx.compose.foundation.verticalScroll
import androidx.compose.material3.AlertDialog
import androidx.compose.material3.Button
import androidx.compose.material3.Card
import androidx.compose.material3.CardDefaults
import androidx.compose.material3.Checkbox
import androidx.compose.material3.CircularProgressIndicator
import androidx.compose.material3.HorizontalDivider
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
import androidx.compose.runtime.produceState
import androidx.compose.runtime.remember
import androidx.compose.runtime.rememberCoroutineScope
import androidx.compose.runtime.setValue
import androidx.compose.ui.Alignment
import androidx.compose.ui.Modifier
import androidx.compose.ui.graphics.asImageBitmap
import androidx.compose.ui.layout.ContentScale
import androidx.compose.ui.platform.LocalContext
import androidx.compose.ui.res.stringResource
import androidx.compose.ui.text.font.FontWeight
import androidx.compose.ui.unit.dp
import androidx.lifecycle.ViewModel
import androidx.lifecycle.viewModelScope
import androidx.lifecycle.viewmodel.compose.viewModel
import coil.compose.AsyncImage
import com.zunico.invoicepos.R
import com.zunico.invoicepos.ZunicoApp
import com.zunico.invoicepos.data.InvoiceEntity
import com.zunico.invoicepos.data.InvoiceFileEntity
import com.zunico.invoicepos.data.InvoiceLineEntity
import com.zunico.invoicepos.data.LineDecision
import com.zunico.invoicepos.data.MatchResult
import com.zunico.invoicepos.data.ProductEntity
import com.zunico.invoicepos.data.RecordStatus
import com.zunico.invoicepos.data.Repository
import com.zunico.invoicepos.data.StoredPage
import com.zunico.invoicepos.domain.Matching
import com.zunico.invoicepos.domain.Money
import com.zunico.invoicepos.util.Files
import kotlinx.coroutines.Dispatchers
import kotlinx.coroutines.flow.MutableStateFlow
import kotlinx.coroutines.flow.first
import kotlinx.coroutines.launch
import kotlinx.coroutines.withContext
import java.io.File

class InvoiceViewModel(val repo: Repository, val id: Long) : ViewModel() {
    private val dao = repo.db.invoices()
    val invoice = dao.observe(id)
    val lines = dao.lines(id)
    val files = dao.files(id)
    val categories = repo.db.catalog().categories()
    val busy = MutableStateFlow(false)
    val message = MutableStateFlow<String?>(null)
    val error = MutableStateFlow<Throwable?>(null)

    fun run(block: suspend () -> Unit) {
        viewModelScope.launch {
            busy.value = true
            try { block() } catch (e: Exception) { error.value = e } finally { busy.value = false }
        }
    }

    fun reanalyze(okText: String) {
        if (busy.value) return
        run {
            val o = repo.retryAnalysis(id)
            if (o.error != null) error.value = o.error else message.value = okText
        }
    }
}

@OptIn(ExperimentalLayoutApi::class)
@Composable
fun InvoiceScreen(app: ZunicoApp, id: Long, onBack: () -> Unit, go: (String) -> Unit) {
    val vm: InvoiceViewModel = viewModel(key = "inv$id") { InvoiceViewModel(app.repo, id) }
    val inv by vm.invoice.collectAsState(null)
    val lines by vm.lines.collectAsState(emptyList())
    val files by vm.files.collectAsState(emptyList())
    val cats by vm.categories.collectAsState(emptyList())
    val busy by vm.busy.collectAsState()
    val err by vm.error.collectAsState()
    val msg by vm.message.collectAsState()
    val snackbar = remember { SnackbarHostState() }
    var category by remember { mutableStateOf<String?>(null) }
    var editHeader by remember { mutableStateOf(false) }
    var editLine by remember { mutableStateOf<InvoiceLineEntity?>(null) }
    var linkLine by remember { mutableStateOf<InvoiceLineEntity?>(null) }
    var viewFile by remember { mutableStateOf<InvoiceFileEntity?>(null) }
    var confirmImported by remember { mutableStateOf(false) }
    var showAll by remember { mutableStateOf(false) }
    val ctx = LocalContext.current
    val retryOk = stringResource(R.string.inv_retry_ok)

    LaunchedEffect(msg) { msg?.let { snackbar.showSnackbar(it); vm.message.value = null } }

    AppScaffold(stringResource(R.string.inv_title), onBack, snackbar) { pad ->
        val i = inv ?: return@AppScaffold
        LazyColumn(Modifier.fillMaxSize().padding(pad), contentPadding = androidx.compose.foundation.layout.PaddingValues(12.dp), verticalArrangement = Arrangement.spacedBy(10.dp)) {
            if ((i.status == RecordStatus.FAILED || i.aiRawJson == null) && files.isNotEmpty()) item {
                SectionCard {
                    i.errorMessage?.let { Text(stringResource(R.string.inv_error, it), color = MaterialTheme.colorScheme.error) }
                    Text(stringResource(if (busy) R.string.inv_retry_running else R.string.inv_retry_hint), style = MaterialTheme.typography.bodySmall)
                    BigButton(stringResource(R.string.inv_retry_ai), { vm.reanalyze(retryOk) }, enabled = !busy)
                }
            }
            item {
                SectionCard(stringResource(R.string.inv_header)) {
                    Row(verticalAlignment = Alignment.CenterVertically) {
                        StatusChip(i.status)
                        if (busy) CircularProgressIndicator(Modifier.padding(start = 12.dp).size(24.dp))
                    }
                    LabelValue(stringResource(R.string.inv_supplier), listOfNotNull(i.supplierName, i.supplierNameAr).joinToString(" / ").ifBlank { null })
                    LabelValue(stringResource(R.string.inv_vat_no), i.supplierVat)
                    LabelValue(stringResource(R.string.inv_number), i.invoiceNumber)
                    LabelValue(stringResource(R.string.inv_date), i.invoiceDate)
                    LabelValue(stringResource(R.string.inv_subtotal), Money.format(i.subtotal))
                    LabelValue(stringResource(R.string.inv_discount), Money.format(i.discountTotal))
                    LabelValue(stringResource(R.string.inv_total_vat), Money.format(i.totalVat) + (i.vatPercent?.let { "  (${Money.format(it)}%)" } ?: ""))
                    LabelValue(stringResource(R.string.inv_grand_total), Money.format(i.grandTotal))
                    Text(stringResource(R.string.inv_pages, i.pagesUploaded, i.totalPagesShown?.toString() ?: "?"))
                    i.aiModel?.let { Text(stringResource(R.string.inv_ai_model, it), style = MaterialTheme.typography.bodySmall) }
                    i.aiNotes?.let { Text(stringResource(R.string.inv_ai_notes, it), style = MaterialTheme.typography.bodySmall) }
                    i.errorMessage?.let { Text(stringResource(R.string.inv_error, it), color = MaterialTheme.colorScheme.error) }
                    OutlinedButton(onClick = { editHeader = true }) { Text(stringResource(R.string.edit)) }
                }
            }
            item {
                SectionCard(stringResource(R.string.inv_checks)) {
                    if (i.issuesText.isNullOrBlank() && lines.none { it.needsReview } && i.aiRawJson != null) Text("✔ " + stringResource(R.string.inv_checks_ok), color = MaterialTheme.colorScheme.primary)
                    IssueList(i.issuesText)
                }
            }
            item {
                SectionCard(stringResource(R.string.inv_original)) {
                    Row(Modifier.horizontalScroll(rememberScrollState()), horizontalArrangement = Arrangement.spacedBy(8.dp)) {
                        files.forEach { f -> PageThumb(f, Modifier.size(110.dp).clickable { viewFile = f }) }
                    }
                    FlowRow(horizontalArrangement = Arrangement.spacedBy(8.dp)) {
                        OutlinedButton(onClick = { go(Routes.capture("upload", id)) }) { Text(stringResource(R.string.inv_add_pages)) }
                        OutlinedButton(onClick = { vm.reanalyze(retryOk) }, enabled = !busy && files.isNotEmpty()) { Text(stringResource(R.string.inv_reanalyze)) }
                    }
                }
            }
            item {
                val pending = lines.count { it.productId == null && it.decision == LineDecision.PENDING }
                SectionCard(stringResource(R.string.inv_rows_summary_title)) {
                    Text(stringResource(R.string.inv_rows_summary, lines.size,
                        lines.count { it.decision == LineDecision.NEW_PRODUCT }, lines.count { it.decision == LineDecision.LINKED },
                        pending, lines.count { it.decision == LineDecision.SKIPPED }))
                    if (pending > 0) {
                        Dropdown(stringResource(R.string.inv_category_for_new), listOf("") + cats.map { it.name }, category ?: "", { it.ifEmpty { "—" } }, { category = it.ifEmpty { null } })
                        BigButton(stringResource(R.string.prep_invoice), {
                            vm.run {
                                val p = vm.repo.autoPrepare(id)
                                vm.message.value = ctx.getString(R.string.prep_done, p.created, p.linked, p.attention)
                            }
                        }, enabled = !busy)
                        if (i.issuesText?.contains("DUPLICATE") == true) OutlinedButton(onClick = {
                            vm.run {
                                val p = vm.repo.autoPrepare(id, allowDuplicateInvoice = true)
                                vm.message.value = ctx.getString(R.string.prep_done, p.created, p.linked, p.attention)
                            }
                        }, enabled = !busy) { Text(stringResource(R.string.missing_not_duplicate_invoice)) }
                    } else if (lines.isNotEmpty()) Text("✔ " + stringResource(R.string.inv_rows_all_done), color = MaterialTheme.colorScheme.primary)
                }
            }
            item {
                Row(verticalAlignment = Alignment.CenterVertically) {
                    Text(stringResource(if (showAll) R.string.inv_lines_all else R.string.inv_lines_attention), style = MaterialTheme.typography.titleMedium, modifier = Modifier.weight(1f))
                    TextButton(onClick = { showAll = !showAll }) { Text(stringResource(if (showAll) R.string.inv_show_attention else R.string.inv_show_all)) }
                }
            }
            val shown = if (showAll) lines else lines.filter { it.productId == null && it.decision == LineDecision.PENDING }
            items(shown, key = { it.id }) { l ->
                LineCard(app, l,
                    onEdit = { editLine = l },
                    onNew = { vm.run { vm.repo.createProductFromLine(l.id, category) } },
                    onLink = { linkLine = l },
                    onSkip = { vm.run { vm.repo.skipLine(l.id) } },
                    onOpenProduct = { go(Routes.product(it)) },
                )
            }
            item { OutlinedButton(onClick = { vm.run { vm.repo.addLine(id) } }) { Text(stringResource(R.string.inv_add_line)) } }
            item {
                SectionCard(stringResource(R.string.status)) {
                    FlowRow(horizontalArrangement = Arrangement.spacedBy(8.dp), verticalArrangement = Arrangement.spacedBy(8.dp)) {
                        OutlinedButton(onClick = { vm.run { vm.repo.setInvoiceStatus(id, if (i.status == RecordStatus.HOLD) RecordStatus.DRAFT else RecordStatus.HOLD) } }) {
                            Text(stringResource(if (i.status == RecordStatus.HOLD) R.string.inv_unhold else R.string.inv_mark_hold))
                        }
                        OutlinedButton(onClick = { confirmImported = true }, enabled = i.status == RecordStatus.EXPORTED) { Text(stringResource(R.string.inv_mark_imported)) }
                    }
                    BigButton(stringResource(R.string.xl_generate_pos), { go(Routes.excel(id)) })
                }
            }
        }
    }

    if (editHeader) inv?.let { HeaderDialog(it, onDismiss = { editHeader = false }) { e -> editHeader = false; vm.run { vm.repo.updateInvoiceHeader(e) } } }
    editLine?.let { l -> LineDialog(l, onDismiss = { editLine = null }) { e -> editLine = null; vm.run { vm.repo.fixLine(e) } } }
    linkLine?.let { l -> LinkDialog(app, l, category, onDismiss = { linkLine = null }) { action -> linkLine = null; vm.run { action() } } }
    viewFile?.let { f ->
        AlertDialog(onDismissRequest = { viewFile = null }, confirmButton = { TextButton(onClick = { viewFile = null }) { Text(stringResource(R.string.close)) } },
            text = { Column(Modifier.verticalScroll(rememberScrollState())) { PageThumb(f, Modifier.fillMaxWidth(), full = true) } })
    }
    if (confirmImported) ConfirmDialog(stringResource(R.string.inv_confirm_imported_msg), { vm.run { vm.repo.setInvoiceStatus(id, RecordStatus.IMPORTED_CONFIRMED) } }) { confirmImported = false }
    err?.let { e ->
        AlertDialog(onDismissRequest = { vm.error.value = null }, text = { Text(errorText(e)) },
            confirmButton = { TextButton(onClick = { vm.error.value = null }) { Text(stringResource(R.string.ok)) } })
    }
}

@Composable
fun PageThumb(f: InvoiceFileEntity, modifier: Modifier, full: Boolean = false) {
    if (f.mimeType == "application/pdf") {
        val bmp by produceState<Bitmap?>(null, f.path) { value = withContext(Dispatchers.IO) { Files.renderPdfPage(File(f.path), 0, if (full) 1400 else 300) } }
        bmp?.let { Image(it.asImageBitmap(), null, modifier, contentScale = ContentScale.Fit) } ?: Text("PDF", modifier)
    } else {
        AsyncImage(model = File(f.path), contentDescription = null, modifier = modifier, contentScale = if (full) ContentScale.FillWidth else ContentScale.Crop)
    }
}

@OptIn(ExperimentalLayoutApi::class)
@Composable
private fun LineCard(
    app: ZunicoApp, l: InvoiceLineEntity, onEdit: () -> Unit, onNew: () -> Unit, onLink: () -> Unit, onSkip: () -> Unit,
    onOpenProduct: (Long) -> Unit,
) {
    val product by produceState<ProductEntity?>(null, l.productId) { value = l.productId?.let { app.repo.db.products().get(it) } }
    val needs = l.productId == null && l.decision == LineDecision.PENDING && app.repo.lineProblems(l).isNotEmpty()
    Card(
        Modifier.fillMaxWidth(),
        colors = CardDefaults.cardColors(containerColor = if (needs) MaterialTheme.colorScheme.errorContainer.copy(alpha = 0.45f) else MaterialTheme.colorScheme.surfaceVariant.copy(alpha = 0.5f)),
    ) {
        Column(Modifier.padding(12.dp), verticalArrangement = Arrangement.spacedBy(4.dp)) {
            Row(verticalAlignment = Alignment.CenterVertically) {
                Text("#${l.lineNo}", fontWeight = FontWeight.Bold)
                l.sourcePage?.let { Text("  " + stringResource(R.string.inv_line_page, it), style = MaterialTheme.typography.bodySmall) }
                if (needs) Text("  " + stringResource(R.string.inv_needs_review), color = MaterialTheme.colorScheme.error, style = MaterialTheme.typography.bodySmall)
            }
            l.nameEn?.let { Text(it, fontWeight = FontWeight.SemiBold) }
            l.nameAr?.let { Text(it, fontWeight = FontWeight.SemiBold) }
            val meta = listOfNotNull(l.size?.let { "${stringResource(R.string.inv_line_size)}: $it" }, l.brand?.let { "${stringResource(R.string.inv_line_brand)}: $it" })
            if (meta.isNotEmpty()) Text(meta.joinToString(" · "), style = MaterialTheme.typography.bodySmall)
            Text("${stringResource(R.string.inv_line_qty)}: ${l.quantity?.let { Money.format(it).removeSuffix(".00") } ?: "?"} ${l.unit ?: ""}  ×  ${Money.format(l.unitPrice)}" +
                (l.discount?.let { "  − ${Money.format(it)}" } ?: "") + "  =  ${Money.format(l.lineTotal)}", style = MaterialTheme.typography.bodyLarge)
            l.supplierItemRef?.let { Text("${stringResource(R.string.inv_line_ref)}: $it", style = MaterialTheme.typography.bodySmall) }
            if (l.barcode != null) Text("${stringResource(R.string.inv_line_barcode)}: ${l.barcode}", style = MaterialTheme.typography.bodySmall)
            else l.barcodeRaw?.let { Text(stringResource(R.string.inv_line_barcode_raw, it), style = MaterialTheme.typography.bodySmall, color = MaterialTheme.colorScheme.error) }
            l.piecesPerPack?.let { Text("${stringResource(R.string.prod_pcs_box)}: $it", style = MaterialTheme.typography.bodySmall) }
            IssueList(l.issuesText)
            HorizontalDivider()
            when {
                l.productId != null -> {
                    Text(stringResource(R.string.inv_line_linked, product?.let { listOfNotNull(it.itemCode, Matching.displayName(it.nameEn ?: it.nameAr, it.size)).joinToString(" · ") } ?: "#${l.productId}"),
                        color = MaterialTheme.colorScheme.primary, modifier = Modifier.clickable { onOpenProduct(l.productId) })
                }
                l.decision == LineDecision.SKIPPED -> Text(stringResource(R.string.inv_line_skipped))
            }
            FlowRow(horizontalArrangement = Arrangement.spacedBy(6.dp)) {
                OutlinedButton(onClick = onEdit) { Text(stringResource(if (l.productId == null && l.decision == LineDecision.PENDING) R.string.missing_fix else R.string.edit)) }
                if (l.productId == null) {
                    Button(onClick = onNew) { Text(stringResource(R.string.inv_line_new)) }
                    OutlinedButton(onClick = onLink) { Text(stringResource(R.string.inv_line_link)) }
                    if (l.decision != LineDecision.SKIPPED) TextButton(onClick = onSkip) { Text(stringResource(R.string.inv_line_skip)) }
                }
            }
        }
    }
}

@Composable
private fun HeaderDialog(i: InvoiceEntity, onDismiss: () -> Unit, onSave: (InvoiceEntity) -> Unit) {
    var e by remember { mutableStateOf(i) }
    AlertDialog(
        onDismissRequest = onDismiss,
        confirmButton = { Button(onClick = { onSave(e) }) { Text(stringResource(R.string.save)) } },
        dismissButton = { TextButton(onClick = onDismiss) { Text(stringResource(R.string.cancel)) } },
        text = {
            Column(Modifier.verticalScroll(rememberScrollState()), verticalArrangement = Arrangement.spacedBy(6.dp)) {
                Field(stringResource(R.string.inv_supplier), e.supplierName, { e = e.copy(supplierName = it.ifBlank { null }) })
                Field(stringResource(R.string.inv_supplier_ar), e.supplierNameAr, { e = e.copy(supplierNameAr = it.ifBlank { null }) })
                Field(stringResource(R.string.inv_vat_no), e.supplierVat, { e = e.copy(supplierVat = it.ifBlank { null }) })
                Field(stringResource(R.string.inv_number), e.invoiceNumber, { e = e.copy(invoiceNumber = it.ifBlank { null }) })
                Field(stringResource(R.string.inv_date), e.invoiceDate, { e = e.copy(invoiceDate = it.ifBlank { null }) })
                NumberField(stringResource(R.string.inv_subtotal), e.subtotal, { e = e.copy(subtotal = it) })
                NumberField(stringResource(R.string.inv_discount), e.discountTotal, { e = e.copy(discountTotal = it) })
                NumberField(stringResource(R.string.inv_total_vat), e.totalVat, { e = e.copy(totalVat = it) })
                NumberField(stringResource(R.string.inv_grand_total), e.grandTotal, { e = e.copy(grandTotal = it) })
                NumberField(stringResource(R.string.inv_vat_percent), e.vatPercent, { e = e.copy(vatPercent = it) })
                NumberField(stringResource(R.string.inv_pages_on_invoice), e.totalPagesShown?.toDouble(), { e = e.copy(totalPagesShown = it?.toInt()) })
                Field(stringResource(R.string.inv_notes), e.notes, { e = e.copy(notes = it.ifBlank { null }) }, singleLine = false)
            }
        },
    )
}

@Composable
internal fun LineDialog(l: InvoiceLineEntity, onDismiss: () -> Unit, onSave: (InvoiceLineEntity) -> Unit) {
    var e by remember { mutableStateOf(l) }
    AlertDialog(
        onDismissRequest = onDismiss,
        confirmButton = { Button(onClick = { onSave(e) }) { Text(stringResource(R.string.save)) } },
        dismissButton = { TextButton(onClick = onDismiss) { Text(stringResource(R.string.cancel)) } },
        text = {
            Column(Modifier.verticalScroll(rememberScrollState()), verticalArrangement = Arrangement.spacedBy(6.dp)) {
                Field(stringResource(R.string.inv_line_name_en), e.nameEn, { e = e.copy(nameEn = it.ifBlank { null }) })
                Field(stringResource(R.string.inv_line_name_ar), e.nameAr, { e = e.copy(nameAr = it.ifBlank { null }) })
                Field(stringResource(R.string.inv_line_size), e.size, { e = e.copy(size = it.ifBlank { null }) })
                Field(stringResource(R.string.inv_line_brand), e.brand, { e = e.copy(brand = it.ifBlank { null }) })
                Field(stringResource(R.string.inv_line_ref), e.supplierItemRef, { e = e.copy(supplierItemRef = it.ifBlank { null }) })
                Field(stringResource(R.string.inv_line_barcode), e.barcodeRaw, { e = e.copy(barcodeRaw = it.filter { c -> !c.isWhitespace() }.ifBlank { null }) }, numeric = true)
                NumberField(stringResource(R.string.inv_line_qty), e.quantity, { e = e.copy(quantity = it) })
                Field(stringResource(R.string.inv_line_unit), e.unit, { e = e.copy(unit = it.ifBlank { null }) })
                NumberField(stringResource(R.string.inv_line_price), e.unitPrice, { e = e.copy(unitPrice = it) })
                NumberField(stringResource(R.string.inv_line_discount), e.discount, { e = e.copy(discount = it) })
                NumberField(stringResource(R.string.inv_line_vat), e.vatPercent, { e = e.copy(vatPercent = it) })
                NumberField(stringResource(R.string.inv_line_total), e.lineTotal, { e = e.copy(lineTotal = it) })
                NumberField(stringResource(R.string.inv_line_pack), e.piecesPerPack?.toDouble(), { e = e.copy(piecesPerPack = it?.toInt()) })
            }
        },
    )
}

@Composable
internal fun LinkDialog(app: ZunicoApp, l: InvoiceLineEntity, category: String?, onDismiss: () -> Unit, onAction: (suspend () -> Unit) -> Unit) {
    val repo = app.repo
    val matches by produceState<List<MatchResult>?>(null, l.id) { value = repo.matchesForLine(l) }
    var q by remember { mutableStateOf("") }
    val found by produceState(emptyList<ProductEntity>(), q) {
        value = if (q.length < 2) emptyList() else repo.db.products().search(q, "", "").first().take(20)
    }
    AlertDialog(
        onDismissRequest = onDismiss,
        confirmButton = { TextButton(onClick = onDismiss) { Text(stringResource(R.string.cancel)) } },
        title = { Text(stringResource(R.string.inv_line_matches)) },
        text = {
            Column(Modifier.heightIn(max = 520.dp).verticalScroll(rememberScrollState()), verticalArrangement = Arrangement.spacedBy(6.dp)) {
                when {
                    matches == null -> CircularProgressIndicator()
                    matches!!.isEmpty() -> Text(stringResource(R.string.inv_line_no_match))
                }
                matches.orEmpty().forEach { m ->
                    val differentSize = m.reason == Matching.Reason.SAME_NAME_DIFFERENT_SIZE
                    val label = m.product?.let { p -> listOfNotNull(p.itemCode, Matching.displayName(p.nameEn ?: p.nameAr, p.size), p.brand, p.barcode).joinToString(" · ") }
                        ?: m.pos?.let { p -> stringResource(R.string.inv_line_pos_match, listOfNotNull(p.itemCode, p.name, p.barcode).joinToString(" · ")) } ?: ""
                    Card(Modifier.fillMaxWidth().clickable(enabled = !differentSize) {
                        val p = m.product; val pos = m.pos
                        if (p != null) onAction { repo.linkLine(l.id, p.id) } else if (pos != null) onAction { repo.linkLineToPos(l.id, pos, category) }
                    }) {
                        Column(Modifier.padding(10.dp)) {
                            Text(label)
                            Text(m.reason.name.replace('_', ' ').lowercase(), style = MaterialTheme.typography.bodySmall,
                                color = if (differentSize) MaterialTheme.colorScheme.error else MaterialTheme.colorScheme.primary)
                        }
                    }
                }
                HorizontalDivider()
                Field(stringResource(R.string.search), q, { q = it })
                found.forEach { p ->
                    Card(Modifier.fillMaxWidth().clickable { onAction { repo.linkLine(l.id, p.id) } }) {
                        Text(listOfNotNull(p.itemCode, Matching.displayName(p.nameEn ?: p.nameAr, p.size), p.brand).joinToString(" · "), Modifier.padding(10.dp))
                    }
                }
            }
        },
    )
}

