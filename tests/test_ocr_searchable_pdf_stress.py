import sys
import tempfile
import unittest
from pathlib import Path

sys.path.insert(0, str(Path(__file__).resolve().parents[1] / "scripts"))
import audit_ocr_searchable_pdf_stress as mod

REPO_ROOT = Path(__file__).resolve().parents[1]


class OcrAndSearchablePdfStressTests(unittest.TestCase):
    def test_repo_stress_parity_and_fail_closed_gate(self):
        res = mod.audit_repo(REPO_ROOT)
        self.assertEqual(res["status"], "SOFTWARE_OCR_PDF_STRESS_VERIFIED_DEVICE_BENCHMARK_OPEN")
        self.assertEqual(res["traceCount"], 15)
        self.assertEqual(res["missingFiles"], [])
        self.assertEqual(res["mismatches"], [])
        self.assertFalse(res["releaseApproved"])

    def test_winansi_turkish_folding_thresholds_and_1000p_slope(self):
        folded = mod.fold_to_pdf_ascii_literal(r"Şirket (İzmir) \ ĞÜÖÇ ₺")
        self.assertEqual(folded, r"Sirket \(Izmir\) \\ GUOC ?")
        bench = mod.simulate_1000p_streaming_leak_check()
        self.assertEqual(bench["pagesStreamed"], 1000)
        self.assertEqual(bench["totalWordsEmitted"], 6000)
        self.assertEqual(bench["workingSetSlopeBytesPerPage"], 1024)
        self.assertTrue(bench["peakMemoryUnder128Mb"])

    def test_missing_files_fail_closed(self):
        with tempfile.TemporaryDirectory() as td:
            res = mod.audit_repo(Path(td))
            self.assertEqual(res["status"], "BLOCKED")
            self.assertFalse(res["releaseApproved"])


if __name__ == "__main__":
    unittest.main()
