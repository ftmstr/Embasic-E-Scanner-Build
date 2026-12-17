package com.embasic.escanner.android

import java.security.MessageDigest
import java.security.SecureRandom

/**
 * Clean-room zero-dependency QR pairing session & ephemeral token/nonce generator (NET-02).
 * Only SHA-256(token) and consumed nonces are retained in memory; raw ephemeral tokens
 * are returned once inside the encoded QR payload URI and authenticated against ReceiveGateV1.
 */
data class QrPairingSession(
    val sessionId: String,
    val tokenSha256: String,
    val nonce: String,
    val hostPort: String,
    val certFingerprintSha256: String,
    val issuedAtMillis: Long,
    val expiresAtMillis: Long,
    val maxPageBytes: Long,
    val maxPages: Int
) {
    fun openReceiveGate(): ReceiveGateV1? =
        ReceiveGateV1.open(sessionId, tokenSha256, issuedAtMillis, expiresAtMillis, maxPageBytes, maxPages)

    data class ParsedPayload(
        val sessionId: String,
        val rawToken: String,
        val nonce: String,
        val hostPort: String,
        val certFingerprintSha256: String,
        val issuedAtMillis: Long,
        val expiresAtMillis: Long
    )

    data class IssuedPairing(
        val session: QrPairingSession,
        val qrPayloadUri: String,
        val rawToken: String,
        val nonce: String
    )

    companion object {
        const val URI_PREFIX: String = "embasic://pair/v1?"
        const val MAX_PAYLOAD_LENGTH: Int = 512
        const val DEFAULT_TTL_MILLIS: Long = 120_000L
        const val MAX_TTL_MILLIS: Long = ReceiveGateV1.MAX_TTL_MILLIS
        const val MIN_PORT: Int = 1024
        const val MAX_PORT: Int = 65535

        private val rng = SecureRandom()

        fun isCanonicalNonce(value: String?): Boolean =
            value != null && value.length == 32 && value.all { it in '0'..'9' || it in 'a'..'f' }

        fun isValidHostPort(value: String?): Boolean {
            if (value == null || value.isEmpty() || value.length > 128) return false
            if (value.any { it.isWhitespace() || it == '@' || it == '/' || it == '?' || it == '#' || it == '\\' }) {
                return false
            }
            val colon = value.lastIndexOf(':')
            if (colon <= 0 || colon >= value.length - 1) return false
            val host = value.substring(0, colon)
            val portStr = value.substring(colon + 1)
            if (host.contains(':') || !host.all { it in 'a'..'z' || it in 'A'..'Z' || it in '0'..'9' || it == '.' || it == '-' }) {
                return false
            }
            if (host.startsWith('.') || host.endsWith('.')) return false
            val port = parseCanonicalLong(portStr)?.toInt() ?: return false
            return port in MIN_PORT..MAX_PORT
        }

        private fun parseCanonicalLong(raw: String?): Long? {
            if (raw.isNullOrEmpty() || raw.length > 19) return null
            if (raw.length > 1 && raw[0] == '0') return null
            if (!raw.all { it in '0'..'9' }) return null
            return raw.toLongOrNull()
        }

        fun sha256LowerHex(asciiValue: String): String {
            val digest = MessageDigest.getInstance("SHA-256").digest(asciiValue.toByteArray(Charsets.US_ASCII))
            return toLowerHex(digest)
        }

        private fun toLowerHex(bytes: ByteArray): String {
            val sb = StringBuilder(bytes.size * 2)
            for (b in bytes) {
                val v = b.toInt() and 0xFF
                sb.append(Character.forDigit(v ushr 4, 16))
                sb.append(Character.forDigit(v and 0x0F, 16))
            }
            return sb.toString()
        }

        private fun randomUuidV4(): String {
            val bytes = ByteArray(16)
            rng.nextBytes(bytes)
            bytes[6] = ((bytes[6].toInt() and 0x0F) or 0x40).toByte()
            bytes[8] = ((bytes[8].toInt() and 0x3F) or 0x80).toByte()
            val hex = toLowerHex(bytes)
            return "${hex.substring(0, 8)}-${hex.substring(8, 12)}-${hex.substring(12, 16)}-${hex.substring(16, 20)}-${hex.substring(20, 32)}"
        }

        fun issue(
            hostPort: String,
            certFingerprintSha256: String,
            issuedAtMillis: Long,
            ttlMillis: Long = DEFAULT_TTL_MILLIS,
            maxPageBytes: Long = 32L * 1024L * 1024L,
            maxPages: Int = 200
        ): IssuedPairing? {
            if (!isValidHostPort(hostPort) ||
                !PageTransferIntegrity.isCanonicalSha256(certFingerprintSha256) ||
                issuedAtMillis < 0L ||
                ttlMillis <= 0L ||
                ttlMillis > MAX_TTL_MILLIS ||
                maxPageBytes <= 0L ||
                maxPages !in 1..ReceiveGateV1.MAX_PAGES
            ) {
                return null
            }

            val sessionId = randomUuidV4()
            val tokenBytes = ByteArray(32)
            rng.nextBytes(tokenBytes)
            val rawToken = toLowerHex(tokenBytes)
            val tokenSha256 = sha256LowerHex(rawToken)

            val nonceBytes = ByteArray(16)
            rng.nextBytes(nonceBytes)
            val nonce = toLowerHex(nonceBytes)

            val expiresAtMillis = issuedAtMillis + ttlMillis
            val uri = "${URI_PREFIX}s=$sessionId&t=$rawToken&n=$nonce&h=$hostPort&p=$certFingerprintSha256&iat=$issuedAtMillis&exp=$expiresAtMillis"
            if (uri.length > MAX_PAYLOAD_LENGTH) return null

            val session = QrPairingSession(
                sessionId = sessionId,
                tokenSha256 = tokenSha256,
                nonce = nonce,
                hostPort = hostPort,
                certFingerprintSha256 = certFingerprintSha256,
                issuedAtMillis = issuedAtMillis,
                expiresAtMillis = expiresAtMillis,
                maxPageBytes = maxPageBytes,
                maxPages = maxPages
            )
            return IssuedPairing(session, uri, rawToken, nonce)
        }

        fun parsePayloadUri(uri: String?): ParsedPayload? {
            if (uri == null || uri.length > MAX_PAYLOAD_LENGTH || !uri.startsWith(URI_PREFIX)) return null
            if (uri.any { it.isWhitespace() || it == '#' }) return null
            val query = uri.substring(URI_PREFIX.length)
            if (query.isEmpty()) return null

            val fields = HashMap<String, String>(8)
            val parts = query.split('&')
            if (parts.size != 7) return null

            for (part in parts) {
                val eq = part.indexOf('=')
                if (eq <= 0 || eq >= part.length - 1) return null
                val key = part.substring(0, eq)
                val value = part.substring(eq + 1)
                if (fields.containsKey(key)) return null
                fields[key] = value
            }

            val s = fields["s"]
            val t = fields["t"]
            val n = fields["n"]
            val h = fields["h"]
            val p = fields["p"]
            val iat = parseCanonicalLong(fields["iat"]) ?: return null
            val exp = parseCanonicalLong(fields["exp"]) ?: return null

            if (!PageTransferIntegrity.isCanonicalUuid(s) ||
                !PageTransferIntegrity.isCanonicalSha256(t) ||
                !isCanonicalNonce(n) ||
                !isValidHostPort(h) ||
                !PageTransferIntegrity.isCanonicalSha256(p) ||
                iat < 0L ||
                exp <= iat ||
                exp - iat > MAX_TTL_MILLIS
            ) {
                return null
            }

            return ParsedPayload(s!!, t!!, n!!, h!!, p!!, iat, exp)
        }
    }
}

