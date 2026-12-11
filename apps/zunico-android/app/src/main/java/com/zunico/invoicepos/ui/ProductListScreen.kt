package com.zunico.invoicepos.ui

import androidx.compose.foundation.background
import androidx.compose.foundation.border
import androidx.compose.foundation.ExperimentalFoundationApi
import androidx.compose.foundation.combinedClickable
import androidx.compose.foundation.horizontalScroll
import androidx.compose.foundation.layout.Arrangement
import androidx.compose.foundation.layout.Box
import androidx.compose.foundation.layout.Column
import androidx.compose.foundation.layout.ExperimentalLayoutApi
import androidx.compose.foundation.layout.FlowRow
import androidx.compose.foundation.layout.Row
import androidx.compose.foundation.layout.fillMaxSize
import androidx.compose.foundation.layout.height
import androidx.compose.foundation.layout.padding
import androidx.compose.foundation.layout.width
import androidx.compose.foundation.lazy.LazyColumn
import androidx.compose.foundation.lazy.items
import androidx.compose.foundation.rememberScrollState
import androidx.compose.material.icons.Icons
import androidx.compose.material.icons.filled.Add
import androidx.compose.material.icons.filled.SelectAll
import androidx.compose.material3.AlertDialog
import androidx.compose.material3.BottomAppBar
import androidx.compose.material3.Button
import androidx.compose.material3.Checkbox
import androidx.compose.material3.FilterChip
import androidx.compose.material3.Icon
import androidx.compose.material3.IconButton
import androidx.compose.material3.MaterialTheme
import androidx.compose.material3.OutlinedButton
import androidx.compose.material3.SnackbarHostState
import androidx.compose.material3.Text
import androidx.compose.material3.TextButton
import androidx.compose.runtime.Composable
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
import androidx.compose.ui.text.style.TextOverflow
import androidx.compose.ui.unit.Dp
import androidx.compose.ui.unit.dp
import com.zunico.invoicepos.R
import com.zunico.invoicepos.ZunicoApp
import com.zunico.invoicepos.data.ProductEntity
import com.zunico.invoicepos.data.RecordStatus
import com.zunico.invoicepos.domain.Matching
import com.zunico.invoicepos.domain.Money
import kotlinx.coroutines.launch

private enum class LibFilter { ALL, PENDING, EXPORTED, IMPORTED, HOLD }

/** Editable columns of the library table. */
private enum class Col(val width: Dp) { CODE(96.dp), NAME(210.dp), SIZE(70.dp), CATEGORY(110.dp), PRATE(76.dp), SRATE(76.dp), VAT(52.dp), BARCODE(126.dp), UNIT(56.dp), STATUS(96.dp) }

/**
 * Compact, Excel-style product table: search, category and status filters, Select All, bulk
 * edit, tap a cell to edit it in place, export the selection or every eligible product.
 */
