from pathlib import Path
import sys
import unittest

sys.path.insert(0, str(Path(__file__).resolve().parents[1] / "scripts"))
import audit_physical_device_acceptance as rel2

REPO_ROOT = Path(__file__).resolve().parents[1]
GOLDEN_PATH = REPO_ROOT / "tests/golden/physical-device-acceptance-v1.tsv"
KT_PATH = REPO_ROOT / "android/app/src/main/kotlin/com/embasic/escanner/android/PhysicalDeviceAcceptanceContract.kt"
CS_PATH = REPO_ROOT / "windows/Embasic.EScanner.Desktop/PhysicalDeviceAcceptanceContract.cs"


class PhysicalDeviceAcceptanceTests(unittest.TestCase):

    def test_real_repo_has_all_10_code_targets_wired_but_zero_physical_runs_fail_closed(self):
        res = rel2.audit_repo(REPO_ROOT)
        self.assertTrue(res["harnessCodeTargetsWired"])
        self.assertEqual(res["wiredTargetCount"], 10)
        self.assertEqual(res["missingCodeTargets"], [])
        self.assertEqual(res["mandatoryProbeCount"], 10)
        self.assertEqual(res["acceptedProbeCount"], 0)
        self.assertFalse(res["physicalQaComplete"])
        self.assertEqual(res["status"], "OPEN_PHYSICAL_HARDWARE_QA_REQUIRED")
        self.assertEqual(len(res["missingProbes"]), 10)
        self.assertFalse(res["releaseApproved"])

    def test_golden_traces_match_contract(self):
        lines = [
            ln
            for ln in GOLDEN_PATH.read_text(encoding="utf-8").splitlines()
            if ln.strip() and not ln.startswith("#")
        ]
        self.assertEqual(len(lines), 12)
        for line in lines:
            cols = line.split("\t")
            self.assertEqual(len(cols), 13)
            actual = rel2.evaluate_probe(
                platform=cols[1],
                probe_id=cols[2],
                device_model_present=(cols[3] == "true"),
                os_build_present=(cols[4] == "true"),
                is_physical_hardware=(cols[5] == "true"),
                target_gate_id=cols[6],
                probe_passed=(cols[7] == "true"),
                evidence_sha256=cols[8],
                metric_value=int(cols[9]),
                metric_limit=int(cols[10]),
            )
            self.assertEqual(actual["verdict"], cols[11], msg=cols[0])
            self.assertEqual(actual["releaseApproved"], (cols[12] == "true"), msg=cols[0])
            self.assertFalse(actual["releaseApproved"])

    def test_complete_ten_probe_physical_suite_never_grants_release_alone(self):
        sha = "a" * 64
        full = [
            {
                "platform": spec["platform"],
                "probeId": spec["probeId"],
                "deviceModelPresent": True,
                "osBuildPresent": True,
                "isPhysicalHardware": True,
                "targetGateId": spec["targetGateId"],
                "probePassed": True,
                "evidenceSha256": sha,
                "metricValue": spec["defaultLimit"] // 2,
                "metricLimit": spec["defaultLimit"],
            }
            for spec in rel2.PROBE_SPECS
        ]
        ok_suite = rel2.evaluate_suite(full)
        self.assertEqual(ok_suite["acceptedProbeCount"], 10)
        self.assertTrue(ok_suite["physicalQaComplete"])
        self.assertEqual(ok_suite["missingProbes"], [])
        self.assertFalse(ok_suite["releaseApproved"])

        # Emulator trace in one slot must drop suite completeness to False
        emulator_full = list(full)
        emulator_full[0] = {**emulator_full[0], "isPhysicalHardware": False}
        bad_suite = rel2.evaluate_suite(emulator_full)
        self.assertEqual(bad_suite["acceptedProbeCount"], 9)
        self.assertFalse(bad_suite["physicalQaComplete"])
        self.assertEqual(bad_suite["missingProbes"], ["AND_CAMERAX_CAPTURE"])
        self.assertFalse(bad_suite["releaseApproved"])

    def test_kotlin_and_csharp_probe_and_verdict_parity(self):
        kt_txt = KT_PATH.read_text(encoding="utf-8")
        cs_txt = CS_PATH.read_text(encoding="utf-8")
        for spec in rel2.PROBE_SPECS:
            self.assertIn(spec["probeId"], kt_txt)
            self.assertIn(spec["probeId"], cs_txt)
        for verdict in (
            "ACCEPTED_PHYSICAL_PROBE",
            "OPEN_NOT_EXECUTED_IN_SANDBOX",
            "REJECTED_EMULATOR_OR_VIRTUAL",
            "REJECTED_INVALID_EVIDENCE_OR_BUDGET",
            "REJECTED_PROBE_FAILED",
        ):
            self.assertIn(verdict, kt_txt)
            self.assertIn(verdict, cs_txt)


if __name__ == "__main__":
    unittest.main()
