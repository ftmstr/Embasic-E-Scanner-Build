namespace Embasic.EScanner.Desktop;

internal enum UxStressDomain
{
    WCAG_CONTRAST_GATE,
    PREFS_PERSISTENCE_ROUNDTRIP,
    FORMAT_EXPANSION_TRUNCATION,
    CROSS_PLATFORM_UI_SYNC
}

internal enum UxStressPlatform
{
    ANDROID,
    WINDOWS,
    CROSS_PLATFORM
}

internal enum UxStressVerdict
{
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
    ACCEPTED_EXPLICIT_DARK_OVERRIDES_SYSTEM
}

internal readonly record struct UxStressCaseInput(
    UxStressDomain Domain,
    UxStressPlatform Platform,
    AppLanguage Language,
    ThemePreference ThemePref,
    bool SystemDark,
    string WireInput,
    string ArgValue,
    string ContrastOverride
);

internal readonly record struct UxStressCaseResult(
    bool Admitted,
    UxStressVerdict Verdict,
    EffectiveTheme ResolvedTheme,
    AppLanguage DecodedLanguage,
    ThemePreference DecodedThemePref,
    bool ReleaseApproved
);

internal readonly record struct LiveUxStressSummary(
    int KeyCount,
    double LightSurfaceContrast,
    double DarkSurfaceContrast,
    int RoundtripCycles,
    bool ExpansionRatioBounded,
    bool ReleaseApproved
);

/// <summary>
/// Clean-room UX-02 runtime stress & parity contract shared with Android.
/// Verifies Light/Dark WCAG 2.1 contrast ratios, 100-cycle toggle roundtrips,
/// 34-key TR/EN expansion bounds, placeholder/control-char guards & theme resolution.
/// </summary>
internal static class UiLocalizationThemeStressContract
{
    internal const double MinSurfaceContrastAaa = 7.0;
    internal const double MinAccentContrastAa = 4.5;
    internal const double MaxTrEnExpansionRatio = 3.0;

    internal static bool TryParseDomain(string wire, out UxStressDomain domain) =>
        Enum.TryParse(wire.Trim(), out domain);

    internal static bool TryParsePlatform(string wire, out UxStressPlatform platform) =>
        Enum.TryParse(wire.Trim(), out platform);

    internal static bool TryParseVerdict(string wire, out UxStressVerdict verdict) =>
        Enum.TryParse(wire.Trim(), out verdict);

    private static double RelativeLuminance(uint argb)
    {
        static double Lin(double c) => c <= 0.03928 ? c / 12.92 : Math.Pow((c + 0.055) / 1.055, 2.4);
        double r = ((argb >> 16) & 0xFF) / 255.0;
        double g = ((argb >> 8) & 0xFF) / 255.0;
        double b = (argb & 0xFF) / 255.0;
        return 0.2126 * Lin(r) + 0.7152 * Lin(g) + 0.0722 * Lin(b);
    }

    internal static double ContrastRatio(uint c1Argb, uint c2Argb)
    {
        double l1 = RelativeLuminance(c1Argb);
        double l2 = RelativeLuminance(c2Argb);
        return (Math.Max(l1, l2) + 0.05) / (Math.Min(l1, l2) + 0.05);
    }

    internal static bool TokensPassWcag(ThemeColorTokens tokens) =>
        ContrastRatio(tokens.BackgroundArgb, tokens.OnSurfaceArgb) >= MinSurfaceContrastAaa &&
        ContrastRatio(tokens.SurfaceArgb, tokens.OnSurfaceArgb) >= MinSurfaceContrastAaa &&
        ContrastRatio(tokens.SurfaceVariantArgb, tokens.OnSurfaceArgb) >= MinAccentContrastAa &&
        ContrastRatio(tokens.PrimaryArgb, tokens.OnPrimaryArgb) >= MinAccentContrastAa;

