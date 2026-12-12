import os
from pathlib import Path
import shutil
import sys
import tempfile
import unittest

sys.path.insert(0, str(Path(__file__).resolve().parents[1] / "scripts"))
import audit_legal_provenance_closure as legal
import audit_android_dependency_graph as depgraph

REPO_ROOT = Path(__file__).resolve().parents[1]
GOLDEN_PATH = REPO_ROOT / "tests/golden/legal-provenance-ledger-v1.tsv"


class LegalProvenanceClosureTests(unittest.TestCase):
    def test_real_repo_third_party_sha256_and_notice_ledger(self):
        result = legal.audit_repo(REPO_ROOT)
        tp = result["thirdPartyTexts"]
        self.assertTrue(tp["thirdPartyIntact"])
        self.assertEqual(tp["pinnedCount"], 8)
        self.assertEqual(tp["verifiedCount"], 8)
        self.assertEqual(tp["unregisteredFiles"], [])

        notice = result["noticeLedger"]
        self.assertEqual(notice["resolvedRowCount"], len(depgraph.NOTICE_LABELS))
        parsed_purls = {row["purl"] for row in notice["rows"]}
        self.assertEqual(parsed_purls, set(depgraph.NOTICE_LABELS.keys()))

        self.assertEqual(result["status"], "OPEN_HARD_GATE")
        self.assertFalse(result["releaseApproved"])
        spdx = result["spdxPartialInventory"]
        self.assertEqual(spdx["spdxVersion"], "SPDX-2.3")
        self.assertEqual(spdx["dataLicense"], "CC0-1.0")
        self.assertFalse(spdx["legalSummary"]["sbomComplete"])
        self.assertTrue(all(pkg["licenseConcluded"] == "NOASSERTION" for pkg in spdx["packages"]))

    def test_golden_legal_provenance_traces(self):
        lines = GOLDEN_PATH.read_text(encoding="utf-8").splitlines()
        self.assertGreaterEqual(len(lines), 8)
        for line in lines[1:]:
            cols = line.split("\t")
            (
                case_id,
                resolved_s,
                missing_s,
                plugins_s,
                not_cached_s,
                no_direct_s,
                unreadable_s,
                win_ok_s,
                root_ok_s,
                tp_ok_s,
                exp_verdict,
                exp_spdx,
                exp_rel_s,
            ) = cols
            out = legal.evaluate_legal_provenance_closure(
                resolved_notice_count=int(resolved_s),
                missing_notice_count=int(missing_s),
                selected_plugin_modules=int(plugins_s),
                pom_not_cached=int(not_cached_s),
                pom_no_direct_license=int(no_direct_s),
                pom_unreadable=int(unreadable_s),
                win_build_tools_ok=(win_ok_s == "true"),
                root_license_ok=(root_ok_s == "true"),
                third_party_intact=(tp_ok_s == "true"),
            )
            self.assertEqual(out["verdict"], exp_verdict, msg=case_id)
            self.assertEqual(out["spdxConcluded"], exp_spdx, msg=case_id)
            self.assertEqual(out["releaseApproved"], (exp_rel_s == "true"), msg=case_id)

    def test_rejects_spoofed_notice_escalation_or_unregistered_third_party(self):
        with self.assertRaises(legal.LegalAuditError):
            legal.parse_notice_markdown_ledger(
                "# Third-party notices — REVIEW INCOMPLETE\nNOT a full SBOM\nLICENSE_GRANT_APPROVED\n"
            )

        with self.assertRaises(legal.LegalAuditError):
            legal.parse_notice_markdown_ledger(
                "# Third-party notices — REVIEW INCOMPLETE\nNOT a full SBOM\n"
                "| `pkg:maven/junit/junit@4.13.2` | test | EPL-1.0 |\n"
                "| `pkg:maven/junit/junit@4.13.2` | test | EPL-1.0 |\n"
            )

        with tempfile.TemporaryDirectory() as td:
            tmp_repo = Path(td)
            shutil.copytree(REPO_ROOT / "third_party", tmp_repo / "third_party")
            shutil.copy2(REPO_ROOT / "THIRD-PARTY-NOTICES.md", tmp_repo / "THIRD-PARTY-NOTICES.md")
            extra = tmp_repo / "third_party" / "rogue.txt"
            extra.write_text("unverified", encoding="utf-8")
            tp = legal.verify_retained_third_party_texts(tmp_repo)
            self.assertFalse(tp["thirdPartyIntact"])
            self.assertEqual(tp["unregisteredFiles"], ["third_party/rogue.txt"])


if __name__ == "__main__":
    unittest.main()
