#!/usr/bin/env python3
"""Deterministic legal provenance, NOTICE ledger, 42 POM queue & SPDX-2.3 readiness audit.

Fail-closed by design: supplier POM labels, upstream LICENSE/NOTICE byte parity,
or partial SPDX-2.3 inventories NEVER grant legal clearance or commercial release.
"""
from __future__ import annotations

import argparse
import hashlib
import json
from pathlib import Path
import re
import sys

MAX_LEGAL_TEXT_BYTES = 1_048_576
PURL_RE = re.compile(r"pkg:maven/([A-Za-z0-9_.-]+)/([A-Za-z0-9_.-]+)@([A-Za-z0-9_.-]+)\Z")

PINNED_THIRD_PARTY_TEXTS = {
    "third_party/androidx-futures110-later-source/META-INF/NOTICE.txt": {
        "sha256": "bbc5cb91e1d3001b0ae4516809602e7698d3694afd6683b29effa8b80ec01de2",
        "purl": "pkg:maven/androidx.concurrent/concurrent-futures@1.1.0",
        "spdxHint": "Apache-2.0",
        "scopeNote": "Later 2026 source NOTICE snapshot; not 2020 release waiver",
    },
    "third_party/androidx-interpolator-source-snapshot/LICENSE.txt": {
        "sha256": "809fa1ed21450f59827d1e9aec720bbc4b687434fa22283c6cb5dd82a47ab9c0",
        "purl": "pkg:maven/androidx.interpolator/interpolator@1.0.0",
        "spdxHint": "Apache-2.0",
        "scopeNote": "Pre-deletion AndroidX root Apache-2.0 text; shared across AndroidX probes",
    },
    "third_party/gradle-wrapper/LICENSE": {
        "sha256": "9536d88ea948603d18e232a13f5958d67807cd80828036b082bff171d2cf0703",
        "purl": "pkg:generic/gradle-wrapper@8.14.6",
        "spdxHint": "Apache-2.0",
        "scopeNote": "Build-tool wrapper source license only; not linked app runtime",
    },
    "third_party/guava-listenablefuture100-v27-source/COPYING": {
        "sha256": "cfc7749b96f63bd31c3c42b5c471bf756814053e847c10f3eb003417bc523d30",
        "purl": "pkg:maven/com.google.guava/listenablefuture@1.0",
        "spdxHint": "Apache-2.0",
        "scopeNote": "Guava v27.0 COPYING text; redistribution sign-off open",
    },
    "third_party/jspecify-1.0.0/LICENSE": {
        "sha256": "cfc7749b96f63bd31c3c42b5c471bf756814053e847c10f3eb003417bc523d30",
        "purl": "pkg:maven/org.jspecify/jspecify@1.0.0",
        "spdxHint": "Apache-2.0",
        "scopeNote": "JSpecify 1.0.0 tagged LICENSE bytes; redistribution sign-off open",
    },
    "third_party/kotlinx-coroutines-core-jvm-1.8.1/LICENSE.txt": {
        "sha256": "b1febe6399dffb10d19d35e7663ab16300c93cb0476a94115df1cc0097a8ffd8",
        "purl": "pkg:maven/org.jetbrains.kotlinx/kotlinx-coroutines-core-jvm@1.8.1",
        "spdxHint": "Apache-2.0",
        "scopeNote": "Kotlinx Coroutines 1.8.1 tagged LICENSE bytes; shared with coroutines-android",
    },
    "third_party/kotlinx-serialization-core-jvm-1.7.3/LICENSE.txt": {
        "sha256": "c5accbbd8546e94c34aed24afe689a617627d18eed5a6c48277e48db57c23851",
        "purl": "pkg:maven/org.jetbrains.kotlinx/kotlinx-serialization-core-jvm@1.7.3",
        "spdxHint": "Apache-2.0",
        "scopeNote": "Kotlinx Serialization 1.7.3 tagged LICENSE bytes",
    },
    "third_party/kotlinx-serialization-core-jvm-1.7.3/NOTICE.txt": {
        "sha256": "ec77bba5c852830abfdefcdefbf4a22577ff4df79ec323a898d5100ca1d6f8d6",
        "purl": "pkg:maven/org.jetbrains.kotlinx/kotlinx-serialization-core-jvm@1.7.3",
        "spdxHint": "Apache-2.0",
        "scopeNote": "Kotlinx Serialization 1.7.3 Apache-2.0 Section 4(d) NOTICE bytes",
    },
}

