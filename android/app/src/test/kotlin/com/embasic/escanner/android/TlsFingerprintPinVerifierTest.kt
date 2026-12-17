package com.embasic.escanner.android

import org.junit.Assert.assertEquals
import org.junit.Assert.assertFalse
import org.junit.Assert.assertNull
import org.junit.Assert.assertTrue
import org.junit.Test

class TlsFingerprintPinVerifierTest {
    @Test fun sharedGoldenFixtureMatchesAllPinningCases() {
        val input = javaClass.classLoader!!.getResourceAsStream("tls-pinning-v1.tsv")
            ?: error("Missing shared TLS pinning golden fixture tls-pinning-v1.tsv")
        var rows = 0
        input.bufferedReader().useLines { lines ->
            for (line in lines.filter { it.isNotBlank() && !it.startsWith("#") }) {
                val p = line.split('\t')
                assertEquals("Golden columns: $line", 10, p.size)
                val caseId = p[0]
                val expectedPin = p[1]
                val expectedHost = p[2]
                val spki = p[3].ifEmpty { null }
                val der = p[4].ifEmpty { null }
                val sans = if (p[5].isEmpty()) emptyList() else p[5].split(';')
                val notBefore = p[6].toLong()
                val notAfter = p[7].toLong()
                val now = p[8].toLong()
                val expectedDecision = TlsFingerprintPinVerifier.PinDecision.valueOf(p[9])

                val presented = TlsFingerprintPinVerifier.PresentedCertificate(
                    spkiSha256 = spki,
                    derSha256 = der,
                    sanHosts = sans,
                    notBeforeMillis = notBefore,
                    notAfterMillis = notAfter
                )
                val actual = TlsFingerprintPinVerifier.verify(expectedPin, expectedHost, presented, now)
                assertEquals(caseId, expectedDecision, actual)
                rows++
            }
        }
        assertEquals(10, rows)
    }

    @Test fun pinnedHandshakeRejectsMitmBeforeConsumingNonceAndAllowsRealPeer() {
        val realSpki = TlsFingerprintPinVerifier.sha256LowerHex("real-server-spki-v1".toByteArray())
        val mitmSpki = TlsFingerprintPinVerifier.sha256LowerHex("attacker-mitm-spki".toByteArray())

        val issued = QrPairingSession.issue("192.168.1.42:8443", realSpki, 10_000L, 60_000L)!!
        val coordinator = QrPairingCoordinator()
        val gate = coordinator.register(issued.session)!!

        // 1. MITM attempt rejected BEFORE touching ReceiveGate or consuming nonce
        val mitmCert = TlsFingerprintPinVerifier.PresentedCertificate(
            spkiSha256 = mitmSpki,
            derSha256 = null,
            sanHosts = listOf("192.168.1.42"),
            notBeforeMillis = 1_000L,
            notAfterMillis = 100_000L
        )
        val mitmResult = TlsFingerprintPinVerifier.authorizePinnedSession(
            coordinator, issued.qrPayloadUri, mitmCert, 15_000L
        )
        assertFalse(mitmResult.authorized)
        assertEquals(TlsFingerprintPinVerifier.PinDecision.REJECTED_PIN_MISMATCH, mitmResult.pinDecision)
        assertNull(mitmResult.consumeDecision)
        assertEquals(ReceiveGateV1.Phase.PENDING, gate.phase)

        // 2. Genuine pinned peer completes handshake & authorizes ReceiveGate
        val validCert = TlsFingerprintPinVerifier.PresentedCertificate(
            spkiSha256 = realSpki,
            derSha256 = null,
            sanHosts = listOf("192.168.1.42"),
            notBeforeMillis = 1_000L,
            notAfterMillis = 100_000L
        )
        val okResult = TlsFingerprintPinVerifier.authorizePinnedSession(
            coordinator, issued.qrPayloadUri, validCert, 15_001L
        )
        assertTrue(okResult.authorized)
        assertEquals(TlsFingerprintPinVerifier.PinDecision.VERIFIED, okResult.pinDecision)
        assertEquals(QrPairingCoordinator.ConsumeDecision.ACCEPTED, okResult.consumeDecision)
        assertEquals(ReceiveGateV1.Phase.AUTHORIZED, gate.phase)
    }
}
