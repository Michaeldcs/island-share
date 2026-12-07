package com.islandshare.data

import android.content.Context
import android.content.SharedPreferences
import com.islandshare.protocol.Json

/** One finished (or failed) transfer, shown in the Transfers tab. */
data class TransferRecord(
    val id: String,
    val direction: String, // "sent" | "received"
    val peerAlias: String,
    val fileNames: List<String>,
    val totalBytes: Long,
    val status: String, // "done" | "failed" | "rejected"
    val detail: String = "",
    val timestampMs: Long = System.currentTimeMillis(),
)

/** Transfer history (SharedPreferences JSON, newest first, capped at 100). */
class TransferHistory(context: Context) {

    private val prefs: SharedPreferences =
        context.getSharedPreferences(PREFS, Context.MODE_PRIVATE)

    companion object {
        private const val PREFS = "island_share_history"
        private const val KEY_RECORDS = "records_json"
        private const val MAX_RECORDS = 100
    }

    @Synchronized
    fun records(): List<TransferRecord> {
        val raw = prefs.getString(KEY_RECORDS, null) ?: return emptyList()
        return try {
            val arr = Json.parse(raw)
            if (arr !is Json.Value.Arr) return emptyList()
            arr.items.mapNotNull { v ->
                if (v !is Json.Value.Obj) return@mapNotNull null
                TransferRecord(
                    id = v.str("id") ?: return@mapNotNull null,
                    direction = v.str("direction") ?: "?",
                    peerAlias = v.str("peerAlias") ?: "?",
                    fileNames = (v.arr("fileNames")?.items ?: emptyList())
                        .mapNotNull { (it as? Json.Value.Str)?.v },
                    totalBytes = v.long("totalBytes") ?: 0L,
                    status = v.str("status") ?: "?",
                    detail = v.str("detail") ?: "",
                    timestampMs = v.long("timestampMs") ?: 0L,
                )
            }
        } catch (_: Exception) {
            emptyList()
        }
    }

    @Synchronized
    fun add(record: TransferRecord) {
        val list = (listOf(record) + records()).take(MAX_RECORDS)
        val json = "[" + list.joinToString(",") { r ->
            Json.objOf(
                "id" to r.id,
                "direction" to r.direction,
                "peerAlias" to r.peerAlias,
                "fileNames" to Json.RawJson("[" + r.fileNames.joinToString(",") { Json.quote(it) } + "]"),
                "totalBytes" to r.totalBytes,
                "status" to r.status,
                "detail" to r.detail,
                "timestampMs" to r.timestampMs,
            )
        } + "]"
        prefs.edit().putString(KEY_RECORDS, json).apply()
    }

    @Synchronized
    fun clear() {
        prefs.edit().remove(KEY_RECORDS).apply()
    }
}
