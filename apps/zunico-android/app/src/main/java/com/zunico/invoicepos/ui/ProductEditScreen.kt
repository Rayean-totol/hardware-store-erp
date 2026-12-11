package com.zunico.invoicepos.ui

import android.net.Uri
import androidx.activity.compose.rememberLauncherForActivityResult
import androidx.activity.result.contract.ActivityResultContracts
import androidx.compose.foundation.layout.Arrangement
import androidx.compose.foundation.layout.Column
import androidx.compose.foundation.layout.ExperimentalLayoutApi
import androidx.compose.foundation.layout.FlowRow
import androidx.compose.foundation.layout.Row
import androidx.compose.foundation.layout.fillMaxSize
import androidx.compose.foundation.layout.fillMaxWidth
import androidx.compose.foundation.layout.padding
import androidx.compose.foundation.layout.size
import androidx.compose.foundation.rememberScrollState
import androidx.compose.foundation.verticalScroll
import androidx.compose.material3.MaterialTheme
import androidx.compose.material3.OutlinedButton
import androidx.compose.material3.SnackbarHostState
import androidx.compose.material3.Text
import androidx.compose.runtime.Composable
import androidx.compose.runtime.LaunchedEffect
import androidx.compose.runtime.collectAsState
import androidx.compose.runtime.getValue
import androidx.compose.runtime.mutableStateOf
import androidx.compose.runtime.produceState
import androidx.compose.runtime.remember
import androidx.compose.runtime.rememberCoroutineScope
import androidx.compose.runtime.saveable.rememberSaveable
import androidx.compose.runtime.setValue
import androidx.compose.ui.Modifier
import androidx.compose.ui.layout.ContentScale
import androidx.compose.ui.platform.LocalContext
import androidx.compose.ui.res.stringResource
import androidx.compose.ui.unit.dp
import androidx.core.content.FileProvider
import coil.compose.AsyncImage
import com.zunico.invoicepos.R
import com.zunico.invoicepos.ZunicoApp
import com.zunico.invoicepos.data.BarcodeSource
import com.zunico.invoicepos.data.InvoiceLineEntity
import com.zunico.invoicepos.data.ProductEntity
import com.zunico.invoicepos.data.RecordStatus
import com.zunico.invoicepos.domain.Matching
import com.zunico.invoicepos.domain.Money
import com.zunico.invoicepos.domain.Pricing
import com.zunico.invoicepos.util.Files
import kotlinx.coroutines.flow.flowOf
import kotlinx.coroutines.launch
import java.io.File

