package com.embasic.escanner.android

import android.app.Instrumentation
import android.content.Context
import android.content.Intent
import android.os.SystemClock
import android.view.KeyEvent
import android.view.View
import android.view.accessibility.AccessibilityNodeInfo
import java.io.File

internal class InventoryAccessibilitySmoke(private val instrumentation: Instrumentation) {
    private val target = instrumentation.targetContext
    private val automation = instrumentation.uiAutomation

    fun run() {
        val originals = File(target.filesDir, "originals")
        val preferences = target.getSharedPreferences("scan-workspace-v1", Context.MODE_PRIVATE)
        check(!originals.exists() || originals.list()?.isEmpty() == true) {
            "Inventory smoke requires an empty disposable debug workspace"
        }
        check(!preferences.contains("order")) { "Inventory smoke requires a fresh workspace manifest" }

        val activity = instrumentation.startActivitySync(
            Intent(Intent.ACTION_MAIN)
                .setClassName(target.packageName, MainActivity::class.java.name)
                .addFlags(Intent.FLAG_ACTIVITY_NEW_TASK)
        )
        try {
            val refresh = awaitNode("enabled Refresh storage button") {
                it.isEnabled && it.isClickable && it.isRefreshButton()
            }
            check(refresh.performAction(AccessibilityNodeInfo.ACTION_FOCUS)) {
                "Refresh storage did not accept input focus"
            }
            awaitNode("keyboard input focus on Refresh storage") {
                it.isFocused && it.isRefreshButton()
            }
            instrumentation.sendKeyDownUpSync(KeyEvent.KEYCODE_ENTER)

            val result = awaitNode("inventory refresh result") {
                val text = it.text?.toString()
                text == "Depolama envanteri yenilendi." || text == "Storage inventory refreshed."
            }
            check(result.liveRegion == View.ACCESSIBILITY_LIVE_REGION_POLITE) {
                "The refresh result is not exposed as a polite live region"
            }
        } finally {
            instrumentation.runOnMainSync { activity.finish() }
        }
    }

    private fun AccessibilityNodeInfo.hasRefreshLabel(): Boolean =
        listOf(text, contentDescription).any {
            it?.toString() == "Depolamayı yenile" || it?.toString() == "Refresh storage"
        }

    // Compose can expose the label as a child of the actionable semantics node.
    // Do not accept arbitrary ancestors, another window, or a disabled control.
    private fun AccessibilityNodeInfo.isRefreshButton(): Boolean {
        if (!isClickable || !isEnabled || !isFocusable) return false
        if (hasRefreshLabel()) return true
        for (index in 0 until minOf(childCount, 16)) {
            val child = getChild(index) ?: continue
            if (child.isClickable) continue
            if (child.hasRefreshLabel()) return true
        }
        return false
    }

    // Bounded structural evidence only, from the disposable synthetic workspace.
    // No arbitrary text, content descriptions or document contents are logged.
    private fun describeWindow(): String {
        val root = automation.rootInActiveWindow ?: return "root=absent"
        if (root.packageName?.toString() != target.packageName) return "root=other-package"
        val pending = ArrayDeque<AccessibilityNodeInfo>()
        pending.addLast(root)
        val summaries = mutableListOf<String>()
        var visited = 0
        while (pending.isNotEmpty() && visited < 64) {
            val node = pending.removeFirst()
            visited++
            val bounds = android.graphics.Rect().also { node.getBoundsInScreen(it) }
            summaries.add("class=${node.className} visible=${node.isVisibleToUser} " +
                "enabled=${node.isEnabled} clickable=${node.isClickable} focusable=${node.isFocusable} " +
                "refreshLabel=${node.hasRefreshLabel()} bounds=$bounds children=${node.childCount}")
            for (index in 0 until minOf(node.childCount, 16))
                node.getChild(index)?.let(pending::addLast)
        }
        return "root=target nodes=$visited " + summaries.joinToString(" | ")
    }

    private fun awaitNode(
        description: String,
        matches: (AccessibilityNodeInfo) -> Boolean
    ): AccessibilityNodeInfo {
        val deadline = SystemClock.elapsedRealtime() + 8_000
        do {
            val root = automation.rootInActiveWindow
            if (root?.packageName?.toString() == target.packageName) {
                val pending = ArrayDeque<AccessibilityNodeInfo>()
                pending.addLast(checkNotNull(root))
                for (visited in 0 until 512) {
                    val node = pending.removeFirstOrNull() ?: break
                    if (node.isVisibleToUser && matches(node)) return node
                    for (index in 0 until node.childCount)
                        node.getChild(index)?.let(pending::addLast)
                }
            }
            SystemClock.sleep(100)
        } while (SystemClock.elapsedRealtime() < deadline)
        error("Timed out waiting for $description; ${describeWindow()}")
    }
}
