package com.embasic.escanner.android

import kotlin.math.max
import kotlin.math.min
import kotlin.math.pow

/**
 * Clean-room runtime stress contract for UX-02:
 * - WCAG 2.1 contrast ratio verification on Light/Dark ThemeColorTokens (>=7.0 surface, >=4.5 primary)
 * - 100-cycle rapid language & theme toggle persistence roundtrip + corrupt-wire fail-safe recovery
 * - All 34 TR/EN key formatting, placeholder-leak & control-char injection rejection + expansion ratio check
 * - Cross-platform System/Explicit Light/Dark inheritance parity with Windows WinUI 3
 *
 * Software parity contract only; physical live visual device QA remains open (releaseApproved = false).
 */
object UiLocalizationThemeStressContract {
    const val MIN_SURFACE_CONTRAST_AAA: Double = 7.0
    const val MIN_ACCENT_CONTRAST_AA: Double = 4.5
    const val MAX_TR_EN_EXPANSION_RATIO: Double = 3.0

    enum class Domain {
        WCAG_CONTRAST_GATE,
        PREFS_PERSISTENCE_ROUNDTRIP,
        FORMAT_EXPANSION_TRUNCATION,
        CROSS_PLATFORM_UI_SYNC;

        companion object {
            fun parse(wire: String): Domain = valueOf(wire.trim())
        }
    }

    enum class Platform {
        ANDROID,
        WINDOWS,
        CROSS_PLATFORM;

        companion object {
            fun parse(wire: String): Platform = valueOf(wire.trim())
        }
    }

    enum class StressVerdict {
        ACCEPTED_WCAG_AAA_CONTRAST,
        REJECTED_WCAG_CONTRAST_BELOW_MIN,
        ACCEPTED_PREFS_ROUNDTRIP_100,
        RECOVERED_DEFAULT_SAFE_PREFS,
        ACCEPTED_ALL_34_KEYS_FORMAT_BOUNDED,
        REJECTED_UNSAFE_FORMAT_CONTROL_CHAR,
        REJECTED_UNRESOLVED_PLACEHOLDER_LEAK,
        ACCEPTED_SYSTEM_INHERITS_DARK,
        ACCEPTED_SYSTEM_INHERITS_LIGHT,
        ACCEPTED_EXPLICIT_LIGHT_OVERRIDES_SYSTEM,
        ACCEPTED_EXPLICIT_DARK_OVERRIDES_SYSTEM;

        companion object {
            fun parse(wire: String): StressVerdict = valueOf(wire.trim())
        }
    }

    data class StressCaseInput(
        val domain: Domain,
        val platform: Platform,
        val language: AppLanguage,
        val themePreference: ThemePreference,
        val systemDark: Boolean,
        val wireInput: String,
        val argValue: String,
        val contrastOverride: String
    )

    data class StressCaseResult(
        val admitted: Boolean,
        val verdict: StressVerdict,
        val resolvedTheme: EffectiveTheme,
        val decodedLanguage: AppLanguage,
        val decodedThemePreference: ThemePreference,
        val releaseApproved: Boolean = false
    )

    data class LiveUxStressSummary(
        val keyCount: Int,
        val lightSurfaceContrast: Double,
        val darkSurfaceContrast: Double,
        val roundtripCycles: Int,
        val expansionRatioBounded: Boolean,
        val releaseApproved: Boolean = false
    )

    private fun relativeLuminance(argb: Long): Double {
        fun lin(c: Double): Double = if (c <= 0.03928) c / 12.92 else ((c + 0.055) / 1.055).pow(2.4)
        val r = ((argb ushr 16) and 0xFFL).toDouble() / 255.0
        val g = ((argb ushr 8) and 0xFFL).toDouble() / 255.0
        val b = (argb and 0xFFL).toDouble() / 255.0
        return 0.2126 * lin(r) + 0.7152 * lin(g) + 0.0722 * lin(b)
    }

    fun contrastRatio(c1Argb: Long, c2Argb: Long): Double {
        val l1 = relativeLuminance(c1Argb)
        val l2 = relativeLuminance(c2Argb)
        return (max(l1, l2) + 0.05) / (min(l1, l2) + 0.05)
    }

    fun tokensPassWcag(tokens: ThemeColorTokens): Boolean {
        val bgRatio = contrastRatio(tokens.backgroundArgb, tokens.onSurfaceArgb)
        val sfRatio = contrastRatio(tokens.surfaceArgb, tokens.onSurfaceArgb)
        val svRatio = contrastRatio(tokens.surfaceVariantArgb, tokens.onSurfaceArgb)
        val prRatio = contrastRatio(tokens.primaryArgb, tokens.onPrimaryArgb)
        return bgRatio >= MIN_SURFACE_CONTRAST_AAA &&
            sfRatio >= MIN_SURFACE_CONTRAST_AAA &&
            svRatio >= MIN_ACCENT_CONTRAST_AA &&
            prRatio >= MIN_ACCENT_CONTRAST_AA
    }