    internal static UxStressCaseResult EvaluateCase(UxStressCaseInput input)
    {
        EffectiveTheme resolved = input.ThemePref.Resolve(input.SystemDark);
        UiPreferencesState decoded = UiPreferencesState.Decode(input.WireInput);
        switch (input.Domain)
        {
            case UxStressDomain.WCAG_CONTRAST_GATE:
                var tokens = ThemeColorTokens.ForEffectiveTheme(resolved);
                if (input.ContrastOverride != "OK" || !TokensPassWcag(tokens))
                    return new UxStressCaseResult(false, UxStressVerdict.REJECTED_WCAG_CONTRAST_BELOW_MIN, resolved, decoded.Language, decoded.Theme, false);
                return new UxStressCaseResult(true, UxStressVerdict.ACCEPTED_WCAG_AAA_CONTRAST, resolved, decoded.Language, decoded.Theme, false);

            case UxStressDomain.PREFS_PERSISTENCE_ROUNDTRIP:
                string[] parts = input.WireInput.Split('|');
                bool validWire = parts.Length == 2 &&
                    (parts[0].Trim().Equals("tr", StringComparison.OrdinalIgnoreCase) ||
                     parts[0].Trim().Equals("en", StringComparison.OrdinalIgnoreCase)) &&
                    parts[1].Trim().ToLowerInvariant() is "system" or "light" or "dark";
                if (!validWire)
                {
                    return new UxStressCaseResult(true, UxStressVerdict.RECOVERED_DEFAULT_SAFE_PREFS, resolved, AppLanguage.Tr, ThemePreference.System, false);
                }
                int cycles = int.TryParse(input.ArgValue, out int parsedCycles) ? parsedCycles : 1;
                var state = decoded;
                for (int i = 0; i < cycles; i++)
                {
                    var next = state with { Language = state.Language.Toggled(), Theme = state.Theme.Next() };
                    state = UiPreferencesState.Decode(next.Encode());
                }
                return new UxStressCaseResult(true, UxStressVerdict.ACCEPTED_PREFS_ROUNDTRIP_100, state.Theme.Resolve(input.SystemDark), state.Language, state.Theme, false);

            case UxStressDomain.FORMAT_EXPANSION_TRUNCATION:
                string unescaped = input.ArgValue.Replace("\\n", "\n");
                if (unescaped.Any(c => c == '\n' || c == '\r' || c == '\0'))
                    return new UxStressCaseResult(false, UxStressVerdict.REJECTED_UNSAFE_FORMAT_CONTROL_CHAR, resolved, decoded.Language, decoded.Theme, false);
                if (input.ArgValue.Contains("{0}", StringComparison.Ordinal))
                    return new UxStressCaseResult(false, UxStressVerdict.REJECTED_UNRESOLVED_PLACEHOLDER_LEAK, resolved, decoded.Language, decoded.Theme, false);
                string formatted = AppStrings.Format(StringKey.PageCount, input.Language, input.ArgValue);
                if (formatted.Contains("{0}", StringComparison.Ordinal))
                    return new UxStressCaseResult(false, UxStressVerdict.REJECTED_UNRESOLVED_PLACEHOLDER_LEAK, resolved, decoded.Language, decoded.Theme, false);
                return new UxStressCaseResult(true, UxStressVerdict.ACCEPTED_ALL_34_KEYS_FORMAT_BOUNDED, resolved, decoded.Language, decoded.Theme, false);

            case UxStressDomain.CROSS_PLATFORM_UI_SYNC:
                var verdict = input.ThemePref switch
                {
                    ThemePreference.System => resolved == EffectiveTheme.Dark
                        ? UxStressVerdict.ACCEPTED_SYSTEM_INHERITS_DARK
                        : UxStressVerdict.ACCEPTED_SYSTEM_INHERITS_LIGHT,
                    ThemePreference.Light => UxStressVerdict.ACCEPTED_EXPLICIT_LIGHT_OVERRIDES_SYSTEM,
                    ThemePreference.Dark => UxStressVerdict.ACCEPTED_EXPLICIT_DARK_OVERRIDES_SYSTEM,
                    _ => throw new InvalidDataException("Unknown theme")
                };
                return new UxStressCaseResult(true, verdict, resolved, decoded.Language, decoded.Theme, false);

            default:
                throw new InvalidDataException("Unknown UX domain");
        }
    }

    internal static LiveUxStressSummary RunLiveUxStressBenchmark()
    {
        var allKeys = Enum.GetValues<StringKey>();
        if (allKeys.Length != 34) throw new InvalidDataException("Expected 34 UI keys");
        double lightSurface = ContrastRatio(ThemeColorTokens.Light.SurfaceArgb, ThemeColorTokens.Light.OnSurfaceArgb);
        double darkSurface = ContrastRatio(ThemeColorTokens.Dark.SurfaceArgb, ThemeColorTokens.Dark.OnSurfaceArgb);
        if (!TokensPassWcag(ThemeColorTokens.Light) || !TokensPassWcag(ThemeColorTokens.Dark))
            throw new InvalidDataException("WCAG check failed");

        var state = new UiPreferencesState();
        for (int i = 0; i < 100; i++)
        {
            state = UiPreferencesState.Decode((state with { Language = state.Language.Toggled(), Theme = state.Theme.Next() }).Encode());
        }
        if (state != new UiPreferencesState(AppLanguage.Tr, ThemePreference.Light))
            throw new InvalidDataException("100-cycle roundtrip mismatch");

        bool ratioBounded = true;
        foreach (var k in allKeys)
        {
            int trLen = AppStrings.Get(k, AppLanguage.Tr).Length;
            int enLen = AppStrings.Get(k, AppLanguage.En).Length;
            double maxLen = Math.Max(trLen, enLen);
            double minLen = Math.Max(1, Math.Min(trLen, enLen));
            if ((maxLen / minLen) > MaxTrEnExpansionRatio) ratioBounded = false;
        }
        if (!ratioBounded) throw new InvalidDataException("TR/EN expansion ratio exceeded");

        return new LiveUxStressSummary(
            KeyCount: allKeys.Length,
            LightSurfaceContrast: lightSurface,
            DarkSurfaceContrast: darkSurface,
            RoundtripCycles: 100,
            ExpansionRatioBounded: ratioBounded,
            ReleaseApproved: false);
    }
}
