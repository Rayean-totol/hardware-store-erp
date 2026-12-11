package com.zunico.invoicepos.ui

import androidx.compose.foundation.layout.Arrangement
import androidx.compose.foundation.layout.Box
import androidx.compose.foundation.layout.Column
import androidx.compose.foundation.layout.ColumnScope
import androidx.compose.foundation.layout.PaddingValues
import androidx.compose.foundation.layout.Row
import androidx.compose.foundation.layout.fillMaxWidth
import androidx.compose.foundation.layout.heightIn
import androidx.compose.foundation.layout.padding
import androidx.compose.foundation.text.KeyboardOptions
import androidx.compose.material.icons.Icons
import androidx.compose.material.icons.automirrored.filled.ArrowBack
import androidx.compose.material.icons.filled.ArrowDropDown
import androidx.compose.material3.AlertDialog
import androidx.compose.material3.AssistChip
import androidx.compose.material3.AssistChipDefaults
import androidx.compose.material3.Button
import androidx.compose.material3.Card
import androidx.compose.material3.CardDefaults
import androidx.compose.material3.DropdownMenu
import androidx.compose.material3.DropdownMenuItem
import androidx.compose.material3.ExperimentalMaterial3Api
import androidx.compose.material3.Icon
import androidx.compose.material3.IconButton
import androidx.compose.material3.MaterialTheme
import androidx.compose.material3.OutlinedButton
import androidx.compose.material3.OutlinedTextField
import androidx.compose.material3.Scaffold
import androidx.compose.material3.SnackbarHost
import androidx.compose.material3.SnackbarHostState
import androidx.compose.material3.Text
import androidx.compose.material3.TextButton
import androidx.compose.material3.TopAppBar
import androidx.compose.material3.TopAppBarDefaults
import androidx.compose.runtime.Composable
import androidx.compose.runtime.LaunchedEffect
import androidx.compose.runtime.getValue
import androidx.compose.runtime.mutableStateOf
import androidx.compose.runtime.remember
import androidx.compose.runtime.setValue
import androidx.compose.ui.Modifier
import androidx.compose.ui.graphics.Color
import androidx.compose.ui.platform.LocalContext
import androidx.compose.ui.res.stringResource
import androidx.compose.ui.text.font.FontWeight
import androidx.compose.ui.text.input.KeyboardType
import androidx.compose.ui.unit.dp
import com.zunico.invoicepos.R
import com.zunico.invoicepos.ai.AiException
import com.zunico.invoicepos.data.RecordStatus
import com.zunico.invoicepos.data.ValidationException
import com.zunico.invoicepos.domain.Money

@OptIn(ExperimentalMaterial3Api::class)
@Composable
fun AppScaffold(
    title: String,
    onBack: (() -> Unit)?,
    snackbar: SnackbarHostState? = null,
    actions: @Composable () -> Unit = {},
    bottomBar: @Composable () -> Unit = {},
    content: @Composable (PaddingValues) -> Unit,
) {
    Scaffold(
        topBar = {
            TopAppBar(
                title = { Text(title, maxLines = 1) },
                navigationIcon = {
                    if (onBack != null) IconButton(onClick = onBack) {
                        Icon(Icons.AutoMirrored.Filled.ArrowBack, contentDescription = stringResource(R.string.back))
                    }
                },
                actions = { actions() },
                colors = TopAppBarDefaults.topAppBarColors(
                    containerColor = MaterialTheme.colorScheme.primary,
                    titleContentColor = MaterialTheme.colorScheme.onPrimary,
                    navigationIconContentColor = MaterialTheme.colorScheme.onPrimary,
                    actionIconContentColor = MaterialTheme.colorScheme.onPrimary,
                ),
            )
        },
        snackbarHost = { snackbar?.let { SnackbarHost(it) } },
        bottomBar = bottomBar,
        content = content,
    )
}

