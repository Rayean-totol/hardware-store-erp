package com.zunico.invoicepos.data

import android.content.Context
import androidx.room.Database
import androidx.room.Room
import androidx.room.RoomDatabase
import androidx.room.TypeConverters

/**
 * Version 2. Every schema change has a real, additive Migration; destructive fallback is never
 * enabled, so a missing migration fails loudly instead of wiping records.
 *
 * v1 → v2 (app 1.2): products.duplicateOk (user confirmed "not a duplicate"), default 0.
 */
@Database(
    entities = [
        SupplierEntity::class, InvoiceEntity::class, InvoiceFileEntity::class, InvoiceLineEntity::class,
        ProductEntity::class, BarcodeHistoryEntity::class, PriceHistoryEntity::class, ExportEntity::class,
        CategoryEntity::class, PosProductEntity::class, CounterEntity::class,
    ],
    version = 2,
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
        val MIGRATION_1_2 = object : androidx.room.migration.Migration(1, 2) {
            override fun migrate(db: androidx.sqlite.db.SupportSQLiteDatabase) {
                db.execSQL("ALTER TABLE products ADD COLUMN duplicateOk INTEGER NOT NULL DEFAULT 0")
            }
        }

        val MIGRATIONS = arrayOf<androidx.room.migration.Migration>(MIGRATION_1_2)

        fun build(context: Context): AppDatabase =
            Room.databaseBuilder(context, AppDatabase::class.java, "zunico.db")
                .addMigrations(*MIGRATIONS)
                .build()
    }
}
