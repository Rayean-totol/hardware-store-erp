package com.zunico.invoicepos.ui

import androidx.appcompat.app.AppCompatDelegate
import androidx.compose.foundation.layout.Arrangement
import androidx.compose.foundation.layout.Column
import androidx.compose.foundation.layout.ExperimentalLayoutApi
import androidx.compose.foundation.layout.FlowRow
import androidx.compose.foundation.layout.Row
import androidx.compose.foundation.layout.fillMaxSize
import androidx.compose.foundation.layout.padding
import androidx.compose.foundation.rememberScrollState
import androidx.compose.foundation.verticalScroll
import androidx.compose.material3.AssistChip
import androidx.compose.material3.Button
import androidx.compose.material3.FilterChip
import androidx.compose.material3.MaterialTheme
import androidx.compose.material3.OutlinedButton
import androidx.compose.material3.OutlinedTextField
import androidx.compose.material3.SnackbarHostState
import androidx.compose.material3.Switch
import androidx.compose.material3.Text
import androidx.compose.runtime.Composable
import androidx.compose.ui.text.font.FontWeight
import androidx.compose.material3.HorizontalDivider
import androidx.compose.material3.TextButton
import androidx.compose.material3.AlertDialog
import com.zunico.invoicepos.excel.TemplateCheck
import androidx.activity.result.contract.ActivityResultContracts
import androidx.activity.compose.rememberLauncherForActivityResult
import androidx.compose.runtime.LaunchedEffect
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
import androidx.compose.ui.text.input.PasswordVisualTransformation
import androidx.compose.ui.unit.dp
import androidx.core.os.LocaleListCompat
import com.zunico.invoicepos.BuildConfig
import com.zunico.invoicepos.R
import com.zunico.invoicepos.ZunicoApp
import com.zunico.invoicepos.ai.ClaudeInvoiceExtractor
import com.zunico.invoicepos.data.CategoryEntity
import com.zunico.invoicepos.excel.MrpMode
import kotlinx.coroutines.Dispatchers
import kotlinx.coroutines.launch
import kotlinx.coroutines.withContext

