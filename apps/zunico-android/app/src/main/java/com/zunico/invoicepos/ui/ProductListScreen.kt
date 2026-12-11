package com.zunico.invoicepos.ui

import androidx.compose.foundation.ExperimentalFoundationApi
import androidx.compose.foundation.combinedClickable
import androidx.compose.foundation.layout.Arrangement
import androidx.compose.foundation.layout.Column
import androidx.compose.foundation.layout.ExperimentalLayoutApi
import androidx.compose.foundation.layout.FlowRow
import androidx.compose.foundation.layout.PaddingValues
import androidx.compose.foundation.layout.Row
import androidx.compose.foundation.layout.fillMaxSize
import androidx.compose.foundation.layout.fillMaxWidth
import androidx.compose.foundation.layout.padding
import androidx.compose.foundation.layout.size
import androidx.compose.foundation.lazy.LazyColumn
import androidx.compose.foundation.lazy.items
import androidx.compose.foundation.rememberScrollState
import androidx.compose.foundation.verticalScroll
import androidx.compose.material.icons.Icons
import androidx.compose.material.icons.filled.Add
import androidx.compose.material.icons.filled.SelectAll
import androidx.compose.material3.AlertDialog
import androidx.compose.material3.BottomAppBar
import androidx.compose.material3.Button
import androidx.compose.material3.Card
import androidx.compose.material3.CardDefaults
import androidx.compose.material3.Checkbox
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
import androidx.compose.ui.layout.ContentScale
import androidx.compose.ui.platform.LocalContext
import androidx.compose.ui.res.stringResource
import androidx.compose.ui.text.font.FontWeight
import androidx.compose.ui.unit.dp
import coil.compose.AsyncImage
import com.zunico.invoicepos.R
import com.zunico.invoicepos.ZunicoApp
import com.zunico.invoicepos.data.RecordStatus
import com.zunico.invoicepos.data.Repository
import com.zunico.invoicepos.domain.Matching
import com.zunico.invoicepos.domain.Money
import kotlinx.coroutines.launch
import java.io.File

val ROUND_STEPS = listOf(0.0, 0.05, 0.25, 0.5, 1.0)

@OptIn(ExperimentalFoundationApi::class, ExperimentalLayoutApi::class)
@Composable
fun ProductListScreen(app: ZunicoApp, onBack: () -> Unit, go: (String) -> Unit) {
    var q by remember { mutableStateOf("") }
    var status by remember { mutableStateOf<RecordStatus?>(null) }
    var category by remember { mutableStateOf("") }
    val cats by remember { app.repo.db.catalog().categories() }.collectAsState(emptyList())
    val list by remember(q, status, category) { app.repo.db.products().search(q.trim(), status?.name ?: "", category) }.collectAsState(emptyList())
    val selected by app.selectedProducts.collectAsState()
    var bulk by remember { mutableStateOf(false) }
    val scope = rememberCoroutineScope()
    val snackbar = remember { SnackbarHostState() }
    val ctx = LocalContext.current

    fun toggle(id: Long) { app.selectedProducts.value = if (id in selected) selected - id else selected + id }

    AppScaffold(
        stringResource(R.string.prod_title), onBack, snackbar,
        actions = {
            IconButton(onClick = { app.selectedProducts.value = if (selected.isEmpty()) list.map { it.id }.toSet() else emptySet() }) {
                Icon(Icons.Default.SelectAll, stringResource(R.string.select_all))
            }
            IconButton(onClick = { go(Routes.product(0)) }) { Icon(Icons.Default.Add, stringResource(R.string.prod_new)) }
        },
        bottomBar = {
            if (selected.isNotEmpty()) BottomAppBar {
                FlowRow(Modifier.padding(horizontal = 8.dp), horizontalArrangement = Arrangement.spacedBy(6.dp)) {
                    Text(stringResource(R.string.selected_count, selected.size), Modifier.align(Alignment.CenterVertically))
                    Button(onClick = { bulk = true }) { Text(stringResource(R.string.prod_bulk_price)) }
                    OutlinedButton(onClick = {
                        scope.launch {
                            try {
                                val (c, b) = app.repo.generateMissing(selected.toList())
                                snackbar.showSnackbar(ctx.getString(R.string.prod_gen_missing_done, c, b))
                            } catch (e: Exception) { snackbar.showSnackbar(errorMessage(ctx, e)) }
                        }
                    }) { Text(stringResource(R.string.prod_gen_missing)) }
                    OutlinedButton(onClick = { go(Routes.excel(-1)) }) { Text(stringResource(R.string.home_excel)) }
                }
            }
        },
    ) { pad ->
        Column(Modifier.fillMaxSize().padding(pad).padding(horizontal = 12.dp)) {
            Field(stringResource(R.string.search), q, { q = it }, Modifier.padding(top = 8.dp))
            StatusFilter(status) { status = it }
            Dropdown(stringResource(R.string.prod_filter_category), listOf("") + cats.map { it.name }, category, { it.ifEmpty { stringResource(R.string.all) } }, { category = it })
            if (list.isEmpty()) Text(stringResource(R.string.prod_empty), Modifier.padding(16.dp))
            LazyColumn(verticalArrangement = Arrangement.spacedBy(8.dp), contentPadding = PaddingValues(vertical = 8.dp)) {
                items(list, key = { it.id }) { p ->
                    val sel = p.id in selected
                    Card(
                        Modifier.fillMaxWidth().combinedClickable(
                            onClick = { if (selected.isNotEmpty()) toggle(p.id) else go(Routes.product(p.id)) },
                            onLongClick = { toggle(p.id) },
                        ),
                        colors = CardDefaults.cardColors(containerColor = if (sel) MaterialTheme.colorScheme.primaryContainer else MaterialTheme.colorScheme.surfaceVariant.copy(alpha = 0.5f)),
                    ) {
                        Row(Modifier.padding(10.dp), verticalAlignment = Alignment.CenterVertically) {
                            Checkbox(sel, { toggle(p.id) })
                            if (p.photoPath != null) AsyncImage(File(p.photoPath), null, Modifier.size(56.dp), contentScale = ContentScale.Crop)
                            Column(Modifier.weight(1f).padding(start = 8.dp)) {
                                Text(Matching.displayName(p.nameEn ?: p.nameAr, p.size), fontWeight = FontWeight.SemiBold)
                                if (p.nameEn != null && p.nameAr != null) Text(p.nameAr)
                                Text(listOfNotNull(p.itemCode, p.barcode, p.category, p.brand).joinToString(" · "), style = MaterialTheme.typography.bodySmall)
                                Text("PRATE ${Money.format(p.purchaseRate)} · SRATE ${Money.format(p.saleRate)}")
                                if (p.existsInPos) Text(stringResource(R.string.prod_pos_existing), style = MaterialTheme.typography.bodySmall, color = MaterialTheme.colorScheme.tertiary)
                            }
                            StatusChip(p.status)
                        }
                    }
                }
            }
        }
    }
    if (bulk) BulkDialog(app.repo, selected.toList(), cats.map { it.name }, onDismiss = { bulk = false }) { n ->
        bulk = false; scope.launch { snackbar.showSnackbar(ctx.getString(R.string.saved) + " ($n)") }
    }
}

