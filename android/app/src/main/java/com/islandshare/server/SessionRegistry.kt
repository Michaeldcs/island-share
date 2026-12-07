package com.islandshare.server

import com.islandshare.protocol.DeviceInfo
import com.islandshare.protocol.FileMeta
import java.util.UUID
import java.util.concurrent.CompletableFuture
import java.util.concurrent.ConcurrentHashMap
import java.util.concurrent.TimeUnit

/** Decision the user (or the auto-accept rule) makes about an incoming session. */
enum class SessionDecision { PENDING, ACCEPTED, REJECTED }

/** One incoming prepare-upload session (docs §4.1). */
class ReceiveSession(
    val sessionId: String,
    val sender: DeviceInfo,
    val files: Map<String, FileMeta>,
    val tokens: Map<String, String>,
) {
    /** Completed when the user taps Accept/Reject (or auto-accept decides). */
    val decisionFuture = CompletableFuture<SessionDecision>()
    @Volatile var decision: SessionDecision = SessionDecision.PENDING
    /** fileId -> received bytes so far (for progress). */
    val receivedBytes = ConcurrentHashMap<String, Long>()
    /** fileId -> true when fully received and verified. */
    val completedFiles = ConcurrentHashMap<String, Boolean>()
    val createdAtMs: Long = System.currentTimeMillis()

    fun decide(d: SessionDecision) {
        decision = d
        decisionFuture.complete(d)
    }

    /** Waits for the decision; false on timeout (treated as rejected). */
    fun awaitDecision(timeoutMs: Long): SessionDecision = try {
        decisionFuture.get(timeoutMs, TimeUnit.MILLISECONDS)
    } catch (_: Exception) {
        SessionDecision.REJECTED
    }

    fun totalBytes(): Long = files.values.sumOf { it.size }
    fun receivedTotal(): Long = receivedBytes.values.sum()
}

/** In-memory registry of incoming sessions, keyed by sessionId. */
class SessionRegistry {
    private val sessions = ConcurrentHashMap<String, ReceiveSession>()

    fun create(sender: DeviceInfo, files: Map<String, FileMeta>): ReceiveSession {
        val sessionId = UUID.randomUUID().toString()
        val tokens = files.keys.associateWith { UUID.randomUUID().toString().replace("-", "") }
        val session = ReceiveSession(sessionId, sender, files, tokens)
        sessions[sessionId] = session
        return session
    }

    fun get(sessionId: String): ReceiveSession? = sessions[sessionId]

    fun remove(sessionId: String) {
        sessions.remove(sessionId)
    }

    fun decide(sessionId: String, decision: SessionDecision): Boolean {
        val s = sessions[sessionId] ?: return false
        s.decide(decision)
        return true
    }

    /** Drop sessions older than [maxAgeMs] that never completed. */
    fun prune(maxAgeMs: Long = 15 * 60 * 1000L) {
        val now = System.currentTimeMillis()
        sessions.entries.removeIf { now - it.value.createdAtMs > maxAgeMs }
    }
}
