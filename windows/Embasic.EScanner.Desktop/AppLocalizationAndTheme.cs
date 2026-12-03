namespace Embasic.EScanner.Desktop;

internal enum AppLanguage
{
    Tr,
    En
}

internal enum EffectiveTheme
{
    Light,
    Dark
}

internal enum ThemePreference
{
    System,
    Light,
    Dark
}

internal sealed record ThemeColorTokens(
    EffectiveTheme Theme,
    uint BackgroundArgb,
    uint SurfaceArgb,
    uint SurfaceVariantArgb,
    uint PrimaryArgb,
    uint OnPrimaryArgb,
    uint OnSurfaceArgb,
    uint OutlineArgb,
    uint DangerArgb)
{
    internal static readonly ThemeColorTokens Light = new(
        EffectiveTheme.Light,
        0xFFF8FAFCu,
        0xFFFFFFFFu,
        0xFFE2E8F0u,
        0xFF0F766Eu,
        0xFFFFFFFFu,
        0xFF0F172Au,
        0xFFCBD5E1u,
        0xFFB91C1Cu);

    internal static readonly ThemeColorTokens Dark = new(
        EffectiveTheme.Dark,
        0xFF0B1120u,
        0xFF111827u,
        0xFF1E293Bu,
        0xFF2DD4BFu,
        0xFF042F2Eu,
        0xFFF8FAFCu,
        0xFF334155u,
        0xFFF87171u);

    internal static ThemeColorTokens ForEffectiveTheme(EffectiveTheme theme) =>
        theme == EffectiveTheme.Dark ? Dark : Light;

    internal static string ToHex(uint argb) => $"#{argb:X8}";
}

internal enum StringKey
{
    AppBrand,
    WorkspaceTitle,
    WorkspaceSubtitle,
    AddImages,
    SavePdf,
    EmptyWorkspace,
    PageCount,
    PageTitle,
    StatusLoading,
    StatusBusy,
    StatusPageDeleted,
    StatusOrderUpdated,
    Rotate90,
    ResetRotation,
    Crop4Corners,
    DeletePage,
    ExportJpeg,
    ExportPng,
    UndoAction,
    RedoAction,
    FilterOriginal,
    FilterDocument,
    FilterReceipt,
    FilterWhiteboard,
    EdgeQualityScore,
    PairQrTitle,
    TlsPinVerified,
    TlsPinRejected,
    LanguageLabel,
    ThemeLabel,
    ThemeModeCycle,
    ThemeSystem,
    ThemeLight,
    ThemeDark,
}

internal static class AppLocalizationContract
{
    private static readonly IReadOnlyDictionary<string, StringKey> WireLookup =
        new Dictionary<string, StringKey>(StringComparer.Ordinal)
        {
        ["app_brand"] = StringKey.AppBrand,
        ["workspace_title"] = StringKey.WorkspaceTitle,
        ["workspace_subtitle"] = StringKey.WorkspaceSubtitle,
        ["add_images"] = StringKey.AddImages,
        ["save_pdf"] = StringKey.SavePdf,
        ["empty_workspace"] = StringKey.EmptyWorkspace,
        ["page_count"] = StringKey.PageCount,
        ["page_title"] = StringKey.PageTitle,
        ["status_loading"] = StringKey.StatusLoading,
        ["status_busy"] = StringKey.StatusBusy,
        ["status_page_deleted"] = StringKey.StatusPageDeleted,
        ["status_order_updated"] = StringKey.StatusOrderUpdated,
        ["rotate_90"] = StringKey.Rotate90,
        ["reset_rotation"] = StringKey.ResetRotation,
        ["crop_4_corners"] = StringKey.Crop4Corners,
        ["delete_page"] = StringKey.DeletePage,
        ["export_jpeg"] = StringKey.ExportJpeg,
        ["export_png"] = StringKey.ExportPng,
        ["undo_action"] = StringKey.UndoAction,
        ["redo_action"] = StringKey.RedoAction,
        ["filter_original"] = StringKey.FilterOriginal,
        ["filter_document"] = StringKey.FilterDocument,
        ["filter_receipt"] = StringKey.FilterReceipt,
        ["filter_whiteboard"] = StringKey.FilterWhiteboard,
        ["edge_quality_score"] = StringKey.EdgeQualityScore,
        ["pair_qr_title"] = StringKey.PairQrTitle,
        ["tls_pin_verified"] = StringKey.TlsPinVerified,
        ["tls_pin_rejected"] = StringKey.TlsPinRejected,
        ["language_label"] = StringKey.LanguageLabel,
        ["theme_label"] = StringKey.ThemeLabel,
        ["theme_mode_cycle"] = StringKey.ThemeModeCycle,
        ["theme_system"] = StringKey.ThemeSystem,
        ["theme_light"] = StringKey.ThemeLight,
        ["theme_dark"] = StringKey.ThemeDark,
        };

