package com.interviewcorgi.android

import android.content.Context
import android.graphics.Color
import android.graphics.PixelFormat
import android.graphics.drawable.GradientDrawable
import android.os.Build
import android.view.Gravity
import android.view.MotionEvent
import android.view.View
import android.view.WindowManager
import android.widget.LinearLayout
import android.widget.ScrollView
import android.widget.TextView

/** Separate overlay windows keep the header draggable while the answer body passes touches through. */
class AnswerOverlay(private val context: Context, private val store: Store) {
    private val wm = context.getSystemService(WindowManager::class.java)
    private val density = context.resources.displayMetrics.density
    private fun dp(value: Int) = (value * density).toInt()
    private val header = object : LinearLayout(context) {
        override fun performClick(): Boolean { super.performClick(); return true }
    }
    private val body = ScrollView(context)
    private val content = LinearLayout(context)
    private val status = TextView(context)
    private val toggle = TextView(context)
    private val turns = mutableListOf<Turn>()
    private var x = dp(20)
    private var y = dp(110)
    private var shown = false
    private var startX = 0f
    private var startY = 0f
    private var baseX = 0
    private var baseY = 0
    private fun background(color: Int, radius: Float = 12f) = GradientDrawable().apply { setColor(color); cornerRadius = dp(radius.toInt()).toFloat() }
    private fun params(isHeader: Boolean): WindowManager.LayoutParams {
        val flags = WindowManager.LayoutParams.FLAG_NOT_FOCUSABLE or
            (if (!isHeader && store.passThrough) WindowManager.LayoutParams.FLAG_NOT_TOUCHABLE else 0)
        return WindowManager.LayoutParams(dp(store.widthDp), if (isHeader) dp(48) else dp(store.heightDp - 48),
            WindowManager.LayoutParams.TYPE_APPLICATION_OVERLAY, flags, PixelFormat.TRANSLUCENT).apply {
            gravity = Gravity.TOP or Gravity.START; x = this@AnswerOverlay.x; y = this@AnswerOverlay.y + if (isHeader) 0 else dp(48)
            // Android 12+ blocks touches behind a more opaque pass-through overlay.
            alpha = if (!isHeader && store.passThrough) 0.75f else 1f
        }
    }
    fun show() {
        if (shown) return
        header.orientation = LinearLayout.HORIZONTAL
        header.gravity = Gravity.CENTER_VERTICAL
        header.setPadding(dp(10), 0, dp(10), 0)
        header.background = background(Color.rgb(15, 23, 42))
        status.setTextColor(Color.WHITE); status.textSize = 13f; status.text = "连接中"
        header.addView(status, LinearLayout.LayoutParams(0, -2, 1f))
        toggle.setTextColor(Color.WHITE); toggle.textSize = 13f; toggle.setPadding(dp(8), dp(8), dp(8), dp(8))
        header.addView(toggle)
        toggle.setOnClickListener { store.passThrough = !store.passThrough; updateTouch() }
        header.setOnTouchListener { _: View, event: MotionEvent ->
            when (event.actionMasked) {
                MotionEvent.ACTION_DOWN -> { startX = event.rawX; startY = event.rawY; baseX = x; baseY = y; true }
                MotionEvent.ACTION_MOVE -> { x = baseX + (event.rawX - startX).toInt(); y = baseY + (event.rawY - startY).toInt(); move(); true }
                MotionEvent.ACTION_UP -> { if (kotlin.math.abs(event.rawX - startX) < dp(8) && kotlin.math.abs(event.rawY - startY) < dp(8)) header.performClick(); true }
                else -> true
            }
        }
        content.orientation = LinearLayout.VERTICAL
        content.setPadding(dp(12), dp(12), dp(12), dp(12))
        body.addView(content)
        body.background = background(Color.rgb(23, 32, 51))
        wm.addView(body, params(false)); wm.addView(header, params(true))
        shown = true; updateTouch()
    }
    private fun move() {
        if (!shown) return
        wm.updateViewLayout(header, params(true)); wm.updateViewLayout(body, params(false))
    }
    private fun updateTouch() {
        toggle.text = if (store.passThrough) "穿透：开" else "穿透：关"
        if (shown) wm.updateViewLayout(body, params(false))
    }
    fun status(message: String) { status.text = message.take(38) }
    fun add(turn: Turn) { turns.add(turn); refresh() }
    fun refresh() {
        if (!shown) return
        val oldY = body.scrollY
        val atBottom = oldY >= body.getChildAt(0).height - body.height - dp(24)
        content.removeAllViews()
        turns.filter { it.status != "已忽略" }.forEach { turn ->
            val card = TextView(context).apply {
                text = "问：${turn.question}\n\n${turn.answer.ifBlank { "正在回答…" }}\n${turn.status}"
                setTextColor(Color.WHITE); textSize = 15f
                setPadding(dp(10), dp(10), dp(10), dp(10))
                background = background(Color.rgb(40, 54, 77))
            }
            content.addView(card, LinearLayout.LayoutParams(-1, -2).apply { bottomMargin = dp(10) })
        }
        body.post { body.scrollTo(0, if (atBottom) content.height else oldY) }
    }
    fun close() {
        if (!shown) return
        shown = false
        wm.removeViewImmediate(header); wm.removeViewImmediate(body)
    }
}