@Composable
fun statusLabel(s: RecordStatus): String = stringResource(
    when (s) {
        RecordStatus.DRAFT -> R.string.status_draft
        RecordStatus.READY -> R.string.status_ready
        RecordStatus.EXPORTED -> R.string.status_exported
        RecordStatus.IMPORTED_CONFIRMED -> R.string.status_imported
        RecordStatus.FAILED -> R.string.status_failed
        RecordStatus.HOLD -> R.string.status_hold
    },
)

fun statusColor(s: RecordStatus): Color = when (s) {
    RecordStatus.DRAFT -> Color(0xFF757575)
    RecordStatus.READY -> Color(0xFF1565C0)
    RecordStatus.EXPORTED -> Color(0xFF6A1B9A)
    RecordStatus.IMPORTED_CONFIRMED -> Color(0xFF2E7D32)
    RecordStatus.FAILED -> Color(0xFFC62828)
    RecordStatus.HOLD -> Color(0xFFEF6C00)
}

@Composable
fun StatusChip(s: RecordStatus) {
    AssistChip(
        onClick = {}, label = { Text(statusLabel(s)) },
        colors = AssistChipDefaults.assistChipColors(labelColor = statusColor(s)),
    )
}

/** Localized message for any error thrown by the repository or AI client. */
@Composable
fun errorText(e: Throwable): String {
    val ctx = LocalContext.current
    return errorMessage(ctx, e)
}

fun errorMessage(ctx: android.content.Context, e: Throwable): String = when (e) {
    is AiException -> when (e.kind) {
        AiException.Kind.NO_KEY -> ctx.getString(R.string.err_no_key)
        AiException.Kind.AUTH -> ctx.getString(R.string.err_auth)
        AiException.Kind.RATE_LIMIT -> ctx.getString(R.string.err_rate)
        AiException.Kind.NETWORK -> ctx.getString(R.string.err_network)
        AiException.Kind.REFUSED -> ctx.getString(R.string.err_refused)
        AiException.Kind.TRUNCATED -> ctx.getString(R.string.err_truncated)
        AiException.Kind.BAD_REPLY -> ctx.getString(R.string.err_bad_reply)
        AiException.Kind.SERVER -> ctx.getString(R.string.err_server, e.message ?: "")
        AiException.Kind.BAD_SCHEMA -> ctx.getString(R.string.err_bad_schema) + "\n" + (e.message ?: "")
    }
    is ValidationException -> {
        val id = ctx.resources.getIdentifier(e.code, "string", ctx.packageName)
        if (id == 0) e.code else if (e.arg != null) ctx.getString(id, e.arg) else ctx.getString(id)
    }
    else -> ctx.getString(R.string.err_generic, e.message ?: e.javaClass.simpleName)
}

/** Title for a validator issue code stored as "CODE: detail". */
@Composable
fun issueTitle(code: String): String {
    val ctx = LocalContext.current
    val id = ctx.resources.getIdentifier("issue_$code", "string", ctx.packageName)
    return if (id == 0) code else stringResource(id)
}

@Composable
fun IssueList(text: String?) {
    if (text.isNullOrBlank()) return
    Column(verticalArrangement = Arrangement.spacedBy(4.dp)) {
        text.lines().filter { it.isNotBlank() }.forEach { line ->
            val code = line.substringBefore(':')
            val detail = line.substringAfter(':', "").trim()
            val title = if (code == "DUPLICATE") stringResource(R.string.inv_duplicate_warning, detail) else issueTitle(code)
            Text("⚠ $title" + if (code != "DUPLICATE" && detail.isNotEmpty()) " — $detail" else "",
                color = MaterialTheme.colorScheme.error, style = MaterialTheme.typography.bodyMedium)
        }
    }
}

@Composable
fun SectionCard(title: String? = null, modifier: Modifier = Modifier, content: @Composable ColumnScope.() -> Unit) {
    Card(modifier.fillMaxWidth(), colors = CardDefaults.cardColors(containerColor = MaterialTheme.colorScheme.surfaceVariant.copy(alpha = 0.5f))) {
        Column(Modifier.padding(14.dp), verticalArrangement = Arrangement.spacedBy(8.dp)) {
            if (title != null) Text(title, style = MaterialTheme.typography.titleMedium, fontWeight = FontWeight.SemiBold)
            content()
        }
    }
}

