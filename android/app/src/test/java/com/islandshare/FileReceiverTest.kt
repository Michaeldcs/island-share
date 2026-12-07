package com.islandshare

import com.islandshare.protocol.Fingerprint
import com.islandshare.server.FileReceiver
import org.junit.Assert.assertEquals
import org.junit.Test
import java.io.ByteArrayInputStream

/** Fixture tests for file-name sanitizing, MIME guessing and hashing. */
class FileReceiverTest {

    @Test
    fun `sanitize strips directories and traversal`() {
        assertEquals("foto.jpg", FileReceiver.sanitizeFileName("../../etc/foto.jpg"))
        assertEquals("foto.jpg", FileReceiver.sanitizeFileName("C:\\Users\\x\\foto.jpg"))
        assertEquals("arquivo", FileReceiver.sanitizeFileName(""))
        assertEquals("a_b.jpg", FileReceiver.sanitizeFileName("a<b.jpg"))
        assertEquals("foto.jpg", FileReceiver.sanitizeFileName("  foto.jpg  "))
    }

    @Test
    fun `guess mime by extension`() {
        assertEquals("image/jpeg", FileReceiver.guessMime("foto.JPG"))
        assertEquals("image/png", FileReceiver.guessMime("x.png"))
        assertEquals("video/mp4", FileReceiver.guessMime("v.mp4"))
        assertEquals("application/pdf", FileReceiver.guessMime("doc.pdf"))
        assertEquals("application/octet-stream", FileReceiver.guessMime("sem-extensao"))
        assertEquals("application/octet-stream", FileReceiver.guessMime("x.xyz"))
    }

    @Test
    fun `sha256 of known bytes`() {
        val hash = FileReceiver.sha256Of(ByteArrayInputStream("abc".toByteArray()))
        assertEquals(
            "ba7816bf8f01cfea414140de5dae2223b00361a396177a9cb410ff61f20015ad",
            hash,
        )
        assertEquals(64, Fingerprint.sha256Hex(ByteArray(0)).length)
    }
}
