package com.zunico.invoicepos

import android.app.Application
import com.zunico.invoicepos.data.AppDatabase
import com.zunico.invoicepos.data.Repository
import com.zunico.invoicepos.data.SettingsStore
import kotlinx.coroutines.flow.MutableStateFlow

/** Manual dependency container (one database, one repository for the whole app). */
class ZunicoApp : Application() {
    lateinit var repo: Repository
        private set

    /** Products selected in the Product Library, used by the Excel Generator "Selected" scope. */
    val selectedProducts = MutableStateFlow<Set<Long>>(emptySet())

    override fun onCreate() {
        super.onCreate()
        repo = Repository(this, AppDatabase.build(this), SettingsStore(this))
    }
}
