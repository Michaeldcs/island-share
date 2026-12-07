package com.islandshare.service

import android.app.Notification
import android.app.NotificationChannel
import android.app.NotificationManager
import android.app.PendingIntent
import android.app.Service
import android.content.Context
import android.content.Intent
import android.net.Uri
import android.os.Build
import android.os.IBinder
import android.util.Log
import androidx.core.app.NotificationCompat
import androidx.core.app.NotificationManagerCompat
import com.islandshare.MainActivity
import com.islandshare.R
import com.islandshare.data.SettingsStore
import com.islandshare.data.SharedFileResolver
import com.islandshare.data.TransferHistory
import com.islandshare.data.TransferRecord
import com.islandshare.discovery.DeviceStore
import com.islandshare.discovery.DiscoveryManager
import com.islandshare.net.LocalSendClient
import com.islandshare.protocol.CertManager
import com.islandshare.protocol.DeviceInfo
import com.islandshare.protocol.Protocol
import com.islandshare.server.FileReceiver
import com.islandshare.server.ReceiveServer
import com.islandshare.server.ReceiveSession
import com.islandshare.server.SessionDecision
import com.islandshare.server.SessionRegistry
import kotlinx.coroutines.CoroutineScope
import kotlinx.coroutines.Dispatchers
import kotlinx.coroutines.SupervisorJob
import kotlinx.coroutines.cancel
import kotlinx.coroutines.launch
import java.util.UUID
import java.util.concurrent.ConcurrentHashMap

/**
 * Foreground service: owns discovery, the embedded HTTPS receive server,
 * outgoing send jobs and all transfer notifications.
 *
 * Started on app launch and (when Settings.backgroundServer is on) at boot.
 * START_STICKY so the PC can reach the phone even after the app is swiped
 * away — that is the whole point of PC → phone.
 */
class TransferService : Service() {

    companion object {
        const val ACTION_START = "com.islandshare.START"
        const val ACTION_STOP = "com.islandshare.STOP"
        const val ACTION_SEND = "com.islandshare.SEND"
        const val ACTION_REFRESH = "com.islandshare.REFRESH"
        const val EXTRA_TARGET_FINGERPRINT = "target_fingerprint"
        const val EXTRA_URIS = "uris"
        const val EXTRA_TEXT = "text"

        const val CHANNEL_STATUS = "island_status"
        const val CHANNEL_TRANSFER = "island_transfer"
        const val CHANNEL_RECEIVE = "island_receive"

        const val NOTIF_STATUS_ID = 1001
        const val NOTIF_SEND_BASE = 2000
        const val NOTIF_RECEIVE_BASE = 3000

        private const val TAG = "TransferService"

        fun start(context: Context) {
            val intent = Intent(context, TransferService::class.java).setAction(ACTION_START)
            context.startForegroundService(intent)
        }

        /** Ask the service to send [uris] (or [text]) to a known device. */
        fun send(context: Context, targetFingerprint: String, uris: ArrayList<Uri> = arrayListOf(), text: String? = null) {
            val intent = Intent(context, TransferService::class.java).setAction(ACTION_SEND)
                .putExtra(EXTRA_TARGET_FINGERPRINT, targetFingerprint)
                .putParcelableArrayListExtra(EXTRA_URIS, uris)
            if (text != null) intent.putExtra(EXTRA_TEXT, text)
            context.startForegroundService(intent)
        }
    }

    private val scope = CoroutineScope(Dispatchers.IO + SupervisorJob())
    private lateinit var settings: SettingsStore
    private lateinit var deviceStore: DeviceStore
    private lateinit var history: TransferHistory
    private lateinit var certManager: CertManager
    private lateinit var discovery: DiscoveryManager
    private lateinit var server: ReceiveServer
    private val registry = SessionRegistry()

    /** Our identity, computed once (cert generation happens on first run). */
    private lateinit var ourInfo: DeviceInfo

