package com.islandshare.service

import android.content.Context
import android.content.Intent
import android.content.pm.ShortcutInfo
import android.content.pm.ShortcutManager
import android.graphics.drawable.Icon
import android.os.Build
import com.islandshare.R
import com.islandshare.ShareActivity
import com.islandshare.discovery.DeviceStore
import com.islandshare.protocol.DeviceInfo

/**
 * Direct share targets: one dynamic shortcut per known PC, so the PC shows
 * up DIRECTLY in the Android share sheet (Gallery → Share → "Acer Nitro")
 * without opening our app first.
 *
 * How it works (Android Sharesheet direct share):
 *  - The shortcut's intent has action ACTION_SEND and the target activity
 *    (ShareActivity) declares the matching ACTION_SEND intent-filter.
 *  - Shortcuts are marked long-lived so the system keeps showing them in
 *    the share sheet even when the app has not run recently.
 *  - The intent carries the target fingerprint in an extra; ShareActivity
 *    starts the send immediately, no intermediate screen.
 *  - Only devices seen in the last 7 days are published (stale PCs would
 *    fail to send), capped by the system's max shortcut count.
 *
 * The cache is the key to "instant": shortcuts are rebuilt from
 * [DeviceStore] whenever discovery reports a change and whenever the
 * service starts — the share sheet never waits for a network round-trip.
 */
object ShareShortcutManager {

    const val EXTRA_TARGET_FINGERPRINT = "target_fingerprint"
    private const val STALE_AFTER_MS = 7L * 24 * 60 * 60 * 1000

    fun refresh(context: Context, deviceStore: DeviceStore) {
        if (Build.VERSION.SDK_INT < Build.VERSION_CODES.N_MR1) return
        val manager = context.getSystemService(ShortcutManager::class.java) ?: return
        val now = System.currentTimeMillis()
        val devices = deviceStore.knownDevices()
            .filter { it.fingerprint.isNotBlank() && now - it.lastSeenMs < STALE_AFTER_MS }
            .sortedByDescending { it.lastSeenMs }
            .take(manager.maxShortcutCountPerActivity.coerceAtLeast(1))
        val shortcuts = devices.map { device -> shortcutFor(context, device) }
        try {
            manager.dynamicShortcuts = shortcuts
        } catch (e: Exception) {
            // Rate-limited or otherwise unavailable — the intent-filter
            // fallback (ShareActivity) still covers sending.
            android.util.Log.w("ShareShortcut", "Could not publish shortcuts: ${e.message}")
        }
    }

    private fun shortcutFor(context: Context, device: DeviceInfo): ShortcutInfo {
        val intent = Intent(context, ShareActivity::class.java).apply {
            action = Intent.ACTION_SEND
            putExtra(EXTRA_TARGET_FINGERPRINT, device.fingerprint)
            // The share sheet matches shortcuts by action + type; "*/*"
            // covers images, video and generic files.
            type = "*/*"
            addFlags(Intent.FLAG_ACTIVITY_NEW_TASK or Intent.FLAG_ACTIVITY_CLEAR_TASK)
        }
        return ShortcutInfo.Builder(context, "send-to-${device.fingerprint.take(16)}")
            .setShortLabel(device.alias)
            .setLongLabel("Enviar para ${device.alias}")
            .setIcon(Icon.createWithResource(context, R.drawable.ic_computer))
            .setIntent(intent)
            .setLongLived(true)
            .build()
    }
}
