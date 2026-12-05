import sys
import tempfile
import unittest
from pathlib import Path

sys.path.insert(0, str(Path(__file__).resolve().parents[1] / "scripts"))
import audit_product_readiness_matrix as m

REPO_ROOT = Path(__file__).resolve().parents[1]

class ProductReadinessMatrixTests(unittest.TestCase):
    def test_weights_sum_to_100(self):
        self.assertEqual(sum(w for _, _, w in m.TRACKS), 100)
        res = m.evaluate_repo(REPO_ROOT)
        self.assertEqual(res["totalWeight"], 100)

    def test_real_repo_stays_hard_no_go(self):
        res = m.evaluate_repo(REPO_ROOT)
        self.assertFalse(res["releaseApproved"])
        self.assertEqual(res["releaseDecision"], "RELEASE HARD NO-GO")
        self.assertGreater(res["openHardGateCount"], 0)
        self.assertLessEqual(res["overallCompletionPercent"], 75.0)
        self.assertGreater(res["overallCompletionPercent"], 10.0)

    def test_empty_repo_scores_zero_and_fails_closed(self):
        with tempfile.TemporaryDirectory() as td:
            res = m.evaluate_repo(Path(td))
            self.assertEqual(res["overallCompletionPercent"], 0.0)
            self.assertFalse(res["releaseApproved"])
            self.assertEqual(res["releaseDecision"], "RELEASE HARD NO-GO")

if __name__ == "__main__":
    unittest.main()
