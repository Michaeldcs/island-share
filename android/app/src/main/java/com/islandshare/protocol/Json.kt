package com.islandshare.protocol

/**
 * Minimal JSON parser/builder for the LocalSend protocol messages.
 *
 * Deliberately dependency-free (no kotlinx-serialization / Gson / Moshi):
 * the protocol only needs small flat objects, and keeping this hand-rolled
 * makes the whole protocol layer unit-testable on the JVM without Android
 * stubs (org.json is an Android stub in unit tests).
 *
 * Supports: objects, arrays, strings (with \" \\ \/ \b \f \n \r \t and
 * \uXXXX escapes), numbers (long/double), booleans, null.
 * Not supported: duplicate keys (last wins), numbers beyond double range.
 */
object Json {

    sealed interface Value {
        data class Obj(val map: LinkedHashMap<String, Value>) : Value {
            fun str(key: String): String? = (map[key] as? Str)?.v
            fun bool(key: String): Boolean? = (map[key] as? Bool)?.v
            fun num(key: String): Double? = (map[key] as? Num)?.v
            fun long(key: String): Long? = (map[key] as? Num)?.v?.toLong()
            fun obj(key: String): Obj? = map[key] as? Obj
            fun arr(key: String): Arr? = map[key] as? Arr
            fun has(key: String): Boolean = map.containsKey(key)
        }
        data class Arr(val items: List<Value>) : Value
        data class Str(val v: String) : Value
        data class Num(val v: Double) : Value
        data class Bool(val v: Boolean) : Value
        object Null : Value
    }

    fun parse(text: String): Value {
        val p = Parser(text)
        val v = p.value()
        p.skipWs()
        require(p.atEnd()) { "Trailing data after JSON value" }
        return v
    }

    fun parseObject(text: String): Value.Obj {
        val v = parse(text)
        require(v is Value.Obj) { "Expected JSON object, got $v" }
        return v
    }

    private class Parser(private val s: String) {
        private var i = 0
        fun atEnd(): Boolean = i >= s.length

        fun skipWs() {
            while (i < s.length && s[i] in " \t\r\n") i++
        }

        fun value(): Value {
            skipWs()
            require(i < s.length) { "Unexpected end of JSON" }
            return when (val c = s[i]) {
                '{' -> obj()
                '[' -> arr()
                '"' -> Value.Str(string())
                't' -> literal("true", Value.Bool(true))
                'f' -> literal("false", Value.Bool(false))
                'n' -> literal("null", Value.Null)
                else -> number()
            }
        }

        private fun literal(word: String, v: Value): Value {
            require(s.startsWith(word, i)) { "Invalid literal at $i" }
            i += word.length
            return v
        }

        private fun obj(): Value.Obj {
            i++ // {
            val map = LinkedHashMap<String, Value>()
            skipWs()
            if (i < s.length && s[i] == '}') { i++; return Value.Obj(map) }
            while (true) {
                skipWs()
                require(i < s.length && s[i] == '"') { "Expected object key at $i" }
                val key = string()
                skipWs()
                require(i < s.length && s[i] == ':') { "Expected ':' at $i" }
                i++
                map[key] = value()
                skipWs()
                require(i < s.length) { "Unexpected end of object" }
                when (s[i]) {
                    ',' -> { i++; continue }
                    '}' -> { i++; return Value.Obj(map) }
                    else -> error("Expected ',' or '}' at $i")
                }
            }
        }

        private fun arr(): Value.Arr {
            i++ // [
            val items = mutableListOf<Value>()
            skipWs()
            if (i < s.length && s[i] == ']') { i++; return Value.Arr(items) }
            while (true) {
                items += value()
                skipWs()
                require(i < s.length) { "Unexpected end of array" }
                when (s[i]) {
                    ',' -> { i++; continue }
                    ']' -> { i++; return Value.Arr(items) }
                    else -> error("Expected ',' or ']' at $i")
                }
            }
        }

        private fun string(): String {
            require(s[i] == '"') { "Expected '\"' at $i" }
            i++
            val out = StringBuilder()
            while (i < s.length) {
                val c = s[i++]
                when (c) {
                    '"' -> return out.toString()
                    '\\' -> {
                        require(i < s.length) { "Dangling escape" }
                        when (val e = s[i++]) {
                            '"' -> out.append('"')
                            '\\' -> out.append('\\')
                            '/' -> out.append('/')
                            'b' -> out.append('\b')
                            'f' -> out.append('\u000C')
                            'n' -> out.append('\n')
                            'r' -> out.append('\r')
                            't' -> out.append('\t')
                            'u' -> {
                                require(i + 4 <= s.length) { "Bad \\u escape" }
                                out.append(s.substring(i, i + 4).toInt(16).toChar())
                                i += 4
                            }
                            else -> error("Unknown escape \\$e")
                        }
                    }
                    else -> out.append(c)
                }
            }
            error("Unterminated string")
        }

        private fun number(): Value.Num {
            val start = i
            while (i < s.length && s[i] in "-+0123456789.eE") i++
            require(i > start) { "Invalid value at $start" }
            return Value.Num(s.substring(start, i).toDouble())
        }
    }

    /** Small builder: object { "a" to "b", "n" to 3, ... } — null values omitted. */
    fun objOf(vararg pairs: Pair<String, Any?>): String {
        val sb = StringBuilder("{")
        var first = true
        for ((k, v) in pairs) {
            if (v == null) continue
            if (!first) sb.append(',')
            first = false
            sb.append(quote(k)).append(':').append(valueOf(v))
        }
        return sb.append('}').toString()
    }

    fun valueOf(v: Any?): String = when (v) {
        null -> "null"
        is String -> quote(v)
        is Boolean -> v.toString()
        is Number -> if (v is Double || v is Float) {
            val d = v.toDouble()
            if (d == d.toLong().toDouble()) d.toLong().toString() else d.toString()
        } else v.toString()
        is Map<*, *> -> objOf(*v.entries.map { (k, vv) -> k.toString() to vv }.toTypedArray())
        is List<*> -> "[" + v.joinToString(",") { valueOf(it) } + "]"
        is RawJson -> v.json
        else -> quote(v.toString())
    }

    /** Pre-encoded JSON fragment, inserted verbatim. */
    class RawJson(val json: String)

    fun quote(s: String): String {
        val sb = StringBuilder("\"")
        for (c in s) {
            when (c) {
                '"' -> sb.append("\\\"")
                '\\' -> sb.append("\\\\")
                '\b' -> sb.append("\\b")
                '\u000C' -> sb.append("\\f")
                '\n' -> sb.append("\\n")
                '\r' -> sb.append("\\r")
                '\t' -> sb.append("\\t")
                else -> if (c.code < 0x20) sb.append(String.format("\\u%04x", c.code)) else sb.append(c)
            }
        }
        return sb.append('"').toString()
    }
}
