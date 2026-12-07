package com.islandshare.net

import java.io.ByteArrayOutputStream
import java.io.InputStream

/**
 * Minimal HTTP/1.1 request parser for the embedded receive server.
 *
 * Pure functions over streams — no Android dependency, fully unit-testable.
 * Supports:
 *  - Request line: METHOD SP PATH[?QUERY] SP HTTP/x.y
 *  - Headers (case-insensitive names), Content-Length bodies
 *  - Chunked transfer-encoding bodies (some HTTP clients send these for
 *    streaming uploads)
 *  - Connection: close semantics (we always answer with Connection: close
 *    and a Content-Length, so keep-alive is never required)
 *
 * Deliberately small: the server only needs POST/GET with the LocalSend
 * routes. Anything malformed throws [HttpParseException] and the server
 * answers 400.
 */
class HttpParseException(message: String) : Exception(message)

data class HttpRequest(
    val method: String,
    val rawPath: String,
    val path: String,
    val query: Map<String, String>,
    val headers: Map<String, String>,
    /** Raw body bytes (already de-chunked when needed). */
    val body: ByteArray,
) {
    fun header(name: String): String? = headers.entries
        .firstOrNull { it.key.equals(name, ignoreCase = true) }?.value
}

object HttpRequestParser {
    private const val MAX_HEADERS_BYTES = 64 * 1024
    private const val MAX_BODY_BYTES = 8L * 1024 * 1024 * 1024 // 8 GiB sanity cap

    /**
     * Reads ONLY the request line + headers, leaving the stream positioned
     * at the start of the body. The caller then decides how to consume the
     * body (buffered for small JSON, streamed for file uploads).
     */
    data class Head(
        val method: String,
        val rawPath: String,
        val path: String,
        val query: Map<String, String>,
        val headers: Map<String, String>,
    ) {
        fun header(name: String): String? = headers.entries
            .firstOrNull { it.key.equals(name, ignoreCase = true) }?.value
        val contentLength: Long? get() = header("content-length")?.toLongOrNull()
        val isChunked: Boolean get() = (header("transfer-encoding") ?: "").contains("chunked", ignoreCase = true)
    }

    fun parseHead(input: InputStream): Head {
        val head = readHead(input)
        val lines = head.split("\r\n")
        if (lines.isEmpty()) throw HttpParseException("Empty request")
        val requestLine = lines[0].split(" ")
        if (requestLine.size < 3) throw HttpParseException("Bad request line: ${lines[0]}")
        val headers = LinkedHashMap<String, String>()
        for (line in lines.drop(1)) {
            if (line.isBlank()) continue
            val idx = line.indexOf(':')
            if (idx <= 0) throw HttpParseException("Bad header: $line")
            headers[line.substring(0, idx).trim().lowercase()] = line.substring(idx + 1).trim()
        }
        val (path, query) = splitTarget(requestLine[1])
        return Head(requestLine[0].uppercase(), requestLine[1], path, query, headers)
    }

    /** Reads the body of [head] fully into memory (small JSON bodies). */
    fun readBodyBytes(input: InputStream, head: Head): ByteArray = when {
        head.isChunked -> readChunked(input)
        head.contentLength != null && head.contentLength!! > 0 -> {
            require(head.contentLength!! <= MAX_BODY_BYTES) { "Body too large" }
            readExact(input, head.contentLength!!.toInt())
        }
        else -> ByteArray(0)
    }

    /** Wraps the body of [head] as a stream (large file uploads). */
    fun bodyStream(input: InputStream, head: Head): StreamingBody = when {
        head.isChunked -> StreamingBody(ChunkedInputStream(input), -1L)
        head.contentLength != null && head.contentLength!! > 0 ->
            StreamingBody(LimitedInputStream(input, head.contentLength!!), head.contentLength!!)
        else -> StreamingBody(input, 0L)
    }

