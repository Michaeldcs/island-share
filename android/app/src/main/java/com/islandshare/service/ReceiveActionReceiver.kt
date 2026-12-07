package com.islandshare.service

import android.content.BroadcastReceiver
import android.content.Context
import android.content.Intent
import com.islandshare.server.SessionDecision

/**
 * Handles the Accept / Reject actions of the incoming-transfer
 * notification. The decision unblocks the prepare-upload handler that is
 * waiting on the session (see ReceiveServer).
 *
 * The receiver cannot reach the running service instance directly, so it
 * starts the service with a decision intent; the service applies it to
 * its SessionRegistry. If the service was killed meanwhile, the decision
 * is lost — the sender then gets a 403 after the 120 s timeout, which is
 * the safe failure.
 */
class ReceiveActionReceiver : BroadcastReceiver() {

    companion object {
        const val ACTION_ACCEPT = "com.islandshare.ACCEPT"
        const val ACTION_ACCEPT_TRUST = "com.islandshare.ACCEPT_TRUST"
        const val ACTION_REJECT = "com.islandshare.REJECT"
        const val EXTRA_SESSION_ID = "session_id"
        const val EXTRA_TRUST = "trust"

        fun acceptIntent(context: Context, sessionId: String): Intent =
            Intent(context, ReceiveActionReceiver::class.java).apply {
                action = ACTION_ACCEPT
                putExtra(EXTRA_SESSION_ID, sessionId)
            }

        fun acceptAndTrustIntent(context: Context, sessionId: String): Intent =
            Intent(context, ReceiveActionReceiver::class.java).apply {
                action = ACTION_ACCEPT_TRUST
                putExtra(EXTRA_SESSION_ID, sessionId)
            }

        fun rejectIntent(context: Context, sessionId: String): Intent =
            Intent(context, ReceiveActionReceiver::class.java).apply {
                action = ACTION_REJECT
                putExtra(EXTRA_SESSION_ID, sessionId)
            }
    }

    override fun onReceive(context: Context, intent: Intent) {
        val sessionId = intent.getStringExtra(EXTRA_SESSION_ID) ?: return
        val decision = when (intent.action) {
            ACTION_ACCEPT, ACTION_ACCEPT_TRUST -> SessionDecision.ACCEPTED
            ACTION_REJECT -> SessionDecision.REJECTED
            else -> return
        }
        // Route through the service so the decision lands on the live
        // SessionRegistry (the same instance the server is waiting on).
        val serviceIntent = Intent(context, TransferService::class.java).apply {
            action = TransferService.ACTION_START
            putExtra(EXTRA_SESSION_ID, sessionId)
            putExtra("decision", decision.name)
            putExtra(EXTRA_TRUST, intent.action == ACTION_ACCEPT_TRUST)
        }
        context.startForegroundService(serviceIntent)
    }
}
