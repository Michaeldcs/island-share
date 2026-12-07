package com.islandshare.server

import android.util.Log
import com.islandshare.data.SettingsStore
import com.islandshare.discovery.DeviceStore
import com.islandshare.net.HttpRequestParser
import com.islandshare.protocol.DeviceInfo
import com.islandshare.protocol.Fingerprint
import com.islandshare.protocol.PrepareUploadRequest
import com.islandshare.protocol.PrepareUploadResponse
import com.islandshare.protocol.Protocol
import java.io.InputStream
import java.io.OutputStream
import java.security.cert.Certificate
import java.security.cert.X509Certificate
import java.util.concurrent.ExecutorService
import java.util.concurrent.Executors
import java.util.concurrent.atomic.AtomicBoolean
import javax.net.ssl.SSLContext
import javax.net.ssl.SSLServerSocket
import javax.net.ssl.SSLSocket

/**
 * Embedded HTTPS server (LocalSend Upload API, docs §3–§4) on port 53317.
 *
 * Hand-rolled over SSLSocket on purpose (no NanoHTTPD): the receive path
 * streams multi-hundred-MB uploads straight to disk, and a minimal server
 * gives exact control over the LocalSend routes, the accept-before-upload
 * handshake and the per-file token checks. HTTP parsing lives in
 * [HttpRequestParser] and is unit-tested; this class only routes.
 *
 * Trust: in HTTPS mode a device's fingerprint is defined as the SHA-256
 * of its TLS certificate (docs §2). The *client* side pins the server's
 * certificate to the fingerprint learned from discovery. The server side
 * cannot see the sender's certificate (no client auth in LocalSend), so
 * the sender is identified by the fingerprint it claims in the JSON body
 * — see [senderIdentity].
 *
 * prepare-upload flow: the handler creates the session, then WAITS for the
 * user's Accept/Reject (or the auto-accept rule) for up to
 * [DECISION_TIMEOUT_MS] before answering — the sender waits, exactly like
 * the official app. Auto-accept only applies to trusted devices and only
 * when the user enabled it (default OFF).
 */