DISALLOWED_ESCALATION_MARKERS = (
    "LICENSE_GRANT_APPROVED",
    "COMMERCIAL_REDIST_CLEARED",
    "WAIVED_BY_PROVENANCE",
    "FULL_SBOM_COMPLETE",
)


class LegalAuditError(ValueError):
    pass


def _read_bounded_bytes(path: Path) -> bytes:
    if path.is_symlink() or not path.is_file():
        raise LegalAuditError(f"missing or symlinked legal file: {path}")
    size = path.stat().st_size
    if size <= 0 or size > MAX_LEGAL_TEXT_BYTES:
        raise LegalAuditError(f"invalid legal file size ({size} bytes): {path}")
    return path.read_bytes()


def verify_retained_third_party_texts(repo: Path) -> dict:
    tp_root = repo / "third_party"
    if not tp_root.is_dir() or tp_root.is_symlink():
        raise LegalAuditError("missing or symlinked third_party directory")

    verified = []
    mismatches = []
    for rel_path, meta in sorted(PINNED_THIRD_PARTY_TEXTS.items()):
        target = repo / rel_path
        try:
            raw = _read_bounded_bytes(target)
            actual_sha = hashlib.sha256(raw).hexdigest()
            matched = actual_sha == meta["sha256"]
            if not matched:
                mismatches.append({"path": rel_path, "reason": "SHA256_MISMATCH", "actualSha256": actual_sha})
            verified.append({
                "path": rel_path,
                "purl": meta["purl"],
                "expectedSha256": meta["sha256"],
                "actualSha256": actual_sha,
                "bytes": len(raw),
                "matched": matched,
                "spdxHint": meta["spdxHint"],
            })
        except LegalAuditError as exc:
            mismatches.append({"path": rel_path, "reason": str(exc)})

    actual_files = sorted(
        p.relative_to(repo).as_posix()
        for p in tp_root.rglob("*")
        if p.is_file() or p.is_symlink()
    )
    unregistered = [p for p in actual_files if p not in PINNED_THIRD_PARTY_TEXTS]
    if unregistered:
        for p in unregistered:
            mismatches.append({"path": p, "reason": "UNREGISTERED_THIRD_PARTY_FILE"})

    return {
        "pinnedCount": len(PINNED_THIRD_PARTY_TEXTS),
        "verifiedCount": sum(1 for item in verified if item["matched"]),
        "unregisteredFiles": unregistered,
        "mismatches": mismatches,
        "thirdPartyIntact": len(mismatches) == 0 and len(verified) == len(PINNED_THIRD_PARTY_TEXTS),
        "items": verified,
    }


def parse_notice_markdown_ledger(notice_text: str) -> dict:
    if "REVIEW INCOMPLETE" not in notice_text or "NOT a full SBOM" not in notice_text:
        raise LegalAuditError("THIRD-PARTY-NOTICES.md missing fail-closed incomplete scope banner")
    upper = notice_text.upper()
    for marker in DISALLOWED_ESCALATION_MARKERS:
        if marker in upper:
            raise LegalAuditError(f"disallowed legal escalation marker in NOTICE: {marker}")

    rows = []
    seen_purls: set[str] = set()
    for line in notice_text.splitlines():
        if not line.startswith("|") or "`pkg:maven/" not in line:
            continue
        fields = [part.strip() for part in line.split("|")]
        if len(fields) != 5 or fields[0] or fields[-1]:
            raise LegalAuditError(f"malformed NOTICE markdown table row: {line}")
        raw_purl = fields[1]
        if not (raw_purl.startswith("`") and raw_purl.endswith("`")):
            raise LegalAuditError(f"NOTICE PURL must be backtick-quoted: {raw_purl}")
        purl = raw_purl[1:-1]
        if not PURL_RE.fullmatch(purl):
            raise LegalAuditError(f"invalid Maven PURL in NOTICE: {purl}")
        if purl in seen_purls:
            raise LegalAuditError(f"duplicate PURL row in NOTICE: {purl}")
        seen_purls.add(purl)
        rows.append({
            "purl": purl,
            "scope": fields[2],
            "supplierMetadata": fields[3],
            "licenseConcluded": "NOASSERTION",
        })

    if not rows:
        raise LegalAuditError("no resolved Maven PURL rows parsed from THIRD-PARTY-NOTICES.md")

    return {
        "resolvedRowCount": len(rows),
        "rows": rows,
        "incompleteBannerVerified": True,
    }