    internal static string Code(this AppLanguage language) =>
        language == AppLanguage.En ? "en" : "tr";

    internal static AppLanguage Toggle(this AppLanguage language) =>
        language == AppLanguage.Tr ? AppLanguage.En : AppLanguage.Tr;

    internal static AppLanguage ParseLanguage(string? raw) =>
        string.Equals(raw?.Trim(), "en", StringComparison.OrdinalIgnoreCase)
            ? AppLanguage.En
            : AppLanguage.Tr;

    internal static string Code(this ThemePreference pref) => pref switch
    {
        ThemePreference.Light => "light",
        ThemePreference.Dark => "dark",
        _ => "system",
    };

    internal static ThemePreference Next(this ThemePreference pref) => pref switch
    {
        ThemePreference.System => ThemePreference.Light,
        ThemePreference.Light => ThemePreference.Dark,
        _ => ThemePreference.System,
    };

    internal static bool ResolveIsDark(this ThemePreference pref, bool systemIsDark) => pref switch
    {
        ThemePreference.System => systemIsDark,
        ThemePreference.Light => false,
        ThemePreference.Dark => true,
        _ => systemIsDark,
    };

    internal static EffectiveTheme Resolve(this ThemePreference pref, bool systemIsDark) =>
        pref.ResolveIsDark(systemIsDark) ? EffectiveTheme.Dark : EffectiveTheme.Light;

    internal static ThemePreference ParseTheme(string? raw)
    {
        string? norm = raw?.Trim().ToLowerInvariant();
        return norm switch
        {
            "light" => ThemePreference.Light,
            "dark" => ThemePreference.Dark,
            _ => ThemePreference.System,
        };
    }

    internal static bool TryParseWireKey(string wireKey, out StringKey key) =>
        WireLookup.TryGetValue(wireKey, out key);

    internal static IReadOnlyCollection<string> AllWireKeys => WireLookup.Keys;
}

internal static class AppStrings
{
    internal static string Get(StringKey key, AppLanguage language) =>
        language == AppLanguage.En ? GetEn(key) : GetTr(key);

    internal static string Format(StringKey key, AppLanguage language, params object[] args)
    {
        string result = Get(key, language);
        for (int i = 0; i < args.Length; i++)
            result = result.Replace("{" + i + "}", args[i]?.ToString() ?? string.Empty, StringComparison.Ordinal);
        return result;
    }

    internal static string ThemeDisplayName(ThemePreference preference, AppLanguage language) => preference switch
    {
        ThemePreference.Light => Get(StringKey.ThemeLight, language),
        ThemePreference.Dark => Get(StringKey.ThemeDark, language),
        _ => Get(StringKey.ThemeSystem, language),
    };

