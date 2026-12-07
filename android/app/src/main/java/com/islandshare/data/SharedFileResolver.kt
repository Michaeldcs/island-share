package com.islandshare.data

import android.content.ContentResolver
import android.content.Context
import android.net.Uri
import android.provider.OpenableColumns
import android.webkit.MimeTypeMap
import com.islandshare.protocol.FileMeta
import java.io.InputStream
import java.util.UUID

/**
 * Resolves content:// URIs received from the share sheet (or the file
 * picker) into [FileMeta] + a fresh [InputStream] per read.
 * The stream is opened on demand — the send path opens it once to hash
 * (optional) and once to upload.
 */
class SharedFileResolver(private val context: Context) {

    data class SharedFile(
        val uri: Uri?,
        val meta: FileMeta,
        /** In-memory content for shared text (ACTION_SEND text/plain). */
        val inlineBytes: ByteArray? = null,
        private val contentResolver: ContentResolver? = null,
    ) {
        fun openStream(): InputStream =
            inlineBytes?.inputStream()
                ?: contentResolver?.openInputStream(uri!!)
                ?: throw IllegalStateException("Cannot open $uri")
    }

    /** Resolve one URI. Falls back to a generated name when the provider
     *  does not expose one. */
    fun resolve(uri: Uri): SharedFile {
        var name: String? = null
        var size = -1L
        var mime: String? = null
        context.contentResolver.query(uri, null, null, null, null)?.use { c ->
            if (c.moveToFirst()) {
                val nameIdx = c.getColumnIndex(OpenableColumns.DISPLAY_NAME)
                if (nameIdx >= 0) name = c.getString(nameIdx)
                val sizeIdx = c.getColumnIndex(OpenableColumns.SIZE)
                if (sizeIdx >= 0) size = c.getLong(sizeIdx)
            }
        }
        mime = context.contentResolver.getType(uri)
        if (name.isNullOrBlank()) {
            val ext = MimeTypeMap.getSingleton().getExtensionFromMimeType(mime ?: "")
            name = "arquivo-${System.currentTimeMillis()}" + if (!ext.isNullOrBlank()) ".$ext" else ""
        }
        if (size < 0) {
            // Unknown size: measure by streaming once (needed for
            // Content-Length + the optional SHA-256).
            size = context.contentResolver.openInputStream(uri)?.use { it.countBytes() } ?: 0L
        }
        val meta = FileMeta(
            id = UUID.randomUUID().toString(),
            fileName = name,
            size = size,
            fileType = mime ?: guessMime(name),
        )
        return SharedFile(uri, meta, contentResolver = context.contentResolver)
    }

    /** Shared text (ACTION_SEND with text/plain) becomes a small .txt file. */
    fun fromText(text: String): SharedFile {
        val bytes = text.toByteArray(Charsets.UTF_8)
        val meta = FileMeta(
            id = UUID.randomUUID().toString(),
            fileName = "texto-${System.currentTimeMillis()}.txt",
            size = bytes.size.toLong(),
            fileType = "text/plain",
        )
        return SharedFile(uri = null, meta = meta, inlineBytes = bytes)
    }

    private fun guessMime(name: String): String {
        val ext = name.substringAfterLast('.', "").lowercase()
        return MimeTypeMap.getSingleton().getMimeTypeFromExtension(ext)
            ?: "application/octet-stream"
    }

    private fun InputStream.countBytes(): Long {
        var total = 0L
        val buf = ByteArray(64 * 1024)
        while (true) {
            val n = read(buf)
            if (n < 0) break
            total += n
        }
        return total
    }
}