    override fun onCreate() {
        super.onCreate()
        settings = SettingsStore(this)
        deviceStore = DeviceStore(this)
        history = TransferHistory(this)
        certManager = CertManager(this)
        ourInfo = buildOurInfo()
        discovery = DiscoveryManager(this, deviceStore, { ourInfo }) {
            scope.launch(Dispatchers.Main) { refreshShortcuts() }
        }
        val fileReceiver = FileReceiver(this)
        server = ReceiveServer(
            sslContext = certManager.serverSslContext(),
            ourInfoProvider = { ourInfo },
            deviceStore = deviceStore,
            settings = settings,
            fileReceiver = fileReceiver,
            registry = registry,
            listener = object : ReceiveServer.Listener {
                override fun onIncomingSession(session: ReceiveSession) = showAcceptNotification(session)
                override fun onReceiveProgress(session: ReceiveSession, fileId: String, received: Long, total: Long) =
                    showReceiveProgress(session, fileId, received, total)
                override fun onFileReceived(session: ReceiveSession, file: FileReceiver.ReceivedFile) {
                    lastUriBySession[session.sessionId] = file.uri
                }
                override fun onSessionFinished(session: ReceiveSession) =
                    this@TransferService.onSessionFinished(session)
                override fun onSessionRejected(session: ReceiveSession) {
                    cancelNotification(NOTIF_RECEIVE_BASE + session.sessionId.hashCode().mod(1000))
                    history.add(
                        TransferRecord(
                            id = UUID.randomUUID().toString(),
                            direction = "received",
                            peerAlias = session.sender.alias,
                            fileNames = session.files.values.map { it.fileName },
                            totalBytes = session.totalBytes(),
                            status = "rejected",
                        )
                    )
                }
            },
        )
        createChannels()
    }

    override fun onStartCommand(intent: Intent?, flags: Int, startId: Int): Int {
        startForeground(NOTIF_STATUS_ID, statusNotification())
        discovery.start()
        try { server.start() } catch (e: Exception) {
            Log.e(TAG, "Receive server failed to start: ${e.message}")
        }
        refreshShortcuts()
        when (intent?.action) {
            ACTION_SEND -> {
                val fp = intent.getStringExtra(EXTRA_TARGET_FINGERPRINT) ?: ""
                val uris = intent.getParcelableArrayListExtra<Uri>(EXTRA_URIS) ?: arrayListOf()
                val text = intent.getStringExtra(EXTRA_TEXT)
                scope.launch { runSend(fp, uris, text) }
            }
            ACTION_REFRESH -> {
                // Manual refresh: re-announce + legacy subnet sweep.
                discovery.announce()
                scope.launch { discovery.sweepSubnet() }
            }
            ACTION_STOP -> stopSelf()
            ACTION_START -> {
                // Accept/Reject routed from the notification (ReceiveActionReceiver).
                val sessionId = intent.getStringExtra(ReceiveActionReceiver.EXTRA_SESSION_ID)
                val decisionName = intent.getStringExtra("decision")
                if (sessionId != null && decisionName != null) {
                    runCatching { SessionDecision.valueOf(decisionName) }.getOrNull()?.let {
                        decideSession(sessionId, it)
                        if (it == SessionDecision.ACCEPTED && intent.getBooleanExtra("trust", false)) {
                            registry.get(sessionId)?.sender?.fingerprint?.let { fp ->
                                if (fp.isNotBlank()) deviceStore.setTrusted(fp, true)
                            }
                        }
                    }
                }
            }
        }
        return START_STICKY
    }

    override fun onDestroy() {
        discovery.stop()
        server.stop()
        scope.cancel()
        super.onDestroy()
    }

    override fun onBind(intent: Intent?): IBinder? = null

    // ---- Identity ----

