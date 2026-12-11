package com.zunico.invoicepos

import android.os.Bundle
import androidx.activity.compose.setContent
import androidx.activity.enableEdgeToEdge
import androidx.appcompat.app.AppCompatActivity
import com.zunico.invoicepos.ui.AppNavigation
import com.zunico.invoicepos.ui.ZunicoTheme

class MainActivity : AppCompatActivity() {
    override fun onCreate(savedInstanceState: Bundle?) {
        super.onCreate(savedInstanceState)
        enableEdgeToEdge()
        val app = application as ZunicoApp
        setContent { ZunicoTheme { AppNavigation(app) } }
    }
}
