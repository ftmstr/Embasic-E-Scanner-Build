package com.embasic.escanner.android

import com.embasic.escanner.android.PhysicalDeviceAcceptanceContract.DevicePlatform

import java.io.File
import org.junit.Assert.assertEquals
import org.junit.Assert.assertFalse
import org.junit.Assert.assertTrue
import org.junit.Test

class PhysicalDeviceEvidenceGeneratorContractTest {

    private fun findGolden(): File {
        val candidates = listOf(
            File("tests/golden/physical-device-packager-v1.tsv"),
            File("../tests/golden/physical-device-packager-v1.tsv"),
            File("../../tests/golden/physical-device-packager-v1.tsv")
        )
        return candidates.first { it.isFile }
    }

    @Test
    fun allSixteenPhysicalDevicePackagerTracesVerifyFailClosed() {
        var rows = 0
        findGolden().readLines().forEach { raw ->
            val line = raw.trim()
            if (line.isEmpty() || line.startsWith("#")) return@forEach
            val fields = line.split('\t')
            assertEquals(11, fields.size)
            val result = PhysicalDeviceEvidenceGeneratorContract.evaluateCase(
                PhysicalDeviceEvidenceGeneratorContract.PackagerCaseInput(
                    domain = PhysicalDeviceEvidenceGeneratorContract.Domain.parse(fields[1]),
                    platform = DevicePlatform.valueOf(fields[2]),
                    probesCollected = fields[3].toInt(),
                    preflightFlags = fields[4],
                    failureSeverity = fields[5],
                    manifestShaOk = fields[6].toBooleanStrict(),
                    emulatorDetected = fields[7].toBooleanStrict()
                )
            )
            assertEquals(fields[0], fields[8].toBooleanStrict(), result.admitted)
            assertEquals(fields[0], fields[9].toBooleanStrict(), result.bundleReady)
            assertEquals(fields[0], PhysicalDeviceEvidenceGeneratorContract.PackagerVerdict.parse(fields[10]), result.verdict)
            assertFalse(result.releaseApproved)
            rows++
        }
        assertEquals(16, rows)
    }

    @Test
    fun sandboxTemplateAndLogSanitizerEnforceZeroHardwareClaimAndNoSecrets() {
        val tpl = PhysicalDeviceEvidenceGeneratorContract.buildDryRunTemplateSummary()
        assertEquals(10, tpl.mandatoryProbeCount)
        assertEquals(0, tpl.probesExecuted)
        assertFalse(tpl.physicalHardwareExecuted)
        assertFalse(tpl.releaseApproved)
        assertTrue(PhysicalDeviceEvidenceGeneratorContract.containsSensitiveSecretToken("Authorization: Bearer abc"))
        assertFalse(PhysicalDeviceEvidenceGeneratorContract.containsSensitiveSecretToken("WIN_WINRT_PDF_REOPEN step=3 exit=0"))
    }
}
