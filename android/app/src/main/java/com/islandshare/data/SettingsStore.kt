package com.islandshare.data

import android.content.Context
import android.content.SharedPreferences
import android.os.Build

/** User settings (SharedPreferences). Auto-accept is OFF by default. */
class SettingsStore(context: Context) {

    private val prefs: SharedPreferences =
        context.getSharedPreferences(PREFS, Context.MODE_PRIVATE)

    companion object {
        private const val PREFS = "island_share_settings"
        private const val KEY_DEVICE_NAME = "device_name"
        private const val KEY_AUTO_ACCEPT = "auto_accept_trusted"
        private const val KEY_BACKGROUND_SERVER = "background_server"
        private const val KEY_FIRST_RUN = "first_run_done"
    }

    /** Shown to other devices as our alias. Defaults to the device model. */
    var deviceName: String
        get() = prefs.getString(KEY_DEVICE_NAME, null) ?: defaultName()
        set(value) { prefs.edit().putString(KEY_DEVICE_NAME, value.trim().ifBlank { defaultName() }).apply() }

    /** Auto-accept uploads from TRUSTED devices without asking. Default OFF. */
    var autoAccept: Boolean
        get() = prefs.getBoolean(KEY_AUTO_ACCEPT, false)
        set(value) { prefs.edit().putBoolean(KEY_AUTO_ACCEPT, value).apply() }

    /** Keep the receive server + discovery running in the background (and
     *  restart them after boot). Default ON — otherwise the PC cannot reach
     *  the phone unless the app is open. */
    var backgroundServer: Boolean
        get() = prefs.getBoolean(KEY_BACKGROUND_SERVER, true)
        set(value) { prefs.edit().putBoolean(KEY_BACKGROUND_SERVER, value).apply() }

    var firstRunDone: Boolean
        get() = prefs.getBoolean(KEY_FIRST_RUN, false)
        set(value) { prefs.edit().putBoolean(KEY_FIRST_RUN, value).apply() }

    private fun defaultName(): String {
        val model = Build.MODEL ?: "Celular"
        return model.trim().ifBlank { "Celular" }
    }

    fun addListener(listener: SharedPreferences.OnSharedPreferenceChangeListener) {
        prefs.registerOnSharedPreferenceChangeListener(listener)
    }

    fun removeListener(listener: SharedPreferences.OnSharedPreferenceChangeListener) {
        prefs.unregisterOnSharedPreferenceChangeListener(listener)
    }
}
