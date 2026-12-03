from pathlib import Path
import sys
import unittest

sys.path.insert(0, str(Path(__file__).resolve().parents[1] / "scripts"))
import audit_storage_pdf_fault_injection as flt

REPO_ROOT = Path(__file__).resolve().parents[1]
GOLDEN_PATH = REPO_ROOT / "tests/golden/storage-pdf-fault-injection-v1.tsv"
KT_PATH = REPO_ROOT / "android/app/src/main/kotlin/com/embasic/escanner/android/StorageAndPdfFaultInjectionContract.kt"
CS_PATH = REPO_ROOT / "windows/Embasic.EScanner.Desktop/StorageAndPdfFaultInjectionContract.cs"


class StoragePdfFaultInjectionTests(unittest.TestCase):

    def test_real_repo_sources_and_1_20_100_500_1000p_milestones(self):
        res = flt.audit_repo(REPO_ROOT)
        self.assertEqual(res["missingSources"], [])
        self.assertEqual(res["sourcesWiredCount"], 7)
        self.assertTrue(res["allMilestonesWithinBudget"])
        self.assertEqual([m["pageCount"] for m in res["pageMilestones"]], [1, 20, 100, 500, 1000])
        self.assertFalse(res["physicalDeviceHardwareQaExecuted"])
        self.assertFalse(res["releaseApproved"])

    def test_golden_fault_injection_matrix_14_traces(self):
        lines = [
            ln
            for ln in GOLDEN_PATH.read_text(encoding="utf-8").splitlines()
            if ln.strip() and not ln.startswith("#")
        ]
        self.assertEqual(len(lines), 14)
        for line in lines:
            cols = line.split("\t")
            self.assertEqual(len(cols), 13)
            actual = flt.evaluate_fault_simulation(
                domain=cols[1],
                platform=cols[2],
                page_count=int(cols[3]),
                peak_heap_mb=int(cols[4]),
                heap_limit_mb=int(cols[5]),
                injected_fault=cols[6],
                stage_sha_matched=(cols[7] == "true"),
                orphan_swept=(cols[8] == "true"),
            )
            self.assertEqual(actual["verdict"], cols[9], msg=cols[0])
            self.assertEqual(actual["targetPreserved"], (cols[10] == "true"), msg=cols[0])
            self.assertEqual(actual["tokenRegrantBlocked"], (cols[11] == "true"), msg=cols[0])
            self.assertEqual(actual["releaseApproved"], (cols[12] == "true"), msg=cols[0])
            self.assertFalse(actual["releaseApproved"])

    def test_kotlin_and_csharp_fault_and_verdict_parity(self):
        kt_txt = KT_PATH.read_text(encoding="utf-8")
        cs_txt = CS_PATH.read_text(encoding="utf-8")
        for fault in (
            "STALE_CLOUD_READBACK",
            "ZERO_READ_SPIN_16",
            "OUTPUT_CLOSE_IO_ERROR",
            "STAGE_MUTATED_DURING_COPY",
            "SYMLINK_ESCAPE_DETECTED",
            "HOSTILE_ROOT_RENAME",
            "OWNER_PROCESS_KILLED",
            "REPARSE_OR_SYMLINK_ATTACK",
            "MEMORY_PRESSURE_OOM",
            "DISK_FULL_OR_CORRUPT_XREF",
        ):
            self.assertIn(fault, kt_txt)
            self.assertIn(fault, cs_txt)
        for verdict in (
            "COMMITTED_ATOMIC_REPLACE",
            "COMMITTED_JOURNAL_CLEAN",
            "COMMITTED_PDF_STREAM",
            "ROLLED_BACK_TARGET_PRESERVED",
            "POISONED_HOSTILE_RENAME",
            "RECOVERED_SAFE_FAIL_CLOSED",
            "REJECTED_UNSAFE_STAGE_OR_SYMLINK",
        ):
            self.assertIn(verdict, kt_txt)
            self.assertIn(verdict, cs_txt)


if __name__ == "__main__":
    unittest.main()
