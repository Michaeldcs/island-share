package com.islandshare.ui

import android.net.Uri
import androidx.compose.foundation.layout.Column
import androidx.compose.foundation.layout.Spacer
import androidx.compose.foundation.layout.fillMaxSize
import androidx.compose.foundation.layout.fillMaxWidth
import androidx.compose.foundation.layout.height
import androidx.compose.foundation.layout.padding
import androidx.compose.foundation.lazy.LazyColumn
import androidx.compose.foundation.lazy.items
import androidx.compose.material3.Button
import androidx.compose.material3.Card
import androidx.compose.material3.MaterialTheme
import androidx.compose.material3.OutlinedButton
import androidx.compose.material3.Text
import androidx.compose.runtime.Composable
import androidx.compose.ui.Modifier
import androidx.compose.ui.platform.LocalContext
import androidx.compose.ui.unit.dp
import com.islandshare.protocol.DeviceType

/**
 * Fallback send screen (ShareActivity without a shortcut target): the user
 * picks one of the discovered PCs. Shown only when the share did not come
 * from a direct-share shortcut.
 */
@Composable
fun SendScreen(
    uris: List<Uri>,
    text: String?,
    onSendTo: (fingerprint: String) -> Unit,
    onCancel: () -> Unit,
) {
    val context = LocalContext.current
    val devices = rememberKnownDevices(context)
    val pcs = devices.filter { it.deviceType == DeviceType.DESKTOP }
    val count = uris.size + if (text != null) 1 else 0
    Column(Modifier.fillMaxSize().padding(24.dp)) {
        Text(
            "Enviar para o PC",
            style = MaterialTheme.typography.headlineSmall,
        )
        Spacer(Modifier.height(8.dp))
        Text(
            if (count == 1) "1 arquivo para enviar. Escolha o destino:"
            else "$count arquivos para enviar. Escolha o destino:",
            style = MaterialTheme.typography.bodyLarge,
        )
        Spacer(Modifier.height(16.dp))
        if (pcs.isEmpty()) {
            Card(Modifier.fillMaxWidth()) {
                Column(Modifier.padding(16.dp)) {
                    Text(noPcHint(), style = MaterialTheme.typography.bodyLarge)
                    Spacer(Modifier.height(8.dp))
                    Text(
                        "Confira: celular e PC na mesma Wi-Fi, ilha aberta no PC e rede do Windows marcada como Privada (não Pública).",
                        style = MaterialTheme.typography.bodyMedium,
                        color = MaterialTheme.colorScheme.onSurfaceVariant,
                    )
                }
            }
        } else {
            LazyColumn(verticalArrangement = androidx.compose.foundation.layout.Arrangement.spacedBy(8.dp)) {
                items(pcs, key = { it.fingerprint }) { device ->
                    Card(Modifier.fillMaxWidth()) {
                        Column(Modifier.padding(16.dp)) {
                            Text(device.alias, style = MaterialTheme.typography.titleMedium)
                            Text(
                                listOfNotNull(
                                    device.deviceModel,
                                    device.ip.ifBlank { null },
                                    if (device.isFresh) "online" else "visto ${lastSeenText(device.lastSeenMs)}",
                                ).joinToString(" · "),
                                style = MaterialTheme.typography.bodyMedium,
                                color = MaterialTheme.colorScheme.onSurfaceVariant,
                            )
                            Spacer(Modifier.height(8.dp))
                            Button(onClick = { onSendTo(device.fingerprint) }) {
                                Text("Enviar para ${device.alias}")
                            }
                        }
                    }
                }
            }
        }
        Spacer(Modifier.height(16.dp))
        OutlinedButton(onClick = onCancel, modifier = Modifier.fillMaxWidth()) {
            Text("Cancelar")
        }
    }
}
