#!/usr/bin/env python3
"""Deterministic legal-debt clustering & closure triage for 85 NOTICE, 42 POM & Windows BuildTools (REL-01).

Fail-closed by design:
- Verifies that every referenced repo source-review (14 non-NOTICE scripts), exact-license
  (5 EDL/BSD/EPL scripts), and Windows NuGet BuildTools auditor exists on disk.
- Clusters the 85 unresolved Android runtime/test NOTICE items (1 + 13 + 47 + 24 = 85),
  42 selected Gradle plugin POM gaps (12 + 5 + 25 = 42), and 16 Windows NuGet restore
  packages (15 direct nuspec + 1 Microsoft.Windows.SDK.BuildTools 10.0.26100.4654).
- Never grants commercial redistribution or release approval (releaseApproved always False).
"""

from __future__ import annotations

import argparse
import json
from pathlib import Path
import sys

NOTICE_C1_SCRIPTS = [
    "scripts/audit_androidx_annotationjvm191_source_review.py",
]

NOTICE_C2_SCRIPTS = [
    "scripts/audit_androidx_activity182_source_review.py",
    "scripts/audit_androidx_activitycompose182_source_review.py",
    "scripts/audit_androidx_activityktx182_source_review.py",
    "scripts/audit_androidx_annotationexperimental141_source_review.py",
    "scripts/audit_androidx_corecommon220_source_review.py",
    "scripts/audit_androidx_coreruntime220_source_review.py",
    "scripts/audit_androidx_futures110_source_review.py",
    "scripts/audit_androidx_interpolator100_source_review.py",
    "scripts/audit_androidx_pooling100_source_review.py",
    "scripts/audit_androidx_startup111_source_review.py",
    "scripts/audit_androidx_tracing120_source_review.py",
    "scripts/audit_guava_listenablefuture100_source_review.py",
    "scripts/audit_jetbrains_annotations2300_source_review.py",
]

POM_C1_SCRIPTS = [
    "scripts/audit_missing_maven_pom_sources.py",
    "scripts/reconcile_gradle_pom_license_gaps.py",
]

POM_C2_SCRIPTS = [
    "scripts/audit_activation_api121_exact_license.py",
    "scripts/audit_fastinfoset1216_exact_license.py",
    "scripts/audit_istack308_exact_license.py",
    "scripts/audit_jaf120_exact_license.py",
    "scripts/audit_jaxbapi232_exact_license.py",
]

WINDOWS_SCRIPTS = [
    "scripts/audit_winapp_sdk_restore.py",
    "scripts/audit_windows_sdk_buildtools_nupkg.py",
]

ALL_CLUSTER_AUDITORS = sorted(set(
    NOTICE_C1_SCRIPTS + NOTICE_C2_SCRIPTS + POM_C1_SCRIPTS + POM_C2_SCRIPTS + WINDOWS_SCRIPTS
))

NOTICE_CLUSTERS = [
    {
        "clusterId": "NOTICE_C1_HOSTED_CI_SHA_PIN_PENDING",
        "count": 1,
        "priority": "P0",
        "description": "androidx.annotation:annotation-jvm@1.9.1 awaiting hosted CI artifact PUBLISHED_SHA256 pin",
        "auditors": NOTICE_C1_SCRIPTS,
        "nextAction": "Push TUR 036-049 patch, inspect android-annotationjvm191-source-evidence, then pin PUBLISHED_SHA256.",
    },
    {
        "clusterId": "NOTICE_C2_SOURCE_REVIEW_IN_REPO_OPEN_SIGNOFF",
        "count": 13,
        "priority": "P1",
        "description": "13 AndroidX/Guava/JetBrains modules with bounded source-review scripts in repo awaiting NOTICE ledger admission",
        "auditors": NOTICE_C2_SCRIPTS,
        "nextAction": "Verify hosted source-evidence SHA pins and admit verified NOTICE rows without dropping attribution notices.",
    },
    {
        "clusterId": "NOTICE_C3_COMPOSE_UI_LIFECYCLE_BOM",
        "count": 47,
        "priority": "P2",
        "description": "Compose UI / Foundation / Material3 / Lifecycle / SavedState runtime transitives under compose-bom:2025.08.00",
        "auditors": ["scripts/audit_android_dependency_graph.py"],
        "nextAction": "Capture resolved Android debug/release classpath and batch-audit Google Maven POM + Apache-2.0 LICENSE/NOTICE bytes.",
    },
    {
        "clusterId": "NOTICE_C4_KOTLIN_COLLECTION_OTHER_TRANSITIVES",
        "count": 24,
        "priority": "P2",
        "description": "Remaining Kotlin/AndroidX collection, coroutines/serialization companions & unit-test transitives",
        "auditors": ["scripts/audit_android_dependency_graph.py"],
        "nextAction": "Reconcile exact resolved coordinates against Maven Central/Google Maven source tags and NOTICE texts.",
    },
]

