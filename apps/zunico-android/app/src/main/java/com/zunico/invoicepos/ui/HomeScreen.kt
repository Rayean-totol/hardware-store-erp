package com.zunico.invoicepos.ui

import androidx.compose.foundation.layout.Arrangement
import androidx.compose.foundation.layout.Column
import androidx.compose.foundation.layout.PaddingValues
import androidx.compose.foundation.layout.Spacer
import androidx.compose.foundation.layout.fillMaxSize
import androidx.compose.foundation.layout.fillMaxWidth
import androidx.compose.foundation.layout.height
import androidx.compose.foundation.layout.padding
import androidx.compose.foundation.layout.size
import androidx.compose.foundation.lazy.grid.GridCells
import androidx.compose.foundation.lazy.grid.GridItemSpan
import androidx.compose.foundation.lazy.grid.LazyVerticalGrid
import androidx.compose.foundation.lazy.grid.items
import androidx.compose.material.icons.Icons
import androidx.compose.material.icons.filled.AddBox
import androidx.compose.material.icons.filled.CloudUpload
import androidx.compose.material.icons.filled.ContentCopy
import androidx.compose.material.icons.filled.DocumentScanner
import androidx.compose.material.icons.filled.History
import androidx.compose.material.icons.filled.Inventory2
import androidx.compose.material.icons.filled.LocalShipping
import androidx.compose.material.icons.filled.ReceiptLong
import androidx.compose.material.icons.filled.Settings
import androidx.compose.material.icons.filled.ReportProblem
import androidx.compose.material.icons.filled.TableChart
import androidx.compose.material3.Card
import androidx.compose.material3.CardDefaults
import androidx.compose.material3.Icon
import androidx.compose.material3.MaterialTheme
import androidx.compose.material3.Text
import androidx.compose.runtime.Composable
import androidx.compose.runtime.collectAsState
import androidx.compose.runtime.getValue
import androidx.compose.runtime.remember
import androidx.compose.ui.Alignment
import androidx.compose.ui.Modifier
import androidx.compose.ui.graphics.vector.ImageVector
import androidx.compose.ui.res.stringResource
import androidx.compose.ui.text.font.FontWeight
import androidx.compose.ui.text.style.TextAlign
import androidx.compose.ui.unit.dp
import com.zunico.invoicepos.R
import com.zunico.invoicepos.ZunicoApp

private data class Tile(val label: Int, val icon: ImageVector, val route: String, val primary: Boolean = false)

@Composable
fun HomeScreen(app: ZunicoApp, go: (String) -> Unit) {
    val db = app.repo.db
    val productCount by remember { db.products().count() }.collectAsState(0)
    val invoiceCount by remember { db.invoices().count() }.collectAsState(0)
    val hasKey by app.repo.settings.hasKey.collectAsState()
    val bulk by app.bulk.state.collectAsState()
    val pendingRows by remember { db.invoices().pendingLines() }.collectAsState(emptyList())
    val badInvoices by remember { db.invoices().problemInvoices() }.collectAsState(emptyList())
    val tiles = listOf(
        Tile(R.string.home_scan, Icons.Default.DocumentScanner, Routes.capture("scan"), true),
        Tile(R.string.home_upload, Icons.Default.CloudUpload, Routes.capture("upload"), true),
        Tile(R.string.xl_generate_pos, Icons.Default.TableChart, Routes.excel(), true),
        Tile(R.string.missing_title, Icons.Default.ReportProblem, Routes.MISSING),
        Tile(R.string.home_products, Icons.Default.Inventory2, Routes.PRODUCTS),
        Tile(R.string.home_invoices, Icons.Default.ReceiptLong, Routes.invoices()),
        Tile(R.string.home_exports, Icons.Default.History, Routes.EXPORTS),
        Tile(R.string.home_manual, Icons.Default.AddBox, Routes.product(0)),
        Tile(R.string.home_suppliers, Icons.Default.LocalShipping, Routes.SUPPLIERS),
        Tile(R.string.home_duplicates, Icons.Default.ContentCopy, Routes.DUPLICATES),
        Tile(R.string.home_settings, Icons.Default.Settings, Routes.SETTINGS),
    )
    AppScaffold(title = stringResource(R.string.app_name), onBack = null) { pad ->
        LazyVerticalGrid(
            columns = GridCells.Fixed(2), modifier = Modifier.fillMaxSize().padding(pad),
            contentPadding = PaddingValues(14.dp), horizontalArrangement = Arrangement.spacedBy(12.dp), verticalArrangement = Arrangement.spacedBy(12.dp),
        ) {
            item(span = { GridItemSpan(2) }) {
                Column {
                    Text(stringResource(R.string.home_stats, productCount, invoiceCount), style = MaterialTheme.typography.bodyLarge)
                    if (bulk.running || bulk.finished) {
                        Spacer(Modifier.height(6.dp))
                        BulkProgressCard(bulk, go, onRetry = { app.bulk.retry(it) }, onDismiss = { app.bulk.dismiss() }, onOpen = { go(Routes.invoice(it)) })
                    }
                    val attention = pendingRows.size + badInvoices.size
                    if (attention > 0) {
                        Spacer(Modifier.height(6.dp))
                        Card(onClick = { go(Routes.MISSING) }, colors = CardDefaults.cardColors(containerColor = MaterialTheme.colorScheme.tertiaryContainer)) {
                            Text("⚠ " + stringResource(R.string.home_attention, attention), Modifier.padding(12.dp))
                        }
                    }
                    if (!hasKey) {
                        Spacer(Modifier.height(6.dp))
                        Card(onClick = { go(Routes.SETTINGS) }, colors = CardDefaults.cardColors(containerColor = MaterialTheme.colorScheme.errorContainer)) {
                            Text(stringResource(R.string.home_no_key), Modifier.padding(12.dp))
                        }
                    }
                }
            }
            items(tiles) { t ->
                Card(
                    onClick = { go(t.route) }, modifier = Modifier.fillMaxWidth().height(124.dp),
                    colors = CardDefaults.cardColors(
                        containerColor = if (t.primary) MaterialTheme.colorScheme.primary else MaterialTheme.colorScheme.primaryContainer,
                        contentColor = if (t.primary) MaterialTheme.colorScheme.onPrimary else MaterialTheme.colorScheme.onPrimaryContainer,
                    ),
                ) {
                    Column(Modifier.fillMaxSize().padding(10.dp), horizontalAlignment = Alignment.CenterHorizontally, verticalArrangement = Arrangement.Center) {
                        Icon(t.icon, null, Modifier.size(40.dp))
                        Spacer(Modifier.height(8.dp))
                        Text(stringResource(t.label), textAlign = TextAlign.Center, fontWeight = FontWeight.SemiBold, style = MaterialTheme.typography.titleSmall)
                    }
                }
            }
        }
    }
}