@Composable
private fun BulkDialog(repo: Repository, ids: List<Long>, cats: List<String>, onDismiss: () -> Unit, onDone: (Int) -> Unit) {
    val s by repo.settings.settings.collectAsState()
    var markup by remember { mutableStateOf<Double?>(s.defaultMarkup) }
    var useMarkup by remember { mutableStateOf(true) }
    var sale by remember { mutableStateOf<Double?>(null) }
    var round by remember { mutableStateOf(s.roundStep) }
    var category by remember { mutableStateOf("") }
    var status by remember { mutableStateOf<RecordStatus?>(null) }
    var error by remember { mutableStateOf<String?>(null) }
    val scope = rememberCoroutineScope()
    val ctx = LocalContext.current
    AlertDialog(
        onDismissRequest = onDismiss, title = { Text(stringResource(R.string.prod_bulk_price) + " · " + stringResource(R.string.selected_count, ids.size)) },
        confirmButton = {
            Button(onClick = {
                scope.launch {
                    try {
                        val n = repo.bulkEdit(ids, Repository.BulkEdit(
                            markup = if (useMarkup) markup else null, sale = if (!useMarkup) sale else null,
                            roundStep = round.takeIf { it > 0 }, category = category.ifEmpty { null }, status = status,
                        ))
                        onDone(n)
                    } catch (e: Exception) { error = errorMessage(ctx, e) }
                }
            }) { Text(stringResource(R.string.apply)) }
        },
        dismissButton = { TextButton(onClick = onDismiss) { Text(stringResource(R.string.cancel)) } },
        text = {
            Column(Modifier.verticalScroll(rememberScrollState()), verticalArrangement = Arrangement.spacedBy(6.dp)) {
                Row(verticalAlignment = Alignment.CenterVertically) {
                    Checkbox(useMarkup, { useMarkup = true }); Text(stringResource(R.string.prod_bulk_markup))
                }
                if (useMarkup) NumberField(stringResource(R.string.prod_markup), markup, { markup = it })
                Row(verticalAlignment = Alignment.CenterVertically) {
                    Checkbox(!useMarkup, { useMarkup = false }); Text(stringResource(R.string.prod_bulk_sale))
                }
                if (!useMarkup) NumberField(stringResource(R.string.prod_sale), sale, { sale = it })
                Text(stringResource(if (s.saleIncludesVat) R.string.prod_sale_vat_incl else R.string.prod_sale_vat_excl), style = MaterialTheme.typography.bodySmall)
                Dropdown(stringResource(R.string.prod_round), ROUND_STEPS, round, { if (it == 0.0) "0.01" else it.toString() }, { round = it })
                Dropdown(stringResource(R.string.prod_bulk_category), listOf("") + cats, category, { it.ifEmpty { "—" } }, { category = it })
                Dropdown(stringResource(R.string.prod_bulk_status), listOf<RecordStatus?>(null, RecordStatus.DRAFT, RecordStatus.READY, RecordStatus.HOLD), status,
                    { it?.let { st -> statusLabel(st) } ?: "—" }, { status = it })
                error?.let { Text(it, color = MaterialTheme.colorScheme.error) }
            }
        },
    )
}
