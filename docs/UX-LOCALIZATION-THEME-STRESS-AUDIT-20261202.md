# UX-02 Runtime TR/EN Localization, Light/Dark WCAG AAA Contrast & Preference Persistence Stress Audit (2026-12-02)

- **Decision**: `SOFTWARE_UX_STRESS_VERIFIED_UI_QA_OPEN` (`releaseApproved = false`)
- **Scope**:
  - `WCAG_CONTRAST_GATE`: Validates WCAG 2.1 relative luminance & contrast ratios (`>= 7.0:1` surface/background AAA, `>= 4.5:1` accent AA) across Light/Dark `ThemeColorTokens`, rejecting low-contrast overrides.
  - `PREFS_PERSISTENCE_ROUNDTRIP`: Runs `100` rapid `TR <-> EN` and `SYSTEM -> LIGHT -> DARK` toggle/serialize/decode cycles and verifies deterministic safe recovery (`tr|system`) on corrupt or extra-field wire strings.
  - `FORMAT_EXPANSION_TRUNCATION`: Enforces bounded TR/EN text expansion (`<= 3.0x`) across all `34` `StringKey` entries and blocks control-character (`\n`/`\r`/`\0`) or unresolved `{0}` placeholder leaks.
  - `CROSS_PLATFORM_UI_SYNC`: Verifies `MainActivity.kt` & `MainWindow.xaml.cs` system dark-mode inheritance vs explicit Light/Dark overrides.
- **Shared Fixtures & Artifacts**:
  - `tests/golden/ux-localization-theme-stress-v1.tsv` (16 golden traces `UXS-01`..`UXS-16`)
  - `android/app/src/main/kotlin/com/embasic/escanner/android/UiLocalizationThemeStressContract.kt`
  - `android/app/src/test/kotlin/com/embasic/escanner/android/UiLocalizationThemeStressContractTest.kt`
  - `windows/Embasic.EScanner.Desktop/UiLocalizationThemeStressContract.cs`
  - `windows/Embasic.EScanner.RotationSelfTest/Program.cs`
  - `scripts/audit_ux_localization_theme_stress.py` & `tests/test_ux_localization_theme_stress.py`