    private fun buildOurInfo(): DeviceInfo {
        val fingerprint = try {
            certManager.fingerprint()
        } catch (e: Exception) {
            Log.e(TAG, "Certificate unavailable, using random fingerprint: ${e.message}")
            UUID.randomUUID().toString().replace("-", "")
        }
        return DeviceInfo(
            alias = settings.deviceName,
            deviceModel = Build.MODEL,
            deviceType = com.islandshare.protocol.DeviceType.MOBILE,
            fingerprint = fingerprint,
            port = Protocol.PORT,
            protocol = "https",
            download = false,
            ip = "",
        )
    }

    fun ourInfo(): DeviceInfo = ourInfo

    fun knownDevices(): List<DeviceInfo> = deviceStore.knownDevices()

    // ---- Send path ----

    private suspend fun runSend(targetFingerprint: String, uris: List<Uri>, text: String?) {
        val target = deviceStore.byFingerprint(targetFingerprint)
        if (target == null || target.ip.isBlank()) {
            Log.w(TAG, "Send target unknown: $targetFingerprint")
            return
        }
        val resolver = SharedFileResolver(this)
        val files = mutableListOf<SharedFileResolver.SharedFile>()
        for (uri in uris) {
            try { files += resolver.resolve(uri) } catch (e: Exception) {
                Log.w(TAG, "Cannot resolve $uri: ${e.message}")
            }
        }
        if (text != null) files += resolver.fromText(text)
        if (files.isEmpty()) return
        val jobId = UUID.randomUUID().toString()
        val notifId = NOTIF_SEND_BASE + (jobId.hashCode().mod(900))
        val client = LocalSendClient()
        try {
            // Optional SHA-256 for files up to 512 MiB (docs §4.1: nullable).
            val metas = files.map { f ->
                val meta = f.meta
                if (meta.size in 1..(512L * 1024 * 1024)) {
                    try {
                        val hash = f.openStream().use { com.islandshare.server.FileReceiver.sha256Of(it) }
                        meta.copy(sha256 = hash)
                    } catch (_: Exception) { meta }
                } else meta
            }
            showSendProgress(notifId, target.alias, 0, metas.sumOf { it.size }, metas.size)
            val prepared = client.prepareUpload(target, ourInfo, metas)
            var sentBytes = 0L
            val totalBytes = metas.sumOf { it.size }
            for ((index, file) in files.withIndex()) {
                val meta = metas[index]
                val token = prepared.tokens[meta.id]
                    ?: throw java.io.IOException("O PC não devolveu token para ${meta.fileName}")
                file.openStream().use { stream ->
                    client.upload(target, prepared.sessionId, meta, token, stream) { sent, _ ->
                        showSendProgress(notifId, target.alias, sentBytes + sent, totalBytes, metas.size)
                    }
                }
                sentBytes += meta.size
                showSendProgress(notifId, target.alias, sentBytes, totalBytes, metas.size)
            }
            showSendDone(notifId, target.alias, metas.size)
            history.add(
                TransferRecord(
                    id = jobId, direction = "sent", peerAlias = target.alias,
                    fileNames = metas.map { it.fileName }, totalBytes = totalBytes, status = "done",
                )
            )
        } catch (e: Exception) {
            val reason = (e as? LocalSendClient.SendError)?.message ?: "Falha no envio: ${e.message}"
            Log.w(TAG, "Send failed: $reason")
            showSendFailed(notifId, target.alias, reason)
            history.add(
                TransferRecord(
                    id = jobId, direction = "sent", peerAlias = target.alias,
                    fileNames = files.map { it.meta.fileName },
                    totalBytes = files.sumOf { it.meta.size }, status = "failed", detail = reason,
                )
            )
        }
    }

    // ---- Receive path ----

    private fun onSessionFinished(session: ReceiveSession) {
        cancelNotification(NOTIF_RECEIVE_BASE + session.sessionId.hashCode().mod(1000))
        val names = session.files.values.map { it.fileName }
        history.add(
            TransferRecord(
                id = session.sessionId, direction = "received", peerAlias = session.sender.alias,
                fileNames = names, totalBytes = session.totalBytes(), status = "done",
            )
        )
        // "Recebido — tocar para abrir": opens the last received file (the
        // common case is a single photo/video).
        val uri = lastReceivedUri(session.sessionId)
        showReceivedDone(session, uri)
    }