POM_CLUSTERS = [
    {
        "clusterId": "POM_C1_NOT_CACHED_BOUNDED_FETCH",
        "count": 12,
        "priority": "P0",
        "description": "12 POM_NOT_CACHED selected Gradle plugin child modules requiring allowlisted HTTPS fetch + SHA-256 verification",
        "auditors": POM_C1_SCRIPTS,
        "nextAction": "Run bounded remote POM research on hosted CI and reconcile SHA-256 digests without parent license inheritance.",
    },
    {
        "clusterId": "POM_C2_EXACT_EDL_BSD_FIVE_SCRIPTS",
        "count": 5,
        "priority": "P1",
        "description": "5 GlassFish/Jakarta JAXB/Activation/FastInfoset modules (EDL-1.0/EPL-1.0/BSD-3-Clause) with exact_license auditors in repo",
        "auditors": POM_C2_SCRIPTS,
        "nextAction": "Complete human legal boundary sign-off confirming build-classpath isolation vs APK exclusion.",
    },
    {
        "clusterId": "POM_C3_PARENT_INHERITANCE_FORBIDDEN_25",
        "count": 25,
        "priority": "P2",
        "description": "25 POM_WITHOUT_DIRECT_LICENSE_NAME child modules where automatic parent POM inheritance is blocked",
        "auditors": ["scripts/reconcile_gradle_pom_license_gaps.py"],
        "nextAction": "Inspect each child JAR META-INF/LICENSE + exact parent tag separately before legal clearance.",
    },
]

WINDOWS_CLUSTERS = [
    {
        "clusterId": "WIN_C1_DIRECT_NUSPEC_DECLARED_15",
        "count": 15,
        "priority": "P1",
        "description": "WindowsAppSDK 2.6.4 + 14 companion NuGet packages with direct <license> declarations",
        "auditors": ["scripts/audit_winapp_sdk_restore.py"],
        "nextAction": "Archive exact Microsoft/MIT/Apache license texts and verify runtime MSIX payload notices.",
    },
    {
        "clusterId": "WIN_C2_BUILDTOOLS_NO_DIRECT_NUSPEC_1",
        "count": 1,
        "priority": "P0",
        "description": "Microsoft.Windows.SDK.BuildTools 10.0.26100.4654 (NO_DIRECT_NUSPEC_LICENSE, aka.ms/WinSDKLicenseURL, dual SHA-512 checked)",
        "auditors": ["scripts/audit_windows_sdk_buildtools_nupkg.py"],
        "nextAction": "Verify exact REDIST.TXT terms and confirm zero unauthorized BuildTools binaries are bundled in Windows installer.",
    },
]


