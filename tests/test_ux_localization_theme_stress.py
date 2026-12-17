import sys
import tempfile
import unittest
from pathlib import Path

sys.path.insert(0, str(Path(__file__).resolve().parents[1] / "scripts"))
import audit_ux_localization_theme_stress as mod

REPO_ROOT = Path(__file__).resolve().parents[1]


class UxLocalizationThemeStressTests(unittest.TestCase):
    def test_repo_ux_stress_parity_and_fail_closed_gate(self):
        res = mod.audit_repo(REPO_ROOT)
        self.assertEqual(res["status"], "SOFTWARE_UX_STRESS_VERIFIED_UI_QA_OPEN")
        self.assertEqual(res["traceCount"], 16)
        self.assertEqual(res["missingFiles"], [])
        self.assertEqual(res["mismatches"], [])
        self.assertEqual(res["liveStress"]["keyCount"], 34)
        self.assertTrue(res["liveStress"]["expansionRatioBounded"])
        self.assertEqual(res["liveStress"]["finalPrefAfter100"], "tr|light")
        self.assertFalse(res["releaseApproved"])

    def test_wcag_contrast_and_placeholder_leak_guards(self):
        bad_wcag = mod.evaluate_case(
            domain="WCAG_CONTRAST_GATE",
            platform="ANDROID",
            language="TR",
            theme_pref="LIGHT",
            system_dark=False,
            wire_input="tr|light",
            arg_value="100",
            contrast_override="LOW_SURFACE_2_1",
        )
        self.assertFalse(bad_wcag["admitted"])
        self.assertEqual(bad_wcag["verdict"], "REJECTED_WCAG_CONTRAST_BELOW_MIN")

        bad_ctrl = mod.evaluate_case(
            domain="FORMAT_EXPANSION_TRUNCATION",
            platform="WINDOWS",
            language="EN",
            theme_pref="DARK",
            system_dark=True,
            wire_input="en|dark",
            arg_value="BAD\\nPIN",
            contrast_override="OK",
        )
        self.assertFalse(bad_ctrl["admitted"])
        self.assertEqual(bad_ctrl["verdict"], "REJECTED_UNSAFE_FORMAT_CONTROL_CHAR")

    def test_missing_files_fail_closed(self):
        with tempfile.TemporaryDirectory() as td:
            res = mod.audit_repo(Path(td))
            self.assertEqual(res["status"], "BLOCKED")
            self.assertFalse(res["releaseApproved"])


if __name__ == "__main__":
    unittest.main()
