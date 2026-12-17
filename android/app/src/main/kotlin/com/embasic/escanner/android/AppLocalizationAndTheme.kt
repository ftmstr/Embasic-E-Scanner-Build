package com.embasic.escanner.android

/**
 * Clean-room zero-dependency TR/EN localization table, light/dark theme tokens,
 * and preference state shared identically with Windows WinUI 3 (`AppLocalizationAndTheme.cs`).
 */
enum class AppLanguage(val code: String, val displayName: String) {
    TR("tr", "TR"),
    EN("en", "EN");

    fun toggled(): AppLanguage = if (this == TR) EN else TR

    companion object {
        fun parse(raw: String?): AppLanguage {
            val normalized = raw?.trim()?.lowercase()
            return entries.firstOrNull { it.code == normalized } ?: TR
        }
    }
}

enum class EffectiveTheme {
    LIGHT,
    DARK
}

enum class ThemePreference(val code: String) {
    SYSTEM("system"),
    LIGHT("light"),
    DARK("dark");

    fun resolveIsDark(systemIsDark: Boolean): Boolean = when (this) {
        SYSTEM -> systemIsDark
        LIGHT -> false
        DARK -> true
    }

    fun resolve(systemIsDark: Boolean): EffectiveTheme =
        if (resolveIsDark(systemIsDark)) EffectiveTheme.DARK else EffectiveTheme.LIGHT

    fun next(): ThemePreference = when (this) {
        SYSTEM -> LIGHT
        LIGHT -> DARK
        DARK -> SYSTEM
    }

    companion object {
        fun parse(raw: String?): ThemePreference {
            val normalized = raw?.trim()?.lowercase()
            return entries.firstOrNull { it.code == normalized } ?: SYSTEM
        }
    }
}

data class ThemeColorTokens(
    val theme: EffectiveTheme,
    val backgroundArgb: Long,
    val surfaceArgb: Long,
    val surfaceVariantArgb: Long,
    val primaryArgb: Long,
    val onPrimaryArgb: Long,
    val onSurfaceArgb: Long,
    val outlineArgb: Long,
    val dangerArgb: Long
) {
    companion object {
        val LIGHT = ThemeColorTokens(
            theme = EffectiveTheme.LIGHT,
            backgroundArgb = 0xFFF8FAFC,
            surfaceArgb = 0xFFFFFFFF,
            surfaceVariantArgb = 0xFFE2E8F0,
            primaryArgb = 0xFF0F766E,
            onPrimaryArgb = 0xFFFFFFFF,
            onSurfaceArgb = 0xFF0F172A,
            outlineArgb = 0xFFCBD5E1,
            dangerArgb = 0xFFB91C1C
        )

        val DARK = ThemeColorTokens(
            theme = EffectiveTheme.DARK,
            backgroundArgb = 0xFF0B1120,
            surfaceArgb = 0xFF111827,
            surfaceVariantArgb = 0xFF1E293B,
            primaryArgb = 0xFF2DD4BF,
            onPrimaryArgb = 0xFF042F2E,
            onSurfaceArgb = 0xFFF8FAFC,
            outlineArgb = 0xFF334155,
            dangerArgb = 0xFFF87171
        )

        fun forEffectiveTheme(theme: EffectiveTheme): ThemeColorTokens =
            if (theme == EffectiveTheme.DARK) DARK else LIGHT
    }
}

