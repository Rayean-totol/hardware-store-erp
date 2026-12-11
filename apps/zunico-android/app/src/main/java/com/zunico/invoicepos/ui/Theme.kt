package com.zunico.invoicepos.ui

import androidx.compose.foundation.isSystemInDarkTheme
import androidx.compose.material3.MaterialTheme
import androidx.compose.material3.Typography
import androidx.compose.material3.darkColorScheme
import androidx.compose.material3.lightColorScheme
import androidx.compose.runtime.Composable
import androidx.compose.ui.graphics.Color
import androidx.compose.ui.text.TextStyle
import androidx.compose.ui.unit.sp

private val Green = Color(0xFF0B5D4B)
private val Gold = Color(0xFFFFC93C)

private val Light = lightColorScheme(
    primary = Green, onPrimary = Color.White, primaryContainer = Color(0xFFCDEDE3), onPrimaryContainer = Color(0xFF00201A),
    secondary = Color(0xFF7A5900), secondaryContainer = Color(0xFFFFE08E), tertiary = Color(0xFF3D5A80),
    error = Color(0xFFB3261E), errorContainer = Color(0xFFF9DEDC),
)
private val Dark = darkColorScheme(primary = Color(0xFF8DD5BF), secondary = Gold, primaryContainer = Color(0xFF00513F))

@Composable
fun ZunicoTheme(content: @Composable () -> Unit) {
    val base = Typography()
    MaterialTheme(
        colorScheme = if (isSystemInDarkTheme()) Dark else Light,
        typography = base.copy(bodyLarge = base.bodyLarge.copy(fontSize = 17.sp), bodyMedium = base.bodyMedium.copy(fontSize = 15.sp),
            labelLarge = TextStyle(fontSize = 16.sp)),
        content = content,
    )
}
