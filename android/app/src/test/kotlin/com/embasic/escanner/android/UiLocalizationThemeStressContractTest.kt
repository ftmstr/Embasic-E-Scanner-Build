package com.embasic.escanner.android

import java.io.File
import org.junit.Assert.assertEquals
import org.junit.Assert.assertFalse
import org.junit.Assert.assertTrue
import org.junit.Test

class UiLocalizationThemeStressContractTest {
    private fun findGolden(): File {
        val candidates = listOf(
            File("tests/golden/ux-localization-theme-stress-v1.tsv"),
            File("../tests/golden/ux-localization-theme-stress-v1.tsv"),
            File("../../tests/golden/ux-localization-theme-stress-v1.tsv")
        )
        return candidates.first { it.isFile }
    }

    @Test
    fun allSixteenUxLocalizationThemeStressTracesVerifyFailClosed() {
        var rows = 0
        findGolden().readLines().forEach { raw ->
            val line = raw.trim()
            if (line.isEmpty() || line.startsWith("#")) return@forEach
            val fields = line.split('\t')
            assertEquals(11, fields.size)
            val result = UiLocalizationThemeStressContract.evaluateCase(
                UiLocalizationThemeStressContract.StressCaseInput(
                    domain = UiLocalizationThemeStressContract.Domain.parse(fields[1]),
                    platform = UiLocalizationThemeStressContract.Platform.parse(fields[2]),
                    language = AppLanguage.parse(fields[3]),
                    themePreference = ThemePreference.parse(fields[4]),
                    systemDark = fields[5].toBooleanStrict(),
                    wireInput = fields[6],
                    argValue = fields[7],
                    contrastOverride = fields[8]
                )
            )
            assertEquals(fields[0], fields[9].toBooleanStrict(), result.admitted)
            assertEquals(fields[0], UiLocalizationThemeStressContract.StressVerdict.parse(fields[10]), result.verdict)
            assertFalse(result.releaseApproved)
            rows++
        }
        assertEquals(16, rows)
    }

    @Test
    fun liveWcagAnd100CycleToggleRoundtripStressPasses() {
        val summary = UiLocalizationThemeStressContract.runLiveUxStressBenchmark()
        assertEquals(34, summary.keyCount)
        assertTrue(summary.lightSurfaceContrast >= 7.0)
        assertTrue(summary.darkSurfaceContrast >= 7.0)
        assertEquals(100, summary.roundtripCycles)
        assertTrue(summary.expansionRatioBounded)
        assertFalse(summary.releaseApproved)
    }
}
