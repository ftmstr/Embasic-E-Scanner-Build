import sys
import tempfile
import unittest
from pathlib import Path

sys.path.insert(0, str(Path(__file__).resolve().parents[1] / "scripts"))
import audit_legal_handoff_and_signing_precheck as mod

REPO_ROOT = Path(__file__).resolve().parents[1]


class LegalHandoffAndSigningPrecheckTests(unittest.TestCase):
    def test_real_repo_passes_all_16_handoff_and_signing_precheck_traces(self):
        res = mod.audit_repo(REPO_ROOT)
        self.assertEqual(res["status"], "SOFTWARE_LEGAL_HANDOFF_PRECHECK_VERIFIED_COUNSEL_SIGNING_OPEN")
        self.assertEqual(res["traceCount"], 16)
        live = res["liveRepoState"]
        self.assertFalse(live["rootLicensePresent"])
        self.assertTrue(live["thirdPartyNoticesPresent"])
        self.assertTrue(live["manifestOfflineIsolated"])
        self.assertFalse(live["hashPinsVerified"])
        self.assertEqual(live["noticeDebtCount"], 85)
        self.assertEqual(live["pomDebtCount"], 42)
        self.assertFalse(res["releaseApproved"])

    def test_placeholder_license_and_buildtools_conflation_reject_fail_closed(self):
        r1 = mod.evaluate_case("ROOT_LICENSE_AND_NOTICE_PREFLIGHT", "WINDOWS", "ROOT_LICENSE_PLACEHOLDER_TODO", "NOTICE_85_POM_42_CLUSTERED", "KEYSTORE_ABSENT", True, False)
        self.assertFalse(r1["bundleComplete"])
        self.assertEqual(r1["verdict"], "REJECTED_PLACEHOLDER_OR_STUB_LICENSE")
        r2 = mod.evaluate_case("POM_REDIST_COUNSEL_HANDOFF", "WINDOWS", "ROOT_LICENSE_VALID_UTF8", "MS_BUILDTOOLS_REDIST_MERGED_ILLICITLY", "KEYSTORE_ABSENT", True, True)
        self.assertFalse(r2["bundleComplete"])
        self.assertEqual(r2["verdict"], "REJECTED_BUILDTOOLS_REDIST_CONFLATION")

    def test_empty_repo_fails_closed(self):
        with tempfile.TemporaryDirectory() as td:
            res = mod.audit_repo(Path(td))
            self.assertEqual(res["status"], "BLOCKED")
            self.assertFalse(res["releaseApproved"])


if __name__ == "__main__":
    unittest.main()
