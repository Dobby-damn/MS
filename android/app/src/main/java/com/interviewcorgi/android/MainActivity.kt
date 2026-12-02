package com.interviewcorgi.android

import android.Manifest
import android.app.Activity
import android.content.Intent
import android.content.pm.PackageManager
import android.net.Uri
import android.os.Build
import android.os.Bundle
import android.provider.Settings
import android.media.projection.MediaProjectionManager
import android.media.projection.MediaProjectionConfig
import android.view.ViewGroup
import android.widget.*

class MainActivity : Activity() {
    private lateinit var store: Store
    private lateinit var status: TextView
    private fun dp(n: Int) = (n * resources.displayMetrics.density).toInt()
    override fun onCreate(savedInstanceState: Bundle?) {
        super.onCreate(savedInstanceState)
        store = Store(this)
        val scroll = ScrollView(this)
        val root = LinearLayout(this).apply { orientation = LinearLayout.VERTICAL; setPadding(dp(20), dp(18), dp(20), dp(30)) }
        scroll.addView(root)
        setContentView(scroll)
        root.addView(TextView(this).apply { text = "面试小柯基 Android v.0"; textSize = 24f })
        root.addView(TextView(this).apply { text = "语音面试：收听手机中其他应用播放的声音，答案追加在悬浮窗。启动时需要授权系统音频采集。" })
        status = TextView(this).apply { text = store.lastError.ifBlank { "尚未开启" }; textSize = 16f }
        root.addView(status)
        fun field(label: String, value: String, lines: Int = 1): EditText {
            root.addView(TextView(this).apply { text = label; textSize = 16f; setPadding(0, dp(14), 0, 0) })
            return EditText(this).also { it.setText(value); it.minLines = lines; it.maxLines = if (lines == 1) 1 else 12; root.addView(it, ViewGroup.LayoutParams(-1, -2)) }
        }
        val speechUrl = field("语音接口地址", store.speechUrl)
        val speechModel = field("语音识别模型", store.speechModel)
        val answerUrl = field("文字接口地址", store.answerUrl)
        val answerModel = field("文字回答模型", store.answerModel)
        val key = field("API Key（留空表示沿用已保存的密钥）", "").apply { inputType = 129 }
        val rules = field("自定义回答规则", store.rules, 4)
        val material = field("面试材料", store.material, 5)
        val width = field("悬浮窗宽度（dp）", store.widthDp.toString()).apply { inputType = 2 }
        val height = field("悬浮窗高度（dp）", store.heightDp.toString()).apply { inputType = 2 }
        val save = Button(this).apply { text = "保存设置" }
        root.addView(save)
        save.setOnClickListener {
            store.speechUrl = speechUrl.text.toString(); store.speechModel = speechModel.text.toString()
            store.answerUrl = answerUrl.text.toString(); store.answerModel = answerModel.text.toString()
            store.apiKey = key.text.toString(); key.text.clear()
            store.rules = rules.text.toString(); store.material = material.text.toString()
            store.widthDp = width.text.toString().toIntOrNull() ?: 320
            store.heightDp = height.text.toString().toIntOrNull() ?: 400
            Toast.makeText(this, "已保存", Toast.LENGTH_SHORT).show()
        }
        val start = Button(this).apply { text = "授权系统声音并开启监听" }
        root.addView(start)
        start.setOnClickListener {
            if (store.apiKey.isBlank() || store.speechModel.isBlank() || store.answerModel.isBlank()) {
                status.text = "请先保存模型配置和 API Key"; return@setOnClickListener
            }
            if (!Settings.canDrawOverlays(this)) {
                startActivity(Intent(Settings.ACTION_MANAGE_OVERLAY_PERMISSION, Uri.parse("package:$packageName")))
                status.text = "请允许悬浮窗，然后再点开启"; return@setOnClickListener
            }
            if (checkSelfPermission(Manifest.permission.RECORD_AUDIO) != PackageManager.PERMISSION_GRANTED) {
                requestPermissions(arrayOf(Manifest.permission.RECORD_AUDIO), 10); return@setOnClickListener
            }
            val manager = getSystemService(MediaProjectionManager::class.java)
            val consent = if (Build.VERSION.SDK_INT >= 34) manager.createScreenCaptureIntent(MediaProjectionConfig.createConfigForDefaultDisplay()) else manager.createScreenCaptureIntent()
            startActivityForResult(consent, 12)
            status.text = "等待系统授权"
        }
        root.addView(Button(this).apply { text = "关闭语音监听"; setOnClickListener { startService(Intent(this@MainActivity, InterviewService::class.java).setAction("stop")); status.text = "已停止" } })
        root.addView(Button(this).apply { text = "查看本机问答记录"; setOnClickListener {
            val text = store.turns().joinToString("\n\n") { "问题：${it.question}\n答案：${it.answer}\n状态：${it.status}" }
            android.app.AlertDialog.Builder(this@MainActivity).setTitle("面试记录").setMessage(text.ifBlank { "暂无记录" }).setPositiveButton("关闭", null).show()
        } })
        if (Build.VERSION.SDK_INT >= 33 && checkSelfPermission(Manifest.permission.POST_NOTIFICATIONS) != PackageManager.PERMISSION_GRANTED)
            requestPermissions(arrayOf(Manifest.permission.POST_NOTIFICATIONS), 11)
    }
    override fun onRequestPermissionsResult(requestCode: Int, permissions: Array<out String>, grantResults: IntArray) {
        super.onRequestPermissionsResult(requestCode, permissions, grantResults)
        if (requestCode == 10) status.text = if (grantResults.firstOrNull() == PackageManager.PERMISSION_GRANTED) "录音权限已允许，请再次点击开启" else "需要录音权限"
    }
    @Deprecated("The system MediaProjection permission still uses an activity result on the supported API levels")
    override fun onActivityResult(requestCode: Int, resultCode: Int, data: Intent?) {
        super.onActivityResult(requestCode, resultCode, data)
        if (requestCode != 12) return
        if (resultCode != RESULT_OK || data == null) { status.text = "未取得系统音频采集授权"; return }
        startForegroundService(Intent(this, InterviewService::class.java).setAction("start")
            .putExtra("projectionResult", resultCode).putExtra("projectionData", data))
        status.text = "正在启动系统声音监听"
    }
    override fun onResume() { super.onResume(); if (::status.isInitialized && store.lastError.isNotBlank()) status.text = store.lastError }
}
