import json
import sys
import tempfile
import unittest
from pathlib import Path

sys.path.insert(0, str(Path(__file__).resolve().parents[1] / "scripts"))
import audit_physical_device_evidence_packager as mod

REPO_ROOT = Path(__file__).resolve().parents[1]


class PhysicalDeviceEvidencePackagerTests(unittest.TestCase):
    def test_real_repo_passes_all_16_packager_traces(self):
        res = mod.audit_repo(REPO_ROOT)
        self.assertEqual(res["status"], "SOFTWARE_PACKAGER_VERIFIED_PHYSICAL_QA_OPEN")
        self.assertEqual(res["traceCount"], 16)
        self.assertEqual(res["mandatoryProbeCount"], 10)
        self.assertEqual(res["probesExecutedInSandbox"], 0)
        self.assertFalse(res["releaseApproved"])

    def test_dry_run_template_is_strictly_non_approved_and_zero_probes(self):
        with tempfile.TemporaryDirectory() as td:
            out_path = Path(td) / "template.json"
            tpl = mod.build_dry_run_bundle_template("02e3fc98849c66f6c8fcc0d3960d0176028a69f4")
            out_path.write_text(json.dumps(tpl, indent=2), encoding="utf-8")
            loaded = json.loads(out_path.read_text(encoding="utf-8"))
            self.assertEqual(loaded["mandatoryProbeCount"], 10)
            self.assertEqual(loaded["probesExecuted"], 0)
            self.assertFalse(loaded["physicalHardwareExecuted"])
            self.assertFalse(loaded["bundleSealed"])
            self.assertFalse(loaded["releaseApproved"])

    def test_secret_token_in_failure_log_is_rejected_and_empty_repo_blocks(self):
        self.assertTrue(mod.contains_sensitive_secret_token("Authorization: Bearer topsecret"))
        self.assertFalse(mod.contains_sensitive_secret_token("AND_SAF_ATOMIC_REPLACE step=2 rc=0"))
        with tempfile.TemporaryDirectory() as td:
            res = mod.audit_repo(Path(td))
            self.assertEqual(res["status"], "BLOCKED")
            self.assertFalse(res["releaseApproved"])


if __name__ == "__main__":
    unittest.main()