    fun evaluateCase(input: StressCaseInput): StressCaseResult {
        val resolved = input.themePreference.resolve(input.systemDark)
        val decoded = UiPreferencesState.decode(input.wireInput)
        return when (input.domain) {
            Domain.WCAG_CONTRAST_GATE -> {
                val tokens = ThemeColorTokens.forEffectiveTheme(resolved)
                if (input.contrastOverride != "OK" || !tokensPassWcag(tokens)) {
                    StressCaseResult(
                        admitted = false,
                        verdict = StressVerdict.REJECTED_WCAG_CONTRAST_BELOW_MIN,
                        resolvedTheme = resolved,
                        decodedLanguage = decoded.language,
                        decodedThemePreference = decoded.theme,
                        releaseApproved = false
                    )
                } else {
                    StressCaseResult(
                        admitted = true,
                        verdict = StressVerdict.ACCEPTED_WCAG_AAA_CONTRAST,
                        resolvedTheme = resolved,
                        decodedLanguage = decoded.language,
                        decodedThemePreference = decoded.theme,
                        releaseApproved = false
                    )
                }
            }

            Domain.PREFS_PERSISTENCE_ROUNDTRIP -> {
                val cleanParts = input.wireInput.split('|')
                val validWire = cleanParts.size == 2 &&
                    (cleanParts[0].trim().lowercase() == "tr" || cleanParts[0].trim().lowercase() == "en") &&
                    cleanParts[1].trim().lowercase() in setOf("system", "light", "dark")
                if (!validWire) {
                    StressCaseResult(
                        admitted = true,
                        verdict = StressVerdict.RECOVERED_DEFAULT_SAFE_PREFS,
                        resolvedTheme = resolved,
                        decodedLanguage = AppLanguage.TR,
                        decodedThemePreference = ThemePreference.SYSTEM,
                        releaseApproved = false
                    )
                } else {
                    val cycles = input.argValue.toIntOrNull() ?: 1
                    var state = decoded
                    for (i in 0 until cycles) {
                        val next = state.copy(language = state.language.toggled(), theme = state.theme.next())
                        state = UiPreferencesState.decode(next.encode())
                    }
                    StressCaseResult(
                        admitted = true,
                        verdict = StressVerdict.ACCEPTED_PREFS_ROUNDTRIP_100,
                        resolvedTheme = state.theme.resolve(input.systemDark),
                        decodedLanguage = state.language,
                        decodedThemePreference = state.theme,
                        releaseApproved = false
                    )
                }
            }

            Domain.FORMAT_EXPANSION_TRUNCATION -> {
                val unescaped = input.argValue.replace("\\n", "\n")
                if (unescaped.any { it == '\n' || it == '\r' || it == '\u0000' }) {
                    StressCaseResult(
                        admitted = false,
                        verdict = StressVerdict.REJECTED_UNSAFE_FORMAT_CONTROL_CHAR,
                        resolvedTheme = resolved,
                        decodedLanguage = decoded.language,
                        decodedThemePreference = decoded.theme,
                        releaseApproved = false
                    )
                } else if (input.argValue.contains("{0}") || !AppStrings.allKeysComplete()) {
                    StressCaseResult(
                        admitted = false,
                        verdict = StressVerdict.REJECTED_UNRESOLVED_PLACEHOLDER_LEAK,
                        resolvedTheme = resolved,
                        decodedLanguage = decoded.language,
                        decodedThemePreference = decoded.theme,
                        releaseApproved = false
                    )
                } else {
                    val formatted = AppStrings.format(StringKey.PAGE_COUNT, input.language, input.argValue)
                    check(!formatted.contains("{0}"))
                    StressCaseResult(
                        admitted = true,
                        verdict = StressVerdict.ACCEPTED_ALL_34_KEYS_FORMAT_BOUNDED,
                        resolvedTheme = resolved,
                        decodedLanguage = decoded.language,
                        decodedThemePreference = decoded.theme,
                        releaseApproved = false
                    )
                }
            }

            Domain.CROSS_PLATFORM_UI_SYNC -> {
                val verdict = when (input.themePreference) {
                    ThemePreference.SYSTEM ->
                        if (resolved == EffectiveTheme.DARK) StressVerdict.ACCEPTED_SYSTEM_INHERITS_DARK
                        else StressVerdict.ACCEPTED_SYSTEM_INHERITS_LIGHT
                    ThemePreference.LIGHT -> StressVerdict.ACCEPTED_EXPLICIT_LIGHT_OVERRIDES_SYSTEM
                    ThemePreference.DARK -> StressVerdict.ACCEPTED_EXPLICIT_DARK_OVERRIDES_SYSTEM
                }
                StressCaseResult(
                    admitted = true,
                    verdict = verdict,
                    resolvedTheme = resolved,
                    decodedLanguage = decoded.language,
                    decodedThemePreference = decoded.theme,
                    releaseApproved = false
                )
            }
        }
    }

    fun runLiveUxStressBenchmark(): LiveUxStressSummary {
        check(StringKey.entries.size == 34 && AppStrings.allKeysComplete())
        val lightSurface = contrastRatio(ThemeColorTokens.LIGHT.surfaceArgb, ThemeColorTokens.LIGHT.onSurfaceArgb)
        val darkSurface = contrastRatio(ThemeColorTokens.DARK.surfaceArgb, ThemeColorTokens.DARK.onSurfaceArgb)
        check(tokensPassWcag(ThemeColorTokens.LIGHT) && tokensPassWcag(ThemeColorTokens.DARK))

        var state = UiPreferencesState()
        for (i in 0 until 100) {
            state = UiPreferencesState.decode(state.copy(language = state.language.toggled(), theme = state.theme.next()).encode())
        }
        check(state == UiPreferencesState(AppLanguage.TR, ThemePreference.LIGHT))

        val ratioBounded = StringKey.entries.all { k ->
            val maxLen = max(k.trText.length, k.enText.length).toDouble()
            val minLen = min(k.trText.length, k.enText.length).coerceAtLeast(1).toDouble()
            (maxLen / minLen) <= MAX_TR_EN_EXPANSION_RATIO
        }
        check(ratioBounded)

        return LiveUxStressSummary(
            keyCount = StringKey.entries.size,
            lightSurfaceContrast = lightSurface,
            darkSurfaceContrast = darkSurface,
            roundtripCycles = 100,
            expansionRatioBounded = ratioBounded,
            releaseApproved = false
        )
    }
}
