package com.zunico.invoicepos.ui

import androidx.compose.runtime.Composable
import androidx.navigation.NavType
import androidx.navigation.compose.NavHost
import androidx.navigation.compose.composable
import androidx.navigation.compose.rememberNavController
import androidx.navigation.navArgument
import com.zunico.invoicepos.ZunicoApp

object Routes {
    const val HOME = "home"
    const val CAPTURE = "capture/{mode}/{invoiceId}"
    fun capture(mode: String, invoiceId: Long = 0) = "capture/$mode/$invoiceId"
    const val INVOICE = "invoice/{id}"
    fun invoice(id: Long) = "invoice/$id"
    const val INVOICES = "invoices/{supplierId}"
    fun invoices(supplierId: Long = 0) = "invoices/$supplierId"
    const val PRODUCTS = "products"
    const val PRODUCT = "product/{id}"
    fun product(id: Long) = "product/$id"
    const val SUPPLIERS = "suppliers"
    const val EXCEL = "excel/{invoiceId}"
    fun excel(invoiceId: Long = 0) = "excel/$invoiceId"
    const val EXPORTS = "exports"
    const val DUPLICATES = "duplicates"
    const val SETTINGS = "settings"
    const val MISSING = "missing"
}

@Composable
fun AppNavigation(app: ZunicoApp) {
    val nav = rememberNavController()
    val back: () -> Unit = { nav.popBackStack() }
    NavHost(nav, startDestination = Routes.HOME) {
        composable(Routes.HOME) { HomeScreen(app) { nav.navigate(it) } }
        composable(Routes.CAPTURE, listOf(navArgument("mode") { type = NavType.StringType }, navArgument("invoiceId") { type = NavType.LongType })) {
            CaptureScreen(app, it.arguments!!.getString("mode")!!, it.arguments!!.getLong("invoiceId"), back, { r -> nav.navigate(r) }) { id ->
                nav.navigate(Routes.invoice(id)) { popUpTo(Routes.HOME) }
            }
        }
        composable(Routes.INVOICE, listOf(navArgument("id") { type = NavType.LongType })) {
            InvoiceScreen(app, it.arguments!!.getLong("id"), back) { r -> nav.navigate(r) }
        }
        composable(Routes.INVOICES, listOf(navArgument("supplierId") { type = NavType.LongType })) {
            InvoiceListScreen(app, it.arguments!!.getLong("supplierId"), back) { id -> nav.navigate(Routes.invoice(id)) }
        }
        composable(Routes.PRODUCTS) { ProductListScreen(app, back) { r -> nav.navigate(r) } }
        composable(Routes.PRODUCT, listOf(navArgument("id") { type = NavType.LongType })) {
            ProductEditScreen(app, it.arguments!!.getLong("id"), back) { r -> nav.navigate(r) }
        }
        composable(Routes.SUPPLIERS) { SupplierScreen(app, back) { id -> nav.navigate(Routes.invoices(id)) } }
        composable(Routes.EXCEL, listOf(navArgument("invoiceId") { type = NavType.LongType })) {
            ExcelScreen(app, it.arguments!!.getLong("invoiceId"), back) { r -> nav.navigate(r) }
        }
        composable(Routes.EXPORTS) { ExportsScreen(app, back) }
        composable(Routes.DUPLICATES) { DuplicatesScreen(app, back) { id -> nav.navigate(Routes.invoice(id)) } }
        composable(Routes.SETTINGS) { SettingsScreen(app, back) }
        composable(Routes.MISSING) { MissingInfoScreen(app, back) { r -> nav.navigate(r) } }
    }
}
