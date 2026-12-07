package com.islandshare.protocol

import java.security.MessageDigest

/**
 * LocalSend Protocol v2.2 — constants, message models and JSON codecs.
 *
 * Authority: https://github.com/localsend/protocol (README, v2.2).
 * All code here is our own implementation written from that public
 * documentation. Nothing is copied from the LocalSend app.
 *
 * Differences between the project spec summary and the docs (docs win):
 *  1. The JSON field "version" is the protocol version "2.0" (major.minor),
 *     even though the document itself is titled "Protocol v2.2".
 *  2. The multicast response is an HTTP POST /register to the announcer
 *     FIRST; a UDP reply (announce=false) is only a fallback.
 *  3. A response is only triggered when the announce message has
 *     "announce": true. Replies carry "announce": false.
 *  4. In HTTPS mode the "fingerprint" JSON field is IGNORED — the real
 *     fingerprint is the SHA-256 of the TLS certificate (docs §2). The
 *     JSON field only matters for plain-HTTP mode.
 *  5. prepare-upload errors include 204 (finished, no transfer needed),
 *     401 (PIN), 409 (blocked by another session), 429 (too many
 *     requests) — not just 400/403/500.
 *  6. The reverse Download API (prepare-download / download) exists in
 *     v2.2 but is NOT required for phone<->PC transfers (the receiver
 *     always runs the server); it is not implemented in v1.
 *  7. GET /api/localsend/v2/info is legacy/debug only; /register is the
 *     discovery route.
 */
object Protocol {
    const val MULTICAST_ADDRESS = "224.0.0.167"
    const val PORT = 53317
    const val VERSION = "2.0" // protocol version (major.minor) — see note 1 above
    const val API_BASE = "/api/localsend/v2"
    const val REGISTER_PATH = "$API_BASE/register"
    const val INFO_PATH = "$API_BASE/info"
    const val PREPARE_UPLOAD_PATH = "$API_BASE/prepare-upload"
    const val UPLOAD_PATH = "$API_BASE/upload"
    const val CANCEL_PATH = "$API_BASE/cancel"

    /** How long a discovered device stays "fresh" before it is shown as stale. */
    const val DEVICE_FRESH_MS = 60_000L
    /** Announce interval while the discovery service is running. */
    const val ANNOUNCE_INTERVAL_MS = 30_000L

    fun baseUrl(protocol: String, ip: String, port: Int): String = "$protocol://$ip:$port"
    fun registerUrl(protocol: String, ip: String, port: Int): String =
        baseUrl(protocol, ip, port) + REGISTER_PATH
    fun prepareUploadUrl(protocol: String, ip: String, port: Int): String =
        baseUrl(protocol, ip, port) + PREPARE_UPLOAD_PATH
    fun uploadUrl(protocol: String, ip: String, port: Int, sessionId: String, fileId: String, token: String): String =
        baseUrl(protocol, ip, port) + UPLOAD_PATH +
            "?sessionId=${encode(sessionId)}&fileId=${encode(fileId)}&token=${encode(token)}"
    fun cancelUrl(protocol: String, ip: String, port: Int, sessionId: String): String =
        baseUrl(protocol, ip, port) + CANCEL_PATH + "?sessionId=${encode(sessionId)}"

    private fun encode(s: String): String =
        java.net.URLEncoder.encode(s, Charsets.UTF_8.name()).replace("+", "%20")
}

enum class DeviceType(val wire: String) {
    MOBILE("mobile"),
    DESKTOP("desktop"),
    WEB("web"),
    HEADLESS("headless"),
    SERVER("server");

    companion object {
        /** Unknown values fall back to DESKTOP (official implementation behavior). */
        fun fromWire(v: String?): DeviceType =
            entries.firstOrNull { it.wire == v } ?: DESKTOP
    }
}

