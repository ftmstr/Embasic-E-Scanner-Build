package com.embasic.escanner.android

import java.util.concurrent.CountDownLatch
import java.util.concurrent.Executors
import java.util.concurrent.atomic.AtomicInteger
import org.junit.Assert.assertEquals
import org.junit.Assert.assertNotNull
import org.junit.Assert.assertNull
import org.junit.Assert.assertTrue
import org.junit.Test

class QrPairingSessionTest {
    private val samplePin = "c".repeat(64)

    @Test fun sharedGoldenFixtureMatchesAllQrPairingValidationCases() {
        val input = javaClass.classLoader!!.getResourceAsStream("qr-pairing-v1.tsv")
            ?: error("Missing shared QR pairing golden fixture qr-pairing-v1.tsv")
        var rows = 0
        input.bufferedReader().useLines { lines ->
            for (line in lines.filter { it.isNotBlank() && !it.startsWith("#") }) {
                val p = line.split('\t')
                assertEquals("Golden columns: $line", 3, p.size)
                val parsed = QrPairingSession.parsePayloadUri(p[1])
                if (p[2] == "ALLOW") {
                    assertNotNull("Expected ALLOW for ${p[0]}", parsed)
                } else {
                    assertNull("Expected REJECT for ${p[0]}", parsed)
                }
                rows++
            }
        }
        assertEquals(10, rows)
    }

    @Test fun issuedSessionAuthenticatesOnceAndBlocksReplayExpiryAndRollback() {
        val issued = QrPairingSession.issue("192.168.1.42:8443", samplePin, 10_000L, 60_000L)!!
        assertTrue(issued.rawToken != issued.session.tokenSha256)
        assertEquals(QrPairingSession.sha256LowerHex(issued.rawToken), issued.session.tokenSha256)

        val coord = QrPairingCoordinator()
        val gate = coord.register(issued.session)!!
        assertEquals(ReceiveGateV1.Phase.PENDING, gate.phase)

        // Clock rollback rejected before authentication
        assertEquals(
            QrPairingCoordinator.ConsumeDecision.REJECTED_EXPIRED,
            coord.consumeAndAuthenticate(issued.qrPayloadUri, 9_999L)
        )

        // First valid consumption authorizes gate
        assertEquals(
            QrPairingCoordinator.ConsumeDecision.ACCEPTED,
            coord.consumeAndAuthenticate(issued.qrPayloadUri, 15_000L)
        )
        assertEquals(ReceiveGateV1.Phase.AUTHORIZED, gate.phase)

        // Replay must be rejected
        assertEquals(
            QrPairingCoordinator.ConsumeDecision.REJECTED_REPLAY,
            coord.consumeAndAuthenticate(issued.qrPayloadUri, 15_001L)
        )

        // Expired fresh session rejected
        val expired = QrPairingSession.issue("192.168.1.42:8443", samplePin, 1_000L, 5_000L)!!
        coord.register(expired.session)!!
        assertEquals(
            QrPairingCoordinator.ConsumeDecision.REJECTED_EXPIRED,
            coord.consumeAndAuthenticate(expired.qrPayloadUri, 6_000L)
        )
    }

    @Test fun concurrentReplayRacePermitsSingleWinnerOnly() {
        val issued = QrPairingSession.issue("10.0.0.12:8443", samplePin, 1_000L, 60_000L)!!
        val coord = QrPairingCoordinator()
        coord.register(issued.session)!!

        val threads = 8
        val pool = Executors.newFixedThreadPool(threads)
        val start = CountDownLatch(1)
        val done = CountDownLatch(threads)
        val accepted = AtomicInteger(0)

        for (i in 0 until threads) {
            pool.execute {
                start.await()
                if (coord.consumeAndAuthenticate(issued.qrPayloadUri, 2_000L) ==
                    QrPairingCoordinator.ConsumeDecision.ACCEPTED
                ) {
                    accepted.incrementAndGet()
                }
                done.countDown()
            }
        }
        start.countDown()
        done.await()
        pool.shutdown()

        assertEquals(1, accepted.get())
    }
}
