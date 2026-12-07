package com.islandshare

import com.islandshare.protocol.Json
import org.junit.Assert.assertEquals
import org.junit.Assert.assertNull
import org.junit.Assert.assertTrue
import org.junit.Test

/** Fixture tests for the hand-rolled JSON parser/builder (no network). */
class JsonTest {

    @Test
    fun `parse flat object`() {
        val obj = Json.parseObject("""{"alias":"Acer Nitro","port":53317,"download":true}""")
        assertEquals("Acer Nitro", obj.str("alias"))
        assertEquals(53317L, obj.long("port"))
        assertEquals(true, obj.bool("download"))
    }

    @Test
    fun `parse nested object and array`() {
        val obj = Json.parseObject("""{"files":{"a":{"id":"a","size":10}},"tags":["x","y"]}""")
        val file = obj.obj("files")!!.obj("a")!!
        assertEquals("a", file.str("id"))
        assertEquals(10L, file.long("size"))
        assertEquals(2, obj.arr("tags")!!.items.size)
    }

    @Test
    fun `parse null and missing keys`() {
        val obj = Json.parseObject("""{"deviceModel":null}""")
        assertNull(obj.str("deviceModel"))
        assertNull(obj.str("nope"))
    }

    @Test
    fun `parse string escapes`() {
        val obj = Json.parseObject("""{"a":"x\ny\"z\\\/\u0041"}""")
        assertEquals("x\ny\"z\\/A", obj.str("a"))
    }

    @Test
    fun `parse numbers`() {
        val obj = Json.parseObject("""{"i":42,"f":1.5,"neg":-3}""")
        assertEquals(42.0, obj.num("i")!!, 0.0)
        assertEquals(1.5, obj.num("f")!!, 0.0)
        assertEquals(-3.0, obj.num("neg")!!, 0.0)
    }

    @Test(expected = IllegalArgumentException::class)
    fun `parse malformed throws`() {
        Json.parseObject("""{"a":}""")
    }

    @Test(expected = IllegalArgumentException::class)
    fun `parse trailing data throws`() {
        Json.parse("""{} garbage""")
    }

    @Test
    fun `build object omits nulls and quotes strings`() {
        val json = Json.objOf("a" to "x\"y", "b" to 3, "c" to null, "d" to true)
        assertEquals("""{"a":"x\"y","b":3,"d":true}""", json)
        // Round-trip.
        val obj = Json.parseObject(json)
        assertEquals("x\"y", obj.str("a"))
        assertEquals(3L, obj.long("b"))
    }

    @Test
    fun `build nested raw json`() {
        val inner = Json.objOf("id" to "f1", "size" to 99)
        val json = Json.objOf("files" to Json.RawJson("""{"f1":$inner}"""))
        val obj = Json.parseObject(json)
        assertEquals(99L, obj.obj("files")!!.obj("f1")!!.long("size"))
    }

    @Test
    fun `quote escapes control chars`() {
        assertEquals("\"a\\nb\"", Json.quote("a\nb"))
        assertEquals("\"a\\u0001b\"", Json.quote("a\u0001b"))
    }
}
