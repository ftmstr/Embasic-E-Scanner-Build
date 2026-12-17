import sys
import tempfile
import unittest
from pathlib import Path

sys.path.insert(0, str(Path(__file__).resolve().parents[1] / "scripts"))
import audit_capture_exif_export_parity as mod

REPO_ROOT = Path(__file__).resolve().parents[1]


class CrossPlatformCaptureExportParityTests(unittest.TestCase):
    def test_repo_parity_and_fail_closed_gate(self):
        res = mod.audit_repo(REPO_ROOT)
        self.assertEqual(res["status"], "SOFTWARE_CAPTURE_EXPORT_PARITY_VERIFIED_DEVICE_QA_OPEN")
        self.assertEqual(res["traceCount"], 16)
        self.assertEqual(res["missingFiles"], [])
        self.assertEqual(res["mismatches"], [])
        self.assertFalse(res["releaseApproved"])

    def test_all_eight_exif_tags_jpeg_matte_png_alpha_and_pdf_reopen(self):
        matrix = mod.run_live_parity_matrix()
        self.assertEqual(matrix["exifTagsVerified"], 8)
        self.assertTrue(matrix["originalShasPreserved"])
        self.assertTrue(matrix["pngAlphaPreserved"])
        self.assertTrue(matrix["jpegWhiteMatteMatched"])
        self.assertTrue(matrix["stagedPdfReopenAccepted"])
        self.assertTrue(matrix["corruptPdfReopenRejected"])

    def test_missing_files_fail_closed(self):
        with tempfile.TemporaryDirectory() as td:
            res = mod.audit_repo(Path(td))
            self.assertEqual(res["status"], "BLOCKED")
            self.assertFalse(res["releaseApproved"])


if __name__ == "__main__":
    unittest.main()
