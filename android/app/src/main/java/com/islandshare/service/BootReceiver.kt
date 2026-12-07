package com.islandshare.service

import android.content.BroadcastReceiver
import android.content.Context
import android.content.Intent
import com.islandshare.data.SettingsStore

/** Restarts the receive server + discovery after boot, when the user kept
 *  the background server enabled (default ON). */
class BootReceiver : BroadcastReceiver() {
    override fun onReceive(context: Context, intent: Intent) {
        if (intent.action != Intent.ACTION_BOOT_COMPLETED) return
        if (!SettingsStore(context).backgroundServer) return
        TransferService.start(context)
    }
}
