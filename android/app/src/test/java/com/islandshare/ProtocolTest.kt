package com.islandshare

import com.islandshare.protocol.DeviceInfo
import com.islandshare.protocol.DeviceType
import com.islandshare.protocol.FileMeta
import com.islandshare.protocol.Fingerprint
import com.islandshare.protocol.Json
import com.islandshare.protocol.PrepareUploadRequest
import com.islandshare.protocol.PrepareUploadResponse
import com.islandshare.protocol.Protocol
import org.junit.Assert.assertEquals
import org.junit.Assert.assertFalse
import org.junit.Assert.assertTrue
import org.junit.Test

/** Fixture tests for the LocalSend Protocol v2.2 message codecs + URLs. */
class ProtocolTest {

    private val pc = DeviceInfo(
        alias = "Acer Nitro",
        deviceModel = "Windows",
        deviceType = DeviceType.DESKTOP,
        fingerprint = "a".repeat(64),
        port = 53317,
        protocol = "https",
        download = true,
        ip = "192.168.1.10",
    )

    @Test
    fun `announce message matches docs section 3_1`() {
        val json = pc.toJson(announce = true)
        val obj = Json.parseObject(json)
        assertEquals("Acer Nitro", obj.str("alias"))
        assertEquals("2.0", obj.str("version"))
        assertEquals("Windows", obj.str("deviceModel"))
        assertEquals("desktop", obj.str("deviceType"))
        assertEquals("a".repeat(64), obj.str("fingerprint"))
        assertEquals(53317L, obj.long("port"))
        assertEquals("https", obj.str("protocol"))
        assertEquals(true, obj.bool("download"))
        assertEquals(true, obj.bool("announce"))
    }

    @Test
    fun `register message has no announce field`() {
        val obj = Json.parseObject(pc.toJson())
        assertFalse(obj.has("announce"))
    }

    @Test
    fun `parse announce from the wire`() {
        val wire = """{"alias":"Nice Orange","version":"2.0","deviceModel":"Samsung","deviceType":"mobile","fingerprint":"abc","port":53317,"protocol":"https","download":true,"announce":true}"""
        val device = DeviceInfo.fromJson(wire)
        assertEquals("Nice Orange", device.alias)
        assertEquals(DeviceType.MOBILE, device.deviceType)
        assertEquals("Samsung", device.deviceModel)
        assertTrue((Json.parseObject(wire).bool("announce") ?: false))
    }

    @Test
    fun `unknown device type falls back to desktop`() {
        assertEquals(DeviceType.DESKTOP, DeviceType.fromWire("toaster"))
        assertEquals(DeviceType.DESKTOP, DeviceType.fromWire(null))
        assertEquals(DeviceType.MOBILE, DeviceType.fromWire("mobile"))
    }

    @Test
    fun `fingerprint is sha256 hex`() {
        // Known vector: SHA-256("abc").
        assertEquals(
            "ba7816bf8f01cfea414140de5dae2223b00361a396177a9cb410ff61f20015ad",
            Fingerprint.sha256Hex("abc"),
        )
        assertTrue(Fingerprint.isValid("a".repeat(64)))
        assertFalse(Fingerprint.isValid("xyz"))
        assertFalse(Fingerprint.isValid(null))
        assertFalse(Fingerprint.isValid("A".repeat(64))) // lowercase hex only
    }

    @Test
    fun `prepare-upload request round trip`() {
        val file = FileMeta(id = "f1", fileName = "foto.jpg", size = 1234, fileType = "image/jpeg", sha256 = "b".repeat(64))
        val req = PrepareUploadRequest(pc, mapOf("f1" to file))
        val parsed = PrepareUploadRequest.fromJson(req.toJson())
        assertEquals("Acer Nitro", parsed.info.alias)
        assertEquals(1, parsed.files.size)
        val back = parsed.files.getValue("f1")
        assertEquals("foto.jpg", back.fileName)
        assertEquals(1234L, back.size)
        assertEquals("image/jpeg", back.fileType)
        assertEquals("b".repeat(64), back.sha256)
    }

    @Test
    fun `prepare-upload response round trip`() {
        val resp = PrepareUploadResponse("sess-1", mapOf("f1" to "tok-1", "f2" to "tok-2"))
        val parsed = PrepareUploadResponse.fromJson(resp.toJson())
        assertEquals("sess-1", parsed.sessionId)
        assertEquals("tok-1", parsed.tokens["f1"])
        assertEquals("tok-2", parsed.tokens["f2"])
    }

    @Test
    fun `url building`() {
        assertEquals("https://192.168.1.10:53317", Protocol.baseUrl("https", "192.168.1.10", 53317))
        assertEquals(
            "https://192.168.1.10:53317/api/localsend/v2/register",
            Protocol.registerUrl("https", "192.168.1.10", 53317),
        )
        assertEquals(
            "https://192.168.1.10:53317/api/localsend/v2/prepare-upload",
            Protocol.prepareUploadUrl("https", "192.168.1.10", 53317),
        )
        val upload = Protocol.uploadUrl("https", "192.168.1.10", 53317, "s 1", "f/1", "t+1")
        assertTrue(upload.startsWith("https://192.168.1.10:53317/api/localsend/v2/upload?"))
        assertTrue(upload.contains("sessionId=s%201"))
        assertTrue(upload.contains("fileId=f%2F1"))
        assertTrue(upload.contains("token=t%2B1"))
        assertEquals(
            "https://192.168.1.10:53317/api/localsend/v2/cancel?sessionId=s%201",
            Protocol.cancelUrl("https", "192.168.1.10", 53317, "s 1"),
        )
    }

    @Test
    fun `defaults are multicast 224_0_0_167 port 53317`() {
        assertEquals("224.0.0.167", Protocol.MULTICAST_ADDRESS)
        assertEquals(53317, Protocol.PORT)
        assertEquals("/api/localsend/v2/register", Protocol.REGISTER_PATH)
        assertEquals("/api/localsend/v2/prepare-upload", Protocol.PREPARE_UPLOAD_PATH)
        assertEquals("/api/localsend/v2/upload", Protocol.UPLOAD_PATH)
    }
}