    // The server publishes files one by one; keep the last URI per session.
    private val lastUriBySession = ConcurrentHashMap<String, Uri>()
    private fun lastReceivedUri(sessionId: String): Uri? = lastUriBySession[sessionId]

    // ---- Shortcuts (share sheet direct targets) ----

    private fun refreshShortcuts() {
        ShareShortcutManager.refresh(this, deviceStore)
    }

    // ---- Notifications ----

    private fun createChannels() {
        val nm = getSystemService(Context.NOTIFICATION_SERVICE) as NotificationManager
        nm.createNotificationChannel(
            NotificationChannel(CHANNEL_STATUS, "Island Share ativo", NotificationManager.IMPORTANCE_LOW).apply {
                description = "Mostra que o recebimento está ativo"
            }
        )
        nm.createNotificationChannel(
            NotificationChannel(CHANNEL_TRANSFER, "Transferências", NotificationManager.IMPORTANCE_LOW).apply {
                description = "Progresso de envios e recebimentos"
            }
        )
        nm.createNotificationChannel(
            NotificationChannel(CHANNEL_RECEIVE, "Recebimentos", NotificationManager.IMPORTANCE_HIGH).apply {
                description = "Pedidos de envio do PC — Aceitar ou Recusar"
            }
        )
    }

    private fun statusNotification(): Notification {
        val openApp = PendingIntent.getActivity(
            this, 0, Intent(this, MainActivity::class.java),
            PendingIntent.FLAG_UPDATE_CURRENT or PendingIntent.FLAG_IMMUTABLE,
        )
        return NotificationCompat.Builder(this, CHANNEL_STATUS)
            .setSmallIcon(R.drawable.ic_island)
            .setContentTitle("Island Share ativo")
            .setContentText("Pronto para receber do PC — ${ourInfo.alias}")
            .setContentIntent(openApp)
            .setOngoing(true)
            .build()
    }

    private fun showSendProgress(id: Int, peer: String, sent: Long, total: Long, count: Int) {
        val pct = if (total > 0) (sent * 100 / total).toInt() else 0
        val n = NotificationCompat.Builder(this, CHANNEL_TRANSFER)
            .setSmallIcon(R.drawable.ic_island)
            .setContentTitle("Enviando para $peer")
            .setContentText("$count arquivo(s) — $pct%")
            .setProgress(100, pct, total <= 0)
            .setOngoing(true)
            .build()
        NotificationManagerCompat.from(this).notify(id, n)
    }

    private fun showSendDone(id: Int, peer: String, count: Int) {
        val n = NotificationCompat.Builder(this, CHANNEL_TRANSFER)
            .setSmallIcon(R.drawable.ic_island)
            .setContentTitle("Enviado para $peer")
            .setContentText(if (count == 1) "1 arquivo enviado" else "$count arquivos enviados")
            .setAutoCancel(true)
            .build()
        NotificationManagerCompat.from(this).notify(id, n)
    }

    private fun showSendFailed(id: Int, peer: String, reason: String) {
        val n = NotificationCompat.Builder(this, CHANNEL_TRANSFER)
            .setSmallIcon(R.drawable.ic_island)
            .setContentTitle("Não foi possível enviar para $peer")
            .setContentText(reason)
            .setStyle(NotificationCompat.BigTextStyle().bigText(reason))
            .setAutoCancel(true)
            .build()
        NotificationManagerCompat.from(this).notify(id, n)
    }

