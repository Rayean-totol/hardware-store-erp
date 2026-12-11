package com.zunico.invoicepos.data

import android.content.Context
import android.security.keystore.KeyGenParameterSpec
import android.security.keystore.KeyProperties
import android.util.Base64
import com.zunico.invoicepos.excel.ExportOptions
import com.zunico.invoicepos.excel.MrpMode
import kotlinx.coroutines.flow.MutableStateFlow
import kotlinx.coroutines.flow.StateFlow
import java.security.KeyStore
import javax.crypto.Cipher
import javax.crypto.KeyGenerator
import javax.crypto.SecretKey
import javax.crypto.spec.GCMParameterSpec

data class AppSettings(
    val model: String = DEFAULT_MODEL,
    val defaultVat: Double = 15.0,
    val defaultUnit: String = "PC",
    val defaultManufacturer: String = "<NONE>",
    val itemCodePrefix: String = "ZN",
    val itemCodeDigits: Int = 6,
    val barcodePrefix: String = "20",
    val defaultMarkup: Double = 30.0,
    val roundStep: Double = 0.25,
    val mrpMode: MrpMode = MrpMode.SAME_AS_SRATE,
    val saleIncludesVat: Boolean = false,
    /** v1.2: create/link products automatically after AI reading. */
    val autoPrepare: Boolean = true,
    /** v1.2: give new products without a printed barcode an in-store barcode automatically. */
    val autoBarcode: Boolean = false,
    /** v1.2: category for new products (as named in the POS); blank = none. */
    val defaultCategory: String = "",
    /** v1.2: write an empty SRATE/MRP cell instead of 0 when no selling price is set. */
    val blankSaleWhenMissing: Boolean = false,
    /** v1.2: sheet name and 16 header texts confirmed from the user's real POS file (null = built-in). */
    val templateSheet: String? = null,
    val templateHeaders: List<String?>? = null,
) {
    fun exportOptions() = ExportOptions(mrpMode, saleIncludesVat, defaultUnit, defaultManufacturer, blankSaleWhenMissing,
        templateSheet ?: "Sheet1", templateHeaders)

    companion object {
        const val DEFAULT_MODEL = "claude-opus-5-5"
        val MODELS = listOf("claude-opus-5-5", "claude-sonnet-5-5", "claude-fable-5-2")
    }
}

/** Plain settings in SharedPreferences; the API key encrypted with an Android Keystore AES-GCM key. */
class SettingsStore(context: Context) {
    private val prefs = context.getSharedPreferences("settings", Context.MODE_PRIVATE)
    private val secure = context.getSharedPreferences("secure", Context.MODE_PRIVATE)

    private val _settings = MutableStateFlow(load())
    val settings: StateFlow<AppSettings> = _settings

    private val _hasKey = MutableStateFlow(secure.contains(KEY_CIPHER))
    val hasKey: StateFlow<Boolean> = _hasKey

    private fun load() = AppSettings(
        model = prefs.getString("model", AppSettings.DEFAULT_MODEL)!!,
        defaultVat = prefs.getFloat("vat", 15f).toDouble(),
        defaultUnit = prefs.getString("unit", "PC")!!,
        defaultManufacturer = prefs.getString("manufacturer", "<NONE>")!!,
        itemCodePrefix = prefs.getString("codePrefix", "ZN")!!,
        itemCodeDigits = prefs.getInt("codeDigits", 6),
        barcodePrefix = prefs.getString("barcodePrefix", "20")!!,
        defaultMarkup = prefs.getFloat("markup", 30f).toDouble(),
        roundStep = prefs.getFloat("round", 0.25f).toDouble(),
        mrpMode = runCatching { MrpMode.valueOf(prefs.getString("mrp", MrpMode.SAME_AS_SRATE.name)!!) }.getOrDefault(MrpMode.SAME_AS_SRATE),
        saleIncludesVat = prefs.getBoolean("saleInclVat", false),
        autoPrepare = prefs.getBoolean("autoPrepare", true),
        autoBarcode = prefs.getBoolean("autoBarcode", false),
        defaultCategory = prefs.getString("defaultCategory", "")!!,
        blankSaleWhenMissing = prefs.getBoolean("blankSale", false),
        templateSheet = prefs.getString("templateSheet", null),
        templateHeaders = prefs.getString("templateHeaders", null)?.let { raw ->
            runCatching {
                val a = org.json.JSONArray(raw)
                (0 until a.length()).map { if (a.isNull(it)) null else a.getString(it) }
            }.getOrNull()?.takeIf { it.size == 16 }
        },
    )