@OptIn(ExperimentalLayoutApi::class)
@Composable
fun ProductListScreen(app: ZunicoApp, onBack: () -> Unit, go: (String) -> Unit) {
    val repo = app.repo
    var q by remember { mutableStateOf("") }
    var filter by remember { mutableStateOf(LibFilter.ALL) }
    var category by remember { mutableStateOf("") }
    val cats by remember { repo.db.catalog().categories() }.collectAsState(emptyList())
    val raw by remember(q, category) { repo.db.products().search(q.trim(), "", category) }.collectAsState(emptyList())
    val list = remember(raw, filter) {
        raw.filter { p ->
            when (filter) {
                LibFilter.ALL -> true
                LibFilter.PENDING -> p.status == RecordStatus.DRAFT || p.status == RecordStatus.READY
                LibFilter.EXPORTED -> p.status == RecordStatus.EXPORTED
                LibFilter.IMPORTED -> p.status == RecordStatus.IMPORTED_CONFIRMED
                LibFilter.HOLD -> p.status == RecordStatus.HOLD || p.status == RecordStatus.FAILED
            }
        }
    }
    val selected by app.selectedProducts.collectAsState()
    var bulk by remember { mutableStateOf(false) }
    var editCell by remember { mutableStateOf<Pair<ProductEntity, Col>?>(null) }
    var confirmImported by remember { mutableStateOf(false) }
    val scope = rememberCoroutineScope()
    val snackbar = remember { SnackbarHostState() }
    val ctx = LocalContext.current
    val hScroll = rememberScrollState()

    fun toggle(id: Long) { app.selectedProducts.value = if (id in selected) selected - id else selected + id }

    AppScaffold(
        stringResource(R.string.prod_title), onBack, snackbar,
        actions = {
            IconButton(onClick = { go(Routes.product(0)) }) { Icon(Icons.Default.Add, stringResource(R.string.prod_new)) }
        },
        bottomBar = {
            if (selected.isNotEmpty()) BottomAppBar {
                FlowRow(Modifier.padding(horizontal = 8.dp), horizontalArrangement = Arrangement.spacedBy(6.dp)) {
                    Text(stringResource(R.string.selected_count, selected.size), Modifier.align(Alignment.CenterVertically))
                    Button(onClick = { bulk = true }) { Text(stringResource(R.string.bulk_edit)) }
                    OutlinedButton(onClick = { go(Routes.excel(-1)) }) { Text(stringResource(R.string.xl_generate_pos)) }
                    OutlinedButton(onClick = { confirmImported = true }) { Text(stringResource(R.string.lib_confirm_imported)) }
                    TextButton(onClick = { app.selectedProducts.value = emptySet() }) { Text(stringResource(R.string.cancel)) }
                }
            }
        },
    ) { pad ->
        Column(Modifier.fillMaxSize().padding(pad).padding(horizontal = 8.dp)) {
            Field(stringResource(R.string.search), q, { q = it }, Modifier.padding(top = 4.dp))
            Row(Modifier.horizontalScroll(rememberScrollState()), horizontalArrangement = Arrangement.spacedBy(6.dp)) {
                LibFilter.entries.forEach { f ->
                    FilterChip(filter == f, { filter = f }, {
                        Text(stringResource(when (f) {
                            LibFilter.ALL -> R.string.all; LibFilter.PENDING -> R.string.lib_pending; LibFilter.EXPORTED -> R.string.status_exported
                            LibFilter.IMPORTED -> R.string.status_imported; LibFilter.HOLD -> R.string.lib_hold
                        }))
                    })
                }
            }
            Row(verticalAlignment = Alignment.CenterVertically) {
                Dropdown(stringResource(R.string.prod_filter_category), listOf("") + cats.map { it.name }, category, { it.ifEmpty { stringResource(R.string.all) } }, { category = it }, Modifier.weight(1f))
                IconButton(onClick = {
                    val ids = list.map { it.id }.toSet()
                    app.selectedProducts.value = if (selected.containsAll(ids) && ids.isNotEmpty()) selected - ids else selected + ids
                }) { Icon(Icons.Default.SelectAll, stringResource(R.string.select_all)) }
            }
            Row(verticalAlignment = Alignment.CenterVertically) {
                Text(stringResource(R.string.lib_count, list.size), style = MaterialTheme.typography.labelMedium, modifier = Modifier.weight(1f))
                TextButton(onClick = { go(Routes.excel(0)) }) { Text(stringResource(R.string.lib_export_all)) }
            }
            if (list.isEmpty()) Text(stringResource(R.string.prod_empty), Modifier.padding(16.dp))
            else Box(Modifier.weight(1f).horizontalScroll(hScroll)) {
                val total = Col.entries.sumOf { it.width.value.toDouble() }.dp + 48.dp
                Column(Modifier.width(total)) {
                    HeaderRow()
                    LazyColumn(Modifier.weight(1f)) {
                        items(list, key = { it.id }) { p ->
                            TableRow(p, p.id in selected, onToggle = { toggle(p.id) }, onCell = { c ->
                                if (c == Col.STATUS || p.existsInPos && c == Col.CODE) go(Routes.product(p.id)) else editCell = p to c
                            }, onOpen = { go(Routes.product(p.id)) })
                        }
                    }
                }
            }
        }
    }

    if (bulk) BulkEditDialog(repo, selected.toList(), cats.map { it.name }, onDismiss = { bulk = false }) { n ->
        bulk = false; scope.launch { snackbar.showSnackbar(ctx.getString(R.string.saved) + " ($n)") }
    }
    if (confirmImported) ConfirmDialog(stringResource(R.string.xl_confirm_imported_msg, selected.size), {
        confirmImported = false
        scope.launch { snackbar.showSnackbar(ctx.getString(R.string.xl_confirmed_n, repo.confirmImported(selected))) }
    }) { confirmImported = false }
    editCell?.let { (p, c) ->
        CellEditDialog(p, c, onDismiss = { editCell = null }) { updated ->
            editCell = null
            scope.launch {
                try { repo.saveProduct(updated) } catch (e: Exception) { snackbar.showSnackbar(errorMessage(ctx, e)) }
            }
        }
    }
}

@Composable
private fun headerText(c: Col) = when (c) {
    Col.CODE -> "ITEMCODE"; Col.NAME -> "ITEMNAME"; Col.SIZE -> stringResource(R.string.inv_line_size); Col.CATEGORY -> "CATEGORY"
    Col.PRATE -> "PRATE"; Col.SRATE -> "SRATE"; Col.VAT -> "VAT"; Col.BARCODE -> "BARCODE"; Col.UNIT -> "UNIT"; Col.STATUS -> stringResource(R.string.status)
}

