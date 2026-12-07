package com.islandshare.ui

import androidx.compose.foundation.layout.Column
import androidx.compose.foundation.layout.Row
import androidx.compose.foundation.layout.Spacer
import androidx.compose.foundation.layout.fillMaxSize
import androidx.compose.foundation.layout.fillMaxWidth
import androidx.compose.foundation.layout.height
import androidx.compose.foundation.layout.padding
import androidx.compose.foundation.rememberScrollState
import androidx.compose.foundation.verticalScroll
import androidx.compose.material.icons.Icons
import androidx.compose.material.icons.filled.Delete
import androidx.compose.material3.AlertDialog
import androidx.compose.material3.Icon
import androidx.compose.material3.IconButton
import androidx.compose.material3.MaterialTheme
import androidx.compose.material3.OutlinedTextField
import androidx.compose.material3.Switch
import androidx.compose.material3.Text
import androidx.compose.material3.TextButton
import androidx.compose.runtime.Composable
import androidx.compose.runtime.LaunchedEffect
import androidx.compose.runtime.getValue
import androidx.compose.runtime.mutableStateOf
import androidx.compose.runtime.remember
import androidx.compose.runtime.setValue
import androidx.compose.ui.Alignment
import androidx.compose.ui.Modifier
import androidx.compose.ui.platform.LocalContext
import androidx.compose.ui.unit.dp
import com.islandshare.data.SettingsStore
import com.islandshare.discovery.DeviceStore
import com.islandshare.protocol.DeviceInfo
import kotlinx.coroutines.delay

/** Settings tab: device name, receive folder, auto-accept (default OFF),
 *  trusted devices, background server toggle, our fingerprint. */
@Composable
fun SettingsScreen(modifier: Modifier = Modifier) {
    val context = LocalContext.current
    val settings = remember { SettingsStore(context) }
    val deviceStore = remember { DeviceStore(context) }
    var deviceName by remember { mutableStateOf(settings.deviceName) }
    var autoAccept by remember { mutableStateOf(settings.autoAccept) }
    var backgroundServer by remember { mutableStateOf(settings.backgroundServer) }
    var trusted by remember { mutableStateOf(emptyList<DeviceInfo>()) }
    var fingerprint by remember { mutableStateOf("") }
    var confirmForget by remember { mutableStateOf<DeviceInfo?>(null) }

    LaunchedEffect(Unit) {
        while (true) {
            val trustedFps = deviceStore.trustedFingerprints()
            trusted = deviceStore.knownDevices().filter { it.fingerprint in trustedFps }
            delay(2000)
        }
    }
    LaunchedEffect(Unit) {
        fingerprint = runCatching {
            com.islandshare.protocol.CertManager(context).fingerprint()
        }.getOrElse { "indisponível" }
    }

    Column(
        modifier.fillMaxSize().padding(16.dp)
            .verticalScroll(rememberScrollState()),
    ) {
        Text("Ajustes", style = MaterialTheme.typography.headlineSmall)
        Spacer(Modifier.height(16.dp))

        Text("Nome do aparelho", style = MaterialTheme.typography.titleMedium)
        Text(
            "É assim que este celular aparece no PC e no menu Compartilhar dos outros aparelhos.",
            style = MaterialTheme.typography.bodyMedium,
            color = MaterialTheme.colorScheme.onSurfaceVariant,
        )
        Spacer(Modifier.height(8.dp))
        OutlinedTextField(
            value = deviceName,
            onValueChange = {
                deviceName = it
                settings.deviceName = it
            },
            modifier = Modifier.fillMaxWidth(),
            singleLine = true,
        )
        Spacer(Modifier.height(24.dp))

        Text("Pasta de recebimento", style = MaterialTheme.typography.titleMedium)
        Text(
            "Downloads/Island Share — fotos e vídeos aparecem na Galeria; os outros arquivos ficam nessa pasta.",
            style = MaterialTheme.typography.bodyMedium,
            color = MaterialTheme.colorScheme.onSurfaceVariant,
        )
        Spacer(Modifier.height(24.dp))

        Row(Modifier.fillMaxWidth(), verticalAlignment = Alignment.CenterVertically) {
            Column(Modifier.weight(1f)) {
                Text("Aceitar automaticamente", style = MaterialTheme.typography.titleMedium)
                Text(
                    "Só vale para aparelhos confiáveis (abaixo). Desligado por padrão: cada envio pede Aceitar.",
                    style = MaterialTheme.typography.bodyMedium,
                    color = MaterialTheme.colorScheme.onSurfaceVariant,
                )
            }
            Switch(
                checked = autoAccept,
                onCheckedChange = {
                    autoAccept = it
                    settings.autoAccept = it
                },
            )
        }
        Spacer(Modifier.height(24.dp))

        Row(Modifier.fillMaxWidth(), verticalAlignment = Alignment.CenterVertically) {
            Column(Modifier.weight(1f)) {
                Text("Manter recebimento ligado", style = MaterialTheme.typography.titleMedium)
                Text(
                    "Deixa o servidor ligado em segundo plano (e após reiniciar o celular) para o PC sempre alcançar este celular.",
                    style = MaterialTheme.typography.bodyMedium,
                    color = MaterialTheme.colorScheme.onSurfaceVariant,
                )
            }
            Switch(
                checked = backgroundServer,
                onCheckedChange = {
                    backgroundServer = it
                    settings.backgroundServer = it
                    if (it) com.islandshare.service.TransferService.start(context)
                },
            )
        }
        Spacer(Modifier.height(24.dp))

        Text("Aparelhos confiáveis", style = MaterialTheme.typography.titleMedium)
        Text(
            "Um aparelho vira confiável quando você marca a opção na primeira vez que ele envia. Toque no lixo para remover.",
            style = MaterialTheme.typography.bodyMedium,
            color = MaterialTheme.colorScheme.onSurfaceVariant,
        )
        Spacer(Modifier.height(8.dp))
        if (trusted.isEmpty()) {
            Text(
                "Nenhum aparelho confiável ainda.",
                color = MaterialTheme.colorScheme.onSurfaceVariant,
            )
        } else {
            for (device in trusted) {
                Row(Modifier.fillMaxWidth(), verticalAlignment = Alignment.CenterVertically) {
                    Text(device.alias, Modifier.weight(1f), style = MaterialTheme.typography.bodyLarge)
                    IconButton(onClick = { confirmForget = device }) {
                        Icon(Icons.Filled.Delete, contentDescription = "Remover confiança")
                    }
                }
            }
        }
        Spacer(Modifier.height(24.dp))

        Text("Minha impressão digital", style = MaterialTheme.typography.titleMedium)
        Text(
            "SHA-256 do certificado deste aparelho — é assim que os outros aparelhos reconhecem este celular.",
            style = MaterialTheme.typography.bodyMedium,
            color = MaterialTheme.colorScheme.onSurfaceVariant,
        )
        Text(
            fingerprint.chunked(16).joinToString("\n"),
            style = MaterialTheme.typography.bodySmall,
            modifier = Modifier.padding(top = 8.dp),
        )
    }

    confirmForget?.let { device ->
        AlertDialog(
            onDismissRequest = { confirmForget = null },
            title = { Text("Remover confiança?") },
            text = { Text("${device.alias} vai voltar a pedir Aceitar em cada envio.") },
            confirmButton = {
                TextButton(onClick = {
                    deviceStore.setTrusted(device.fingerprint, false)
                    confirmForget = null
                }) { Text("Remover") }
            },
            dismissButton = {
                TextButton(onClick = { confirmForget = null }) { Text("Cancelar") }
            },
        )
    }
}