@OptIn(ExperimentalLayoutApi::class)
@Composable
fun ProductEditScreen(app: ZunicoApp, id: Long, onBack: () -> Unit, go: (String) -> Unit) {
    val repo = app.repo
    val s by repo.settings.settings.collectAsState()
    val ctx = LocalContext.current
    val scope = rememberCoroutineScope()
    val snackbar = remember { SnackbarHostState() }
    var productId by rememberSaveable { mutableStateOf(id) }
    var p by remember { mutableStateOf<ProductEntity?>(null) }
    var markup by remember { mutableStateOf<Double?>(null) }
    var dupWarnings by remember { mutableStateOf<List<String>>(emptyList()) }
    val cats by remember { repo.db.catalog().categories() }.collectAsState(emptyList())
    val prices by remember(productId) { if (productId > 0) repo.db.products().priceHistory(productId) else flowOf(emptyList()) }.collectAsState(emptyList())
    val bcHistory by remember(productId) { if (productId > 0) repo.db.barcodes().forProduct(productId) else flowOf(emptyList()) }.collectAsState(emptyList())
    val invoiceLines by produceState(emptyList<InvoiceLineEntity>(), productId) { value = if (productId > 0) repo.db.invoices().linesForProduct(productId) else emptyList() }

    LaunchedEffect(productId) {
        p = if (productId > 0) repo.db.products().get(productId)
        else ProductEntity(vatPercent = s.defaultVat, unit = s.defaultUnit, manufacturer = s.defaultManufacturer)
        markup = Pricing.markupPercent(p?.purchaseRate, p?.saleRate)
    }
    // Live duplicate warning while typing (never blocks; the user decides).
    LaunchedEffect(p?.nameEn, p?.nameAr, p?.size, p?.brand, p?.barcode) {
        val cur = p ?: return@LaunchedEffect
        val c = Matching.Candidate(cur.barcode, cur.nameEn, cur.nameAr, cur.size, cur.brand)
        dupWarnings = repo.allProducts().filter { it.id != cur.id }.mapNotNull { o ->
            val r = Matching.compare(c, Matching.Candidate(o.barcode, o.nameEn, o.nameAr, o.size, o.brand))
            if (r == null || r == Matching.Reason.SAME_NAME_DIFFERENT_SIZE) null
            else "${o.itemCode ?: ""} ${Matching.displayName(o.nameEn ?: o.nameAr, o.size)} (${r.name.lowercase().replace('_', ' ')})"
        }
    }

    var cameraFile by rememberSaveable { mutableStateOf<String?>(null) }
    fun withSaved(block: suspend (Long) -> Unit) = scope.launch {
        try {
            val cur = p ?: return@launch
            val newId = repo.saveProduct(cur)
            productId = newId
            block(newId)
            p = repo.db.products().get(newId)
        } catch (e: Exception) { snackbar.showSnackbar(errorMessage(ctx, e)) }
    }
    val camera = rememberLauncherForActivityResult(ActivityResultContracts.TakePicture()) { ok ->
        val f = cameraFile?.let { File(it) }
        if (ok && f != null && f.length() > 0) withSaved { pid -> repo.savePhoto(pid, Uri.fromFile(f)) }
    }
    val gallery = rememberLauncherForActivityResult(ActivityResultContracts.GetContent()) { uri ->
        if (uri != null) withSaved { pid -> repo.savePhoto(pid, uri) }
    }

    AppScaffold(stringResource(if (productId > 0) R.string.prod_edit else R.string.prod_new), onBack, snackbar,
        bottomBar = {
            Row(Modifier.fillMaxWidth().padding(12.dp)) {
                BigButton(stringResource(R.string.save), {
                    scope.launch {
                        try {
                            val cur = p ?: return@launch
                            productId = repo.saveProduct(cur); p = repo.db.products().get(productId)
                            snackbar.showSnackbar(ctx.getString(R.string.saved))
                        } catch (e: Exception) { snackbar.showSnackbar(errorMessage(ctx, e)) }
                    }
                })
            }
        },
    ) { pad ->
        val cur = p ?: return@AppScaffold
        fun upd(f: (ProductEntity) -> ProductEntity) { p = f(cur) }
        Column(Modifier.fillMaxSize().padding(pad).verticalScroll(rememberScrollState()).padding(12.dp), verticalArrangement = Arrangement.spacedBy(10.dp)) {
            if (dupWarnings.isNotEmpty()) dupWarnings.forEach { Text("⚠ " + stringResource(R.string.prod_duplicate_found, it), color = MaterialTheme.colorScheme.error) }
            if (cur.existsInPos) Text(stringResource(R.string.prod_pos_existing), color = MaterialTheme.colorScheme.tertiary)
            Row { StatusChip(cur.status) }
            SectionCard {
                Field(stringResource(R.string.prod_name_en), cur.nameEn, { v -> upd { it.copy(nameEn = v.ifBlank { null }) } })
                Field(stringResource(R.string.prod_name_ar), cur.nameAr, { v -> upd { it.copy(nameAr = v.ifBlank { null }) } })
                Row(horizontalArrangement = Arrangement.spacedBy(8.dp)) {
                    Field(stringResource(R.string.prod_size), cur.size, { v -> upd { it.copy(size = v.ifBlank { null }) } }, Modifier.weight(1f))
                    Field(stringResource(R.string.prod_brand), cur.brand, { v -> upd { it.copy(brand = v.ifBlank { null }) } }, Modifier.weight(1f))
                }
                Dropdown(stringResource(R.string.prod_category), listOf("") + cats.map { it.name }, cur.category ?: "", { it.ifEmpty { "—" } }, { v -> upd { it.copy(category = v.ifEmpty { null }) } })
                Field(stringResource(R.string.prod_supplier_ref), cur.supplierItemRef, { v -> upd { it.copy(supplierItemRef = v.ifBlank { null }) } })
            }
            SectionCard {
                Row(horizontalArrangement = Arrangement.spacedBy(8.dp)) {
                    Field(stringResource(R.string.prod_item_code), cur.itemCode, { v -> upd { it.copy(itemCode = v.trim().ifBlank { null }) } }, Modifier.weight(1f), enabled = !cur.existsInPos)
                    OutlinedButton(onClick = { scope.launch { val c = repo.generateItemCode(); p = p?.copy(itemCode = c) } }, enabled = cur.itemCode == null && !cur.existsInPos, modifier = Modifier.weight(1f)) {
                        Text(stringResource(R.string.prod_gen_code))
                    }
                }
                Row(horizontalArrangement = Arrangement.spacedBy(8.dp)) {
                    Field(stringResource(R.string.prod_barcode), cur.barcode, { v -> upd { it.copy(barcode = v.filter { c -> !c.isWhitespace() }.ifBlank { null }, barcodeSource = BarcodeSource.MANUAL.name) } },
                        Modifier.weight(1f), numeric = true, supporting = cur.barcodeSource?.let { stringResource(R.string.prod_barcode_source, it) })
                    OutlinedButton(onClick = {
                        scope.launch { val b = repo.generateBarcode(productId.takeIf { it > 0 }); p = p?.copy(barcode = b, barcodeSource = BarcodeSource.GENERATED.name) }
                    }, enabled = cur.barcode == null, modifier = Modifier.weight(1f)) { Text(stringResource(R.string.prod_gen_barcode)) }
                }
                Row(horizontalArrangement = Arrangement.spacedBy(8.dp)) {
                    Field(stringResource(R.string.prod_unit), cur.unit, { v -> upd { it.copy(unit = v.trim().uppercase()) } }, Modifier.weight(1f))
                    NumberField(stringResource(R.string.prod_pcs_box), cur.piecesPerBox?.toDouble(), { v -> upd { it.copy(piecesPerBox = v?.toInt()?.takeIf { n -> n > 0 }) } }, Modifier.weight(1f))
                }
                Field(stringResource(R.string.prod_manufacturer), cur.manufacturer, { v -> upd { it.copy(manufacturer = v) } })
            }
            SectionCard {
                NumberField(stringResource(R.string.prod_purchase), cur.purchaseRate, { v -> upd { it.copy(purchaseRate = v) } })
                Row(horizontalArrangement = Arrangement.spacedBy(8.dp)) {
                    NumberField(stringResource(R.string.prod_markup), markup, { markup = it }, Modifier.weight(1f))
                    OutlinedButton(onClick = {
                        val pr = cur.purchaseRate; val m = markup
                        if (pr != null && m != null) {
                            var sale = Pricing.saleFromMarkup(pr, m)
                            if (s.saleIncludesVat) sale = Pricing.addVat(sale, cur.vatPercent)
                            upd { it.copy(saleRate = Pricing.roundUp(sale, s.roundStep)) }
                        }
                    }, enabled = cur.purchaseRate != null && markup != null, modifier = Modifier.weight(1f)) { Text(stringResource(R.string.prod_apply_markup)) }
                }
                NumberField(stringResource(R.string.prod_sale), cur.saleRate, { v -> upd { it.copy(saleRate = v) }; markup = Pricing.markupPercent(cur.purchaseRate, v?.let { x -> if (s.saleIncludesVat) Pricing.removeVat(x, cur.vatPercent) else x }) },
                    supporting = stringResource(if (s.saleIncludesVat) R.string.prod_sale_vat_incl else R.string.prod_sale_vat_excl))
                cur.saleRate?.let { sr ->
                    val excl = if (s.saleIncludesVat) Pricing.removeVat(sr, cur.vatPercent) else sr
                    val incl = if (s.saleIncludesVat) sr else Pricing.addVat(sr, cur.vatPercent)
                    Text(stringResource(R.string.prod_price_excl, Money.format(excl)) + "   " + stringResource(R.string.prod_price_incl, Money.format(incl)))
                    val packs = Pricing.packs(sr, cur.piecesPerBox)
                    if (packs.box != null) Text(stringResource(R.string.prod_box_prices, Money.format(packs.piece), Money.format(packs.halfBox), Money.format(packs.box)))
                    else Text(stringResource(R.string.prod_box_unknown), style = MaterialTheme.typography.bodySmall)
                }
                cur.purchaseRate?.let { pr -> Text("PRATE: " + stringResource(R.string.prod_price_excl, Money.format(pr)) + "   " + stringResource(R.string.prod_price_incl, Money.format(Pricing.addVat(pr, cur.vatPercent))), style = MaterialTheme.typography.bodySmall) }
                NumberField(stringResource(R.string.prod_mrp), cur.mrp, { v -> upd { it.copy(mrp = v) } }, supporting = stringResource(R.string.set_mrp) + ": " + stringResource(if (s.mrpMode.name == "ZERO") R.string.set_mrp_zero else R.string.set_mrp_same))
                Row(horizontalArrangement = Arrangement.spacedBy(8.dp)) {
                    NumberField(stringResource(R.string.prod_vat), cur.vatPercent, { v -> upd { it.copy(vatPercent = v ?: 0.0) } }, Modifier.weight(1f))
                    NumberField(stringResource(R.string.prod_cst), cur.cst, { v -> upd { it.copy(cst = v ?: 0.0) } }, Modifier.weight(1f))
                    NumberField(stringResource(R.string.prod_ptax), cur.ptax, { v -> upd { it.copy(ptax = v ?: 0.0) } }, Modifier.weight(1f))
                }
                NumberField(stringResource(R.string.prod_initial_qty), cur.initialQty, { v -> upd { it.copy(initialQty = v ?: 0.0) } }, supporting = stringResource(R.string.prod_initial_qty_hint))
                Dropdown(stringResource(R.string.status), listOf(RecordStatus.DRAFT, RecordStatus.READY, RecordStatus.HOLD, RecordStatus.FAILED) +
                    (if (cur.status == RecordStatus.EXPORTED || cur.status == RecordStatus.IMPORTED_CONFIRMED) listOf(RecordStatus.EXPORTED, RecordStatus.IMPORTED_CONFIRMED) else emptyList()),
                    cur.status, { statusLabel(it) }, { v -> upd { it.copy(status = v) } })
            }
            SectionCard(stringResource(R.string.prod_photo)) {
                cur.photoPath?.let { AsyncImage(File(it), null, Modifier.size(180.dp), contentScale = ContentScale.Fit) }
                FlowRow(horizontalArrangement = Arrangement.spacedBy(8.dp)) {
                    OutlinedButton(onClick = {
                        val f = File(File(ctx.cacheDir, "camera").apply { mkdirs() }, "prod_${System.currentTimeMillis()}.jpg")
                        cameraFile = f.absolutePath
                        runCatching { camera.launch(FileProvider.getUriForFile(ctx, Files.authority(ctx), f)) }
                    }) { Text(stringResource(R.string.prod_photo_camera)) }
                    OutlinedButton(onClick = { gallery.launch("image/*") }) { Text(stringResource(R.string.prod_photo_gallery)) }
                    if (cur.photoPath != null) OutlinedButton(onClick = { scope.launch { repo.removePhoto(productId); p = repo.db.products().get(productId) } }) { Text(stringResource(R.string.prod_photo_remove)) }
                }
            }
            if (prices.isNotEmpty()) SectionCard(stringResource(R.string.prod_price_history)) {
                prices.forEach { h -> Text("${fmtDate(h.createdAt)} · ${h.kind} · ${Money.format(h.oldValue)} → ${Money.format(h.newValue)} · ${h.source}", style = MaterialTheme.typography.bodySmall) }
            }
            if (bcHistory.isNotEmpty()) SectionCard(stringResource(R.string.prod_barcode_history)) {
                bcHistory.forEach { h -> Text("${h.barcode} · ${h.source} · ${fmtDate(h.createdAt)}", style = MaterialTheme.typography.bodySmall) }
            }
            if (invoiceLines.isNotEmpty()) SectionCard(stringResource(R.string.prod_invoice_history)) {
                invoiceLines.forEach { l ->
                    OutlinedButton(onClick = { go(Routes.invoice(l.invoiceId)) }, modifier = Modifier.fillMaxWidth()) {
                        Text("#${l.invoiceId} · ${stringResource(R.string.inv_line_qty)} ${l.quantity ?: "?"} ${l.unit ?: ""} × ${Money.format(l.unitPrice)}")
                    }
                }
            }
        }
    }
}
