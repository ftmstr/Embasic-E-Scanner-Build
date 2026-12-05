package com.embasic.escanner.android

import org.junit.Assert.assertEquals
import org.junit.Assert.assertFalse
import org.junit.Assert.assertTrue
import org.junit.Test

class LanQrTlsReplayAndRotationContractTest {

    private fun loadGoldenRows(): List<List<String>> {
        val stream = checkNotNull(
            javaClass.classLoader?.getResourceAsStream("lan-qr-tls-replay-rotation-v1.tsv")
        ) { "Missing golden resource lan-qr-tls-replay-rotation-v1.tsv" }
        return stream.bufferedReader().readLines()
            .filter { it.isNotBlank() && !it.startsWith("#") }
            .map { it.split("\t") }
    }

    @Test
    fun goldenConcurrentQrRaceReplayAndCertRotationMatrixMatchesContract() {
        val rows = loadGoldenRows()
        assertEquals(15, rows.size)
        for (cols in rows) {
            assertEquals(14, cols.size)
            val input = LanQrTlsReplayAndRotationContract.ScenarioInput(
                domain = LanQrTlsReplayAndRotationContract.ReplayRotationDomain.valueOf(cols[1]),
                platform = LanQrTlsReplayAndRotationContract.ReplayRotationPlatform.valueOf(cols[2]),
                workerThreads = cols[3].toInt(),
                nowOffsetMillis = cols[4].toLong(),
                mitmBeforePeer = cols[5].toBooleanStrict(),
                replayAfterSuccess = cols[6].toBooleanStrict(),
                reregisterUsedNonce = cols[7].toBooleanStrict(),
                certRotationMode = LanQrTlsReplayAndRotationContract.CertRotationMode.valueOf(cols[8]),
                sanMatchMode = LanQrTlsReplayAndRotationContract.SanMatchMode.valueOf(cols[9]),
                certValidityOk = cols[10].toBooleanStrict()
            )
            val actual = LanQrTlsReplayAndRotationContract.evaluateScenario(input)
            assertEquals(cols[0], cols[11].toBooleanStrict(), actual.accepted)
            assertEquals(
                cols[0],
                LanQrTlsReplayAndRotationContract.ReplayRotationVerdict.valueOf(cols[12]),
                actual.verdict
            )
            assertEquals(cols[0], cols[13].toBooleanStrict(), actual.releaseApproved)
            assertFalse(actual.releaseApproved)
        }
    }

    @Test
    fun heavy16ThreadPinnedHandshakeRacePermitsExactlyOneWinner() {
        val race = LanQrTlsReplayAndRotationContract.evaluateScenario(
            LanQrTlsReplayAndRotationContract.ScenarioInput(
                domain = LanQrTlsReplayAndRotationContract.ReplayRotationDomain.CONCURRENT_SESSION_RACE,
                platform = LanQrTlsReplayAndRotationContract.ReplayRotationPlatform.ANDROID,
                workerThreads = 16,
                nowOffsetMillis = 2_500L,
                mitmBeforePeer = false,
                replayAfterSuccess = false,
                reregisterUsedNonce = false,
                certRotationMode = LanQrTlsReplayAndRotationContract.CertRotationMode.NONE,
                sanMatchMode = LanQrTlsReplayAndRotationContract.SanMatchMode.EXACT_HOST,
                certValidityOk = true
            )
        )
        assertTrue(race.accepted)
        assertTrue(race.nonceBurned)
        assertEquals(1, race.winnersObserved)
        assertEquals(LanQrTlsReplayAndRotationContract.ReplayRotationVerdict.PASS_SINGLE_WINNER_RACE, race.verdict)
        assertFalse(race.releaseApproved)
    }
}