def evaluate_legal_provenance_closure(
    *,
    resolved_notice_count: int,
    missing_notice_count: int,
    selected_plugin_modules: int,
    pom_not_cached: int,
    pom_no_direct_license: int,
    pom_unreadable: int,
    win_build_tools_ok: bool,
    root_license_ok: bool,
    third_party_intact: bool,
) -> dict:
    ints = (
        resolved_notice_count,
        missing_notice_count,
        selected_plugin_modules,
        pom_not_cached,
        pom_no_direct_license,
        pom_unreadable,
    )
    if any(not isinstance(v, int) or isinstance(v, bool) or v < 0 for v in ints):
        return {
            "verdict": "REJECTED_INVALID_INPUT",
            "spdxConcluded": "NOASSERTION",
            "releaseApproved": False,
            "noticeClosure": "NOT_VERIFIED",
            "licenseClosure": "NOT_VERIFIED",
            "openPomGaps": -1,
        }

    if resolved_notice_count + missing_notice_count == 0:
        return {
            "verdict": "REJECTED_INVALID_INPUT",
            "spdxConcluded": "NOASSERTION",
            "releaseApproved": False,
            "noticeClosure": "NOT_VERIFIED",
            "licenseClosure": "NOT_VERIFIED",
            "openPomGaps": -1,
        }

    open_pom_gaps = pom_not_cached + pom_no_direct_license + pom_unreadable
    if open_pom_gaps > selected_plugin_modules:
        return {
            "verdict": "REJECTED_INVALID_INPUT",
            "spdxConcluded": "NOASSERTION",
            "releaseApproved": False,
            "noticeClosure": "NOT_VERIFIED",
            "licenseClosure": "NOT_VERIFIED",
            "openPomGaps": open_pom_gaps,
        }

    if not third_party_intact:
        return {
            "verdict": "REJECTED_TAMPERED_THIRD_PARTY",
            "spdxConcluded": "NOASSERTION",
            "releaseApproved": False,
            "noticeClosure": "NOT_VERIFIED",
            "licenseClosure": "NOT_VERIFIED",
            "openPomGaps": open_pom_gaps,
        }

    if missing_notice_count == 0 and open_pom_gaps == 0 and win_build_tools_ok and root_license_ok:
        # Even when all inventory gaps close, human legal counsel + signed artifacts keep releaseApproved=False here.
        return {
            "verdict": "CLOSED_PENDING_HUMAN_SIGNOFF",
            "spdxConcluded": "NOASSERTION",
            "releaseApproved": False,
            "noticeClosure": "INVENTORY_COMPLETE_PENDING_SIGNOFF",
            "licenseClosure": "INVENTORY_COMPLETE_PENDING_SIGNOFF",
            "openPomGaps": 0,
        }

    return {
        "verdict": "OPEN_HARD_GATE",
        "spdxConcluded": "NOASSERTION",
        "releaseApproved": False,
        "noticeClosure": "NOT_VERIFIED",
        "licenseClosure": "NOT_VERIFIED",
        "openPomGaps": open_pom_gaps,
    }


