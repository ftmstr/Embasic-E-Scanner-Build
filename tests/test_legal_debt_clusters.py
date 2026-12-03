from pathlib import Path
import sys
import unittest

sys.path.insert(0, str(Path(__file__).resolve().parents[1] / "scripts"))
import audit_legal_debt_clusters as debt

REPO_ROOT = Path(__file__).resolve().parents[1]
GOLDEN_PATH = REPO_ROOT / "tests/golden/legal-debt-triage-v1.tsv"


class LegalDebtClusterTests(unittest.TestCase):

    def test_real_repo_clusters_sum_to_85_42_16_and_all_23_auditors_exist(self):
        res = debt.audit_repo(REPO_ROOT)
        self.assertEqual(res["missingAuditors"], [])
        self.assertEqual(res["auditorsVerifiedCount"], len(debt.ALL_CLUSTER_AUDITORS))
        self.assertEqual(res["noticeDebtOpenTotal"], 85)
        self.assertEqual(res["pomDebtOpenTotal"], 42)
        self.assertEqual(res["windowsNugetPackagesTotal"], 16)
        self.assertEqual(res["windowsBuildToolsGate"], "NOT_VERIFIED_SEPARATE_GATE")
        self.assertEqual(res["triageEvaluation"]["verdict"], "OPEN_LEGAL_DEBT_QUEUE")
        self.assertEqual(res["triageEvaluation"]["totalOpenDebtItems"], 128)
        self.assertFalse(res["releaseApproved"])

    def test_golden_triage_transitions_and_tamper_rejection(self):
        lines = [
            ln
            for ln in GOLDEN_PATH.read_text(encoding="utf-8").splitlines()
            if ln.strip() and not ln.startswith("#")
        ]
        self.assertEqual(len(lines), 10)
        for line in lines:
            cols = line.split("\t")
            self.assertEqual(len(cols), 17)
            actual = debt.evaluate_debt_triage_closure(
                notice_c1=int(cols[1]),
                notice_c2=int(cols[2]),
                notice_c3=int(cols[3]),
                notice_c4=int(cols[4]),
                declared_notice_open=int(cols[5]),
                pom_c1=int(cols[6]),
                pom_c2=int(cols[7]),
                pom_c3=int(cols[8]),
                declared_pom_open=int(cols[9]),
                win_build_tools_open=int(cols[10]),
                win_build_tools_ok=(cols[11] == "true"),
                root_license_ok=(cols[12] == "true"),
                hosted_annotation_pinned=(cols[13] == "true"),
                all_scripts_present=(cols[14] == "true"),
            )
            self.assertEqual(actual["verdict"], cols[15], msg=cols[0])
            self.assertEqual(actual["releaseApproved"], (cols[16] == "true"), msg=cols[0])
            self.assertFalse(actual["releaseApproved"])


if __name__ == "__main__":
    unittest.main()