@OptIn(ExperimentalLayoutApi::class)
@Composable
fun SettingsScreen(app: ZunicoApp, onBack: () -> Unit) {
    val store = app.repo.settings
    val saved by store.settings.collectAsState()
    val hasKey by store.hasKey.collectAsState()
    var s by remember(saved) { mutableStateOf(saved) }
    var key by remember { mutableStateOf("") }
    var nextCode by remember { mutableStateOf<Double?>(null) }
    var nextBarcode by remember { mutableStateOf<Double?>(null) }
    var newCat by remember { mutableStateOf("") }
    var testing by remember { mutableStateOf(false) }
    val cats by remember { app.repo.db.catalog().categories() }.collectAsState(emptyList())
    val scope = rememberCoroutineScope()
    val snackbar = remember { SnackbarHostState() }
    val ctx = LocalContext.current

    LaunchedEffect(Unit) { val (c, b) = app.repo.nextCounters(); nextCode = c.toDouble(); nextBarcode = b.toDouble() }
    var report by remember { mutableStateOf<TemplateCheck.Report?>(null) }
    val templatePicker = rememberLauncherForActivityResult(ActivityResultContracts.OpenDocument()) { uri ->
        if (uri != null) scope.launch {
            try { report = app.repo.checkTemplate(uri) } catch (e: Exception) { snackbar.showSnackbar(errorMessage(ctx, e)) }
        }
    }

    AppScaffold(stringResource(R.string.set_title), onBack, snackbar) { pad ->
        Column(Modifier.fillMaxSize().padding(pad).verticalScroll(rememberScrollState()).padding(12.dp), verticalArrangement = Arrangement.spacedBy(12.dp)) {
            SectionCard(stringResource(R.string.set_language)) {
                val current = AppCompatDelegate.getApplicationLocales().toLanguageTags()
                FlowRow(horizontalArrangement = Arrangement.spacedBy(8.dp)) {
                    listOf("" to stringResource(R.string.set_lang_system), "en" to "English", "ar" to "العربية", "bn" to "বাংলা").forEach { (tag, label) ->
                        FilterChip(current == tag || (tag.isNotEmpty() && current.startsWith(tag)), {
                            AppCompatDelegate.setApplicationLocales(if (tag.isEmpty()) LocaleListCompat.getEmptyLocaleList() else LocaleListCompat.forLanguageTags(tag))
                        }, { Text(label) })
                    }
                }
            }
            SectionCard(stringResource(R.string.set_api_key)) {
                if (hasKey) Text(stringResource(R.string.set_api_key_set, store.apiKeyHint() ?: "****"), color = MaterialTheme.colorScheme.primary)
                OutlinedTextField(key, { key = it.trim() }, label = { Text(stringResource(R.string.set_api_key)) }, singleLine = true,
                    visualTransformation = PasswordVisualTransformation(), modifier = Modifier.padding(0.dp))
                Text(stringResource(R.string.set_api_key_hint), style = MaterialTheme.typography.bodySmall)
                Text(stringResource(R.string.set_get_key), style = MaterialTheme.typography.bodySmall)
                Text(stringResource(R.string.set_privacy), style = MaterialTheme.typography.bodySmall)
                FlowRow(horizontalArrangement = Arrangement.spacedBy(8.dp)) {
                    Button(onClick = { store.saveApiKey(key); key = ""; scope.launch { snackbar.showSnackbar(ctx.getString(R.string.saved)) } }, enabled = key.length > 10) { Text(stringResource(R.string.save)) }
                    OutlinedButton(onClick = {
                        testing = true
                        scope.launch {
                            val msg = try {
                                val m = withContext(Dispatchers.IO) { ClaudeInvoiceExtractor(store.apiKey() ?: "", store.settings.value.model).ping() }
                                ctx.getString(R.string.set_test_ok, m)
                            } catch (e: Exception) { errorMessage(ctx, e) }
                            testing = false; snackbar.showSnackbar(msg)
                        }
                    }, enabled = hasKey && !testing) { Text(stringResource(R.string.set_test)) }
                    if (hasKey) OutlinedButton(onClick = { store.clearApiKey() }) { Text(stringResource(R.string.set_api_key_clear)) }
                }
                Dropdown(stringResource(R.string.set_model), com.zunico.invoicepos.data.AppSettings.MODELS, s.model, { it }, { s = s.copy(model = it); store.update(s) })
            }
            SectionCard(stringResource(R.string.set_defaults)) {
                NumberField(stringResource(R.string.set_vat), s.defaultVat, { s = s.copy(defaultVat = it ?: 15.0) })
                Field(stringResource(R.string.set_unit), s.defaultUnit, { s = s.copy(defaultUnit = it.trim().uppercase().ifEmpty { "PC" }) })
                Field(stringResource(R.string.set_manufacturer), s.defaultManufacturer, { s = s.copy(defaultManufacturer = it) })
                NumberField(stringResource(R.string.set_markup), s.defaultMarkup, { s = s.copy(defaultMarkup = it ?: 0.0) })
                Dropdown(stringResource(R.string.set_round), ROUND_STEPS, s.roundStep, { if (it == 0.0) "0.01" else it.toString() }, { s = s.copy(roundStep = it) })
                Dropdown(stringResource(R.string.set_mrp), MrpMode.entries, s.mrpMode, { stringResource(if (it == MrpMode.ZERO) R.string.set_mrp_zero else R.string.set_mrp_same) }, { s = s.copy(mrpMode = it) })
                Row(verticalAlignment = Alignment.CenterVertically) {
                    Text(stringResource(R.string.set_sale_vat), Modifier.weight(1f)); Switch(s.saleIncludesVat, { s = s.copy(saleIncludesVat = it) })
                }
                Row(horizontalArrangement = Arrangement.spacedBy(8.dp)) {
                    Field(stringResource(R.string.set_code_prefix), s.itemCodePrefix, { s = s.copy(itemCodePrefix = it.trim().uppercase()) }, Modifier.weight(1f))
                    NumberField(stringResource(R.string.set_code_digits), s.itemCodeDigits.toDouble(), { s = s.copy(itemCodeDigits = (it ?: 6.0).toInt().coerceIn(3, 12)) }, Modifier.weight(1f))
                }
                NumberField(stringResource(R.string.set_code_next), nextCode, { nextCode = it })
                Dropdown(stringResource(R.string.set_barcode_prefix), (20..29).map { it.toString() }, s.barcodePrefix, { it }, { s = s.copy(barcodePrefix = it) })
                NumberField(stringResource(R.string.set_barcode_next), nextBarcode, { nextBarcode = it })
                HorizontalDivider()
                Text(stringResource(R.string.set_auto_title), style = MaterialTheme.typography.titleSmall)
                Row(verticalAlignment = Alignment.CenterVertically) {
                    Text(stringResource(R.string.set_auto_prepare), Modifier.weight(1f)); Switch(s.autoPrepare, { s = s.copy(autoPrepare = it) })
                }
                Row(verticalAlignment = Alignment.CenterVertically) {
                    Text(stringResource(R.string.set_auto_barcode), Modifier.weight(1f)); Switch(s.autoBarcode, { s = s.copy(autoBarcode = it) })
                }
                Dropdown(stringResource(R.string.set_default_category), listOf("") + cats.map { it.name }, s.defaultCategory, { it.ifEmpty { "—" } }, { s = s.copy(defaultCategory = it) })
                Row(verticalAlignment = Alignment.CenterVertically) {
                    Text(stringResource(R.string.set_blank_sale), Modifier.weight(1f)); Switch(s.blankSaleWhenMissing, { s = s.copy(blankSaleWhenMissing = it) })
                }
                Text(stringResource(R.string.set_blank_sale_hint), style = MaterialTheme.typography.bodySmall)
                BigButton(stringResource(R.string.save), {
                    scope.launch {
                        try {
                            store.update(s)
                            app.repo.setCounters(nextCode?.toLong(), nextBarcode?.toLong())
                            snackbar.showSnackbar(ctx.getString(R.string.saved))
                        } catch (e: Exception) { snackbar.showSnackbar(errorMessage(ctx, e)) }
                    }
                })
            }
            SectionCard(stringResource(R.string.set_categories)) {
                FlowRow(horizontalArrangement = Arrangement.spacedBy(6.dp)) { cats.forEach { c -> AssistChip({}, { Text(c.name) }) } }
                Row(verticalAlignment = Alignment.CenterVertically, horizontalArrangement = Arrangement.spacedBy(8.dp)) {
                    Field(stringResource(R.string.set_category_name), newCat, { newCat = it }, Modifier.weight(1f))
                    Button(onClick = { val n = newCat.trim(); if (n.isNotEmpty()) scope.launch { app.repo.db.catalog().insertCategory(CategoryEntity(n)); newCat = "" } }) {
                        Text(stringResource(R.string.add))
                    }
                }
            }
            SectionCard(stringResource(R.string.tpl_title)) {
                Text(
                    if (saved.templateHeaders != null) stringResource(R.string.tpl_using_file, saved.templateSheet ?: "Sheet1")
                    else stringResource(R.string.tpl_using_builtin),
                    style = MaterialTheme.typography.bodyMedium,
                )
                Text(stringResource(R.string.tpl_hint), style = MaterialTheme.typography.bodySmall)
                FlowRow(horizontalArrangement = Arrangement.spacedBy(8.dp)) {
                    Button(onClick = { templatePicker.launch(arrayOf("application/vnd.openxmlformats-officedocument.spreadsheetml.sheet", "application/octet-stream")) }) {
                        Text(stringResource(R.string.tpl_check))
                    }
                    if (saved.templateHeaders != null) OutlinedButton(onClick = { app.repo.resetTemplate() }) { Text(stringResource(R.string.tpl_reset)) }
                }
            }
            Text(stringResource(R.string.set_about, BuildConfig.VERSION_NAME), style = MaterialTheme.typography.bodySmall)
        }
    }
    report?.let { r -> TemplateReportDialog(r, onDismiss = { report = null }, onApply = {
        app.repo.applyTemplate(r); report = null
        scope.launch { snackbar.showSnackbar(ctx.getString(R.string.tpl_applied)) }
    }) }
}

