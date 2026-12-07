package com.islandshare.discovery

import android.content.Context
import android.net.wifi.WifiManager
import android.util.Log
import com.islandshare.net.LocalSendClient
import com.islandshare.protocol.DeviceInfo
import com.islandshare.protocol.Json
import com.islandshare.protocol.Protocol
import kotlinx.coroutines.CoroutineScope
import kotlinx.coroutines.Dispatchers
import kotlinx.coroutines.Job
import kotlinx.coroutines.async
import kotlinx.coroutines.delay
import kotlinx.coroutines.isActive
import kotlinx.coroutines.launch
import kotlinx.coroutines.withContext
import java.net.DatagramPacket
import java.net.InetAddress
import java.net.MulticastSocket

/**
 * LocalSend discovery (docs §3.1): UDP multicast announce + listen on
 * 224.0.0.167:53317, plus the HTTP register round-trip.
 *
 * Flow:
 *  - On start we announce ourselves (announce=true). Every peer that hears
 *    it POSTs /register back to us — that is how we learn their IP.
 *  - We also listen for peers' announces and answer each one with a
 *    POST /register to the announcer (docs: "First, an HTTP/TCP request
 *    is sent to the origin"). The announce's fingerprint pins the TLS
 *    connection of that register POST.
 *  - Announce repeats every [Protocol.ANNOUNCE_INTERVAL_MS] while running.
 *  - [sweepSubnet] is the legacy HTTP fallback (docs §3.2): POST /register
 *    to every address of the local /24. Only on manual refresh — it is
 *    chatty and slow, never automatic.
 *
 * Self-discovery is filtered by our own fingerprint. Devices are kept in
 * [DeviceStore] so the share sheet stays warm across restarts.
 */
