package com.islandshare.ui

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
import androidx.compose.material.icons.filled.Delete
import androidx.compose.material.icons.filled.Download
import androidx.compose.material.icons.filled.Upload
import androidx.compose.material3.Card
import androidx.compose.material3.Icon
import androidx.compose.material3.IconButton
import androidx.compose.material3.MaterialTheme
import androidx.compose.material3.Text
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
import com.islandshare.data.TransferHistory
import com.islandshare.data.TransferRecord
import kotlinx.coroutines.delay

/** Transfers tab: history of sent / received files. */
@Composable
fun TransfersScreen(modifier: Modifier = Modifier) {
    val context = LocalContext.current
    var records by remember { mutableStateOf(emptyList<TransferRecord>()) }
    LaunchedEffect(Unit) {
        val history = TransferHistory(context)
        while (true) {
            records = history.records()
            delay(2000)
        }
    }
    Column(modifier.fillMaxSize().padding(16.dp)) {
        Row(Modifier.fillMaxWidth(), verticalAlignment = Alignment.CenterVertically) {
            Text(
                "Transferências",
                style = MaterialTheme.typography.headlineSmall,
                modifier = Modifier.weight(1f),
            )
            if (records.isNotEmpty()) {
                IconButton(onClick = { TransferHistory(context).clear() }) {
                    Icon(Icons.Filled.Delete, contentDescription = "Limpar histórico")
                }
            }
        }
        Spacer(Modifier.height(8.dp))
        if (records.isEmpty()) {
            Text(
                "Nenhuma transferência ainda.",
                color = MaterialTheme.colorScheme.onSurfaceVariant,
            )
        } else {
            LazyColumn(verticalArrangement = androidx.compose.foundation.layout.Arrangement.spacedBy(8.dp)) {
                items(records, key = { it.id }) { record ->
                    Card(Modifier.fillMaxWidth()) {
                        Row(Modifier.fillMaxWidth().padding(16.dp), verticalAlignment = Alignment.CenterVertically) {
                            Icon(
                                imageVector = if (record.direction == "sent") Icons.Filled.Upload else Icons.Filled.Download,
                                contentDescription = null,
                            )
                            Column(Modifier.weight(1f).padding(start = 12.dp)) {
                                Text(
                                    record.fileNames.joinToString(", ").ifBlank { "(sem arquivos)" },
                                    style = MaterialTheme.typography.titleMedium,
                                )
                                Text(
                                    "${if (record.direction == "sent") "Para" else "De"} ${record.peerAlias} · " +
                                        "${formatBytes(record.totalBytes)} · ${formatTime(record.timestampMs)}",
                                    style = MaterialTheme.typography.bodyMedium,
                                    color = MaterialTheme.colorScheme.onSurfaceVariant,
                                )
                                val statusText = when (record.status) {
                                    "done" -> "Concluída"
                                    "failed" -> "Falhou${if (record.detail.isNotBlank()) ": ${record.detail}" else ""}"
                                    "rejected" -> "Recusada"
                                    else -> record.status
                                }
                                Text(
                                    statusText,
                                    style = MaterialTheme.typography.bodyMedium,
                                    color = if (record.status == "done") {
                                        MaterialTheme.colorScheme.primary
                                    } else {
                                        MaterialTheme.colorScheme.error
                                    },
                                )
                            }
                        }
                    }
                }
            }
        }
    }
}
