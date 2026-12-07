package com.islandshare.discovery

import android.content.Context
import android.content.SharedPreferences
import com.islandshare.protocol.DeviceInfo
import com.islandshare.protocol.Json

/**
 * Persistence for known + trusted devices (SharedPreferences, JSON).
 * Known devices keep the share-sheet target warm: the PC appears in the
 * share sheet from cache even before the next announce arrives.
 */
class DeviceStore(context: Context) {

    private val prefs: SharedPreferences =
        context.getSharedPreferences(PREFS, Context.MODE_PRIVATE)

    companion object {
        private const val PREFS = "island_share_devices"
        private const val KEY_KNOWN = "known_devices_json"
        private const val KEY_TRUSTED = "trusted_fingerprints_json"
    }

    /** All devices ever seen, newest first. */
    @Synchronized
    fun knownDevices(): List<DeviceInfo> {
        val raw = prefs.getString(KEY_KNOWN, null) ?: return emptyList()
        return try {
            val arr = Json.parse(raw)
            if (arr !is Json.Value.Arr) return emptyList()
            arr.items.mapNotNull { v ->
                if (v !is Json.Value.Obj) return@mapNotNull null
                DeviceInfo(
                    alias = v.str("alias") ?: return@mapNotNull null,
                    version = v.str("version") ?: "2.0",
                    deviceModel = v.str("deviceModel"),
                    deviceType = com.islandshare.protocol.DeviceType.fromWire(v.str("deviceType")),
                    fingerprint = v.str("fingerprint") ?: return@mapNotNull null,
                    port = v.long("port")?.toInt() ?: 53317,
                    protocol = v.str("protocol") ?: "https",
                    download = v.bool("download") ?: false,
                    ip = v.str("ip") ?: "",
                    lastSeenMs = v.long("lastSeenMs") ?: 0L,
                )
            }
        } catch (_: Exception) {
            emptyList()
        }
    }

    /** Insert or refresh a device (matched by fingerprint). */
    @Synchronized
    fun remember(device: DeviceInfo) {
        val list = knownDevices().toMutableList()
        val idx = list.indexOfFirst { it.fingerprint == device.fingerprint }
        if (idx >= 0) list[idx] = device else list.add(0, device)
        save(list)
    }

    @Synchronized
    fun forget(fingerprint: String) {
        save(knownDevices().filter { it.fingerprint != fingerprint })
        setTrusted(fingerprint, false)
    }

    @Synchronized
    fun byFingerprint(fingerprint: String): DeviceInfo? =
        knownDevices().firstOrNull { it.fingerprint == fingerprint }

    private fun save(list: List<DeviceInfo>) {
        val json = "[" + list.joinToString(",") { d ->
            Json.objOf(
                "alias" to d.alias,
                "version" to d.version,
                "deviceModel" to d.deviceModel,
                "deviceType" to d.deviceType.wire,
                "fingerprint" to d.fingerprint,
                "port" to d.port,
                "protocol" to d.protocol,
                "download" to d.download,
                "ip" to d.ip,
                "lastSeenMs" to d.lastSeenMs,
            )
        } + "]"
        prefs.edit().putString(KEY_KNOWN, json).apply()
    }

    // ---- Trusted devices (auto-accept) ----

    @Synchronized
    fun trustedFingerprints(): Set<String> {
        val raw = prefs.getString(KEY_TRUSTED, null) ?: return emptySet()
        return try {
            val arr = Json.parse(raw)
            if (arr !is Json.Value.Arr) return emptySet()
            arr.items.mapNotNull { (it as? Json.Value.Str)?.v }.toSet()
        } catch (_: Exception) {
            emptySet()
        }
    }

    @Synchronized
    fun isTrusted(fingerprint: String): Boolean = trustedFingerprints().contains(fingerprint)

    @Synchronized
    fun setTrusted(fingerprint: String, trusted: Boolean) {
        val set = trustedFingerprints().toMutableSet()
        if (trusted) set += fingerprint else set -= fingerprint
        val json = "[" + set.joinToString(",") { Json.quote(it) } + "]"
        prefs.edit().putString(KEY_TRUSTED, json).apply()
    }
}
