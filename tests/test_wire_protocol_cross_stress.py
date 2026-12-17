import sys
import tempfile
import unittest
from pathlib import Path

sys.path.insert(0, str(Path(__file__).resolve().parents[1] / "scripts"))
import audit_wire_protocol_cross_stress as mod

REPO_ROOT = Path(__file__).resolve().parents[1]


class WireProtocolCrossStressTests(unittest.TestCase):
    def test_real_repo_passes_all_16_wire_and_receive_gate_traces(self):
        res = mod.audit_repo(REPO_ROOT)
        self.assertEqual(res["status"], "SOFTWARE_WIRE_STRESS_VERIFIED_PHYSICAL_QA_OPEN")
        self.assertEqual(res["traceCount"], 16)
        self.assertTrue(res["liveBenchmark"]["sequential1000Committed"])
        self.assertTrue(res["liveBenchmark"]["page1001Rejected"])
        self.assertTrue(res["liveBenchmark"]["partialRereadRecovered"])
        self.assertEqual(res["liveBenchmark"]["malformedFramesRejected"], 3)
        self.assertFalse(res["releaseApproved"])

    def test_non_ascii_and_trailing_bytes_rejected_fail_closed(self):
        self.assertIsNone(mod.parse_page_wire(b"{\xff}", mod.BASE_SESSION_ID, 4096))
        out = mod.evaluate_case("MALFORMED_WIRE_FRAME", "ANDROID", "OVERSIZE_OR_TRAILING_BYTES", "EXACT_BYTES", 1, 100)
        self.assertFalse(out["admitted"])
        self.assertEqual(out["verdict"], "REJECTED_MALFORMED_WIRE_FRAME")
        self.assertFalse(out["releaseApproved"])

    def test_empty_repo_fails_closed(self):
        with tempfile.TemporaryDirectory() as td:
            res = mod.audit_repo(Path(td))
            self.assertEqual(res["status"], "BLOCKED")
            self.assertFalse(res["releaseApproved"])


if __name__ == "__main__":
    unittest.main()
