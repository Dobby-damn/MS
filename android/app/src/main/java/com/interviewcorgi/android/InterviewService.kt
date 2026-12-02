package com.interviewcorgi.android

import android.Manifest
import android.app.*
import android.content.Intent
import android.content.pm.PackageManager
import android.content.pm.ServiceInfo
import android.media.AudioFormat
import android.media.AudioRecord
import android.media.AudioPlaybackCaptureConfiguration
import android.media.AudioAttributes
import android.media.projection.MediaProjection
import android.media.projection.MediaProjectionManager
import android.os.Build
import android.os.Handler
import android.os.IBinder
import android.os.Looper
import android.view.*
import android.widget.*
import okhttp3.*
import okhttp3.MediaType.Companion.toMediaType
import okhttp3.RequestBody.Companion.toRequestBody
import okio.ByteString.Companion.toByteString
import org.json.JSONObject
import java.net.URI
import java.util.UUID
import java.util.concurrent.Executors
import java.util.concurrent.atomic.AtomicBoolean

class InterviewService : Service() {
    private val ui = Handler(Looper.getMainLooper())
    private val worker = Executors.newSingleThreadExecutor()
    private val audioWorker = Executors.newSingleThreadExecutor()
    private val http = OkHttpClient.Builder().build()
    private lateinit var store: Store
    private var overlay: AnswerOverlay? = null
    private var recorder: AudioRecord? = null
    private var projection: MediaProjection? = null
    private var socket: WebSocket? = null
    private var taskId = ""
    private val running = AtomicBoolean(false)
    private val busy = AtomicBoolean(false)
    private var pending = ""
    private var lastSpeech = 0L
    private val queue = ArrayDeque<String>()
    private val turns = mutableListOf<Turn>()
    private var sessionStart = 0
    override fun onBind(intent: Intent?): IBinder? = null
    override fun onCreate() { super.onCreate(); store = Store(this); turns.addAll(store.turns()) }
    override fun onStartCommand(intent: Intent?, flags: Int, startId: Int): Int {
        if (intent?.action == "stop") { stopSelf(); return START_NOT_STICKY }
        if (running.get()) return START_NOT_STICKY
        if (!android.provider.Settings.canDrawOverlays(this)) { stopSelf(); return START_NOT_STICKY }
        val projectionData = if (Build.VERSION.SDK_INT >= 33) intent?.getParcelableExtra("projectionData", Intent::class.java) else legacyProjectionData(intent)
        if (projectionData == null || intent?.getIntExtra("projectionResult", Activity.RESULT_CANCELED) != Activity.RESULT_OK) { stopSelf(); return START_NOT_STICKY }
        store.lastError = ""
        val channel = NotificationChannel("interview", "语音面试监听", NotificationManager.IMPORTANCE_LOW)
        getSystemService(NotificationManager::class.java).createNotificationChannel(channel)
        val notification = Notification.Builder(this, "interview").setSmallIcon(android.R.drawable.ic_btn_speak_now)
            .setContentTitle("面试小柯基正在监听").setContentText("点击返回设置；可在应用内停止")
            .setContentIntent(PendingIntent.getActivity(this, 0, Intent(this, MainActivity::class.java), PendingIntent.FLAG_IMMUTABLE)).build()
        startForeground(1, notification, ServiceInfo.FOREGROUND_SERVICE_TYPE_MEDIA_PROJECTION)
        try {
            projection = getSystemService(MediaProjectionManager::class.java).getMediaProjection(Activity.RESULT_OK, projectionData)
            projection?.registerCallback(object : MediaProjection.Callback() {
                override fun onStop() { if (running.get()) fail("系统声音采集已停止，请重新授权") }
            }, ui)
        } catch (e: Exception) { store.lastError = "系统音频授权失败：${e.message}"; stopSelf(); return START_NOT_STICKY }
        overlay = AnswerOverlay(this, store)
        overlay?.show()
        sessionStart = turns.size
        running.set(true)
        connectSpeech()
        ui.postDelayed(tick, 250)
        return START_NOT_STICKY
    }
    @Suppress("DEPRECATION")
    private fun legacyProjectionData(intent: Intent?): Intent? = intent?.getParcelableExtra("projectionData")
    private fun speechAddress(): String {
        val input = URI(store.speechUrl.trim())
        require(input.scheme == "https" || input.scheme == "wss") { "语音接口须使用 HTTPS 或 WSS" }
        if (input.scheme == "wss") return input.toString()
        return URI("wss", input.userInfo, input.host, input.port, "/api-ws/v1/inference", null, null).toString()
    }
    private fun connectSpeech() {
        try {
            val request = Request.Builder().url(speechAddress()).header("Authorization", "Bearer ${store.apiKey}").build()
            taskId = UUID.randomUUID().toString().replace("-", "")
            socket = http.newWebSocket(request, object : WebSocketListener() {
                override fun onOpen(webSocket: WebSocket, response: Response) {
                    val run = JSONObject().put("header", JSONObject().put("action", "run-task").put("task_id", taskId).put("streaming", "duplex"))
                        .put("payload", JSONObject().put("task_group", "audio").put("task", "asr").put("function", "recognition")
                            .put("model", store.speechModel).put("parameters", JSONObject().put("format", "pcm").put("sample_rate", 16000)
                                .put("heartbeat", true).put("max_sentence_silence", 800)).put("input", JSONObject()))
                    webSocket.send(run.toString())
                }
                override fun onMessage(webSocket: WebSocket, text: String) {
                    val obj = try { JSONObject(text) } catch (_: Exception) { return }
                    val header = obj.optJSONObject("header") ?: return
                    when (header.optString("event")) {
                        "task-started" -> startRecording()
                        "task-failed" -> fail("语音服务：${header.optString("error_code")} ${header.optString("error_message")}")
                        "result-generated" -> {
                            val sentence = obj.optJSONObject("payload")?.optJSONObject("output")?.optJSONObject("sentence") ?: return
                            if (!sentence.optBoolean("heartbeat") && sentence.optBoolean("sentence_end")) {
                                val textPart = sentence.optString("text").trim()
                                if (textPart.isNotEmpty()) ui.post { pending += (if (pending.isEmpty()) "" else " ") + textPart; lastSpeech = System.currentTimeMillis() }
                            }
                        }
                    }
                }
                override fun onFailure(webSocket: WebSocket, t: Throwable, response: Response?) { fail("语音连接中断：${t.message ?: "未知错误"}") }
            })
        } catch (e: Exception) { fail("语音配置错误：${e.message}") }
    }
    private fun startRecording() {
        if (!running.get()) return
        audioWorker.execute {
            try {
                if (checkSelfPermission(Manifest.permission.RECORD_AUDIO) != PackageManager.PERMISSION_GRANTED)
                    throw SecurityException("系统声音采集需要录音权限")
                val size = maxOf(AudioRecord.getMinBufferSize(16000, AudioFormat.CHANNEL_IN_MONO, AudioFormat.ENCODING_PCM_16BIT), 3200)
                val capture = AudioPlaybackCaptureConfiguration.Builder(projection ?: throw IllegalStateException("系统采集授权已失效"))
                    .addMatchingUsage(AudioAttributes.USAGE_MEDIA)
                    .addMatchingUsage(AudioAttributes.USAGE_GAME)
                    .addMatchingUsage(AudioAttributes.USAGE_UNKNOWN).build()
                val audio = AudioRecord.Builder().setAudioPlaybackCaptureConfig(capture)
                    .setAudioFormat(AudioFormat.Builder().setEncoding(AudioFormat.ENCODING_PCM_16BIT).setSampleRate(16000).setChannelMask(AudioFormat.CHANNEL_IN_MONO).build())
                    .setBufferSizeInBytes(size * 2).build()
                if (audio.state != AudioRecord.STATE_INITIALIZED) throw IllegalStateException("录音设备无法初始化")
                recorder = audio; audio.startRecording(); ui.post { overlay?.status("正在听系统声音") }
                val buffer = ByteArray(3200)
                while (running.get()) {
                    val count = audio.read(buffer, 0, buffer.size)
                    if (count > 0 && socket?.send(buffer.copyOf(count).toByteString()) == false) throw IllegalStateException("语音上传队列已满")
                }
            } catch (e: Exception) { fail("录音失败：${e.message}") }
        }
    }
    private val tick = object : Runnable {
        override fun run() {
            if (!running.get()) return
            if (pending.isNotBlank() && System.currentTimeMillis() - lastSpeech > 900) {
                val q = pending.trim(); pending = ""
                if (!isAcknowledgement(q)) {
                    if (queue.size < 5) { queue.addLast(q); processNext() } else overlay?.status("待回答问题已满，请稍后")
                }
            }
            ui.postDelayed(this, 250)
        }
    }
    private fun isAcknowledgement(s: String): Boolean =
        !s.contains('？') && !s.contains('?') && Regex("^(嗯+|恩+|哦+|噢+|啊+|好的|好|是的|对的|对|明白了|明白|了解了|了解|收到|ok|okay|yes)+[。！!，,\\s]*$", RegexOption.IGNORE_CASE).matches(s)
    private fun processNext() {
        if (busy.get() || queue.isEmpty() || !running.get()) return
        val question = queue.removeFirst()
        val turn = Turn(question)
        turns.add(turn); store.saveTurns(turns)
        overlay?.add(turn)
        busy.set(true)
        worker.execute {
            try {
                val history = turns.subList(sessionStart, turns.size - 1).filter { it.status == "完成" }.takeLast(6)
                    .joinToString("\n\n") { "问题：${it.question}\n软件参考答案：${it.answer.take(3000)}" }
                val prompt = store.rules + "\n参考资料：" + store.material.take(18000) + "\n最近问答：" + history +
                    "\n当前问题可能是对上一轮的追问。沿用已经确定的上下文；历史参考答案不代表候选人真实口述。不要编造经历。仅当输入完全是应声且没有问题时返回 [[SKIP]]。"
                val url = store.answerUrl.trimEnd('/').let { if (it.endsWith("/chat/completions")) it else "$it/chat/completions" }
                val payload = JSONObject().put("model", store.answerModel).put("stream", true).put("messages", org.json.JSONArray()
                    .put(JSONObject().put("role", "system").put("content", prompt))
                    .put(JSONObject().put("role", "user").put("content", question)))
                val req = Request.Builder().url(url).header("Authorization", "Bearer ${store.apiKey}")
                    .post(payload.toString().toRequestBody("application/json".toMediaType())).build()
                http.newCall(req).execute().use { response ->
                    if (!response.isSuccessful) throw IllegalStateException("文字模型 HTTP ${response.code}")
                    val body = response.body ?: throw IllegalStateException("文字模型无响应")
                    body.charStream().buffered().useLines { lines ->
                        lines.forEach { line ->
                            if (!running.get()) return@forEach
                            if (!line.startsWith("data: ") || line == "data: [DONE]") return@forEach
                            val data = try { JSONObject(line.substring(6)) } catch (_: Exception) { return@forEach }
                            val delta = data.optJSONArray("choices")?.optJSONObject(0)?.optJSONObject("delta")?.optString("content") ?: ""
                            if (delta.isNotEmpty()) {
                                turn.answer += delta
                                ui.post { overlay?.refresh() }
                            }
                        }
                    }
                }
                if (turn.answer.isBlank()) throw IllegalStateException("文字模型没有返回答案")
                turn.status = if (turn.answer.trim() == "[[SKIP]]") "已忽略" else "完成"
            } catch (e: Exception) { turn.status = "失败：${e.message ?: "未知错误"}" }
            store.saveTurns(turns)
            ui.post { overlay?.refresh(); busy.set(false); processNext() }
        }
    }
    private fun fail(message: String) { ui.post { store.lastError = message; overlay?.status(message); stopSelf() } }
    override fun onDestroy() {
        running.set(false)
        ui.removeCallbacks(tick)
        recorder?.let { try { it.stop() } catch (_: Exception) {}; it.release() }; recorder = null
        projection?.stop(); projection = null
        socket?.let { it.send(JSONObject().put("header", JSONObject().put("action", "finish-task").put("task_id", taskId).put("streaming", "duplex")).put("payload", JSONObject().put("input", JSONObject())).toString()); it.close(1000, "stop") }
        socket = null; overlay?.close(); overlay = null
        store.saveTurns(turns)
        worker.shutdownNow(); audioWorker.shutdownNow(); http.dispatcher.executorService.shutdown()
        super.onDestroy()
    }
}
