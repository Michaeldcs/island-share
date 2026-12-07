package com.islandshare.server

import android.content.ContentValues
import android.content.Context
import android.net.Uri
import android.provider.MediaStore
import android.util.Log
import com.islandshare.protocol.FileMeta
import java.io.File
import java.io.FileInputStream
import java.io.FileOutputStream
import java.io.InputStream
import java.security.MessageDigest

/**
 * Writes received upload streams to disk, verifies the optional SHA-256
 * (docs §4.2: receiver answers 422 on mismatch), then publishes the file
 * to its final location:
 *  - image/* -> MediaStore Images, relative path "Download/Island Share"
 *    (visible in the Gallery)
 *  - video/* -> MediaStore Video, same folder
 *  - anything else -> MediaStore Downloads, "Download/Island Share"
 *
 * Files first land in the app cache dir as ".part" so a failed/interrupted
 * transfer never leaves a half file in the user's folder.
 */
class FileReceiver(private val context: Context) {

    companion object {
        private const val TAG = "FileReceiver"
        const val RECEIVE_FOLDER = "Island Share"
        const val RELATIVE_PATH = "Download/$RECEIVE_FOLDER"
    }

    data class ReceivedFile(val uri: Uri, val displayName: String, val mimeType: String, val size: Long)

    /** Result of streaming one upload into its temp file. */
    sealed interface StreamResult {
        data class Ok(val tempFile: File, val bytes: Long, val sha256: String) : StreamResult
        data class ChecksumMismatch(val tempFile: File) : StreamResult
    }

    /**
     * Streams [input] (exactly [expectedSize] bytes when known, -1 when the
     * length is unknown e.g. chunked) to a temp file while hashing.
     * Returns ChecksumMismatch when [meta.sha256] was provided and differs.
     * The caller deletes [StreamResult.Ok.tempFile] / mismatch file when done.
     */
    fun streamToTemp(meta: FileMeta, input: InputStream, expectedSize: Long): StreamResult {
        val temp = File(context.cacheDir, "recv-${meta.id}-${System.currentTimeMillis()}.part")
        val digest = MessageDigest.getInstance("SHA-256")
        var bytes = 0L
        FileOutputStream(temp).use { out ->
            val buf = ByteArray(64 * 1024)
            var remaining = expectedSize
            while (true) {
                val toRead = if (expectedSize >= 0) minOf(buf.size.toLong(), remaining).toInt() else buf.size
                if (toRead <= 0) break
                val n = input.read(buf, 0, toRead)
                if (n < 0) break
                out.write(buf, 0, n)
                digest.update(buf, 0, n)
                bytes += n
                if (expectedSize >= 0) {
                    remaining -= n
                    if (remaining <= 0) break
                }
            }
        }
        val hex = digest.digest().joinToString("") { "%02x".format(it) }
        if (meta.sha256 != null && !meta.sha256.equals(hex, ignoreCase = true)) {
            Log.w(TAG, "Checksum mismatch for ${meta.fileName}")
            return StreamResult.ChecksumMismatch(temp)
        }
        return StreamResult.Ok(temp, bytes, hex)
    }

    /** Publishes a verified temp file to MediaStore and returns its URI. */
    fun publish(tempFile: File, meta: FileMeta): ReceivedFile {
        val safeName = sanitizeFileName(meta.fileName)
        val mime = meta.fileType.ifBlank { guessMime(safeName) }
        val (collection, values) = when {
            mime.startsWith("image/") -> MediaStore.Images.Media.EXTERNAL_CONTENT_URI to ContentValues().apply {
                put(MediaStore.Images.Media.DISPLAY_NAME, safeName)
                put(MediaStore.Images.Media.MIME_TYPE, mime)
                put(MediaStore.Images.Media.RELATIVE_PATH, RELATIVE_PATH)
                put(MediaStore.Images.Media.IS_PENDING, 1)
            }
            mime.startsWith("video/") -> MediaStore.Video.Media.EXTERNAL_CONTENT_URI to ContentValues().apply {
                put(MediaStore.Video.Media.DISPLAY_NAME, safeName)
                put(MediaStore.Video.Media.MIME_TYPE, mime)
                put(MediaStore.Video.Media.RELATIVE_PATH, RELATIVE_PATH)
                put(MediaStore.Video.Media.IS_PENDING, 1)
            }
            else -> MediaStore.Downloads.EXTERNAL_CONTENT_URI to ContentValues().apply {
                put(MediaStore.Downloads.DISPLAY_NAME, safeName)
                put(MediaStore.Downloads.MIME_TYPE, mime)
                put(MediaStore.Downloads.RELATIVE_PATH, RELATIVE_PATH)
                put(MediaStore.Downloads.IS_PENDING, 1)
            }
        }
        val resolver = context.contentResolver
        val uri = resolver.insert(collection, values)
            ?: throw IllegalStateException("MediaStore insert failed for $safeName")
        try {
            resolver.openOutputStream(uri)?.use { out ->
                FileInputStream(tempFile).use { `in` -> `in`.copyTo(out) }
            } ?: throw IllegalStateException("Could not open $uri for writing")
            values.clear()
            values.put(MediaStore.MediaColumns.IS_PENDING, 0)
            resolver.update(uri, values, null, null)
        } catch (e: Exception) {
            try { resolver.delete(uri, null, null) } catch (_: Exception) {}
            throw e
        }
        return ReceivedFile(uri, safeName, mime, tempFile.length())
    }

    /** Removes path separators / traversal from a sender-provided file name. */
    fun sanitizeFileName(name: String): String = Companion.sanitizeFileName(name)

    fun guessMime(name: String): String = Companion.guessMime(name)

    companion object {
        /** Removes path separators / traversal from a sender-provided file name. */
        fun sanitizeFileName(name: String): String {
            val base = name.substringAfterLast('/').substringAfterLast('\\').trim()
            val clean = base.replace(Regex("[<>:\"|?*\\u0000-\\u001F]"), "_")
            return clean.ifBlank { "arquivo" }
        }

        fun guessMime(name: String): String = when (name.substringAfterLast('.', "").lowercase()) {
            "jpg", "jpeg" -> "image/jpeg"
            "png" -> "image/png"
            "gif" -> "image/gif"
            "webp" -> "image/webp"
            "heic" -> "image/heic"
            "mp4" -> "video/mp4"
            "mov" -> "video/quicktime"
            "mkv" -> "video/x-matroska"
            "mp3" -> "audio/mpeg"
            "wav" -> "audio/wav"
            "pdf" -> "application/pdf"
            "zip" -> "application/zip"
            "txt" -> "text/plain"
            else -> "application/octet-stream"
        }

        /** SHA-256 of a stream — used by the send path for the optional hash. */
        fun sha256Of(input: InputStream): String {
            val digest = MessageDigest.getInstance("SHA-256")
            val buf = ByteArray(64 * 1024)
            while (true) {
                val n = input.read(buf)
                if (n < 0) break
                digest.update(buf, 0, n)
            }
            return digest.digest().joinToString("") { "%02x".format(it) }
        }
    }
}
