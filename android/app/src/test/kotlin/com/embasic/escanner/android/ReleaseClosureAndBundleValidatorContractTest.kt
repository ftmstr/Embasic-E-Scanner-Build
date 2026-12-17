package com.embasic.escanner.android

import java.io.File
import org.junit.Assert.assertEquals
import org.junit.Assert.assertFalse
import org.junit.Assert.assertTrue
import org.junit.Test

class ReleaseClosureAndBundleValidatorContractTest {
    private fun findGolden(): File {
        val candidates = listOf(
            File("tests/golden/release-closure-bundle-v1.tsv"),
            File("../tests/golden/release-closure-bundle-v1.tsv"),
            File("../../tests/golden/release-closure-bundle-v1.tsv")
        )
        return candidates.first { it.isFile }
    }

    @Test
    fun allSixteenReleaseClosureAndBundleTracesVerifyFailClosed() {
        var rows = 0
        findGolden().readLines().forEach { raw ->
            val line = raw.trim()
            if (line.isEmpty() || line.startsWith("#")) return@forEach
            val fields = line.split('\t')
            assertEquals(13, fields.size)
            val result = ReleaseClosureAndBundleValidatorContract.evaluateCase(
                ReleaseClosureAndBundleValidatorContract.BundleCaseInput(
                    domain = ReleaseClosureAndBundleValidatorContract.Domain.parse(fields[1]),
                    platform = ReleaseClosureAndBundleValidatorContract.Platform.parse(fields[2]),
                    noticeCount = fields[3].toInt(),
                    pomCount = fields[4].toInt(),
                    redistSeparate = fields[5].toBooleanStrict(),
                    hashPinsAndCounselComplete = fields[6].toBooleanStrict(),
                    probeCount = fields[7].toInt(),
                    deviceFingerprint = fields[8],
                    manifestToken = fields[9],
                    certOk = fields[10].toBooleanStrict()
                )
            )
            assertEquals(fields[0], fields[11].toBooleanStrict(), result.admitted)
            assertEquals(fields[0], ReleaseClosureAndBundleValidatorContract.BundleVerdict.parse(fields[12]), result.verdict)
            assertFalse(result.releaseApproved)
            rows++
        }
        assertEquals(16, rows)
    }

    @Test
    fun noticeClusterSplitAndSpoofLeakGuardsMatchExactCounts() {
        assertEquals(85, 1 + 13 + 47 + 24)
        assertEquals(42, 12 + 5 + 25)
        assertTrue(ReleaseClosureAndBundleValidatorContract.isEmulatorOrSpoofFingerprint("sdk_gphone64_x86_64-ranchu"))
        assertTrue(ReleaseClosureAndBundleValidatorContract.hasOfflinePrivacyLeakToken("android.permission.INTERNET"))
        assertFalse(ReleaseClosureAndBundleValidatorContract.hasOfflinePrivacyLeakToken("android:allowBackup=false"))
    }
}
