import sys
import tempfile
import unittest
from pathlib import Path

sys.path.insert(0, str(Path(__file__).resolve().parents[1] / "scripts"))
import audit_lan_qr_tls_replay_rotation as mod

REPO_ROOT = Path(__file__).resolve().parents[1]


class LanQrTlsReplayAndRotationTests(unittest.TestCase):
    def test_repo_replay_and_rotation_parity_stays_fail_closed(self):
        res = mod.audit_repo(REPO_ROOT)
        self.assertEqual(res["status"], "SOFTWARE_SECURITY_STRESS_VERIFIED_LAN_HARDWARE_QA_OPEN")
        self.assertEqual(res["traceCount"], 15)
        self.assertEqual(res["missingFiles"], [])
        self.assertEqual(res["mismatches"], [])
        self.assertFalse(res["releaseApproved"])

    def test_16_thread_race_mitm_and_cert_rotation_boundaries(self):
        race = mod.evaluate_scenario(
            domain="CONCURRENT_SESSION_RACE",
            platform="ANDROID",
            worker_threads=16,
            now_offset_millis=2_000,
            mitm_before_peer=False,
            replay_after_success=False,
            reregister_used_nonce=False,
            cert_rotation_mode="NONE",
            san_match_mode="EXACT_HOST",
            cert_validity_ok=True,
        )
        self.assertTrue(race["accepted"])
        self.assertEqual(race["winnersObserved"], 1)
        self.assertFalse(race["releaseApproved"])

        rotated = mod.evaluate_scenario(
            domain="CERT_ROTATION_PINNING",
            platform="WINDOWS",
            worker_threads=1,
            now_offset_millis=2_000,
            mitm_before_peer=False,
            replay_after_success=False,
            reregister_used_nonce=False,
            cert_rotation_mode="ROTATE_NEW_KEY_SPKI",
            san_match_mode="EXACT_HOST",
            cert_validity_ok=True,
        )
        self.assertFalse(rotated["accepted"])
        self.assertFalse(rotated["nonceBurned"])
        self.assertEqual(rotated["verdict"], "REJECTED_UNPINNED_KEY_ROTATION")

    def test_missing_files_fail_closed(self):
        with tempfile.TemporaryDirectory() as td:
            res = mod.audit_repo(Path(td))
            self.assertEqual(res["status"], "BLOCKED")
            self.assertFalse(res["releaseApproved"])


if __name__ == "__main__":
    unittest.main()
