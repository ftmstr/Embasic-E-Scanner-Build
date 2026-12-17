package com.embasic.escanner.android

import org.junit.Assert.assertEquals
import org.junit.Assert.assertFalse
import org.junit.Assert.assertTrue
import org.junit.Test

class ReleaseIsolationAndSigningContractTest {
    private fun loadGoldenRows(): List<List<String>> {
        val stream = checkNotNull(
            javaClass.classLoader?.getResourceAsStream("release-isolation-signing-v1.tsv")
        ) { "Missing golden resource release-isolation-signing-v1.tsv" }
        return stream.bufferedReader().readLines()
            .filter { it.isNotBlank() && !it.startsWith("#") }
            .map { it.split("\t") }
    }

    @Test
    fun goldenTracesMatchContract() {
        val rows = loadGoldenRows()
        assertEquals(8, rows.size)
        for (cols in rows) {
            assertEquals(17, cols.size)
            val input = ReleaseIsolationAndSigningContract.ReleaseGateInput(
                platform = ReleaseIsolationAndSigningContract.ReleasePlatform.valueOf(cols[1]),
                isReleaseVariant = cols[2].toBooleanStrict(),
                isDebuggable = cols[3].toBooleanStrict(),
                allowBackup = cols[4].toBooleanStrict(),
                adSdkInCoreGraph = cols[5].toBooleanStrict(),
                docPayloadSharedWithAdContext = cols[6].toBooleanStrict(),
                telemetryInOfflineCore = cols[7].toBooleanStrict(),
                internetPermissionInOfflineCore = cols[8].toBooleanStrict(),
                signatureSchemeV2V3OrAuthenticode = cols[9].toBooleanStrict(),
                nonTestSigningCertificate = cols[10].toBooleanStrict(),
                signingCertSha256 = cols[11],
                publisherMatched = cols[12].toBooleanStrict()
            )
            val actual = ReleaseIsolationAndSigningContract.evaluateGate(input)
            assertEquals(cols[0], cols[13].toBooleanStrict(), actual.isolatedOfflineCore)
            assertEquals(cols[0], cols[14].toBooleanStrict(), actual.signedPackageValid)
            assertEquals(
                cols[0],
                ReleaseIsolationAndSigningContract.ReleaseGateVerdict.valueOf(cols[15]),
                actual.verdict
            )
            assertEquals(cols[0], cols[16].toBooleanStrict(), actual.releaseApproved)
            assertFalse(actual.releaseApproved)
            assertEquals("CycloneDX", actual.sbomBomFormat)
            assertEquals("1.5", actual.sbomSpecVersion)
        }
    }

    @Test
    fun detectsForbiddenAdAndTelemetryTokens() {
        assertTrue(ReleaseIsolationAndSigningContract.hasForbiddenAdOrTelemetryToken("implementation(\"com.google.android.gms.ads:23.0.0\")"))
        assertTrue(ReleaseIsolationAndSigningContract.hasForbiddenAdOrTelemetryToken("PackageReference Include=\"Microsoft.Advertising.XAML\""))
        assertFalse(ReleaseIsolationAndSigningContract.hasForbiddenAdOrTelemetryToken("implementation(\"androidx.compose.ui:ui\")"))
    }
}