    /**
     * Reads one request from [input]. If [bodyStream] is true the caller
     * wants the body delivered as a stream instead of buffered bytes —
     * used for large file uploads: the returned [HttpRequest.body] is then
     * empty and [StreamingBody] gives the stream + expected length.
     * In streaming mode the caller MUST consume exactly [StreamingBody]
     * bytes (or close the socket) before the next request.
     */
    data class StreamingBody(val stream: InputStream, val length: Long)

    fun parse(input: InputStream, streamBody: Boolean = false): Pair<HttpRequest, StreamingBody?> {
        val head = readHead(input)
        val lines = head.split("\r\n")
        if (lines.isEmpty()) throw HttpParseException("Empty request")
        val requestLine = lines[0].split(" ")
        if (requestLine.size < 3) throw HttpParseException("Bad request line: ${lines[0]}")
        val method = requestLine[0].uppercase()
        val rawTarget = requestLine[1]
        val headers = LinkedHashMap<String, String>()
        for (line in lines.drop(1)) {
            if (line.isBlank()) continue
            val idx = line.indexOf(':')
            if (idx <= 0) throw HttpParseException("Bad header: $line")
            headers[line.substring(0, idx).trim().lowercase()] = line.substring(idx + 1).trim()
        }
        val (path, query) = splitTarget(rawTarget)
        val transferEncoding = headers["transfer-encoding"]?.lowercase() ?: ""
        val contentLength = headers["content-length"]?.toLongOrNull()

        if (streamBody && transferEncoding.contains("chunked")) {
            return HttpRequest(method, rawTarget, path, query, headers, ByteArray(0)) to
                StreamingBody(ChunkedInputStream(input), -1L)
        }
        if (streamBody && contentLength != null && contentLength > 0) {
            return HttpRequest(method, rawTarget, path, query, headers, ByteArray(0)) to
                StreamingBody(LimitedInputStream(input, contentLength), contentLength)
        }
        val body: ByteArray = when {
            transferEncoding.contains("chunked") -> readChunked(input)
            contentLength != null && contentLength > 0 -> {
                require(contentLength <= MAX_BODY_BYTES) { "Body too large: $contentLength" }
                readExact(input, contentLength.toInt())
            }
            else -> ByteArray(0)
        }
        return HttpRequest(method, rawTarget, path, query, headers, body) to null
    }

    /** "http://x/y?..." or "/y?..." -> ("/y", {query map}). */
    fun splitTarget(rawTarget: String): Pair<String, Map<String, String>> {
        var target = rawTarget
        // Absolute-form (http://host:port/path) — strip scheme+authority.
        val schemeIdx = target.indexOf("://")
        if (schemeIdx >= 0) {
            val slash = target.indexOf('/', schemeIdx + 3)
            target = if (slash >= 0) target.substring(slash) else "/"
        }
        val qIdx = target.indexOf('?')
        val path = if (qIdx >= 0) target.substring(0, qIdx) else target
        val query = mutableMapOf<String, String>()
        if (qIdx >= 0) {
            for (pair in target.substring(qIdx + 1).split("&")) {
                if (pair.isEmpty()) continue
                val eq = pair.indexOf('=')
                if (eq >= 0) {
                    query[decode(pair.substring(0, eq))] = decode(pair.substring(eq + 1))
                } else {
                    query[decode(pair)] = ""
                }
            }
        }
        return path to query
    }

    fun decode(s: String): String = try {
        java.net.URLDecoder.decode(s.replace("+", "%2B"), Charsets.UTF_8.name())
    } catch (_: Exception) {
        s
    }

    private fun readHead(input: InputStream): String {
        val out = ByteArrayOutputStream()
        var last4 = 0
        while (true) {
            val b = input.read()
            if (b < 0) throw HttpParseException("Connection closed while reading headers")
            out.write(b)
            if (out.size() > MAX_HEADERS_BYTES) throw HttpParseException("Headers too large")
            last4 = ((last4 shl 8) or (b and 0xFF)) and 0xFFFFFFFF.toInt()
            if (last4 == 0x0D0A0D0A) { // "\r\n\r\n"
                return out.toString(Charsets.UTF_8.name()).trimEnd('\r', '\n')
            }
        }
    }

