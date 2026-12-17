package com.embasic.escanner.android

import org.junit.Assert.assertEquals
import org.junit.Assert.assertFalse
import org.junit.Assert.assertNotNull
import org.junit.Assert.assertTrue
import org.junit.Test

class AppLocalizationAndThemeTest {
    @Test fun sharedLocalizationGoldenMatchesAllKeysAndTranslations() {
        val stream = javaClass.classLoader!!.getResourceAsStream("localization-v1.tsv")
            ?: error("Missing shared localization-v1.tsv fixture")
        val seenKeys = mutableSetOf<String>()
        stream.bufferedReader().useLines { lines ->
            for (line in lines.filter { it.isNotBlank() && !it.startsWith("#") }) {
                val cols = line.split('\t')
                assertEquals("Expected 3 columns: $line", 3, cols.size)
                val key = StringKey.fromWireKey(cols[0])
                assertNotNull("Unknown StringKey wireKey=${cols[0]}", key)
                assertEquals("TR mismatch for ${cols[0]}", cols[1], AppStrings.get(key!!, AppLanguage.TR))
                assertEquals("EN mismatch for ${cols[0]}", cols[2], AppStrings.get(key, AppLanguage.EN))
                seenKeys.add(cols[0])
            }
        }
        assertEquals(StringKey.entries.size, seenKeys.size)
        assertTrue(AppStrings.allKeysComplete())
    }

    @Test fun sharedThemeTokensGoldenMatchesLightAndDarkPalettes() {
        val stream = javaClass.classLoader!!.getResourceAsStream("theme-tokens-v1.tsv")
            ?: error("Missing shared theme-tokens-v1.tsv fixture")
        var rows = 0
        stream.bufferedReader().useLines { lines ->
            for (line in lines.filter { it.isNotBlank() && !it.startsWith("#") }) {
                val cols = line.split('\t')
                assertEquals("Expected 9 columns: $line", 9, cols.size)
                val theme = EffectiveTheme.valueOf(cols[0])
                val tokens = ThemeColorTokens.forEffectiveTheme(theme)
                fun fmt(argb: Long) = "#%08X".format(argb)
                assertEquals(cols[1], fmt(tokens.backgroundArgb))
                assertEquals(cols[2], fmt(tokens.surfaceArgb))
                assertEquals(cols[3], fmt(tokens.surfaceVariantArgb))
                assertEquals(cols[4], fmt(tokens.primaryArgb))
                assertEquals(cols[5], fmt(tokens.onPrimaryArgb))
                assertEquals(cols[6], fmt(tokens.onSurfaceArgb))
                assertEquals(cols[7], fmt(tokens.outlineArgb))
                assertEquals(cols[8], fmt(tokens.dangerArgb))
                rows++
            }
        }
        assertEquals(2, rows)
    }

    @Test fun themePreferenceAndUiPreferencesRoundTripAndFailSafe() {
        assertFalse(ThemePreference.SYSTEM.resolveIsDark(false))
        assertTrue(ThemePreference.SYSTEM.resolveIsDark(true))
        assertFalse(ThemePreference.LIGHT.resolveIsDark(true))
        assertTrue(ThemePreference.DARK.resolveIsDark(false))

        assertEquals(ThemePreference.LIGHT, ThemePreference.SYSTEM.next())
        assertEquals(ThemePreference.DARK, ThemePreference.LIGHT.next())
        assertEquals(ThemePreference.SYSTEM, ThemePreference.DARK.next())

        val prefs = UiPreferencesState(AppLanguage.EN, ThemePreference.DARK)
        assertEquals(prefs, UiPreferencesState.decode(prefs.encode()))
        assertEquals(UiPreferencesState(AppLanguage.TR, ThemePreference.SYSTEM), UiPreferencesState.decode("bad|payload"))
        assertEquals("Sayfa 3", AppStrings.format(StringKey.PAGE_TITLE, AppLanguage.TR, 3))
        assertEquals("Page 3", AppStrings.format(StringKey.PAGE_TITLE, AppLanguage.EN, 3))
    }
}