enum class StringKey(
    val wireKey: String,
    val trText: String,
    val enText: String
) {
        APP_BRAND("app_brand", "EMBASIC / E-SCANNER", "EMBASIC / E-SCANNER"),
        WORKSPACE_TITLE("workspace_title", "Tarama çalışma alanı", "Scan workspace"),
        WORKSPACE_SUBTITLE("workspace_subtitle", "Çevrimdışı · Yerel cihaz çalışma alanı", "Offline · Local device workspace"),
        ADD_IMAGES("add_images", "Görseller ekle", "Add images"),
        SAVE_PDF("save_pdf", "PDF kaydet", "Save PDF"),
        EMPTY_WORKSPACE("empty_workspace", "Henüz sayfa yok. Görsel ekle ile PNG veya JPEG seçin.", "No pages yet. Choose PNG or JPEG via Add images."),
        PAGE_COUNT("page_count", "{0} sayfa", "{0} pages"),
        PAGE_TITLE("page_title", "Sayfa {0}", "Page {0}"),
        STATUS_LOADING("status_loading", "Yerel çalışma alanı yükleniyor…", "Loading local workspace…"),
        STATUS_BUSY("status_busy", "İşlem sürüyor…", "Processing…"),
        STATUS_PAGE_DELETED("status_page_deleted", "Sayfa silindi.", "Page deleted."),
        STATUS_ORDER_UPDATED("status_order_updated", "Sayfa sırası güncellendi.", "Page order updated."),
        ROTATE_90("rotate_90", "↻ 90°", "↻ 90°"),
        RESET_ROTATION("reset_rotation", "Sıfırla", "Reset"),
        CROP_4_CORNERS("crop_4_corners", "4 köşe", "4 corners"),
        DELETE_PAGE("delete_page", "Sil", "Delete"),
        EXPORT_JPEG("export_jpeg", "JPG dışa aktar", "Export JPG"),
        EXPORT_PNG("export_png", "PNG dışa aktar", "Export PNG"),
        UNDO_ACTION("undo_action", "Geri al", "Undo"),
        REDO_ACTION("redo_action", "Yinele", "Redo"),
        FILTER_ORIGINAL("filter_original", "Orijinal", "Original"),
        FILTER_DOCUMENT("filter_document", "Belge", "Document"),
        FILTER_RECEIPT("filter_receipt", "Fiş", "Receipt"),
        FILTER_WHITEBOARD("filter_whiteboard", "Yazı Tahtası", "Whiteboard"),
        EDGE_QUALITY_SCORE("edge_quality_score", "Kalite skoru: {0}/100", "Quality score: {0}/100"),
        PAIR_QR_TITLE("pair_qr_title", "QR ile cihaz eşleştir", "Pair device via QR"),
        TLS_PIN_VERIFIED("tls_pin_verified", "TLS sertifika pini doğrulandı ({0})", "TLS certificate pin verified ({0})"),
        TLS_PIN_REJECTED("tls_pin_rejected", "TLS pin doğrulaması reddedildi: {0}", "TLS pin verification rejected: {0}"),
        LANGUAGE_LABEL("language_label", "Dil", "Language"),
        THEME_LABEL("theme_label", "Tema", "Theme"),
        THEME_MODE_CYCLE("theme_mode_cycle", "Tema: {0}", "Theme: {0}"),
        THEME_SYSTEM("theme_system", "Sistem", "System"),
        THEME_LIGHT("theme_light", "Açık", "Light"),
        THEME_DARK("theme_dark", "Koyu", "Dark");

    companion object {
        fun fromWireKey(wireKey: String): StringKey? =
            entries.firstOrNull { it.wireKey == wireKey }
    }
}

object AppStrings {
    fun get(key: StringKey, language: AppLanguage): String = when (language) {
        AppLanguage.TR -> key.trText
        AppLanguage.EN -> key.enText
    }

    fun format(key: StringKey, language: AppLanguage, vararg args: Any): String {
        var result = get(key, language)
        for (i in args.indices) {
            result = result.replace("{$i}", args[i].toString())
        }
        return result
    }

    fun themeDisplayName(preference: ThemePreference, language: AppLanguage): String =
        when (preference) {
            ThemePreference.SYSTEM -> get(StringKey.THEME_SYSTEM, language)
            ThemePreference.LIGHT -> get(StringKey.THEME_LIGHT, language)
            ThemePreference.DARK -> get(StringKey.THEME_DARK, language)
        }

    fun allKeysComplete(): Boolean =
        StringKey.entries.all { it.trText.isNotBlank() && it.enText.isNotBlank() }
}

data class UiPreferencesState(
    val language: AppLanguage = AppLanguage.TR,
    val theme: ThemePreference = ThemePreference.SYSTEM
) {
    fun encode(): String = "${language.code}|${theme.code}"

    companion object {
        fun decode(raw: String?): UiPreferencesState {
            if (raw.isNullOrBlank()) return UiPreferencesState()
            val parts = raw.split('|')
            if (parts.size != 2) return UiPreferencesState()
            return UiPreferencesState(
                language = AppLanguage.parse(parts[0]),
                theme = ThemePreference.parse(parts[1])
            )
        }
    }
}
