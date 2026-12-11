package com.zunico.invoicepos

import android.app.Application
import com.zunico.invoicepos.data.AppDatabase
import com.zunico.invoicepos.data.BulkProcessor
import com.zunico.invoicepos.data.Repository
import com.zunico.invoicepos.data.SettingsStore
import kotlinx.coroutines.CoroutineScope
import kotlinx.coroutines.Dispatchers
import kotlinx.coroutines.SupervisorJob
import kotlinx.coroutines.flow.MutableStateFlow

/** Manual dependency container (one database, one repository for the whole app). */
class ZunicoApp : Application() {
    lateinit var repo: Repository
        private set
    lateinit var bulk: BulkProcessor
        private set

    /** Work that must continue when a screen is closed (bulk invoice reading). */
    val appScope = CoroutineScope(SupervisorJob() + Dispatchers.Default)

    /** Products selected in the Product Library, used by the Excel Generator "Selected" scope. */
    val selectedProducts = MutableStateFlow<Set<Long>>(emptySet())

    override fun onCreate() {
        super.onCreate()
        repo = Repository(this, AppDatabase.build(this), SettingsStore(this))
        bulk = BulkProcessor(repo, appScope)
    }
}