    private static string GetTr(StringKey key) => key switch
    {
            StringKey.AppBrand => "EMBASIC / E-SCANNER",
            StringKey.WorkspaceTitle => "Tarama çalışma alanı",
            StringKey.WorkspaceSubtitle => "Çevrimdışı · Yerel cihaz çalışma alanı",
            StringKey.AddImages => "Görseller ekle",
            StringKey.SavePdf => "PDF kaydet",
            StringKey.EmptyWorkspace => "Henüz sayfa yok. Görsel ekle ile PNG veya JPEG seçin.",
            StringKey.PageCount => "{0} sayfa",
            StringKey.PageTitle => "Sayfa {0}",
            StringKey.StatusLoading => "Yerel çalışma alanı yükleniyor…",
            StringKey.StatusBusy => "İşlem sürüyor…",
            StringKey.StatusPageDeleted => "Sayfa silindi.",
            StringKey.StatusOrderUpdated => "Sayfa sırası güncellendi.",
            StringKey.Rotate90 => "↻ 90°",
            StringKey.ResetRotation => "Sıfırla",
            StringKey.Crop4Corners => "4 köşe",
            StringKey.DeletePage => "Sil",
            StringKey.ExportJpeg => "JPG dışa aktar",
            StringKey.ExportPng => "PNG dışa aktar",
            StringKey.UndoAction => "Geri al",
            StringKey.RedoAction => "Yinele",
            StringKey.FilterOriginal => "Orijinal",
            StringKey.FilterDocument => "Belge",
            StringKey.FilterReceipt => "Fiş",
            StringKey.FilterWhiteboard => "Yazı Tahtası",
            StringKey.EdgeQualityScore => "Kalite skoru: {0}/100",
            StringKey.PairQrTitle => "QR ile cihaz eşleştir",
            StringKey.TlsPinVerified => "TLS sertifika pini doğrulandı ({0})",
            StringKey.TlsPinRejected => "TLS pin doğrulaması reddedildi: {0}",
            StringKey.LanguageLabel => "Dil",
            StringKey.ThemeLabel => "Tema",
            StringKey.ThemeModeCycle => "Tema: {0}",
            StringKey.ThemeSystem => "Sistem",
            StringKey.ThemeLight => "Açık",
            StringKey.ThemeDark => "Koyu",
        _ => throw new ArgumentOutOfRangeException(nameof(key), key, null),
    };

    private static string GetEn(StringKey key) => key switch
    {
            StringKey.AppBrand => "EMBASIC / E-SCANNER",
            StringKey.WorkspaceTitle => "Scan workspace",
            StringKey.WorkspaceSubtitle => "Offline · Local device workspace",
            StringKey.AddImages => "Add images",
            StringKey.SavePdf => "Save PDF",
            StringKey.EmptyWorkspace => "No pages yet. Choose PNG or JPEG via Add images.",
            StringKey.PageCount => "{0} pages",
            StringKey.PageTitle => "Page {0}",
            StringKey.StatusLoading => "Loading local workspace…",
            StringKey.StatusBusy => "Processing…",
            StringKey.StatusPageDeleted => "Page deleted.",
            StringKey.StatusOrderUpdated => "Page order updated.",
            StringKey.Rotate90 => "↻ 90°",
            StringKey.ResetRotation => "Reset",
            StringKey.Crop4Corners => "4 corners",
            StringKey.DeletePage => "Delete",
            StringKey.ExportJpeg => "Export JPG",
            StringKey.ExportPng => "Export PNG",
            StringKey.UndoAction => "Undo",
            StringKey.RedoAction => "Redo",
            StringKey.FilterOriginal => "Original",
            StringKey.FilterDocument => "Document",
            StringKey.FilterReceipt => "Receipt",
            StringKey.FilterWhiteboard => "Whiteboard",
            StringKey.EdgeQualityScore => "Quality score: {0}/100",
            StringKey.PairQrTitle => "Pair device via QR",
            StringKey.TlsPinVerified => "TLS certificate pin verified ({0})",
            StringKey.TlsPinRejected => "TLS pin verification rejected: {0}",
            StringKey.LanguageLabel => "Language",
            StringKey.ThemeLabel => "Theme",
            StringKey.ThemeModeCycle => "Theme: {0}",
            StringKey.ThemeSystem => "System",
            StringKey.ThemeLight => "Light",
            StringKey.ThemeDark => "Dark",
        _ => throw new ArgumentOutOfRangeException(nameof(key), key, null),
    };
}

internal sealed record UiPreferencesState(
    AppLanguage Language = AppLanguage.Tr,
    ThemePreference Theme = ThemePreference.System)
{
    internal string Encode() => $"{Language.Code()}|{Theme.Code()}";

    internal static UiPreferencesState Decode(string? raw)
    {
        if (string.IsNullOrWhiteSpace(raw)) return new UiPreferencesState();
        string[] parts = raw.Split('|');
        if (parts.Length != 2) return new UiPreferencesState();
        return new UiPreferencesState(
            AppLocalizationContract.ParseLanguage(parts[0]),
            AppLocalizationContract.ParseTheme(parts[1]));
    }
}
