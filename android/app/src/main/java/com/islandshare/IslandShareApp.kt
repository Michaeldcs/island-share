package com.islandshare

import android.app.Application
import com.islandshare.service.TransferService

/** Starts the foreground service (discovery + receive server) on app launch. */
class IslandShareApp : Application() {
    override fun onCreate() {
        super.onCreate()
        TransferService.start(this)
    }
}
