package com.zunico.invoicepos.ui

import androidx.compose.foundation.layout.Arrangement
import androidx.compose.foundation.layout.Column
import androidx.compose.foundation.layout.Row
import androidx.compose.foundation.rememberScrollState
import androidx.compose.foundation.verticalScroll
import androidx.compose.material3.AlertDialog
import androidx.compose.material3.Button
import androidx.compose.material3.Checkbox
import androidx.compose.material3.CircularProgressIndicator
import androidx.compose.material3.HorizontalDivider
import androidx.compose.material3.MaterialTheme
import androidx.compose.material3.RadioButton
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
import androidx.compose.ui.unit.dp
import com.zunico.invoicepos.R
import com.zunico.invoicepos.data.RecordStatus
import com.zunico.invoicepos.data.Repository
import kotlinx.coroutines.launch

val ROUND_STEPS = listOf(0.0, 0.05, 0.25, 0.5, 1.0)

private enum class PriceMode { NONE, MARKUP, FIXED }

/**
 * One dialog for bulk changes: selling price (profit % or fixed), category, unit, VAT,
 * missing item codes / barcodes. Empty fields mean "no change".
 */
@Composable
fun BulkEditDialog(repo: Repository, ids: List<Long>, cats: List<String>, onDismiss: () -> Unit, onDone: (Int) -> Unit) {
    val s by repo.settings.settings.collectAsState()
    var mode by remember { mutableStateOf(PriceMode.NONE) }
    var markup by remember { mutableStateOf<Double?>(s.defaultMarkup) }
    var sale by remember { mutableStateOf<Double?>(null) }
    var round by remember { mutableStateOf(s.roundStep) }
    var category by remember { mutableStateOf("") }
    var unit by remember { mutableStateOf("") }
    var vat by remember { mutableStateOf<Double?>(null) }
    var codes by remember { mutableStateOf(false) }
    var barcodes by remember { mutableStateOf(false) }
    var hold by remember { mutableStateOf(false) }
    var busy by remember { mutableStateOf(false) }
    var error by remember { mutableStateOf<String?>(null) }
    val scope = rememberCoroutineScope()
    val ctx = LocalContext.current
    AlertDialog(
        onDismissRequest = { if (!busy) onDismiss() },
        title = { Text(stringResource(R.string.bulk_edit) + " · " + stringResource(R.string.selected_count, ids.size)) },
        confirmButton = {
            Button(enabled = !busy, onClick = {
                busy = true
                scope.launch {
                    try {
                        val n = repo.bulkEdit(ids, Repository.BulkEdit(
                            markup = if (mode == PriceMode.MARKUP) markup else null,
                            sale = if (mode == PriceMode.FIXED) sale else null,
                            roundStep = round.takeIf { it > 0 && mode != PriceMode.NONE },
                            category = category.trim().ifEmpty { null }, unit = unit.trim().ifEmpty { null }, vat = vat,
                            generateCodes = codes, generateBarcodes = barcodes, status = if (hold) RecordStatus.HOLD else null,
                        ))
                        onDone(n)
                    } catch (e: Exception) { error = errorMessage(ctx, e) } finally { busy = false }
                }
            }) { Text(stringResource(R.string.apply)) }
        },
        dismissButton = { TextButton(onClick = onDismiss, enabled = !busy) { Text(stringResource(R.string.cancel)) } },
        text = {
            Column(Modifier.verticalScroll(rememberScrollState()), verticalArrangement = Arrangement.spacedBy(4.dp)) {
                Text(stringResource(R.string.bulk_sale_price), style = MaterialTheme.typography.titleSmall)
                Row(verticalAlignment = Alignment.CenterVertically) { RadioButton(mode == PriceMode.NONE, { mode = PriceMode.NONE }); Text(stringResource(R.string.bulk_no_change)) }
                Row(verticalAlignment = Alignment.CenterVertically) { RadioButton(mode == PriceMode.MARKUP, { mode = PriceMode.MARKUP }); Text(stringResource(R.string.prod_bulk_markup)) }
                if (mode == PriceMode.MARKUP) NumberField(stringResource(R.string.prod_markup), markup, { markup = it })
                Row(verticalAlignment = Alignment.CenterVertically) { RadioButton(mode == PriceMode.FIXED, { mode = PriceMode.FIXED }); Text(stringResource(R.string.prod_bulk_sale)) }
                if (mode == PriceMode.FIXED) NumberField(stringResource(R.string.prod_sale), sale, { sale = it })
                if (mode != PriceMode.NONE) {
                    Text(stringResource(if (s.saleIncludesVat) R.string.prod_sale_vat_incl else R.string.prod_sale_vat_excl), style = MaterialTheme.typography.bodySmall)
                    Dropdown(stringResource(R.string.prod_round), ROUND_STEPS, round, { if (it == 0.0) "0.01" else it.toString() }, { round = it })
                }
                HorizontalDivider()
                Dropdown(stringResource(R.string.prod_bulk_category), listOf("") + cats, category, { it.ifEmpty { stringResource(R.string.bulk_no_change) } }, { category = it })
                Field(stringResource(R.string.bulk_category_new), category, { category = it })
                Field(stringResource(R.string.bulk_unit), unit, { unit = it }, supporting = stringResource(R.string.bulk_blank_no_change))
                NumberField(stringResource(R.string.bulk_vat), vat, { vat = it }, supporting = stringResource(R.string.bulk_blank_no_change))
                HorizontalDivider()
                Row(verticalAlignment = Alignment.CenterVertically) { Checkbox(codes, { codes = it }); Text(stringResource(R.string.bulk_gen_codes)) }
                Row(verticalAlignment = Alignment.CenterVertically) { Checkbox(barcodes, { barcodes = it }); Text(stringResource(R.string.bulk_gen_barcodes)) }
                Row(verticalAlignment = Alignment.CenterVertically) { Checkbox(hold, { hold = it }); Text(stringResource(R.string.bulk_hold)) }
                if (busy) CircularProgressIndicator()
                error?.let { Text(it, color = MaterialTheme.colorScheme.error) }
            }
        },
    )
}
