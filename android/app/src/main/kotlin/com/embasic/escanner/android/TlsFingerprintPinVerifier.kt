package com.embasic.escanner.android

import java.security.MessageDigest
import java.security.cert.X509Certificate

/**
 * Clean-room zero-dependency HTTPS/WSS certificate fingerprint pinning verifier (NET-03).
 * Performs constant-time SHA-256 verification on SPKI/DER digests, strict SAN host matching
 * (no wildcards), validity window enforcement, and QrPairingCoordinator handshake gating.
 */
object TlsFingerprintPinVerifier {
    private val ZERO_PIN = "0".repeat(64)

    enum class PinDecision {
        VERIFIED,
        REJECTED_MALFORMED_PIN,
        REJECTED_EMPTY_CHAIN,
        REJECTED_HOST_MISMATCH,
        REJECTED_CERT_EXPIRED,
        REJECTED_PIN_MISMATCH
    }

    data class PresentedCertificate(
        val spkiSha256: String?,
        val derSha256: String?,
        val sanHosts: List<String>,
        val notBeforeMillis: Long,
        val notAfterMillis: Long
    ) {
        companion object {
            fun fromX509Certificate(cert: X509Certificate, sanHostsOverride: List<String>? = null): PresentedCertificate {
                val spkiDigest = sha256LowerHex(cert.publicKey.encoded)
                val derDigest = sha256LowerHex(cert.encoded)
                val sans = sanHostsOverride ?: extractSanHosts(cert)
                return PresentedCertificate(
                    spkiSha256 = spkiDigest,
                    derSha256 = derDigest,
                    sanHosts = sans,
                    notBeforeMillis = cert.notBefore.time,
                    notAfterMillis = cert.notAfter.time
                )
            }
        }
    }

    data class PinnedHandshakeResult(
        val pinDecision: PinDecision,
        val consumeDecision: QrPairingCoordinator.ConsumeDecision?
    ) {
        val authorized: Boolean
            get() = pinDecision == PinDecision.VERIFIED &&
                consumeDecision == QrPairingCoordinator.ConsumeDecision.ACCEPTED
    }

    fun isCanonicalPin(pinSha256: String?): Boolean =
        PageTransferIntegrity.isCanonicalSha256(pinSha256) && pinSha256 != ZERO_PIN

    fun extractHostFromHostPort(hostPort: String?): String? {
        if (!QrPairingSession.isValidHostPort(hostPort)) return null
        val colon = hostPort!!.lastIndexOf(':')
        return hostPort.substring(0, colon)
    }

    fun sha256LowerHex(bytes: ByteArray): String {
        val digest = MessageDigest.getInstance("SHA-256").digest(bytes)
        val sb = StringBuilder(digest.size * 2)
        for (b in digest) {
            val v = b.toInt() and 0xFF
            sb.append(Character.forDigit(v ushr 4, 16))
            sb.append(Character.forDigit(v and 0x0F, 16))
        }
        return sb.toString()
    }

    fun verify(
        expectedPinSha256: String?,
        expectedHost: String?,
        presented: PresentedCertificate?,
        nowMillis: Long
    ): PinDecision {
        if (!isCanonicalPin(expectedPinSha256) || !isValidCanonicalHost(expectedHost)) {
            return PinDecision.REJECTED_MALFORMED_PIN
        }
        if (presented == null) {
            return PinDecision.REJECTED_EMPTY_CHAIN
        }

        val hasSpki = isCanonicalPin(presented.spkiSha256)
        val hasDer = isCanonicalPin(presented.derSha256)
        if (!hasSpki && !hasDer) {
            return PinDecision.REJECTED_EMPTY_CHAIN
        }

        if (presented.notBeforeMillis < 0L ||
            presented.notAfterMillis <= presented.notBeforeMillis ||
            nowMillis < presented.notBeforeMillis ||
            nowMillis >= presented.notAfterMillis
        ) {
            return PinDecision.REJECTED_CERT_EXPIRED
        }

        val normalizedHost = expectedHost!!.lowercase()
        val hostMatched = presented.sanHosts.any { candidate ->
            !candidate.contains('*') && candidate.trim().lowercase() == normalizedHost
        }
        if (!hostMatched) {
            return PinDecision.REJECTED_HOST_MISMATCH
        }

        val expectedBytes = decodeHex(expectedPinSha256!!)
        val spkiMatches = hasSpki && MessageDigest.isEqual(expectedBytes, decodeHex(presented.spkiSha256!!))
        val derMatches = hasDer && MessageDigest.isEqual(expectedBytes, decodeHex(presented.derSha256!!))
        return if (spkiMatches || derMatches) {
            PinDecision.VERIFIED
        } else {
            PinDecision.REJECTED_PIN_MISMATCH
        }
    }

    fun authorizePinnedSession(
        coordinator: QrPairingCoordinator,
        qrPayloadUri: String?,
        presented: PresentedCertificate?,
        nowMillis: Long
    ): PinnedHandshakeResult {
        val parsed = QrPairingSession.parsePayloadUri(qrPayloadUri)
            ?: return PinnedHandshakeResult(
                PinDecision.REJECTED_MALFORMED_PIN,
                QrPairingCoordinator.ConsumeDecision.REJECTED_MALFORMED
            )
        val expectedHost = extractHostFromHostPort(parsed.hostPort)
        val pinDecision = verify(parsed.certFingerprintSha256, expectedHost, presented, nowMillis)
        if (pinDecision != PinDecision.VERIFIED) {
            return PinnedHandshakeResult(pinDecision, null)
        }
        val consumeDecision = coordinator.consumeAndAuthenticate(qrPayloadUri, nowMillis)
        return PinnedHandshakeResult(pinDecision, consumeDecision)
    }

    private fun isValidCanonicalHost(host: String?): Boolean {
        if (host.isNullOrEmpty() || host.length > 120) return false
        if (host.contains('*') || host.startsWith('.') || host.endsWith('.')) return false
        return host.all { it in 'a'..'z' || it in 'A'..'Z' || it in '0'..'9' || it == '.' || it == '-' }
    }

    private fun extractSanHosts(cert: X509Certificate): List<String> {
        val altNames = cert.subjectAlternativeNames ?: return emptyList()
        val result = ArrayList<String>()
        for (entry in altNames) {
            if (entry.size >= 2) {
                val type = entry[0] as? Int
                val value = entry[1] as? String
                if ((type == 2 || type == 7) && !value.isNullOrBlank()) {
                    result.add(value)
                }
            }
        }
        return result
    }

    private fun decodeHex(hex: String): ByteArray {
        val out = ByteArray(hex.length / 2)
        for (i in out.indices) {
            out[i] = hex.substring(i * 2, i * 2 + 2).toInt(16).toByte()
        }
        return out
    }
}