    fun update(s: AppSettings) {
        prefs.edit()
            .putString("model", s.model).putFloat("vat", s.defaultVat.toFloat()).putString("unit", s.defaultUnit)
            .putString("manufacturer", s.defaultManufacturer).putString("codePrefix", s.itemCodePrefix)
            .putInt("codeDigits", s.itemCodeDigits.coerceIn(3, 12)).putString("barcodePrefix", s.barcodePrefix)
            .putFloat("markup", s.defaultMarkup.toFloat()).putFloat("round", s.roundStep.toFloat())
            .putString("mrp", s.mrpMode.name).putBoolean("saleInclVat", s.saleIncludesVat)
            .putBoolean("autoPrepare", s.autoPrepare).putBoolean("autoBarcode", s.autoBarcode)
            .putString("defaultCategory", s.defaultCategory.trim()).putBoolean("blankSale", s.blankSaleWhenMissing)
            .putString("templateSheet", s.templateSheet)
            .putString("templateHeaders", s.templateHeaders?.let { h -> org.json.JSONArray().also { a -> h.forEach { a.put(it ?: org.json.JSONObject.NULL) } }.toString() })
            .apply()
        _settings.value = load()
    }

    // ---- API key ----
    private fun secretKey(): SecretKey {
        val ks = KeyStore.getInstance("AndroidKeyStore").apply { load(null) }
        (ks.getKey(ALIAS, null) as? SecretKey)?.let { return it }
        val gen = KeyGenerator.getInstance(KeyProperties.KEY_ALGORITHM_AES, "AndroidKeyStore")
        gen.init(
            KeyGenParameterSpec.Builder(ALIAS, KeyProperties.PURPOSE_ENCRYPT or KeyProperties.PURPOSE_DECRYPT)
                .setBlockModes(KeyProperties.BLOCK_MODE_GCM)
                .setEncryptionPaddings(KeyProperties.ENCRYPTION_PADDING_NONE)
                .setKeySize(256).build(),
        )
        return gen.generateKey()
    }

    fun saveApiKey(key: String) {
        val c = Cipher.getInstance("AES/GCM/NoPadding")
        c.init(Cipher.ENCRYPT_MODE, secretKey())
        val enc = c.doFinal(key.trim().toByteArray(Charsets.UTF_8))
        secure.edit()
            .putString(KEY_CIPHER, Base64.encodeToString(enc, Base64.NO_WRAP))
            .putString(KEY_IV, Base64.encodeToString(c.iv, Base64.NO_WRAP))
            .putString(KEY_HINT, key.trim().takeLast(4))
            .apply()
        _hasKey.value = true
    }

    fun apiKey(): String? {
        val data = secure.getString(KEY_CIPHER, null) ?: return null
        val iv = secure.getString(KEY_IV, null) ?: return null
        return runCatching {
            val c = Cipher.getInstance("AES/GCM/NoPadding")
            c.init(Cipher.DECRYPT_MODE, secretKey(), GCMParameterSpec(128, Base64.decode(iv, Base64.NO_WRAP)))
            String(c.doFinal(Base64.decode(data, Base64.NO_WRAP)), Charsets.UTF_8)
        }.getOrNull()
    }

    fun apiKeyHint(): String? = secure.getString(KEY_HINT, null)

    fun clearApiKey() {
        secure.edit().clear().apply()
        _hasKey.value = false
    }

    companion object {
        private const val ALIAS = "zunico_api_key"
        private const val KEY_CIPHER = "k"
        private const val KEY_IV = "iv"
        private const val KEY_HINT = "hint"
    }
}
