import sys
import tempfile
import unittest
from pathlib import Path

sys.path.insert(0, str(Path(__file__).resolve().parents[1] / "scripts"))
import audit_release_closure_and_bundle_validator as mod

REPO_ROOT = Path(__file__).resolve().parents[1]


class ReleaseClosureAndBundleValidatorTests(unittest.TestCase):
    def test_repo_closure_bundle_validator_and_fail_closed_gate(self):
        res = mod.audit_repo(REPO_ROOT)
        self.assertEqual(res["status"], "RELEASE_CLOSURE_BUNDLE_VALIDATED_GATES_OPEN")
        self.assertEqual(res["traceCount"], 16)
        self.assertTrue(res["liveSummary"]["manifestIsolated"])
        self.assertEqual(res["liveSummary"]["noticeCount"], 85)
        self.assertEqual(res["liveSummary"]["pomCount"], 42)
        self.assertFalse(res["liveSummary"]["hashPinsVerified"])
        self.assertEqual(res["liveSummary"]["physicalRunsExecuted"], 0)
        self.assertFalse(res["releaseApproved"])

    def test_emulator_spoof_and_internet_leak_rejected_fail_closed(self):
        self.assertTrue(mod.is_emulator_or_spoof_fingerprint("sdk_gphone64_x86_64-ranchu"))
        self.assertTrue(mod.has_offline_privacy_leak("uses-permission android.permission.INTERNET"))
        self.assertFalse(mod.has_offline_privacy_leak('android:allowBackup="false"'))

    def test_missing_files_fail_closed(self):
        with tempfile.TemporaryDirectory() as td:
            res = mod.audit_repo(Path(td))
            self.assertEqual(res["status"], "BLOCKED")
            self.assertFalse(res["releaseApproved"])


if __name__ == "__main__":
    unittest.main()
