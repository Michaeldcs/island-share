package com.islandshare.net

import com.islandshare.protocol.DeviceInfo
import com.islandshare.protocol.FileMeta
import com.islandshare.protocol.PinnedTrustManager
import com.islandshare.protocol.PrepareUploadRequest
import com.islandshare.protocol.PrepareUploadResponse
import com.islandshare.protocol.Protocol
import okhttp3.MediaType.Companion.toMediaType
import okhttp3.OkHttpClient
import okhttp3.Request
import okhttp3.RequestBody
import okio.BufferedSink
import java.io.IOException
import java.io.InputStream
import java.util.concurrent.TimeUnit

/**
 * HTTP client side of the LocalSend Upload API (docs §3.2, §4).
 * Talks to a peer's HTTPS server with a self-signed certificate, pinned by
 * the fingerprint we learned from discovery (docs §2).
 */
class LocalSendClient {

    /** One-line, user-facing failure reasons (PT-BR, shown in the UI). */
    sealed class SendError(message: String) : IOException(message) {
        /** Peer not reachable at all — most likely same-Wi-Fi / PC off. */
        class Unreachable(cause: Throwable? = null) :
            SendError("Não foi possível alcançar o PC — mesma Wi-Fi? PC desligado?") {
            init {
                if (cause != null) initCause(cause)
            }
        }
        /** Peer actively refused the transfer. */
        class Rejected : SendError("O PC recusou o envio.")
        /** Another session is in progress on the receiver. */
        class Busy : SendError("O PC está ocupado com outra transferência. Tente de novo.")
        /** The file changed / checksum mismatch. */
        class Checksum : SendError("O arquivo chegou corrompido (checksum). Tente de novo.")
        class PinRequired : SendError("O PC pede um PIN.")
        class InvalidBody : SendError("O PC não entendeu o pedido (dados inválidos).")
        class TooManyRequests : SendError("Muitas tentativas — aguarde um pouco.")
        class ServerError(code: Int) : SendError("O PC devolveu erro $code.")
        class Cancelled : SendError("Envio cancelado.")
    }

    private fun clientFor(fingerprint: String?, readTimeoutSec: Long = 60): Pair<OkHttpClient, PinnedTrustManager> {
        // Blank fingerprint means "unknown yet" -> trust-on-first-use.
        val (ctx, tm) = PinnedTrustManager.sslContext(fingerprint?.ifBlank { null })
        val client = OkHttpClient.Builder()
            .sslSocketFactory(ctx.socketFactory, tm)
            .hostnameVerifier { _, _ -> true } // identity IS the fingerprint, not the hostname
            .connectTimeout(5, TimeUnit.SECONDS)
            .readTimeout(readTimeoutSec, TimeUnit.SECONDS)
            .writeTimeout(0, TimeUnit.SECONDS) // large uploads must not time out mid-write
            .build()
        return client to tm
    }

    /**
     * In HTTPS mode the JSON "fingerprint" field is IGNORED (docs §2) —
     * the real fingerprint is the SHA-256 of the presented certificate.
     * Always prefer the observed certificate fingerprint for https peers.
     */
    private fun withCertFingerprint(device: DeviceInfo, tm: PinnedTrustManager): DeviceInfo =
        if (device.protocol == "https") {
            tm.lastSeenFingerprint?.let { device.copy(fingerprint = it) } ?: device
        } else device

    /** POST /api/localsend/v2/register — two-way discovery (docs §3.2).
     *  Returns the peer's info as it sees itself. */
    @Throws(IOException::class)
    fun register(target: DeviceInfo, ourInfo: DeviceInfo): DeviceInfo {
        val (client, tm) = clientFor(target.fingerprint)
        val req = Request.Builder()
            .url(Protocol.registerUrl(target.protocol, target.ip, target.port))
            .post(jsonBody(ourInfo.toJson()))
            .build()
        client.newCall(req).execute().use { resp ->
            if (!resp.isSuccessful) throw SendError.ServerError(resp.code)
            val body = resp.body?.string() ?: throw IOException("Empty register response")
            val parsed = DeviceInfo.fromJson(body).copy(ip = target.ip, lastSeenMs = System.currentTimeMillis())
            return withCertFingerprint(parsed, tm)
        }
    }