class QrPairingCoordinator {
    enum class ConsumeDecision {
        ACCEPTED,
        REJECTED_MALFORMED,
        REJECTED_UNKNOWN_SESSION,
        REJECTED_EXPIRED,
        REJECTED_REPLAY,
        REJECTED_TOKEN_MISMATCH
    }

    private data class ActiveEntry(
        val session: QrPairingSession,
        val gate: ReceiveGateV1
    )

    private val sessions = HashMap<String, ActiveEntry>()
    private val consumedNonces = HashSet<String>()

    @Synchronized
    fun register(session: QrPairingSession): ReceiveGateV1? {
        if (sessions.containsKey(session.sessionId) || consumedNonces.contains(session.nonce)) {
            return null
        }
        val gate = session.openReceiveGate() ?: return null
        sessions[session.sessionId] = ActiveEntry(session, gate)
        return gate
    }

    @Synchronized
    fun consumeAndAuthenticate(qrPayloadUri: String?, nowMillis: Long): ConsumeDecision {
        val parsed = QrPairingSession.parsePayloadUri(qrPayloadUri) ?: return ConsumeDecision.REJECTED_MALFORMED
        val entry = sessions[parsed.sessionId] ?: return ConsumeDecision.REJECTED_UNKNOWN_SESSION

        if (consumedNonces.contains(parsed.nonce) || parsed.nonce != entry.session.nonce) {
            return ConsumeDecision.REJECTED_REPLAY
        }
        if (nowMillis < entry.session.issuedAtMillis || nowMillis >= entry.session.expiresAtMillis) {
            return ConsumeDecision.REJECTED_EXPIRED
        }
        if (parsed.certFingerprintSha256 != entry.session.certFingerprintSha256 ||
            parsed.hostPort != entry.session.hostPort
        ) {
            return ConsumeDecision.REJECTED_MALFORMED
        }

        val gateDecision = entry.gate.authenticate(parsed.rawToken, nowMillis)
        if (gateDecision != ReceiveGateV1.Decision.ACCEPTED) {
            return ConsumeDecision.REJECTED_TOKEN_MISMATCH
        }

        consumedNonces.add(parsed.nonce)
        return ConsumeDecision.ACCEPTED
    }
}
