import re
import unittest
from pathlib import Path

REPO_ROOT = Path(__file__).resolve().parents[1]
LOC_TSV = REPO_ROOT / "tests/golden/localization-v1.tsv"
THEME_TSV = REPO_ROOT / "tests/golden/theme-tokens-v1.tsv"
KT_FILE = REPO_ROOT / "android/app/src/main/kotlin/com/embasic/escanner/android/AppLocalizationAndTheme.kt"
CS_FILE = REPO_ROOT / "windows/Embasic.EScanner.Desktop/AppLocalizationAndTheme.cs"
MAIN_ACTIVITY = REPO_ROOT / "android/app/src/main/kotlin/com/embasic/escanner/android/MainActivity.kt"
MAIN_WINDOW_CS = REPO_ROOT / "windows/Embasic.EScanner.Desktop/MainWindow.xaml.cs"
MAIN_WINDOW_XAML = REPO_ROOT / "windows/Embasic.EScanner.Desktop/MainWindow.xaml"


def _relative_luminance(hex_argb: str) -> float:
    r = int(hex_argb[3:5], 16) / 255.0
    g = int(hex_argb[5:7], 16) / 255.0
    b = int(hex_argb[7:9], 16) / 255.0

    def lin(c: float) -> float:
        return c / 12.92 if c <= 0.03928 else ((c + 0.055) / 1.055) ** 2.4

    return 0.2126 * lin(r) + 0.7152 * lin(g) + 0.0722 * lin(b)


def _contrast_ratio(c1: str, c2: str) -> float:
    l1, l2 = _relative_luminance(c1), _relative_luminance(c2)
    hi, lo = max(l1, l2), min(l1, l2)
    return (hi + 0.05) / (lo + 0.05)


def _parse_localization_rows() -> list[tuple[str, str, str]]:
    rows = []
    for raw in LOC_TSV.read_text(encoding="utf-8").splitlines():
        if not raw.strip() or raw.lstrip().startswith("#"):
            continue
        cols = raw.split("\t")
        assert len(cols) == 3, f"Invalid column count in {raw}"
        rows.append((cols[0], cols[1], cols[2]))
    return rows


def _parse_theme_rows() -> dict[str, dict[str, str]]:
    headers = ["background", "surface", "surface_variant", "primary", "on_primary", "on_surface", "outline", "danger"]
    themes = {}
    for raw in THEME_TSV.read_text(encoding="utf-8").splitlines():
        if not raw.strip() or raw.lstrip().startswith("#"):
            continue
        cols = raw.split("\t")
        assert len(cols) == 9, f"Invalid theme row: {raw}"
        themes[cols[0]] = dict(zip(headers, cols[1:]))
    return themes


