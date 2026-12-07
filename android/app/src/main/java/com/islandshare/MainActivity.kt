package com.islandshare

import android.Manifest
import android.content.pm.PackageManager
import android.os.Build
import android.os.Bundle
import androidx.activity.ComponentActivity
import androidx.activity.compose.setContent
import androidx.activity.result.contract.ActivityResultContracts
import androidx.compose.foundation.layout.padding
import androidx.compose.material.icons.Icons
import androidx.compose.material.icons.filled.Computer
import androidx.compose.material.icons.filled.History
import androidx.compose.material.icons.filled.Settings
import androidx.compose.material3.Icon
import androidx.compose.material3.NavigationBar
import androidx.compose.material3.NavigationBarItem
import androidx.compose.material3.Scaffold
import androidx.compose.material3.Text
import androidx.compose.runtime.getValue
import androidx.compose.runtime.mutableStateOf
import androidx.compose.runtime.saveable.rememberSaveable
import androidx.compose.runtime.setValue
import androidx.compose.ui.Modifier
import androidx.core.content.ContextCompat
import com.islandshare.ui.DevicesScreen
import com.islandshare.ui.SettingsScreen
import com.islandshare.ui.TransfersScreen
import com.islandshare.ui.theme.IslandShareTheme

class MainActivity : ComponentActivity() {

    private val notificationPermission = registerForActivityResult(
        ActivityResultContracts.RequestPermission()
    ) { /* result is best-effort; transfers still work, notifications do not */ }

    override fun onCreate(savedInstanceState: Bundle?) {
        super.onCreate(savedInstanceState)
        requestNotificationPermissionIfNeeded()
        setContent {
            IslandShareTheme {
                var tab by rememberSaveable { mutableStateOf(Tab.DEVICES) }
                Scaffold(
                    bottomBar = {
                        NavigationBar {
                            for (t in Tab.entries) {
                                NavigationBarItem(
                                    selected = tab == t,
                                    onClick = { tab = t },
                                    icon = {
                                        Icon(
                                            imageVector = when (t) {
                                                Tab.DEVICES -> Icons.Filled.Computer
                                                Tab.TRANSFERS -> Icons.Filled.History
                                                Tab.SETTINGS -> Icons.Filled.Settings
                                            },
                                            contentDescription = null,
                                        )
                                    },
                                    label = { Text(t.label) },
                                )
                            }
                        }
                    }
                ) { padding ->
                    when (tab) {
                        Tab.DEVICES -> DevicesScreen(Modifier.padding(padding))
                        Tab.TRANSFERS -> TransfersScreen(Modifier.padding(padding))
                        Tab.SETTINGS -> SettingsScreen(Modifier.padding(padding))
                    }
                }
            }
        }
    }

    private fun requestNotificationPermissionIfNeeded() {
        if (Build.VERSION.SDK_INT >= Build.VERSION_CODES.TIRAMISU) {
            if (ContextCompat.checkSelfPermission(this, Manifest.permission.POST_NOTIFICATIONS)
                != PackageManager.PERMISSION_GRANTED
            ) {
                notificationPermission.launch(Manifest.permission.POST_NOTIFICATIONS)
            }
        }
    }

    private enum class Tab(val label: String) {
        DEVICES("Aparelhos"),
        TRANSFERS("Transferências"),
        SETTINGS("Ajustes"),
    }
}
