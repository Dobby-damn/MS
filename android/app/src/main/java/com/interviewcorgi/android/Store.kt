package com.interviewcorgi.android

import android.content.Context
import android.security.keystore.KeyGenParameterSpec
import android.security.keystore.KeyProperties
import org.json.JSONArray
import org.json.JSONObject
import java.security.KeyStore
import javax.crypto.Cipher
import javax.crypto.KeyGenerator
import javax.crypto.SecretKey
import javax.crypto.spec.GCMParameterSpec
import android.util.Base64

data class Turn(val question: String, var answer: String = "", var status: String = "生成中", val at: Long = System.currentTimeMillis())

class Store(context: Context) {
    private val prefs = context.getSharedPreferences("settings", Context.MODE_PRIVATE)
    private val alias = "interview-corgi-api-key"
    var speechUrl: String
        get() = prefs.getString("speechUrl", "https://dashscope.aliyuncs.com") ?: ""
        set(v) = prefs.edit().putString("speechUrl", v.trim()).apply()
    var speechModel: String
        get() = prefs.getString("speechModel", "qwen-audio-3.0-asr-flash-streaming") ?: ""
        set(v) = prefs.edit().putString("speechModel", v.trim()).apply()
    var answerUrl: String
        get() = prefs.getString("answerUrl", "https://dashscope.aliyuncs.com/compatible-mode/v1") ?: ""
        set(v) = prefs.edit().putString("answerUrl", v.trim()).apply()
    var answerModel: String
        get() = prefs.getString("answerModel", "qwen3.8-max-0902") ?: ""
        set(v) = prefs.edit().putString("answerModel", v.trim()).apply()
    var rules: String
        get() = prefs.getString("rules", "根据真实资料回答问题，先给结论，再给依据。不要编造个人经历。") ?: ""
        set(v) = prefs.edit().putString("rules", v).apply()
    var material: String
        get() = prefs.getString("material", "") ?: ""
        set(v) = prefs.edit().putString("material", v).apply()
    var widthDp: Int
        get() = prefs.getInt("width", 320)
        set(v) = prefs.edit().putInt("width", v.coerceIn(220, 600)).apply()
    var heightDp: Int
        get() = prefs.getInt("height", 400)
        set(v) = prefs.edit().putInt("height", v.coerceIn(180, 800)).apply()
    var passThrough: Boolean
        get() = prefs.getBoolean("passThrough", true)
        set(v) = prefs.edit().putBoolean("passThrough", v).apply()
    var lastError: String
        get() = prefs.getString("lastError", "") ?: ""
        set(v) = prefs.edit().putString("lastError", v.take(500)).apply()
    private fun key(): SecretKey {
        val ks = KeyStore.getInstance("AndroidKeyStore").apply { load(null) }
        (ks.getKey(alias, null) as? SecretKey)?.let { return it }
        return KeyGenerator.getInstance(KeyProperties.KEY_ALGORITHM_AES, "AndroidKeyStore").run {
            init(KeyGenParameterSpec.Builder(alias, KeyProperties.PURPOSE_ENCRYPT or KeyProperties.PURPOSE_DECRYPT)
                .setBlockModes(KeyProperties.BLOCK_MODE_GCM).setEncryptionPaddings(KeyProperties.ENCRYPTION_PADDING_NONE).build())
            generateKey()
        }
    }
    var apiKey: String
        get() {
            val raw = prefs.getString("key", "") ?: ""
            if (raw.isEmpty()) return ""
            return try {
                val bytes = Base64.decode(raw, Base64.NO_WRAP)
                Cipher.getInstance("AES/GCM/NoPadding").run {
                    init(Cipher.DECRYPT_MODE, key(), GCMParameterSpec(128, bytes.copyOfRange(0, 12)))
                    String(doFinal(bytes.copyOfRange(12, bytes.size)), Charsets.UTF_8)
                }
            } catch (_: Exception) { "" }
        }
        set(v) {
            if (v.isBlank()) return
            val cipher = Cipher.getInstance("AES/GCM/NoPadding").apply { init(Cipher.ENCRYPT_MODE, key()) }
            val bytes = cipher.iv + cipher.doFinal(v.trim().toByteArray(Charsets.UTF_8))
            prefs.edit().putString("key", Base64.encodeToString(bytes, Base64.NO_WRAP)).apply()
        }
    fun turns(): MutableList<Turn> = try {
        val array = JSONArray(prefs.getString("turns", "[]"))
        MutableList(array.length()) { i ->
            val o = array.getJSONObject(i)
            Turn(o.optString("q"), o.optString("a"), o.optString("s"), o.optLong("t"))
        }
    } catch (_: Exception) { mutableListOf() }
    fun saveTurns(turns: List<Turn>) {
        val arr = JSONArray()
        turns.forEach { arr.put(JSONObject().put("q", it.question).put("a", it.answer).put("s", it.status).put("t", it.at)) }
        prefs.edit().putString("turns", arr.toString()).apply()
    }
}
