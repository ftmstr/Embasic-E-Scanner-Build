import sys
import tempfile
import unittest
from pathlib import Path

sys.path.insert(0, str(Path(__file__).resolve().parents[1] / "scripts"))
import audit_imaging_quad_workspace_stress as mod

REPO_ROOT = Path(__file__).resolve().parents[1]


class ImagingQuadAndWorkspaceStressTests(unittest.TestCase):
    def test_repo_stress_parity_and_fail_closed_gate(self):
        result = mod.audit_repo(REPO_ROOT)
        self.assertEqual(result["status"], "SOFTWARE_STRESS_VERIFIED_DEVICE_VISUAL_QA_OPEN")
        self.assertEqual(result["traceCount"], 15)
        self.assertEqual(result["missingFiles"], [])
        self.assertEqual(result["mismatches"], [])
        self.assertFalse(result["releaseApproved"])

    def test_quad_edge_cases_downsampling_and_history_depth_50(self):
        self.assertEqual(
            mod.classify_quad_failure(mod.parse_raw_quad("100,100;900,900;900,100;100,900")),
            "REJECT_NON_CONVEX_OR_BOWTIE_QUAD",
        )
        self.assertEqual(
            mod.classify_quad_failure(mod.parse_raw_quad("100,100;250,100;250,250;100,250")),
            "REJECT_TINY_QUAD_BELOW_5PCT",
        )
        self.assertEqual(
            mod.classify_quad_failure(mod.parse_raw_quad("0,0;1005,0;1000,1000;0,1000")),
            "REJECT_OUT_OF_BOUNDS_QUAD",
        )
        out_w, out_h, factor = mod.measure_crop_output(8000, 6000, [0, 0, 1000, 0, 1000, 1000, 0, 1000])
        self.assertLess(factor, 1.0)
        self.assertLessEqual(out_w, 6000)
        self.assertLessEqual(out_h, 6000)
        self.assertLessEqual(out_w * out_h, 12_000_000)

        sim = mod.simulate_live_history_stress(20, 65)
        self.assertEqual(sim["maxObservedUndoDepth"], 50)
        self.assertEqual(sim["undoStepsExecuted"], 50)
        self.assertEqual(sim["redoStepsExecuted"], 50)
        self.assertTrue(sim["allPagesIntactAfterRoundtrip"])

    def test_missing_files_fail_closed(self):
        with tempfile.TemporaryDirectory() as td:
            res = mod.audit_repo(Path(td))
            self.assertEqual(res["status"], "BLOCKED")
            self.assertFalse(res["releaseApproved"])
            self.assertGreater(len(res["missingFiles"]), 0)


if __name__ == "__main__":
    unittest.main()