def build_spdx23_partial_document(notice_ledger: dict, third_party_audit: dict, closure_eval: dict) -> dict:
    packages = []
    for idx, row in enumerate(notice_ledger["rows"], start=1):
        packages.append({
            "SPDXID": f"SPDXRef-Maven-{idx}",
            "name": row["purl"],
            "versionInfo": row["purl"].rsplit("@", 1)[-1],
            "downloadLocation": "NOASSERTION",
            "filesAnalyzed": False,
            "licenseConcluded": closure_eval["spdxConcluded"],
            "licenseDeclared": "NOASSERTION",
            "comment": f"{row['scope']} | {row['supplierMetadata']}",
            "externalRefs": [
                {
                    "referenceCategory": "PACKAGE-MANAGER",
                    "referenceType": "purl",
                    "referenceLocator": row["purl"],
                }
            ],
        })

    for idx, item in enumerate(third_party_audit["items"], start=1):
        packages.append({
            "SPDXID": f"SPDXRef-RetainedLegalText-{idx}",
            "name": item["path"],
            "versionInfo": "retained-evidence",
            "downloadLocation": "NOASSERTION",
            "filesAnalyzed": False,
            "checksums": [{"algorithm": "SHA256", "checksumValue": item["actualSha256"]}],
            "licenseConcluded": "NOASSERTION",
            "licenseDeclared": "NOASSERTION",
            "comment": f"Retained upstream text for {item['purl']} ({item['spdxHint']} hint; NOT legal grant)",
        })

    return {
        "spdxVersion": "SPDX-2.3",
        "dataLicense": "CC0-1.0",
        "SPDXID": "SPDXRef-DOCUMENT",
        "name": "Embasic-E-Scanner-Partial-Provenance-Inventory",
        "documentNamespace": "https://embasic.local/spdx/partial-provenance-inventory-20261201",
        "creationInfo": {
            "created": "2026-12-01T00:00:00Z",
            "creators": ["Tool: Embasic-audit_legal_provenance_closure-1.0"],
            "comment": "Fail-closed provenance inventory only; NOT a full SBOM or release clearance",
        },
        "packages": packages,
        "legalSummary": {
            "verdict": closure_eval["verdict"],
            "releaseApproved": closure_eval["releaseApproved"],
            "noticeClosure": closure_eval["noticeClosure"],
            "licenseClosure": closure_eval["licenseClosure"],
            "sbomComplete": False,
        },
    }


def audit_repo(repo: Path) -> dict:
    tp = verify_retained_third_party_texts(repo)
    notice_path = repo / "THIRD-PARTY-NOTICES.md"
    if notice_path.is_symlink() or not notice_path.is_file():
        raise LegalAuditError("missing or symlinked THIRD-PARTY-NOTICES.md")
    notice = parse_notice_markdown_ledger(notice_path.read_text(encoding="utf-8"))

    # Baseline known open counts from live hosted CI (02e3fc98):
    # 85 unresolved Android NOTICE rows + 42 selected Gradle plugin POM gaps (12+30+0) + Windows BuildTools REDIST.
    closure = evaluate_legal_provenance_closure(
        resolved_notice_count=notice["resolvedRowCount"],
        missing_notice_count=85,
        selected_plugin_modules=147,
        pom_not_cached=12,
        pom_no_direct_license=30,
        pom_unreadable=0,
        win_build_tools_ok=False,
        root_license_ok=False,
        third_party_intact=tp["thirdPartyIntact"],
    )
    spdx = build_spdx23_partial_document(notice, tp, closure)
    return {
        "schemaVersion": 1,
        "status": closure["verdict"],
        "thirdPartyTexts": tp,
        "noticeLedger": notice,
        "closureEvaluation": closure,
        "spdxPartialInventory": spdx,
        "missingNoticeBaseline": 85,
        "openPomGapsBaseline": 42,
        "windowsBuildToolsRedist": "NOT_VERIFIED_SEPARATE_GATE",
        "releaseApproved": False,
    }


def main(argv: list[str] | None = None) -> int:
    parser = argparse.ArgumentParser(description="Audit legal provenance, NOTICE ledger, and SPDX-2.3 partial inventory.")
    parser.add_argument("--repo", default=".", help="Path to repository root")
    parser.add_argument("--output", help="Optional JSON output path")
    args = parser.parse_args(argv)

    result = audit_repo(Path(args.repo).resolve())
    payload = json.dumps(result, indent=2)
    if args.output:
        Path(args.output).write_text(payload + "\n", encoding="utf-8")
    else:
        print(payload)
    return 0 if result["thirdPartyTexts"]["thirdPartyIntact"] else 1


if __name__ == "__main__":
    sys.exit(main())
