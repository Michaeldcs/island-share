package com.islandshare.ui

import android.content.Context
import androidx.compose.runtime.Composable
import androidx.compose.runtime.LaunchedEffect
import androidx.compose.runtime.getValue
import androidx.compose.runtime.mutableStateOf
import androidx.compose.runtime.remember
import androidx.compose.runtime.setValue
import com.islandshare.discovery.DeviceStore
import com.islandshare.protocol.DeviceInfo
import kotlinx.coroutines.delay
import java.text.SimpleDateFormat
import java.util.Date
import java.util.Locale

/** Polls the device store while the screen is visible (discovery updates
 *  the store in the background service). */
@Composable
fun rememberKnownDevices(context: Context): List<DeviceInfo> {
    var devices by remember { mutableStateOf(emptyList<DeviceInfo>()) }
    LaunchedEffect(Unit) {
        val store = DeviceStore(context)
        while (true) {
            devices = store.knownDevices()
            delay(2000)
        }
    }
    return devices
}

/** One-line failure hint when no PC is visible (spec §4 "Falha clara"). */
fun noPcHint(): String =
    "Nenhum PC encontrado — mesma Wi-Fi? PC desligado? Rede do Windows como Pública?"

fun formatBytes(bytes: Long): String {
    if (bytes < 1024) return "$bytes B"
    val units = arrayOf("KB", "MB", "GB", "TB")
    var v = bytes.toDouble()
    var i = -1
    while (v >= 1024 && i < units.size - 1) { v /= 1024; i++ }
    return String.format(Locale.US, "%.1f %s", v, units[i])
}

fun formatTime(ms: Long): String =
    SimpleDateFormat("dd/MM HH:mm", Locale.getDefault()).format(Date(ms))

fun lastSeenText(lastSeenMs: Long): String {
    val ago = System.currentTimeMillis() - lastSeenMs
    return when {
        ago < 60_000 -> "agora mesmo"
        ago < 3_600_000 -> "há ${ago / 60_000} min"
        ago < 86_400_000 -> "há ${ago / 3_600_000} h"
        else -> "há ${ago / 86_400_000} d"
    }
}
