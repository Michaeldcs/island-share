package com.islandshare.protocol

import android.content.Context
import android.security.keystore.KeyGenParameterSpec
import android.security.keystore.KeyProperties
import android.util.Log
import java.math.BigInteger
import java.security.KeyPairGenerator
import java.security.KeyStore
import java.security.cert.Certificate
import java.security.cert.X509Certificate
import java.util.Calendar
import java.util.Date
import javax.net.ssl.KeyManagerFactory
import javax.net.ssl.SSLContext
import javax.security.auth.x500.X500Principal

/**
 * Self-signed TLS certificate for the embedded HTTPS server, generated once
 * at first run and persisted in the Android Keystore.
 *
 * The LocalSend fingerprint IS this certificate's SHA-256 (docs §2), so the
 * certificate must never be regenerated while known devices remember us —
 * otherwise every peer treats us as a brand-new device. The Keystore entry
 * survives app updates; it is lost only on app uninstall / data wipe.
 *
 * Uses the platform Keystore (no BouncyCastle dependency): KeyPairGenerator
 * with a KeyGenParameterSpec produces a self-signed X.509 certificate
 * automatically when certificateSubject / validity dates are set.
 */
class CertManager(context: Context) {

    companion object {
        private const val TAG = "CertManager"
        private const val KEYSTORE_PROVIDER = "AndroidKeyStore"
        private const val ALIAS = "island-share-server"
        private const val VALIDITY_YEARS = 10
    }

    /** The (single) certificate, generating it on first use. Thread-safe. */
    @Synchronized
    fun certificate(): X509Certificate {
        val ks = loadKeyStore()
        val existing = ks.getCertificate(ALIAS) as? X509Certificate
        if (existing != null) return existing
        Log.i(TAG, "Generating self-signed certificate (first run)")
        val now = Calendar.getInstance()
        val notBefore = now.time
        now.add(Calendar.YEAR, VALIDITY_YEARS)
        val notAfter = now.time
        val spec = KeyGenParameterSpec.Builder(ALIAS, KeyProperties.PURPOSE_SIGN or KeyProperties.PURPOSE_DECRYPT)
            .setKeySize(2048)
            .setCertificateSubject(X500Principal("CN=Island Share, O=Island Share"))
            .setCertificateSerialNumber(BigInteger.valueOf(System.currentTimeMillis()))
            .setCertificateNotBefore(notBefore)
            .setCertificateNotAfter(notAfter)
            .setDigests(KeyProperties.DIGEST_SHA256)
            .setSignaturePaddings(KeyProperties.SIGNATURE_PADDING_RSA_PKCS1)
            .setKeyValidityStart(notBefore)
            .setKeyValidityEnd(notAfter)
            .build()
        val kpg = KeyPairGenerator.getInstance(KeyProperties.KEY_ALGORITHM_RSA, KEYSTORE_PROVIDER)
        kpg.initialize(spec)
        kpg.generateKeyPair()
        return (loadKeyStore().getCertificate(ALIAS) as X509Certificate)
            ?: error("Certificate generation failed")
    }

    /** Our LocalSend fingerprint: SHA-256 of the DER-encoded certificate. */
    fun fingerprint(): String = Fingerprint.sha256Hex(certificate().encoded)

    /** SSLContext presenting our certificate — for the embedded HTTPS server. */
    fun serverSslContext(): SSLContext {
        val ks = loadKeyStore()
        certificate() // ensure generated
        val kmf = KeyManagerFactory.getInstance(KeyManagerFactory.getDefaultAlgorithm())
        kmf.init(ks, null)
        return SSLContext.getInstance("TLS").apply { init(kmf.keyManagers, null, null) }
    }

    private fun loadKeyStore(): KeyStore =
        KeyStore.getInstance(KEYSTORE_PROVIDER).apply { load(null) }

    /** For tests / diagnostics: fingerprint of any certificate. */
    companion object {
        fun fingerprintOf(cert: Certificate): String =
            Fingerprint.sha256Hex(cert.encoded)
    }
}

/** For unit tests that cannot touch the Android Keystore: the pure function
 *  behind the fingerprint (SHA-256 over DER bytes) lives in [Fingerprint]. */
object CertFingerprint {
    fun ofDerBytes(der: ByteArray): String = Fingerprint.sha256Hex(der)
    fun expiry(cert: X509Certificate): Date = cert.notAfter
}