def evaluate_debt_triage_closure(
    *,
    notice_c1: int,
    notice_c2: int,
    notice_c3: int,
    notice_c4: int,
    declared_notice_open: int,
    pom_c1: int,
    pom_c2: int,
    pom_c3: int,
    declared_pom_open: int,
    win_build_tools_open: int,
    win_build_tools_ok: bool,
    root_license_ok: bool,
    hosted_annotation_pinned: bool,
    all_scripts_present: bool,
) -> dict:
    ints = (
        notice_c1,
        notice_c2,
        notice_c3,
        notice_c4,
        declared_notice_open,
        pom_c1,
        pom_c2,
        pom_c3,
        declared_pom_open,
        win_build_tools_open,
    )
    if any(not isinstance(v, int) or isinstance(v, bool) or v < 0 for v in ints):
        return {
            "verdict": "REJECTED_INCONSISTENT_DEBT_LEDGER",
            "totalOpenDebtItems": -1,
            "releaseApproved": False,
        }
    if not all_scripts_present:
        return {
            "verdict": "REJECTED_MISSING_PROVENANCE_AUDITOR",
            "totalOpenDebtItems": declared_notice_open + declared_pom_open + win_build_tools_open,
            "releaseApproved": False,
        }
    notice_sum = notice_c1 + notice_c2 + notice_c3 + notice_c4
    pom_sum = pom_c1 + pom_c2 + pom_c3
    if notice_sum != declared_notice_open or pom_sum != declared_pom_open:
        return {
            "verdict": "REJECTED_INCONSISTENT_DEBT_LEDGER",
            "totalOpenDebtItems": -1,
            "releaseApproved": False,
        }
    if win_build_tools_ok and win_build_tools_open > 0:
        return {
            "verdict": "REJECTED_INCONSISTENT_DEBT_LEDGER",
            "totalOpenDebtItems": -1,
            "releaseApproved": False,
        }
    if hosted_annotation_pinned and notice_c1 > 0:
        return {
            "verdict": "REJECTED_INCONSISTENT_DEBT_LEDGER",
            "totalOpenDebtItems": -1,
            "releaseApproved": False,
        }

    total_open = notice_sum + pom_sum + win_build_tools_open
    if total_open > 0 or not win_build_tools_ok:
        verdict = "OPEN_LEGAL_DEBT_QUEUE"
    elif not root_license_ok:
        verdict = "OPEN_ROOT_LICENSE_REQUIRED"
    else:
        verdict = "CLOSED_PENDING_HUMAN_COUNSEL_SIGNOFF"

    return {
        "verdict": verdict,
        "totalOpenDebtItems": total_open,
        "releaseApproved": False,
    }


def audit_repo(repo: Path) -> dict:
    present_auditors = []
    missing_auditors = []
    for rel in ALL_CLUSTER_AUDITORS:
        p = repo / rel
        if p.is_file() and not p.is_symlink():
            present_auditors.append(rel)
        else:
            missing_auditors.append(rel)

    notice_total = sum(c["count"] for c in NOTICE_CLUSTERS)
    pom_total = sum(c["count"] for c in POM_CLUSTERS)
    win_total = sum(c["count"] for c in WINDOWS_CLUSTERS)

    triage = evaluate_debt_triage_closure(
        notice_c1=NOTICE_CLUSTERS[0]["count"],
        notice_c2=NOTICE_CLUSTERS[1]["count"],
        notice_c3=NOTICE_CLUSTERS[2]["count"],
        notice_c4=NOTICE_CLUSTERS[3]["count"],
        declared_notice_open=85,
        pom_c1=POM_CLUSTERS[0]["count"],
        pom_c2=POM_CLUSTERS[1]["count"],
        pom_c3=POM_CLUSTERS[2]["count"],
        declared_pom_open=42,
        win_build_tools_open=1,
        win_build_tools_ok=False,
        root_license_ok=False,
        hosted_annotation_pinned=False,
        all_scripts_present=(len(missing_auditors) == 0),
    )

    return {
        "schemaVersion": 1,
        "scope": "legal-debt-closure-triage",
        "auditorsVerifiedCount": len(present_auditors),
        "auditorsExpectedCount": len(ALL_CLUSTER_AUDITORS),
        "missingAuditors": missing_auditors,
        "noticeDebtOpenTotal": notice_total,
        "pomDebtOpenTotal": pom_total,
        "windowsNugetPackagesTotal": win_total,
        "windowsBuildToolsGate": "NOT_VERIFIED_SEPARATE_GATE",
        "noticeClusters": NOTICE_CLUSTERS,
        "pomClusters": POM_CLUSTERS,
        "windowsClusters": WINDOWS_CLUSTERS,
        "triageEvaluation": triage,
        "releaseApproved": False,
    }


def main(argv: list[str] | None = None) -> int:
    parser = argparse.ArgumentParser(description="Audit REL-01 85 NOTICE / 42 POM / BuildTools deterministic debt clusters.")
    parser.add_argument("--repo", default=".", help="Path to repository root")
    parser.add_argument("--output", help="Optional JSON output path")
    args = parser.parse_args(argv)

    result = audit_repo(Path(args.repo).resolve())
    payload = json.dumps(result, indent=2)
    if args.output:
        Path(args.output).write_text(payload + "\n", encoding="utf-8")
    else:
        print(payload)
    return 0 if not result["missingAuditors"] else 1


if __name__ == "__main__":
    sys.exit(main())
