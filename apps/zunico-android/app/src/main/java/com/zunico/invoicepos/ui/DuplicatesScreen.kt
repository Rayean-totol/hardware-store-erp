package com.zunico.invoicepos.ui

import androidx.activity.compose.rememberLauncherForActivityResult
import androidx.activity.result.contract.ActivityResultContracts
import androidx.compose.foundation.layout.Arrangement
import androidx.compose.foundation.layout.Column
import androidx.compose.foundation.layout.fillMaxSize
import androidx.compose.foundation.layout.padding
import androidx.compose.foundation.rememberScrollState
import androidx.compose.foundation.verticalScroll
import androidx.compose.material3.CircularProgressIndicator
import androidx.compose.material3.MaterialTheme
import androidx.compose.material3.Text
import androidx.compose.runtime.Composable
import androidx.compose.runtime.collectAsState
import androidx.compose.runtime.getValue
import androidx.compose.runtime.mutableStateOf
import androidx.compose.runtime.remember
import androidx.compose.runtime.rememberCoroutineScope
import androidx.compose.runtime.setValue
import androidx.compose.ui.Modifier
import androidx.compose.ui.platform.LocalContext
import androidx.compose.ui.res.stringResource
import androidx.compose.ui.unit.dp
import com.zunico.invoicepos.R
import com.zunico.invoicepos.ZunicoApp
import com.zunico.invoicepos.data.DuplicateReport
import kotlinx.coroutines.launch

@Composable
fun DuplicatesScreen(app: ZunicoApp, onBack: () -> Unit, @Suppress("UNUSED_PARAMETER") openInvoice: (Long) -> Unit) {
    val repo = app.repo
    val ctx = LocalContext.current
    val scope = rememberCoroutineScope()
    val posCount by remember { repo.db.catalog().posCount() }.collectAsState(0)
    var info by remember { mutableStateOf<String?>(null) }
    var report by remember { mutableStateOf<DuplicateReport?>(null) }
    var busy by remember { mutableStateOf(false) }
    val picker = rememberLauncherForActivityResult(ActivityResultContracts.OpenDocument()) { uri ->
        if (uri != null) {
            busy = true
            scope.launch {
                info = try {
                    val r = repo.importPosList(uri)
                    ctx.getString(R.string.dup_import_result, r.count, r.categories, r.columns)
                } catch (e: Exception) { ctx.getString(R.string.dup_bad_file, errorMessage(ctx, e)) }
                busy = false
            }
        }
    }
    AppScaffold(stringResource(R.string.dup_title), onBack) { pad ->
        Column(Modifier.fillMaxSize().padding(pad).verticalScroll(rememberScrollState()).padding(12.dp), verticalArrangement = Arrangement.spacedBy(10.dp)) {
            SectionCard {
                Text(stringResource(R.string.dup_pos_count, posCount))
                Text(stringResource(R.string.dup_replace_note), style = MaterialTheme.typography.bodySmall)
                BigButton(stringResource(R.string.dup_import_pos), {
                    picker.launch(arrayOf("application/vnd.openxmlformats-officedocument.spreadsheetml.sheet", "text/csv", "text/comma-separated-values", "application/vnd.ms-excel", "*/*"))
                }, outlined = true)
                info?.let { Text(it) }
            }
            BigButton(stringResource(R.string.dup_run), {
                busy = true
                scope.launch { report = repo.duplicateReport(); busy = false }
            }, enabled = !busy)
            if (busy) CircularProgressIndicator()
            report?.let { r ->
                if (r.barcodeConflicts.isEmpty() && r.codeConflicts.isEmpty() && r.nameMatches.isEmpty() && r.invoiceDuplicates.isEmpty())
                    Text("✔ " + stringResource(R.string.dup_none), color = MaterialTheme.colorScheme.primary)
                Group(stringResource(R.string.dup_barcode_conflicts), r.barcodeConflicts)
                Group(stringResource(R.string.dup_code_conflicts), r.codeConflicts)
                Group(stringResource(R.string.dup_name_matches), r.nameMatches)
                Group(stringResource(R.string.dup_invoice_dupes), r.invoiceDuplicates)
            }
        }
    }
}

@Composable
private fun Group(title: String, items: List<String>) {
    if (items.isEmpty()) return
    SectionCard("$title (${items.size})") { items.take(300).forEach { Text("• $it", style = MaterialTheme.typography.bodyMedium) } }
}