class DiscoveryManager(
    private val context: Context,
    private val deviceStore: DeviceStore,
    private val ourInfoProvider: () -> DeviceInfo,
    private val onDevicesChanged: () -> Unit = {},
) {
    companion object {
        private const val TAG = "Discovery"
        private const val SOCKET_TIMEOUT_MS = 2_000
    }

    private val scope = CoroutineScope(Dispatchers.IO + Job())
    private var listenJob: Job? = null
    private var announceJob: Job? = null
    @Volatile private var running = false

    fun start() {
        if (running) return
        running = true
        listenJob = scope.launch { listenLoop() }
        announceJob = scope.launch {
            while (isActive && running) {
                announce()
                delay(Protocol.ANNOUNCE_INTERVAL_MS)
            }
        }
        Log.i(TAG, "Discovery started")
    }

    fun stop() {
        running = false
        listenJob?.cancel()
        announceJob?.cancel()
        Log.i(TAG, "Discovery stopped")
    }

    /** Send one announce now (also called by the announce loop). */
    fun announce() {
        try {
            val us = ourInfoProvider()
            val payload = us.toJson(announce = true).toByteArray(Charsets.UTF_8)
            val group = InetAddress.getByName(Protocol.MULTICAST_ADDRESS)
            MulticastSocket().use { socket ->
                socket.timeToLive = 1 // LAN only
                val packet = DatagramPacket(payload, payload.size, group, Protocol.PORT)
                socket.send(packet)
            }
        } catch (e: Exception) {
            Log.w(TAG, "Announce failed: ${e.message}")
        }
    }

    private suspend fun listenLoop() {
        val wifi = context.applicationContext.getSystemService(Context.WIFI_SERVICE) as? WifiManager
        val lock = wifi?.createMulticastLock("island-share-discovery")?.apply {
            setReferenceCounted(true)
            acquire()
        }
        try {
            MulticastSocket(Protocol.PORT).use { socket ->
                socket.soTimeout = SOCKET_TIMEOUT_MS
                socket.joinGroup(InetAddress.getByName(Protocol.MULTICAST_ADDRESS))
                val buf = ByteArray(8 * 1024)
                while (running) {
                    try {
                        val packet = DatagramPacket(buf, buf.size)
                        socket.receive(packet)
                        val text = String(packet.data, 0, packet.length, Charsets.UTF_8)
                        handleMulticastMessage(text, packet.address.hostAddress ?: "")
                    } catch (e: java.net.SocketTimeoutException) {
                        // Loop again; keeps the loop cancellable.
                    } catch (e: Exception) {
                        if (running) Log.w(TAG, "Listen error: ${e.message}")
                    }
                }
                try { socket.leaveGroup(InetAddress.getByName(Protocol.MULTICAST_ADDRESS)) } catch (_: Exception) {}
            }
        } catch (e: Exception) {
            Log.e(TAG, "Multicast socket failed (multicast may be blocked on this network): ${e.message}")
        } finally {
            try { if (lock?.isHeld == true) lock.release() } catch (_: Exception) {}
        }
    }

    /** Handles one received multicast datagram. Pure-ish: parses the JSON,
     *  ignores our own fingerprint and non-announce replies, and answers
     *  announces with a register POST. Extracted for unit tests. */
    fun handleMulticastMessage(text: String, senderIp: String) {
        val device = try {
            DeviceInfo.fromJson(text)
        } catch (e: Exception) {
            Log.w(TAG, "Ignoring malformed announce: ${e.message}")
            return
        }
        val us = ourInfoProvider()
        if (device.fingerprint.isNotEmpty() && device.fingerprint == us.fingerprint) return // self
        if (device.alias.isBlank()) return
        val withIp = device.copy(ip = senderIp, lastSeenMs = System.currentTimeMillis())
        deviceStore.remember(withIp)
        onDevicesChanged()
        // Only announce==true triggers a response (docs §3.1).
        val announce = try {
            (Json.parseObject(text).bool("announce")) ?: false
        } catch (_: Exception) { false }
        if (announce) {
            scope.launch { answerAnnounce(withIp) }
        }
    }

    private suspend fun answerAnnounce(peer: DeviceInfo) {
        withContext(Dispatchers.IO) {
            try {
                val us = ourInfoProvider()
                val reply = LocalSendClient().register(peer, us)
                deviceStore.remember(reply)
                onDevicesChanged()
            } catch (e: Exception) {
                Log.w(TAG, "register POST to ${peer.ip} failed: ${e.message}")
            }
        }
    }

    /**
     * Legacy HTTP discovery (docs §3.2): POST /register to every host of
     * the current Wi-Fi /24. Manual refresh only. Returns the devices found.
     * The sweep uses trust-on-first-use (we do not know the peer's
     * fingerprint yet) and keeps only the fingerprint the peer presents.
     */
    suspend fun sweepSubnet(onProgress: (done: Int, total: Int) -> Unit = { _, _ -> }): List<DeviceInfo> =
        withContext(Dispatchers.IO) {
            val wifi = context.applicationContext.getSystemService(Context.WIFI_SERVICE) as? WifiManager
            val ipInt = wifi?.connectionInfo?.ipAddress ?: 0
            if (ipInt == 0) return@withContext emptyList()
            // ipAddress is little-endian.
            val base = ipInt and 0xFFFFFF00.toInt()
            val us = ourInfoProvider()
            val found = mutableListOf<DeviceInfo>()
            val semaphore = kotlinx.coroutines.sync.Semaphore(32)
            val jobs = (1..254).mapNotNull { host ->
                val ipBytes = byteArrayOf(
                    (base and 0xFF).toByte(),
                    ((base shr 8) and 0xFF).toByte(),
                    ((base shr 16) and 0xFF).toByte(),
                    host.toByte(),
                )
                val ip = InetAddress.getByAddress(ipBytes).hostAddress ?: return@mapNotNull null
                async {
                    semaphore.acquire()
                    try {
                        // Blank fingerprint -> TOFU: LocalSendClient pins to
                        // nothing and we trust the fingerprint presented.
                        val probe = us.copy(ip = ip, fingerprint = "")
                        LocalSendClient().register(probe, us)
                            .copy(ip = ip, lastSeenMs = System.currentTimeMillis())
                    } catch (_: Exception) {
                        null
                    } finally {
                        semaphore.release()
                    }
                }
            }
            var done = 0
            for (job in jobs) {
                val device = runCatching { job.await() }.getOrNull()
                if (device != null && device.fingerprint.isNotEmpty() && device.fingerprint != us.fingerprint) {
                    deviceStore.remember(device)
                    found += device
                }
                done++
                onProgress(done, 254)
            }
            if (found.isNotEmpty()) onDevicesChanged()
            found
        }
}
