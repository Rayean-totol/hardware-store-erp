package com.zunico.invoicepos.data

import android.content.Context
import androidx.room.Database
import androidx.room.Room
import androidx.room.RoomDatabase
import androidx.room.TypeConverters

/**
 * Version 1. Future schema changes must add a real Migration; destructive fallback is never
 * enabled, so a missing migration fails loudly instead of wiping records.
 */
@Database(
    entities = [
        SupplierEntity::class, InvoiceEntity::class, InvoiceFileEntity::class, InvoiceLineEntity::class,
        ProductEntity::class, BarcodeHistoryEntity::class, PriceHistoryEntity::class, ExportEntity::class,
        CategoryEntity::class, PosProductEntity::class, CounterEntity::class,
    ],
    version = 1,
    exportSchema = true,
)
@TypeConverters(Converters::class)
abstract class AppDatabase : RoomDatabase() {
    abstract fun suppliers(): SupplierDao
    abstract fun invoices(): InvoiceDao
    abstract fun products(): ProductDao
    abstract fun barcodes(): BarcodeDao
    abstract fun exports(): ExportDao
    abstract fun catalog(): CatalogDao

    companion object {
        val MIGRATIONS = arrayOf<androidx.room.migration.Migration>()

        fun build(context: Context): AppDatabase =
            Room.databaseBuilder(context, AppDatabase::class.java, "zunico.db")
                .addMigrations(*MIGRATIONS)
                .build()
    }
}
