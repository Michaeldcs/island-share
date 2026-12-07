package com.islandshare.ui

import android.content.Intent
import androidx.activity.compose.rememberLauncherForActivityResult
import androidx.activity.result.contract.ActivityResultContracts
import androidx.compose.foundation.layout.Arrangement
import androidx.compose.foundation.layout.Column
import androidx.compose.foundation.layout.Row
import androidx.compose.foundation.layout.Spacer
import androidx.compose.foundation.layout.fillMaxSize
import androidx.compose.foundation.layout.fillMaxWidth
import androidx.compose.foundation.layout.height
import androidx.compose.foundation.layout.padding
import androidx.compose.foundation.lazy.LazyColumn
import androidx.compose.foundation.lazy.items
import androidx.compose.material.icons.Icons
import androidx.compose.material.icons.filled.Computer
import androidx.compose.material.icons.filled.PhoneAndroid
import androidx.compose.material.icons.filled.Refresh
import androidx.compose.material.icons.filled.Send
import androidx.compose.material3.Card
import androidx.compose.material3.CircularProgressIndicator
import androidx.compose.material3.Icon
import androidx.compose.material3.IconButton
import androidx.compose.material3.MaterialTheme
import androidx.compose.material3.OutlinedButton
import androidx.compose.material3.Text
import androidx.compose.runtime.Composable
import androidx.compose.runtime.getValue
import androidx.compose.runtime.mutableStateOf
import androidx.compose.runtime.remember
import androidx.compose.runtime.rememberCoroutineScope
import androidx.compose.runtime.setValue
import androidx.compose.ui.Alignment
import androidx.compose.ui.Modifier
import androidx.compose.ui.platform.LocalContext
import androidx.compose.ui.unit.dp
import com.islandshare.protocol.DeviceInfo
import com.islandshare.protocol.DeviceType
import com.islandshare.service.TransferService
import kotlinx.coroutines.launch

/**
 * Devices tab: discovered PCs (and other phones), with a file picker to
 * send files to one of them. Shows a one-line failure hint when no PC is
 * visible instead of failing silently.
 */
@Composable
fun DevicesScreen(modifier: Modifier = Modifier) {
    val context = LocalContext.current
    val scope = rememberCoroutineScope()
    val devices = rememberKnownDevices(context)
    val pcs = devices.filter { it.deviceType == DeviceType.DESKTOP }
    val others = devices.filter { it.deviceType != DeviceType.DESKTOP }
    var sweeping by remember { mutableStateOf(false) }
    var sendTarget by remember { mutableStateOf<DeviceInfo?>(null) }

    val picker = rememberLauncherForActivityResult(
        ActivityResultContracts.GetMultipleContents()
    ) { uris ->
        val target = sendTarget
        if (target != null && uris.isNotEmpty()) {
            TransferService.send(context, target.fingerprint, ArrayList(uris))
        }
        sendTarget = null
    }

    Column(modifier.fillMaxSize().padding(16.dp)) {
        Row(
            modifier = Modifier.fillMaxWidth(),
            horizontalArrangement = Arrangement.SpaceBetween,
            verticalAlignment = Alignment.CenterVertically,
        ) {
            Text("Aparelhos", style = MaterialTheme.typography.headlineSmall)
            IconButton(
                onClick = {
                    if (sweeping) return@IconButton
                    sweeping = true
                    // The service owns our real identity — the refresh goes
                    // through it (re-announce + subnet sweep).
                    context.startForegroundService(
                        Intent(context, TransferService::class.java)
                            .setAction(TransferService.ACTION_REFRESH)
                    )
                    // The list refreshes itself from the store; stop the
                    // spinner after a few seconds.
                    scope.launch {
                        kotlinx.coroutines.delay(8000)
                        sweeping = false
                    }
                },
                enabled = !sweeping,
            ) {
                if (sweeping) CircularProgressIndicator(Modifier.padding(6.dp))
                else Icon(Icons.Filled.Refresh, contentDescription = "Buscar novamente")
            }
        }
        Text(
            "Na mesma Wi-Fi, o PC aparece aqui e direto no menu Compartilhar.",
            style = MaterialTheme.typography.bodyMedium,
            color = MaterialTheme.colorScheme.onSurfaceVariant,
        )
        Spacer(Modifier.height(16.dp))
        if (pcs.isEmpty() && others.isEmpty()) {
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
            LazyColumn(verticalArrangement = Arrangement.spacedBy(8.dp)) {
                items(pcs, key = { it.fingerprint }) { device ->
                    DeviceRow(device, onSend = {
                        sendTarget = device
                        picker.launch("*/*")
                    })
                }
                if (others.isNotEmpty()) {
                    item {
                        Text(
                            "Outros aparelhos",
                            style = MaterialTheme.typography.titleMedium,
                            modifier = Modifier.padding(top = 8.dp),
                        )
                    }
                    items(others, key = { it.fingerprint }) { device ->
                        DeviceRow(device, onSend = {
                            sendTarget = device
                            picker.launch("*/*")
                        })
                    }
                }
            }
        }
    }
}

@Composable
private fun DeviceRow(device: DeviceInfo, onSend: () -> Unit) {
    Card(Modifier.fillMaxWidth()) {
        Row(
            Modifier.fillMaxWidth().padding(16.dp),
            verticalAlignment = Alignment.CenterVertically,
        ) {
            Icon(
                imageVector = if (device.isDesktop) Icons.Filled.Computer else Icons.Filled.PhoneAndroid,
                contentDescription = null,
            )
            Column(Modifier.weight(1f).padding(start = 12.dp)) {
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
            }
            OutlinedButton(onClick = onSend) {
                Icon(Icons.Filled.Send, contentDescription = null)
                Text("Enviar", Modifier.padding(start = 4.dp))
            }
        }
    }
}