class ReceiveServer(
    private val sslContext: SSLContext,
    private val ourInfoProvider: () -> DeviceInfo,
    private val deviceStore: DeviceStore,
    private val settings: SettingsStore,
    private val fileReceiver: FileReceiver,
    private val registry: SessionRegistry,
    private val listener: Listener,
) {
    interface Listener {
        /** A new session needs a decision — show the Accept notification. */
        fun onIncomingSession(session: ReceiveSession)
        fun onReceiveProgress(session: ReceiveSession, fileId: String, received: Long, total: Long)
        fun onFileReceived(session: ReceiveSession, file: FileReceiver.ReceivedFile)
        fun onSessionFinished(session: ReceiveSession)
        fun onSessionRejected(session: ReceiveSession)
    }

    companion object {
        private const val TAG = "ReceiveServer"
        /** How long prepare-upload waits for Accept/Reject before 403. */
        const val DECISION_TIMEOUT_MS = 120_000L
    }

    private val running = AtomicBoolean(false)
    private var serverSocket: SSLServerSocket? = null
    private val pool: ExecutorService = Executors.newCachedThreadPool { r ->
        Thread(r, "island-share-server").apply { isDaemon = true }
    }
    private var acceptThread: Thread? = null

    fun start() {
        if (running.getAndSet(true)) return
        val server = sslContext.serverSocketFactory.createServerSocket(Protocol.PORT) as SSLServerSocket
        server.needClientAuth = false
        serverSocket = server
        acceptThread = Thread({
            while (running.get()) {
                try {
                    val socket = server.accept() as SSLSocket
                    pool.execute { handleConnection(socket) }
                } catch (e: Exception) {
                    if (running.get()) Log.w(TAG, "Accept failed: ${e.message}")
                }
            }
        }, "island-share-accept").apply { isDaemon = true; start() }
        Log.i(TAG, "Listening on port ${Protocol.PORT} (HTTPS)")
    }

    fun stop() {
        running.set(false)
        try { serverSocket?.close() } catch (_: Exception) {}
        try { acceptThread?.interrupt() } catch (_: Exception) {}
        pool.shutdownNow()
    }

    private fun handleConnection(socket: SSLSocket) {
        try {
            socket.soTimeout = 0 // transfers may take a while
            val input = socket.inputStream
            val output = socket.outputStream
            // Headers first: only /upload streams its body, the JSON routes
            // buffer their (small) bodies.
            val head = HttpRequestParser.parseHead(input)
            val peerCert = peerCertificate(socket)
            val peerIp = (socket.remoteSocketAddress as? java.net.InetSocketAddress)?.address?.hostAddress ?: ""
            try {
                when {
                    head.method == "POST" && head.path == Protocol.REGISTER_PATH ->
                        handleRegister(head, input, output, peerIp, peerCert)
                    head.method == "GET" && head.path == Protocol.INFO_PATH ->
                        handleInfo(output)
                    head.method == "POST" && head.path == Protocol.PREPARE_UPLOAD_PATH ->
                        handlePrepareUpload(head, input, output, peerIp, peerCert)
                    head.method == "POST" && head.path == Protocol.UPLOAD_PATH ->
                        handleUpload(head, input, output)
                    head.method == "POST" && head.path == Protocol.CANCEL_PATH ->
                        handleCancel(head, output)
                    else -> writeResponse(output, 404, "application/json", """{"error":"not found"}""")
                }
            } catch (e: Exception) {
                Log.w(TAG, "Handler error for ${head.method} ${head.path}: ${e.message}")
                try { writeResponse(output, 500, "application/json", """{"error":"internal"}""") } catch (_: Exception) {}
            }
        } catch (e: Exception) {
            Log.w(TAG, "Connection error: ${e.message}")
        } finally {
            try { socket.close() } catch (_: Exception) {}
        }
    }

    private fun peerCertificate(socket: SSLSocket): X509Certificate? = try {
        socket.session.peerCertificates.firstOrNull() as? X509Certificate
    } catch (_: Exception) {
        null // handshake may not have completed / no cert presented
    }

    /**
     * Sender identity. In HTTPS mode the fingerprint is *defined* as the
     * SHA-256 of the TLS certificate (docs §2) — but a TLS server only
     * sees the peer's certificate if client authentication is requested,
     * and LocalSend does not request it (the official app never presents
     * a client certificate either). So in practice the sender's identity
     * here is the fingerprint it claims in the JSON body; the certificate
     * override below only applies if a peer ever does present one.
     * The fingerprint is what identifies a known/trusted device and what
     * filters out self-discovery — it is never used as an authentication
     * proof on this side.
     */
    private fun senderIdentity(info: DeviceInfo, peerCert: Certificate?, peerIp: String): DeviceInfo {
        val fp = peerCert?.let { Fingerprint.sha256Hex(it.encoded) } ?: info.fingerprint
        return info.copy(fingerprint = fp, ip = peerIp, lastSeenMs = System.currentTimeMillis())
    }

    private fun handleRegister(
        head: HttpRequestParser.Head,
        input: InputStream,
        output: OutputStream,
        peerIp: String,
        peerCert: X509Certificate?,
    ) {
        val body = HttpRequestParser.readBodyBytes(input, head).decodeToString()
        val peer = DeviceInfo.fromJson(body)
        val identity = senderIdentity(peer, peerCert, peerIp)
        if (identity.fingerprint.isNotEmpty() && identity.fingerprint != ourInfoProvider().fingerprint) {
            deviceStore.remember(identity)
        }
        writeResponse(output, 200, "application/json", ourInfoProvider().toJson())
    }

    private fun handleInfo(output: OutputStream) {
        writeResponse(output, 200, "application/json", ourInfoProvider().toJson())
    }

    private fun handlePrepareUpload(
        head: HttpRequestParser.Head,
        input: InputStream,
        output: OutputStream,
        peerIp: String,
        peerCert: X509Certificate?,
    ) {
        val bodyText = HttpRequestParser.readBodyBytes(input, head).decodeToString()
        val parsed = try {
            PrepareUploadRequest.fromJson(bodyText)
        } catch (e: Exception) {
            writeResponse(output, 400, "application/json", """{"error":"invalid body"}""")
            return
        }
        if (parsed.files.isEmpty()) {
            writeResponse(output, 204, "application/json", "")
            return
        }
        val sender = senderIdentity(parsed.info, peerCert, peerIp)
        deviceStore.remember(sender)
        val session = registry.create(sender, parsed.files)
        val trusted = deviceStore.isTrusted(sender.fingerprint)
        if (settings.autoAccept && trusted) {
            session.decide(SessionDecision.ACCEPTED)
        } else {
            listener.onIncomingSession(session)
            val decision = session.awaitDecision(DECISION_TIMEOUT_MS)
            if (decision != SessionDecision.ACCEPTED) {
                registry.remove(session.sessionId)
                listener.onSessionRejected(session)
                writeResponse(output, 403, "application/json", """{"error":"rejected"}""")
                return
            }
        }
        val response = PrepareUploadResponse(session.sessionId, session.tokens)
        writeResponse(output, 200, "application/json", response.toJson())
    }

    private fun handleUpload(
        head: HttpRequestParser.Head,
        input: InputStream,
        output: OutputStream,
    ) {
        val sessionId = head.query["sessionId"] ?: ""
        val fileId = head.query["fileId"] ?: ""
        val token = head.query["token"] ?: ""
        val session = registry.get(sessionId)
        if (session == null || session.tokens[fileId] != token) {
            writeResponse(output, 403, "application/json", """{"error":"invalid token"}""")
            return
        }
        if (session.decision != SessionDecision.ACCEPTED) {
            writeResponse(output, 403, "application/json", """{"error":"rejected"}""")
            return
        }
        val meta = session.files[fileId]
        if (meta == null) {
            writeResponse(output, 400, "application/json", """{"error":"unknown file"}""")
            return
        }
        val bodyStream = HttpRequestParser.bodyStream(input, head)
        val stream: InputStream = bodyStream.stream
        val expectedSize = bodyStream.length
        val progressStream = object : InputStream() {
            var read = 0L
            override fun read(): Int {
                val b = stream.read()
                if (b >= 0) { read++; report() }
                return b
            }
            override fun read(b: ByteArray, off: Int, len: Int): Int {
                val n = stream.read(b, off, len)
                if (n > 0) { read += n; report() }
                return n
            }
            private fun report() {
                session.receivedBytes[fileId] = read
                listener.onReceiveProgress(session, fileId, read, meta.size)
            }
        }
        val result = try {
            fileReceiver.streamToTemp(meta, progressStream, expectedSize)
        } catch (e: Exception) {
            Log.w(TAG, "Upload stream failed: ${e.message}")
            writeResponse(output, 500, "application/json", """{"error":"receive failed"}""")
            return
        }
        when (result) {
            is FileReceiver.StreamResult.ChecksumMismatch -> {
                result.tempFile.delete()
                writeResponse(output, 422, "application/json", """{"error":"checksum mismatch"}""")
            }
            is FileReceiver.StreamResult.Ok -> {
                try {
                    val received = fileReceiver.publish(result.tempFile, meta)
                    result.tempFile.delete()
                    session.completedFiles[fileId] = true
                    session.receivedBytes[fileId] = meta.size
                    listener.onFileReceived(session, received)
                    writeResponse(output, 200, "application/json", "")
                    if (session.completedFiles.size >= session.files.size) {
                        registry.remove(session.sessionId)
                        listener.onSessionFinished(session)
                    }
                } catch (e: Exception) {
                    Log.w(TAG, "Publish failed: ${e.message}")
                    result.tempFile.delete()
                    writeResponse(output, 500, "application/json", """{"error":"save failed"}""")
                }
            }
        }
    }

    private fun handleCancel(head: HttpRequestParser.Head, output: OutputStream) {
        val sessionId = head.query["sessionId"] ?: ""
        registry.remove(sessionId)
        writeResponse(output, 200, "application/json", "")
    }

    private fun writeResponse(output: OutputStream, code: Int, contentType: String, body: String) {
        val bytes = body.toByteArray(Charsets.UTF_8)
        val head = "HTTP/1.1 $code ${reason(code)}\r\n" +
            "Content-Type: $contentType\r\n" +
            "Content-Length: ${bytes.size}\r\n" +
            "Connection: close\r\n\r\n"
        output.write(head.toByteArray(Charsets.UTF_8))
        output.write(bytes)
        output.flush()
    }

    private fun reason(code: Int): String = when (code) {
        200 -> "OK"
        204 -> "No Content"
        400 -> "Bad Request"
        403 -> "Forbidden"
        404 -> "Not Found"
        422 -> "Unprocessable Entity"
        500 -> "Internal Server Error"
        else -> ""
    }
}