@Composable
private fun HeaderRow() {
    Row(Modifier.background(MaterialTheme.colorScheme.secondaryContainer).height(34.dp), verticalAlignment = Alignment.CenterVertically) {
        Box(Modifier.width(48.dp))
        Col.entries.forEach { c ->
            Text(headerText(c), Modifier.width(c.width).padding(horizontal = 4.dp), style = MaterialTheme.typography.labelSmall, fontWeight = FontWeight.Bold, maxLines = 1)
        }
    }
}

@OptIn(ExperimentalFoundationApi::class)
@Composable
private fun TableRow(p: ProductEntity, selected: Boolean, onToggle: () -> Unit, onCell: (Col) -> Unit, onOpen: () -> Unit) {
    val bg = if (selected) MaterialTheme.colorScheme.primaryContainer else MaterialTheme.colorScheme.surface
    Row(Modifier.background(bg).border(0.5.dp, MaterialTheme.colorScheme.outlineVariant).height(40.dp), verticalAlignment = Alignment.CenterVertically) {
        Checkbox(selected, { onToggle() }, Modifier.width(48.dp))
        Col.entries.forEach { c ->
            val v = when (c) {
                Col.CODE -> p.itemCode ?: "—"
                Col.NAME -> listOfNotNull(p.nameEn ?: p.nameAr).joinToString().ifBlank { "—" }
                Col.SIZE -> p.size ?: ""
                Col.CATEGORY -> p.category ?: "—"
                Col.PRATE -> Money.format(p.purchaseRate)
                Col.SRATE -> Money.format(p.saleRate)
                Col.VAT -> Money.format(p.vatPercent).removeSuffix(".00")
                Col.BARCODE -> p.barcode ?: "—"
                Col.UNIT -> p.unit
                Col.STATUS -> statusLabel(p.status)
            }
            val missing = (c == Col.CODE && p.itemCode == null) || (c == Col.PRATE && p.purchaseRate == null) || (c == Col.NAME && p.nameEn == null && p.nameAr == null)
            Text(
                v, Modifier.width(c.width).combinedClickable(onClick = { onCell(c) }, onLongClick = onOpen).padding(horizontal = 4.dp, vertical = 10.dp),
                maxLines = 1, overflow = TextOverflow.Ellipsis, style = MaterialTheme.typography.bodySmall,
                color = if (missing) MaterialTheme.colorScheme.error else MaterialTheme.colorScheme.onSurface,
                fontWeight = if (c == Col.NAME) FontWeight.SemiBold else null,
            )
        }
    }
}

/** Edit one cell of the table. Saving goes through the same checks as the product screen. */
@Composable
private fun CellEditDialog(p: ProductEntity, c: Col, onDismiss: () -> Unit, onSave: (ProductEntity) -> Unit) {
    var text by remember { mutableStateOf(when (c) {
        Col.CODE -> p.itemCode; Col.NAME -> p.nameEn ?: p.nameAr; Col.SIZE -> p.size; Col.CATEGORY -> p.category
        Col.BARCODE -> p.barcode; Col.UNIT -> p.unit; else -> null
    }.orEmpty()) }
    var num by remember { mutableStateOf(when (c) { Col.PRATE -> p.purchaseRate; Col.SRATE -> p.saleRate; Col.VAT -> p.vatPercent; else -> null }) }
    val numeric = c == Col.PRATE || c == Col.SRATE || c == Col.VAT
    AlertDialog(
        onDismissRequest = onDismiss,
        title = { Text(headerText(c) + " · " + Matching.displayName(p.nameEn ?: p.nameAr, p.size)) },
        confirmButton = {
            Button(onClick = {
                val t = text.trim().ifEmpty { null }
                onSave(when (c) {
                    Col.CODE -> p.copy(itemCode = t)
                    Col.NAME -> if (p.nameEn != null || p.nameAr == null) p.copy(nameEn = t) else p.copy(nameAr = t)
                    Col.SIZE -> p.copy(size = t)
                    Col.CATEGORY -> p.copy(category = t)
                    Col.BARCODE -> p.copy(barcode = t?.filter { !it.isWhitespace() }, barcodeSource = if (t != p.barcode) null else p.barcodeSource)
                    Col.UNIT -> p.copy(unit = t?.uppercase() ?: p.unit)
                    Col.PRATE -> p.copy(purchaseRate = num)
                    Col.SRATE -> p.copy(saleRate = num)
                    Col.VAT -> p.copy(vatPercent = num ?: p.vatPercent)
                    Col.STATUS -> p
                })
            }) { Text(stringResource(R.string.save)) }
        },
        dismissButton = { TextButton(onClick = onDismiss) { Text(stringResource(R.string.cancel)) } },
        text = {
            if (numeric) NumberField(headerText(c), num, { num = it })
            else Field(headerText(c), text, { text = it }, numeric = c == Col.BARCODE)
        },
    )
}
