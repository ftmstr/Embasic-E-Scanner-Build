from pathlib import Path
import sys
import unittest

sys.path.insert(0, str(Path(__file__).resolve().parents[1] / "scripts"))
import audit_release_sbom_ad_isolation_signing as rel3

REPO_ROOT = Path(__file__).resolve().parents[1]
GOLDEN_PATH = REPO_ROOT / "tests/golden/release-isolation-signing-v1.tsv"
KT_PATH = REPO_ROOT / "android/app/src/main/kotlin/com/embasic/escanner/android/ReleaseIsolationAndSigningContract.kt"
CS_PATH = REPO_ROOT / "windows/Embasic.EScanner.Desktop/ReleaseIsolationAndSigningContract.cs"


class ReleaseSbomAdIsolationSigningTests(unittest.TestCase):
    def test_real_repo_is_offline_isolated_but_unsigned_fail_closed(self):
        res = rel3.audit_repo(REPO_ROOT)
        scan = res["isolationScan"]
        self.assertTrue(scan["allowBackupFalseEnforced"])
        self.assertFalse(scan["internetPermissionInCoreManifest"])
        self.assertEqual(scan["adOrTelemetryTokensFound"], [])
        self.assertTrue(scan["coreOfflineIsolated"])

        self.assertEqual(res["status"], "OPEN_UNSIGNED_OR_PRE_RELEASE")
        self.assertFalse(res["sbomComplete"])
        self.assertFalse(res["signedArtifactsPresent"])
        self.assertFalse(res["releaseApproved"])

        sbom = res["cycloneDx15PartialSbom"]
        self.assertEqual(sbom["bomFormat"], "CycloneDX")
        self.assertEqual(sbom["specVersion"], "1.5")
        self.assertGreaterEqual(len(sbom["components"]), 20)
        purls = {c.get("purl") for c in sbom["components"] if c.get("purl")}
        self.assertIn("pkg:nuget/Microsoft.WindowsAppSDK@2.6.4", purls)
        self.assertIn("pkg:maven/junit/junit@4.13.2", purls)

    def test_golden_traces_match_contract(self):
        lines = [
            ln
            for ln in GOLDEN_PATH.read_text(encoding="utf-8").splitlines()
            if ln.strip() and not ln.startswith("#")
        ]
        self.assertEqual(len(lines), 8)
        for line in lines:
            cols = line.split("\t")
            self.assertEqual(len(cols), 17)
            actual = rel3.evaluate_ad_isolation_and_signed_release_gate(
                platform=cols[1],
                is_release_variant=(cols[2] == "true"),
                is_debuggable=(cols[3] == "true"),
                allow_backup=(cols[4] == "true"),
                ad_sdk_in_core_graph=(cols[5] == "true"),
                doc_payload_shared_with_ad_context=(cols[6] == "true"),
                telemetry_in_offline_core=(cols[7] == "true"),
                internet_permission_in_offline_core=(cols[8] == "true"),
                signature_scheme_v2v3_or_authenticode=(cols[9] == "true"),
                non_test_signing_certificate=(cols[10] == "true"),
                signing_cert_sha256=cols[11],
                publisher_matched=(cols[12] == "true"),
            )
            self.assertEqual(actual["isolatedOfflineCore"], (cols[13] == "true"), msg=cols[0])
            self.assertEqual(actual["signedPackageValid"], (cols[14] == "true"), msg=cols[0])
            self.assertEqual(actual["verdict"], cols[15], msg=cols[0])
            self.assertEqual(actual["releaseApproved"], (cols[16] == "true"), msg=cols[0])
            self.assertFalse(actual["releaseApproved"])

    def test_kotlin_and_csharp_tokens_parity(self):
        kt_txt = KT_PATH.read_text(encoding="utf-8")
        cs_txt = CS_PATH.read_text(encoding="utf-8")
        for token in rel3.FORBIDDEN_CORE_AD_TELEMETRY_TOKENS:
            self.assertIn(f'"{token}"', kt_txt)
            self.assertIn(f'"{token}"', cs_txt)
        self.assertIn("CycloneDX", kt_txt)
        self.assertIn("CycloneDX", cs_txt)


if __name__ == "__main__":
    unittest.main()
