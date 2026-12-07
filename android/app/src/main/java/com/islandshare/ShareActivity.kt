package com.islandshare

import android.content.Intent
import android.net.Uri
import android.os.Bundle
import androidx.activity.ComponentActivity
import androidx.activity.compose.setContent
import androidx.compose.foundation.layout.Box
import androidx.compose.foundation.layout.fillMaxSize
import androidx.compose.foundation.layout.padding
import androidx.compose.material3.Text
import androidx.compose.runtime.getValue
import androidx.compose.runtime.mutableStateOf
import androidx.compose.runtime.setValue
import androidx.compose.ui.Alignment
import androidx.compose.ui.Modifier
import androidx.compose.ui.unit.dp
import com.islandshare.discovery.DeviceStore
import com.islandshare.service.ShareShortcutManager
import com.islandshare.service.TransferService
import com.islandshare.ui.SendScreen
import com.islandshare.ui.theme.IslandShareTheme

/**
 * Receives ACTION_SEND / ACTION_SEND_MULTIPLE from any app (intent-filter
 * fallback) and from the share-sheet direct-share shortcuts (which carry
 * the target fingerprint as an extra).
 *
 * Shortcut path: target known -> the send starts immediately and this
 * activity finishes (the progress lives in the notification).
 * Fallback path: no target -> shows the send screen with the discovered
 * PCs so the user picks one.
 */
class ShareActivity : ComponentActivity() {

    private var status by mutableStateOf("Preparando envio…")
    private var finished by mutableStateOf(false)

    override fun onCreate(savedInstanceState: Bundle?) {
        super.onCreate(savedInstanceState)
        val deviceStore = DeviceStore(this)
        val targetFp = intent.getStringExtra(ShareShortcutManager.EXTRA_TARGET_FINGERPRINT)
        val (uris, text) = extractShared(intent)
        if (uris.isEmpty() && text == null) {
            status = "Nada para enviar."
            finished = true
        } else if (targetFp != null && deviceStore.byFingerprint(targetFp) != null) {
            TransferService.send(this, targetFp, ArrayList(uris), text)
            status = "Enviando… acompanhe na notificação."
            finished = true
            // Close after a beat so the user sees the confirmation.
            window.decorView.postDelayed({ finish() }, 900)
        }
        setContent {
            IslandShareTheme {
                if (finished) {
                    Box(Modifier.fillMaxSize(), contentAlignment = Alignment.Center) {
                        Text(status, Modifier.padding(24.dp))
                    }
                } else {
                    SendScreen(
                        uris = uris,
                        text = text,
                        onSendTo = { fingerprint ->
                            TransferService.send(this, fingerprint, ArrayList(uris), text)
                            finish()
                        },
                        onCancel = { finish() },
                    )
                }
            }
        }
        // Keep the service (discovery + server) alive while sharing.
        TransferService.start(this)
    }

    private fun extractShared(intent: Intent): Pair<List<Uri>, String?> {
        return when (intent.action) {
            Intent.ACTION_SEND -> {
                val uri = intent.getParcelableExtra<Uri>(Intent.EXTRA_STREAM)
                val text = intent.getStringExtra(Intent.EXTRA_TEXT)
                val uris = if (uri != null) listOf(uri) else emptyList()
                // Plain text with no stream becomes a .txt file.
                if (uris.isEmpty() && !text.isNullOrBlank()) uris to text else uris to null
            }
            Intent.ACTION_SEND_MULTIPLE -> {
                val uris = intent.getParcelableArrayListExtra<Uri>(Intent.EXTRA_STREAM) ?: emptyList()
                uris to null
            }
            else -> emptyList<Uri>() to null
        }
    }
}
