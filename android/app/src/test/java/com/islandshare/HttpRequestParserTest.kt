package com.islandshare

import com.islandshare.net.HttpParseException
import com.islandshare.net.HttpRequestParser
import org.junit.Assert.assertEquals
import org.junit.Assert.assertNull
import org.junit.Assert.assertTrue
import org.junit.Test
import java.io.ByteArrayInputStream

/** Fixture tests for the embedded server's HTTP request parser. */
class HttpRequestParserTest {

    private fun stream(text: String) = ByteArrayInputStream(text.toByteArray(Charsets.UTF_8))

    @Test
    fun `parse simple GET head`() {
        val head = HttpRequestParser.parseHead(stream("GET /api/localsend/v2/info HTTP/1.1\r\nHost: 192.168.1.5:53317\r\n\r\n"))
        assertEquals("GET", head.method)
        assertEquals("/api/localsend/v2/info", head.path)
        assertTrue(head.query.isEmpty())
        assertEquals("192.168.1.5:53317", head.header("host"))
        assertEquals("192.168.1.5:53317", head.header("HOST")) // case-insensitive
    }

    @Test
    fun `parse query string`() {
        val head = HttpRequestParser.parseHead(
            stream("POST /api/localsend/v2/upload?sessionId=s%201&fileId=f1&token=t1 HTTP/1.1\r\nContent-Length: 0\r\n\r\n")
        )
        assertEquals("s 1", head.query["sessionId"])
        assertEquals("f1", head.query["fileId"])
        assertEquals("t1", head.query["token"])
    }

    @Test
    fun `parse absolute-form target`() {
        val head = HttpRequestParser.parseHead(
            stream("POST http://192.168.1.5:53317/api/localsend/v2/register HTTP/1.1\r\nContent-Length: 0\r\n\r\n")
        )
        assertEquals("/api/localsend/v2/register", head.path)
    }

    @Test
    fun `read content-length body`() {
        val body = """{"alias":"Acer Nitro"}"""
        val input = stream(
            "POST /api/localsend/v2/register HTTP/1.1\r\nContent-Type: application/json\r\nContent-Length: ${body.length}\r\n\r\n$body"
        )
        val head = HttpRequestParser.parseHead(input)
        assertEquals(body, HttpRequestParser.readBodyBytes(input, head).decodeToString())
    }

    @Test
    fun `read chunked body`() {
        val input = stream(
            "POST /api/localsend/v2/upload?sessionId=s&fileId=f&token=t HTTP/1.1\r\nTransfer-Encoding: chunked\r\n\r\n" +
                "5\r\nhello\r\n6\r\n world\r\n0\r\n\r\n"
        )
        val head = HttpRequestParser.parseHead(input)
        assertTrue(head.isChunked)
        assertEquals("hello world", HttpRequestParser.readBodyBytes(input, head).decodeToString())
    }

    @Test
    fun `streaming body stops at content-length`() {
        val input = stream(
            "POST /api/localsend/v2/upload?sessionId=s&fileId=f&token=t HTTP/1.1\r\nContent-Length: 5\r\n\r\nhelloEXTRA"
        )
        val head = HttpRequestParser.parseHead(input)
        val body = HttpRequestParser.bodyStream(input, head)
        assertEquals(5L, body.length)
        assertEquals("hello", body.stream.readBytes().decodeToString())
        // The "EXTRA" bytes are still in the stream (we stop at the length).
        assertEquals("EXTRA".toByteArray().size, input.available())
    }

    @Test
    fun `streaming chunked body decodes on the fly`() {
        val input = stream(
            "POST /api/localsend/v2/upload?sessionId=s&fileId=f&token=t HTTP/1.1\r\nTransfer-Encoding: chunked\r\n\r\n" +
                "3\r\nabc\r\n3\r\ndef\r\n0\r\n\r\n"
        )
        val head = HttpRequestParser.parseHead(input)
        val body = HttpRequestParser.bodyStream(input, head)
        assertEquals(-1L, body.length)
        assertEquals("abcdef", body.stream.readBytes().decodeToString())
    }

    @Test(expected = HttpParseException::class)
    fun `malformed request line throws`() {
        HttpRequestParser.parseHead(stream("GARBAGE\r\n\r\n"))
    }

    @Test
    fun `split target without query`() {
        val (path, query) = HttpRequestParser.splitTarget("/api/localsend/v2/info")
        assertEquals("/api/localsend/v2/info", path)
        assertTrue(query.isEmpty())
    }

    @Test
    fun `decode plus handling`() {
        // '+' in a query value decodes to space only when form-encoded; our
        // decoder treats '+' as literal '+' (values come percent-encoded).
        assertEquals("a+b", HttpRequestParser.decode("a%2Bb"))
        assertNull(HttpRequestParser.splitTarget("/x?empty").second["empty"]?.ifBlank { null })
    }
}