class LocalizationAndThemeParityTests(unittest.TestCase):
    def test_localization_golden_table_has_unique_keys_and_placeholder_parity(self):
        rows = _parse_localization_rows()
        self.assertGreaterEqual(len(rows), 30)
        seen = set()
        for key, tr_val, en_val in rows:
            self.assertRegex(key, r"^[a-z0-9_]+$")
            self.assertNotIn(key, seen)
            seen.add(key)
            self.assertTrue(tr_val.strip())
            self.assertTrue(en_val.strip())
            tr_ph = sorted(re.findall(r"\{\d+\}", tr_val))
            en_ph = sorted(re.findall(r"\{\d+\}", en_val))
            self.assertEqual(tr_ph, en_ph, f"Placeholder mismatch for {key}")

    def test_kotlin_and_csharp_match_localization_golden_table_100_percent(self):
        rows = _parse_localization_rows()
        kt_text = KT_FILE.read_text(encoding="utf-8")
        cs_text = CS_FILE.read_text(encoding="utf-8")

        kt_map = {}
        for m in re.finditer(r'\("([a-z0-9_]+)",\s*"((?:[^"\\]|\\.)*)",\s*"((?:[^"\\]|\\.)*)"\)', kt_text):
            kt_map[m.group(1)] = (m.group(2), m.group(3))

        cs_wire = dict(re.findall(r'\["([a-z0-9_]+)"\]\s*=\s*StringKey\.([A-Za-z0-9]+),', cs_text))
        cs_tr_block = re.search(r'GetTr\(StringKey key\).*?=>\s*key\s*switch\s*\{(.*?)\n\s*\};', cs_text, re.S)
        cs_en_block = re.search(r'GetEn\(StringKey key\).*?=>\s*key\s*switch\s*\{(.*?)\n\s*\};', cs_text, re.S)
        self.assertIsNotNone(cs_tr_block)
        self.assertIsNotNone(cs_en_block)

        cs_tr_map = dict(re.findall(r'StringKey\.([A-Za-z0-9]+)\s*=>\s*"((?:[^"\\]|\\.)*)"', cs_tr_block.group(1)))
        cs_en_map = dict(re.findall(r'StringKey\.([A-Za-z0-9]+)\s*=>\s*"((?:[^"\\]|\\.)*)"', cs_en_block.group(1)))

        self.assertEqual(len(kt_map), len(rows))
        self.assertEqual(len(cs_wire), len(rows))
        for key, tr_val, en_val in rows:
            self.assertEqual(kt_map.get(key), (tr_val, en_val), f"Kotlin mismatch on {key}")
            enum_name = cs_wire[key]
            self.assertEqual(cs_tr_map.get(enum_name), tr_val, f"C# TR mismatch on {key}")
            self.assertEqual(cs_en_map.get(enum_name), en_val, f"C# EN mismatch on {key}")

    def test_theme_tokens_wcag_contrast_and_kotlin_csharp_parity(self):
        themes = _parse_theme_rows()
        self.assertEqual(set(themes.keys()), {"LIGHT", "DARK"})
        kt_text = KT_FILE.read_text(encoding="utf-8")
        cs_text = CS_FILE.read_text(encoding="utf-8")

        for name, tokens in themes.items():
            for tok_name, hex_val in tokens.items():
                self.assertRegex(hex_val, r"^#FF[0-9A-F]{6}$", f"{name}.{tok_name}")
                lit = "0x" + hex_val[1:]
                self.assertIn(lit, kt_text, f"Missing {name}.{tok_name} ({lit}) in Kotlin")
                self.assertIn(lit + "u", cs_text, f"Missing {name}.{tok_name} ({lit}u) in C#")
            self.assertGreaterEqual(_contrast_ratio(tokens["background"], tokens["on_surface"]), 7.0)
            self.assertGreaterEqual(_contrast_ratio(tokens["surface"], tokens["on_surface"]), 7.0)
            self.assertGreaterEqual(_contrast_ratio(tokens["primary"], tokens["on_primary"]), 4.5)

    def test_android_and_windows_uis_wire_localization_and_theme_toggles(self):
        ma = MAIN_ACTIVITY.read_text(encoding="utf-8")
        mw_cs = MAIN_WINDOW_CS.read_text(encoding="utf-8")
        mw_xaml = MAIN_WINDOW_XAML.read_text(encoding="utf-8")

        for sym in ["UiPreferencesState", "AppStrings", "ThemeColorTokens", "isSystemInDarkTheme", "darkColorScheme", "lightColorScheme"]:
            self.assertIn(sym, ma, f"Missing {sym} in MainActivity.kt")

        for sym in ["UiPreferencesState", "AppStrings", "ThemeColorTokens", "RootGrid.RequestedTheme", "LanguageToggle_Click", "ThemeToggle_Click"]:
            self.assertIn(sym, mw_cs, f"Missing {sym} in MainWindow.xaml.cs")

        for sym in ['x:Name="RootGrid"', 'x:Name="LanguageToggleButton"', 'x:Name="ThemeToggleButton"']:
            self.assertIn(sym, mw_xaml, f"Missing {sym} in MainWindow.xaml")


if __name__ == "__main__":
    unittest.main()