    private fun showAcceptNotification(session: ReceiveSession) {
        val id = NOTIF_RECEIVE_BASE + session.sessionId.hashCode().mod(1000)
        val names = session.files.values.joinToString(", ") { it.fileName }
        val accept = PendingIntent.getBroadcast(
            this, id, ReceiveActionReceiver.acceptIntent(this, session.sessionId),
            PendingIntent.FLAG_UPDATE_CURRENT or PendingIntent.FLAG_IMMUTABLE,
        )
        val acceptTrust = PendingIntent.getBroadcast(
            this, id + 100, ReceiveActionReceiver.acceptAndTrustIntent(this, session.sessionId),
            PendingIntent.FLAG_UPDATE_CURRENT or PendingIntent.FLAG_IMMUTABLE,
        )
        val reject = PendingIntent.getBroadcast(
            this, id + 5000, ReceiveActionReceiver.rejectIntent(this, session.sessionId),
            PendingIntent.FLAG_UPDATE_CURRENT or PendingIntent.FLAG_IMMUTABLE,
        )
        val n = NotificationCompat.Builder(this, CHANNEL_RECEIVE)
            .setSmallIcon(R.drawable.ic_island)
            .setContentTitle("${session.sender.alias} quer enviar ${session.files.size} arquivo(s)")
            .setContentText(names)
            .setStyle(NotificationCompat.BigTextStyle().bigText(names))
            .addAction(NotificationCompat.Action.Builder(R.drawable.ic_check, "Aceitar", accept).build())
            .addAction(NotificationCompat.Action.Builder(R.drawable.ic_check, "Aceitar e confiar", acceptTrust).build())
            .addAction(NotificationCompat.Action.Builder(R.drawable.ic_close, "Recusar", reject).build())
            .setAutoCancel(false)
            .setOngoing(true)
            .build()
        NotificationManagerCompat.from(this).notify(id, n)
    }

    private fun showReceiveProgress(session: ReceiveSession, fileId: String, received: Long, total: Long) {
        val id = NOTIF_RECEIVE_BASE + session.sessionId.hashCode().mod(1000)
        val overall = session.receivedTotal()
        val overallTotal = session.totalBytes()
        val pct = if (overallTotal > 0) (overall * 100 / overallTotal).toInt() else 0
        val n = NotificationCompat.Builder(this, CHANNEL_TRANSFER)
            .setSmallIcon(R.drawable.ic_island)
            .setContentTitle("Recebendo de ${session.sender.alias}")
            .setContentText("$pct%")
            .setProgress(100, pct, overallTotal <= 0)
            .setOngoing(true)
            .build()
        NotificationManagerCompat.from(this).notify(id, n)
    }

    private fun showReceivedDone(session: ReceiveSession, uri: Uri?) {
        val id = NOTIF_RECEIVE_BASE + session.sessionId.hashCode().mod(1000)
        val builder = NotificationCompat.Builder(this, CHANNEL_TRANSFER)
            .setSmallIcon(R.drawable.ic_island)
            .setContentTitle("Recebido de ${session.sender.alias}")
            .setContentText("Tocar para abrir")
            .setAutoCancel(true)
        if (uri != null) {
            val mime = session.files.values.firstOrNull()?.fileType ?: "*/*"
            val view = Intent(Intent.ACTION_VIEW).apply {
                setDataAndType(uri, mime)
                addFlags(Intent.FLAG_GRANT_READ_URI_PERMISSION)
            }
            val pi = PendingIntent.getActivity(
                this, id, view, PendingIntent.FLAG_UPDATE_CURRENT or PendingIntent.FLAG_IMMUTABLE,
            )
            builder.setContentIntent(pi)
        }
        NotificationManagerCompat.from(this).notify(id, builder.build())
    }

    private fun cancelNotification(id: Int) {
        NotificationManagerCompat.from(this).cancel(id)
    }

    /** Accept/Reject from the notification — called by [ReceiveActionReceiver]. */
    fun decideSession(sessionId: String, decision: SessionDecision) {
        registry.decide(sessionId, decision)
        if (decision == SessionDecision.REJECTED) {
            cancelNotification(NOTIF_RECEIVE_BASE + sessionId.hashCode().mod(1000))
        }
    }

    fun sessionRegistry(): SessionRegistry = registry
}
