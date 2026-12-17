import sys
import tempfile
import unittest
from pathlib import Path

sys.path.insert(0, str(Path(__file__).resolve().parents[1] / "scripts"))
import audit_e2e_pipeline_and_gate_closure as mod

REPO_ROOT = Path(__file__).resolve().parents[1]


class EndToEndPipelineAndGateClosureTests(unittest.TestCase):
    def test_real_repo_passes_all_16_e2e_and_gate_closure_traces(self):
        res = mod.audit_repo(REPO_ROOT)
        self.assertEqual(res["status"], "SOFTWARE_E2E_VERIFIED_EXTERNAL_PILLARS_OPEN")
        self.assertEqual(res["traceCount"], 16)
        self.assertEqual(res["openHardGateCount"], 11)
        self.assertEqual(res["externalPillarsSatisfied"], 0)
        self.assertEqual(res["softwareCeilingPercent"], 75.0)
        self.assertFalse(res["releaseApproved"])

    def test_missing_any_external_pillar_never_reaches_review_candidate(self):
        for csv in ("NONE", "HW_10|COUNSEL|PROD_KEY", "SHA_PIN|COUNSEL|PROD_KEY", "HW_10|SHA_PIN|COUNSEL"):
            out = mod.evaluate_case("HARD_GATE_CLOSURE_GUARD", "ANDROID", 1, 1, "DOCUMENT", "TR", True, True, csv)
            self.assertFalse(out["candidateForReview"])
            self.assertFalse(out["liveRepoReleaseApproved"])

    def test_empty_repo_fails_closed(self):
        with tempfile.TemporaryDirectory() as td:
            res = mod.audit_repo(Path(td))
            self.assertEqual(res["status"], "BLOCKED")
            self.assertFalse(res["releaseApproved"])


if __name__ == "__main__":
    unittest.main()