@Composable
private fun TemplateReportDialog(r: TemplateCheck.Report, onDismiss: () -> Unit, onApply: () -> Unit) {
    AlertDialog(
        onDismissRequest = onDismiss,
        title = { Text(stringResource(R.string.tpl_result_title)) },
        confirmButton = {
            if (r.compatible && !r.identical) Button(onClick = onApply) { Text(stringResource(R.string.tpl_apply)) }
            else TextButton(onClick = onDismiss) { Text(stringResource(R.string.ok)) }
        },
        dismissButton = { if (r.compatible && !r.identical) TextButton(onClick = onDismiss) { Text(stringResource(R.string.cancel)) } },
        text = {
            Column(Modifier.verticalScroll(rememberScrollState()), verticalArrangement = Arrangement.spacedBy(4.dp)) {
                Text(
                    when { r.identical -> "✔ " + stringResource(R.string.tpl_identical); r.compatible -> stringResource(R.string.tpl_compatible); else -> "⛔ " + stringResource(R.string.tpl_incompatible) },
                    color = if (r.compatible) MaterialTheme.colorScheme.primary else MaterialTheme.colorScheme.error, fontWeight = FontWeight.SemiBold,
                )
                Text(stringResource(R.string.tpl_sheet, r.sheetName ?: "?", r.dataRows))
                r.columns.forEach { c ->
                    val ok = c.status == TemplateCheck.Status.SAME
                    Text(
                        "${c.letter}: ${c.found ?: "—"}" + (if (!ok) "  (${stringResource(R.string.tpl_expected)} ${c.expected ?: "—"} · ${c.status.name.replace('_', ' ').lowercase()})" else ""),
                        color = when (c.status) {
                            TemplateCheck.Status.SAME -> MaterialTheme.colorScheme.onSurface
                            TemplateCheck.Status.DIFFERENT_TEXT -> MaterialTheme.colorScheme.tertiary
                            else -> MaterialTheme.colorScheme.error
                        },
                        style = MaterialTheme.typography.bodySmall,
                    )
                }
            }
        },
    )
}
