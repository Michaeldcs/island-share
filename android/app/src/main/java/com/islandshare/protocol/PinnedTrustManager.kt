package com.islandshare.protocol

import java.security.cert.CertificateException
import java.security.cert.X509Certificate
import javax.net.ssl.SSLContext
import javax.net.ssl.TrustManager
import javax.net.ssl.X509TrustManager

/**
 * TLS trust for talking to other LocalSend devices, whose certificates are
 * self-signed (docs §2). There is no CA to verify against — identity IS the
 * certificate fingerprint.
 *
 * Two modes:
 *  - [pinned]: accept ONLY a certificate whose SHA-256 fingerprint equals
 *    [expectedFingerprint]. Used when sending to a device we discovered
 *    (we know its fingerprint from the announce/register message).
 *  - Trust-on-first-use (expectedFingerprint == null): accept whatever
 *    certificate is presented and remember its fingerprint via
 *    [lastSeenFingerprint]. Used only for the first contact with an
 *    unknown device (e.g. answering a register POST); the caller must
 *    store the observed fingerprint before trusting the device further.
 *
 * The default X509TrustManager is never consulted: a self-signed cert
 * would fail normal chain validation by design.
 */
class PinnedTrustManager(private val expectedFingerprint: String?) : X509TrustManager {

    @Volatile
    var lastSeenFingerprint: String? = null
        private set

    override fun checkClientTrusted(chain: Array<out X509Certificate>?, authType: String?) {
        // We never act as a TLS client that presents a cert; nothing to check.
    }

    override fun checkServerTrusted(chain: Array<out X509Certificate>?, authType: String?) {
        val cert = chain?.firstOrNull()
            ?: throw CertificateException("Empty certificate chain")
        val fp = Fingerprint.sha256Hex(cert.encoded)
        lastSeenFingerprint = fp
        if (expectedFingerprint != null && !fp.equals(expectedFingerprint, ignoreCase = true)) {
            throw CertificateException(
                "Certificate fingerprint mismatch: expected $expectedFingerprint, got $fp"
            )
        }
    }

    override fun getAcceptedIssuers(): Array<X509Certificate> = emptyArray()

    companion object {
        /** OkHttp-ready SSLContext that pins [expectedFingerprint] (or TOFU). */
        fun sslContext(expectedFingerprint: String?): Pair<SSLContext, PinnedTrustManager> {
            val tm = PinnedTrustManager(expectedFingerprint)
            val ctx = SSLContext.getInstance("TLS")
            ctx.init(null, arrayOf<TrustManager>(tm), null)
            return ctx to tm
        }
    }
}