    fun readExact(input: InputStream, length: Int): ByteArray {
        val buf = ByteArray(length)
        var read = 0
        while (read < length) {
            val n = input.read(buf, read, length - read)
            if (n < 0) throw HttpParseException("Connection closed mid-body ($read/$length)")
            read += n
        }
        return buf
    }

    /** Reads a chunked body fully into memory (only used for small bodies). */
    fun readChunked(input: InputStream): ByteArray {
        val out = ByteArrayOutputStream()
        while (true) {
            val sizeLine = readLine(input).trim()
            val size = sizeLine.substringBefore(';').trim().toLongOrNull(16)
                ?: throw HttpParseException("Bad chunk size: $sizeLine")
            if (size == 0L) {
                // Trailer headers until blank line.
                while (readLine(input).isNotEmpty()) { /* skip */ }
                return out.toByteArray()
            }
            if (size > Int.MAX_VALUE) throw HttpParseException("Chunk too large")
            out.write(readExact(input, size.toInt()))
            // CRLF after chunk.
            val cr = input.read(); val lf = input.read()
            if (cr != '\r'.code || lf != '\n'.code) throw HttpParseException("Bad chunk terminator")
        }
    }

    private fun readLine(input: InputStream): String {
        val sb = StringBuilder()
        var prev = -1
        while (true) {
            val b = input.read()
            if (b < 0) throw HttpParseException("Connection closed while reading line")
            if (b == '\n'.code && prev == '\r'.code) {
                sb.deleteCharAt(sb.length - 1)
                return sb.toString()
            }
            sb.append(b.toChar())
            prev = b
        }
    }

    /** InputStream that stops after [remaining] bytes (Content-Length body). */
    class LimitedInputStream(private val inner: InputStream, private var remaining: Long) : InputStream() {
        override fun read(): Int {
            if (remaining <= 0) return -1
            val b = inner.read()
            if (b >= 0) remaining--
            return b
        }

        override fun read(b: ByteArray, off: Int, len: Int): Int {
            if (remaining <= 0) return -1
            val n = inner.read(b, off, minOf(len.toLong(), remaining).toInt())
            if (n > 0) remaining -= n
            return n
        }
    }

    /** Decodes chunked transfer-encoding on the fly. */
    class ChunkedInputStream(private val inner: InputStream) : InputStream() {
        private var chunkRemaining = 0L
        private var finished = false

        override fun read(): Int {
            val buf = ByteArray(1)
            val n = read(buf, 0, 1)
            return if (n <= 0) -1 else buf[0].toInt() and 0xFF
        }

        override fun read(b: ByteArray, off: Int, len: Int): Int {
            if (finished) return -1
            if (chunkRemaining == 0L) {
                if (!nextChunk()) return -1
            }
            val n = inner.read(b, off, minOf(len.toLong(), chunkRemaining).toInt())
            if (n < 0) throw HttpParseException("Connection closed mid-chunk")
            chunkRemaining -= n
            if (chunkRemaining == 0L) {
                // Consume trailing CRLF.
                val cr = inner.read(); val lf = inner.read()
                if (cr != '\r'.code || lf != '\n'.code) throw HttpParseException("Bad chunk terminator")
            }
            return n
        }

        private fun nextChunk(): Boolean {
            val sizeLine = readLine(inner).trim()
            val size = sizeLine.substringBefore(';').trim().toLongOrNull(16)
                ?: throw HttpParseException("Bad chunk size: $sizeLine")
            if (size == 0L) {
                while (readLine(inner).isNotEmpty()) { /* trailers */ }
                finished = true
                return false
            }
            chunkRemaining = size
            return true
        }
    }
}