@Composable
fun Field(label: String, value: String?, onChange: (String) -> Unit, modifier: Modifier = Modifier, numeric: Boolean = false, enabled: Boolean = true, supporting: String? = null, singleLine: Boolean = true) {
    OutlinedTextField(
        value = value ?: "", onValueChange = onChange, label = { Text(label) }, modifier = modifier.fillMaxWidth(),
        singleLine = singleLine, enabled = enabled,
        keyboardOptions = if (numeric) KeyboardOptions(keyboardType = KeyboardType.Decimal) else KeyboardOptions.Default,
        supportingText = supporting?.let { { Text(it) } },
    )
}

/** Numeric text field that keeps the typed text and reports a parsed Double? (null when empty/invalid). */
@Composable
fun NumberField(label: String, value: Double?, onChange: (Double?) -> Unit, modifier: Modifier = Modifier, supporting: String? = null) {
    var text by remember(value == null) { mutableStateOf(value?.let { Money.format(it).removeSuffix(".00") } ?: "") }
    LaunchedEffect(value) {
        if (Money.parse(text) != value) text = value?.let { Money.format(it).removeSuffix(".00") } ?: ""
    }
    OutlinedTextField(
        value = text,
        onValueChange = { text = it; onChange(Money.parse(it)) },
        label = { Text(label) }, singleLine = true, modifier = modifier.fillMaxWidth(),
        keyboardOptions = KeyboardOptions(keyboardType = KeyboardType.Decimal),
        isError = text.isNotBlank() && Money.parse(text) == null,
        supportingText = supporting?.let { { Text(it) } },
    )
}

@Composable
fun <T> Dropdown(label: String, options: List<T>, selected: T?, display: @Composable (T) -> String, onSelect: (T) -> Unit, modifier: Modifier = Modifier) {
    var open by remember { mutableStateOf(false) }
    Box(modifier.fillMaxWidth()) {
        OutlinedButton(onClick = { open = true }, modifier = Modifier.fillMaxWidth().heightIn(min = 52.dp)) {
            Column(Modifier.weight(1f)) {
                Text(label, style = MaterialTheme.typography.labelSmall)
                Text(selected?.let { display(it) } ?: stringResource(R.string.not_set), maxLines = 1)
            }
            Icon(Icons.Default.ArrowDropDown, null)
        }
        DropdownMenu(expanded = open, onDismissRequest = { open = false }) {
            options.forEach { o -> DropdownMenuItem(text = { Text(display(o)) }, onClick = { open = false; onSelect(o) }) }
        }
    }
}

@Composable
fun ConfirmDialog(text: String, onConfirm: () -> Unit, onDismiss: () -> Unit) {
    AlertDialog(
        onDismissRequest = onDismiss, text = { Text(text) },
        confirmButton = { Button(onClick = { onDismiss(); onConfirm() }) { Text(stringResource(R.string.ok)) } },
        dismissButton = { TextButton(onClick = onDismiss) { Text(stringResource(R.string.cancel)) } },
    )
}

@Composable
fun BigButton(text: String, onClick: () -> Unit, modifier: Modifier = Modifier, enabled: Boolean = true, outlined: Boolean = false) {
    val m = modifier.fillMaxWidth().heightIn(min = 54.dp)
    if (outlined) OutlinedButton(onClick = onClick, modifier = m, enabled = enabled) { Text(text) }
    else Button(onClick = onClick, modifier = m, enabled = enabled) { Text(text) }
}

@Composable
fun LabelValue(label: String, value: String?) {
    Row(Modifier.fillMaxWidth(), horizontalArrangement = Arrangement.SpaceBetween) {
        Text(label, style = MaterialTheme.typography.bodyMedium, color = MaterialTheme.colorScheme.onSurfaceVariant)
        Text(value ?: "—", style = MaterialTheme.typography.bodyMedium, fontWeight = FontWeight.Medium)
    }
}