    /** GET /api/localsend/v2/info — debug only (docs §6.1). */
    @Throws(IOException::class)
    fun info(target: DeviceInfo): DeviceInfo {
        val (client, tm) = clientFor(target.fingerprint)
        val req = Request.Builder()
            .url(target.baseUrl + Protocol.INFO_PATH)
            .get()
            .build()
        client.newCall(req).execute().use { resp ->
            if (!resp.isSuccessful) throw SendError.ServerError(resp.code)
            val body = resp.body?.string() ?: throw IOException("Empty info response")
            val parsed = DeviceInfo.fromJson(body).copy(ip = target.ip, lastSeenMs = System.currentTimeMillis())
            return withCertFingerprint(parsed, tm)
        }
    }

    /** POST /api/localsend/v2/prepare-upload (docs §4.1). */
    @Throws(IOException::class)
    fun prepareUpload(
        target: DeviceInfo,
        ourInfo: DeviceInfo,
        files: List<FileMeta>,
        pin: String? = null,
    ): PrepareUploadResponse {
        val (client, _) = clientFor(target.fingerprint, readTimeoutSec = 180)
        val request = PrepareUploadRequest(ourInfo, files.associateBy { it.id })
        var url = Protocol.prepareUploadUrl(target.protocol, target.ip, target.port)
        if (pin != null) url += "?pin=${java.net.URLEncoder.encode(pin, Charsets.UTF_8.name())}"
        val req = Request.Builder().url(url).post(jsonBody(request.toJson())).build()
        try {
            client.newCall(req).execute().use { resp ->
                when (resp.code) {
                    200 -> {
                        val body = resp.body?.string() ?: throw IOException("Empty prepare-upload response")
                        return PrepareUploadResponse.fromJson(body)
                    }
                    204 -> throw SendError.Cancelled() // "Finished (no transfer needed)"
                    400 -> throw SendError.InvalidBody()
                    401 -> throw SendError.PinRequired()
                    403 -> throw SendError.Rejected()
                    409 -> throw SendError.Busy()
                    429 -> throw SendError.TooManyRequests()
                    else -> throw SendError.ServerError(resp.code)
                }
            }
        } catch (e: SendError) {
            throw e
        } catch (e: IOException) {
            throw SendError.Unreachable(e)
        }
    }

    /** POST /api/localsend/v2/upload?sessionId&fileId&token (docs §4.2).
     *  Streams [stream] with progress callbacks; does NOT close [stream]. */
    @Throws(IOException::class)
    fun upload(
        target: DeviceInfo,
        sessionId: String,
        file: FileMeta,
        token: String,
        stream: InputStream,
        onProgress: (sentBytes: Long, totalBytes: Long) -> Unit,
    ) {
        val (client, _) = clientFor(target.fingerprint, readTimeoutSec = 0)
        val url = Protocol.uploadUrl(target.protocol, target.ip, target.port, sessionId, file.id, token)
        val body = object : RequestBody() {
            override fun contentType() = (file.fileType.ifBlank { "application/octet-stream" }).toMediaType()
            override fun contentLength(): Long = file.size
            override fun writeTo(sink: BufferedSink) {
                val buf = ByteArray(64 * 1024)
                var sent = 0L
                while (true) {
                    val n = stream.read(buf)
                    if (n < 0) break
                    sink.write(buf, 0, n)
                    sent += n
                    onProgress(sent, file.size)
                }
            }
        }
        val req = Request.Builder().url(url).post(body).build()
        try {
            client.newCall(req).execute().use { resp ->
                when (resp.code) {
                    200 -> Unit
                    400 -> throw SendError.InvalidBody()
                    403 -> throw SendError.Rejected()
                    409 -> throw SendError.Busy()
                    422 -> throw SendError.Checksum()
                    else -> throw SendError.ServerError(resp.code)
                }
            }
        } catch (e: SendError) {
            throw e
        } catch (e: IOException) {
            throw SendError.Unreachable(e)
        }
    }

    /** POST /api/localsend/v2/cancel?sessionId (docs §4.3). Best-effort. */
    fun cancel(target: DeviceInfo, sessionId: String) {
        try {
            val (client, _) = clientFor(target.fingerprint)
            val req = Request.Builder()
                .url(Protocol.cancelUrl(target.protocol, target.ip, target.port, sessionId))
                .post(jsonBody(""))
                .build()
            client.newCall(req).execute().close()
        } catch (_: Exception) {
            // Best effort only.
        }
    }

    private fun jsonBody(json: String): RequestBody =
        object : RequestBody() {
            override fun contentType() = "application/json".toMediaType()
            override fun contentLength(): Long = json.toByteArray(Charsets.UTF_8).size.toLong()
            override fun writeTo(sink: BufferedSink) {
                sink.write(json.toByteArray(Charsets.UTF_8))
            }
        }
}