/** One device on the LAN, as seen over discovery or the register route. */
data class DeviceInfo(
    val alias: String,
    val version: String = Protocol.VERSION,
    val deviceModel: String? = null,
    val deviceType: DeviceType = DeviceType.DESKTOP,
    /** In HTTPS mode this is the SHA-256 of the TLS certificate. */
    val fingerprint: String,
    val port: Int = Protocol.PORT,
    val protocol: String = "https",
    /** True when the device serves the Download API (v2.2 §5). */
    val download: Boolean = false,
    /** IP address this device was seen at (not part of the wire format). */
    val ip: String = "",
    /** Last time this device was seen, epoch ms (not part of the wire format). */
    val lastSeenMs: Long = System.currentTimeMillis(),
) {
    val isDesktop: Boolean get() = deviceType == DeviceType.DESKTOP
    val baseUrl: String get() = Protocol.baseUrl(protocol, ip, port)
    val isFresh: Boolean get() = System.currentTimeMillis() - lastSeenMs < Protocol.DEVICE_FRESH_MS

    fun toJson(announce: Boolean? = null): String = Json.objOf(
        "alias" to alias,
        "version" to version,
        "deviceModel" to deviceModel,
        "deviceType" to deviceType.wire,
        "fingerprint" to fingerprint,
        "port" to port,
        "protocol" to protocol,
        "download" to download,
        "announce" to announce,
    )

    companion object {
        fun fromJson(obj: Json.Value.Obj): DeviceInfo = DeviceInfo(
            alias = obj.str("alias") ?: "",
            version = obj.str("version") ?: Protocol.VERSION,
            deviceModel = obj.str("deviceModel"),
            deviceType = DeviceType.fromWire(obj.str("deviceType")),
            fingerprint = obj.str("fingerprint") ?: "",
            port = obj.long("port")?.toInt() ?: Protocol.PORT,
            protocol = obj.str("protocol") ?: "https",
            download = obj.bool("download") ?: false,
        )

        fun fromJson(text: String): DeviceInfo = fromJson(Json.parseObject(text))
    }
}

/** One file described in a prepare-upload request. */
data class FileMeta(
    val id: String,
    val fileName: String,
    val size: Long,
    val fileType: String,
    val sha256: String? = null,
    val preview: String? = null,
) {
    fun toJson(): String = Json.objOf(
        "id" to id,
        "fileName" to fileName,
        "size" to size,
        "fileType" to fileType,
        "sha256" to sha256,
        "preview" to preview,
    )

    companion object {
        fun fromJson(obj: Json.Value.Obj): FileMeta = FileMeta(
            id = obj.str("id") ?: "",
            fileName = obj.str("fileName") ?: "",
            size = obj.long("size") ?: 0L,
            fileType = obj.str("fileType") ?: "application/octet-stream",
            sha256 = obj.str("sha256"),
            preview = obj.str("preview"),
        )
    }
}

/** POST /api/localsend/v2/prepare-upload — request body. */
data class PrepareUploadRequest(
    val info: DeviceInfo,
    val files: Map<String, FileMeta>,
) {
    fun toJson(): String {
        val filesJson = files.entries.joinToString(",", "{", "}") { (id, meta) ->
            Json.quote(id) + ":" + meta.toJson()
        }
        return Json.objOf(
            "info" to Json.RawJson(info.toJson()),
            "files" to Json.RawJson(filesJson),
        )
    }

    companion object {
        fun fromJson(text: String): PrepareUploadRequest {
            val root = Json.parseObject(text)
            val info = root.obj("info")?.let { DeviceInfo.fromJson(it) }
                ?: error("prepare-upload: missing info")
            val filesObj = root.obj("files") ?: error("prepare-upload: missing files")
            val files = filesObj.map.entries.mapValues { (_, v) ->
                FileMeta.fromJson(v as Json.Value.Obj)
            }
            return PrepareUploadRequest(info, files)
        }
    }
}

/** POST /api/localsend/v2/prepare-upload — success response. */
data class PrepareUploadResponse(
    val sessionId: String,
    /** fileId -> per-file token */
    val tokens: Map<String, String>,
) {
    fun toJson(): String {
        val tokensJson = tokens.entries.joinToString(",", "{", "}") { (id, token) ->
            Json.quote(id) + ":" + Json.quote(token)
        }
        return Json.objOf("sessionId" to sessionId, "files" to Json.RawJson(tokensJson))
    }

    companion object {
        fun fromJson(text: String): PrepareUploadResponse {
            val root = Json.parseObject(text)
            val filesObj = root.obj("files") ?: error("prepare-upload response: missing files")
            val tokens = filesObj.map.entries.mapValues { (_, v) -> (v as Json.Value.Str).v }
            return PrepareUploadResponse(
                sessionId = root.str("sessionId") ?: "",
                tokens = tokens,
            )
        }
    }
}

/** Fingerprint helpers. In HTTPS mode the fingerprint is the SHA-256 of the
 *  DER-encoded certificate, lowercase hex (docs §2). */
object Fingerprint {
    fun sha256Hex(bytes: ByteArray): String {
        val digest = MessageDigest.getInstance("SHA-256").digest(bytes)
        return digest.joinToString("") { "%02x".format(it) }
    }

    fun sha256Hex(text: String): String = sha256Hex(text.toByteArray(Charsets.UTF_8))

    fun isValid(hex: String?): Boolean =
        hex != null && hex.length == 64 && hex.all { it in '0'..'9' || it in 'a'..'f' }
}
