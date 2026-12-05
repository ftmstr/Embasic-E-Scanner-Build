#!/usr/bin/env python3
"""Deterministic CycloneDX 1.5 SBOM builder, offline-core ad/telemetry isolation check,
and signed APK/AAB + Windows installer pre-acceptance gate (REL-03).

Fail-closed: never claims commercial release readiness, complete transitive SBOM,
or valid publisher signatures until signed artifacts and legal sign-off exist.
"""
from __future__ import annotations

import argparse
import hashlib
import json
from pathlib import Path
import re
import sys

sys.path.insert(0, str(Path(__file__).resolve().parent))
import audit_legal_provenance_closure as legal

SHA256_RE = re.compile(r"^[0-9a-f]{64}\Z")
FORBIDDEN_CORE_AD_TELEMETRY_TOKENS = (
    "com.google.android.gms.ads",
    "play-services-ads",
    "applovin",
    "ironsource",
    "facebook.ads",
    "unity3d.ads",
    "firebase-analytics",
    "mixpanel",
    "amplitude",
    "appsflyer",
    "microsoft.advertising",
    "appcenter.analytics",
)


class ReleaseIsolationError(ValueError):
    pass


def has_forbidden_ad_or_telemetry_token(text: str) -> bool:
    lowered = text.lower()
    return any(tok in lowered for tok in FORBIDDEN_CORE_AD_TELEMETRY_TOKENS)


def evaluate_ad_isolation_and_signed_release_gate(
    *,
    platform: str,
    is_release_variant: bool,
    is_debuggable: bool,
    allow_backup: bool,
    ad_sdk_in_core_graph: bool,
    doc_payload_shared_with_ad_context: bool,
    telemetry_in_offline_core: bool,
    internet_permission_in_offline_core: bool,
    signature_scheme_v2v3_or_authenticode: bool,
    non_test_signing_certificate: bool,
    signing_cert_sha256: str,
    publisher_matched: bool,
) -> dict:
    if platform not in ("ANDROID_AAB", "ANDROID_APK", "WINDOWS_MSIX"):
        raise ReleaseIsolationError(f"unsupported platform: {platform}")

    isolated = (
        not ad_sdk_in_core_graph
        and not doc_payload_shared_with_ad_context
        and not telemetry_in_offline_core
        and not internet_permission_in_offline_core
    )
    cert_ok = bool(SHA256_RE.fullmatch(signing_cert_sha256.strip().lower()))
    android_hardening_ok = True if platform == "WINDOWS_MSIX" else (not is_debuggable and not allow_backup)
    windows_pub_ok = publisher_matched if platform == "WINDOWS_MSIX" else True

    signed_valid = (
        is_release_variant
        and android_hardening_ok
        and windows_pub_ok
        and signature_scheme_v2v3_or_authenticode
        and non_test_signing_certificate
        and cert_ok
    )

    if not isolated:
        verdict = "REJECTED_AD_PRIVACY_LEAK"
    elif not is_release_variant:
        verdict = "OPEN_UNSIGNED_OR_PRE_RELEASE"
    elif not signed_valid:
        verdict = "REJECTED_INVALID_SIGNING_CONFIG"
    else:
        verdict = "READY_FOR_HUMAN_RELEASE_REVIEW"

    return {
        "platform": platform,
        "isolatedOfflineCore": isolated,
        "signedPackageValid": signed_valid,
        "verdict": verdict,
        "releaseApproved": False,
        "sbomBomFormat": "CycloneDX",
        "sbomSpecVersion": "1.5",
    }


def scan_repo_ad_and_network_isolation(repo: Path) -> dict:
    android_manifest = repo / "android/app/src/main/AndroidManifest.xml"
    android_gradle = repo / "android/app/build.gradle.kts"
    win_csproj = repo / "windows/Embasic.EScanner.Desktop/Embasic.EScanner.Desktop.csproj"

    for p in (android_manifest, android_gradle, win_csproj):
        if p.is_symlink() or not p.is_file():
            raise ReleaseIsolationError(f"missing or symlinked build/manifest file: {p}")

    manifest_txt = android_manifest.read_text(encoding="utf-8")
    gradle_txt = android_gradle.read_text(encoding="utf-8")
    csproj_txt = win_csproj.read_text(encoding="utf-8")

    allow_backup_false = 'android:allowBackup="false"' in manifest_txt
    internet_perm = "android.permission.INTERNET" in manifest_txt
    ad_leaks = [
        name
        for name, txt in (
            ("AndroidManifest.xml", manifest_txt),
            ("android/app/build.gradle.kts", gradle_txt),
            ("Embasic.EScanner.Desktop.csproj", csproj_txt),
        )
        if has_forbidden_ad_or_telemetry_token(txt)
    ]

    return {
        "allowBackupFalseEnforced": allow_backup_false,
        "internetPermissionInCoreManifest": internet_perm,
        "adOrTelemetryTokensFound": ad_leaks,
        "coreOfflineIsolated": allow_backup_false and not internet_perm and len(ad_leaks) == 0,
    }


def build_cyclonedx15_partial_sbom(repo: Path, isolation_scan: dict) -> dict:
    tp = legal.verify_retained_third_party_texts(repo)
    notice_txt = (repo / "THIRD-PARTY-NOTICES.md").read_text(encoding="utf-8")
    notice = legal.parse_notice_markdown_ledger(notice_txt)

    gradle_txt = (repo / "android/app/build.gradle.kts").read_text(encoding="utf-8")
    csproj_txt = (repo / "windows/Embasic.EScanner.Desktop/Embasic.EScanner.Desktop.csproj").read_text(encoding="utf-8")

    components = [
        {
            "type": "application",
            "bom-ref": "pkg:generic/embasic-escanner-android@0.1.0-workspace-preview",
            "name": "embasic-escanner-android",
            "version": "0.1.0-workspace-preview",
            "purl": "pkg:generic/embasic-escanner-android@0.1.0-workspace-preview",
            "hashes": [{"alg": "SHA-256", "content": hashlib.sha256(gradle_txt.encode("utf-8")).hexdigest()}],
        },
        {
            "type": "application",
            "bom-ref": "pkg:generic/embasic-escanner-windows-desktop@0.1.0-workspace-preview",
            "name": "embasic-escanner-windows-desktop",
            "version": "0.1.0-workspace-preview",
            "purl": "pkg:generic/embasic-escanner-windows-desktop@0.1.0-workspace-preview",
            "hashes": [{"alg": "SHA-256", "content": hashlib.sha256(csproj_txt.encode("utf-8")).hexdigest()}],
        },
        {
            "type": "library",
            "bom-ref": "pkg:nuget/Microsoft.WindowsAppSDK@2.6.4",
            "name": "Microsoft.WindowsAppSDK",
            "version": "2.6.4",
            "purl": "pkg:nuget/Microsoft.WindowsAppSDK@2.6.4",
            "licenses": [{"expression": "NOASSERTION"}],
        },
    ]

    for row in notice["rows"]:
        components.append({
            "type": "library",
            "bom-ref": row["purl"],
            "name": row["purl"].split("/", 1)[-1].split("@", 1)[0],
            "version": row["purl"].rsplit("@", 1)[-1],
            "purl": row["purl"],
            "licenses": [{"expression": "NOASSERTION"}],
            "properties": [{"name": "embasic:scope", "value": row["scope"]}],
        })

    for item in tp["items"]:
        components.append({
            "type": "file",
            "bom-ref": item["path"],
            "name": item["path"],
            "version": "retained-evidence",
            "hashes": [{"alg": "SHA-256", "content": item["actualSha256"]}],
            "licenses": [{"expression": "NOASSERTION"}],
        })

    return {
        "bomFormat": "CycloneDX",
        "specVersion": "1.5",
        "serialNumber": "urn:uuid:00000000-0000-4000-8000-000000000047",
        "version": 1,
        "metadata": {
            "timestamp": "2026-12-01T00:00:00Z",
            "component": {
                "type": "application",
                "name": "Embasic-E-Scanner",
                "version": "0.1.0-workspace-preview",
            },
            "properties": [
                {"name": "embasic:sbomCompleteness", "value": "PARTIAL_NOT_FOR_RELEASE"},
                {"name": "embasic:coreOfflineIsolated", "value": str(isolation_scan["coreOfflineIsolated"]).lower()},
                {"name": "embasic:releaseApproved", "value": "false"},
            ],
        },
        "components": components,
    }


def audit_repo(repo: Path) -> dict:
    scan = scan_repo_ad_and_network_isolation(repo)
    sbom = build_cyclonedx15_partial_sbom(repo, scan)

    android_gate = evaluate_ad_isolation_and_signed_release_gate(
        platform="ANDROID_AAB",
        is_release_variant=False,
        is_debuggable=True,
        allow_backup=False,
        ad_sdk_in_core_graph=len(scan["adOrTelemetryTokensFound"]) > 0,
        doc_payload_shared_with_ad_context=False,
        telemetry_in_offline_core=len(scan["adOrTelemetryTokensFound"]) > 0,
        internet_permission_in_offline_core=scan["internetPermissionInCoreManifest"],
        signature_scheme_v2v3_or_authenticode=False,
        non_test_signing_certificate=False,
        signing_cert_sha256="",
        publisher_matched=True,
    )
    windows_gate = evaluate_ad_isolation_and_signed_release_gate(
        platform="WINDOWS_MSIX",
        is_release_variant=False,
        is_debuggable=False,
        allow_backup=False,
        ad_sdk_in_core_graph=len(scan["adOrTelemetryTokensFound"]) > 0,
        doc_payload_shared_with_ad_context=False,
        telemetry_in_offline_core=len(scan["adOrTelemetryTokensFound"]) > 0,
        internet_permission_in_offline_core=False,
        signature_scheme_v2v3_or_authenticode=False,
        non_test_signing_certificate=False,
        signing_cert_sha256="",
        publisher_matched=False,
    )

    return {
        "schemaVersion": 1,
        "status": "OPEN_UNSIGNED_OR_PRE_RELEASE",
        "isolationScan": scan,
        "androidSigningPrecheck": android_gate,
        "windowsSigningPrecheck": windows_gate,
        "cycloneDx15PartialSbom": sbom,
        "sbomComplete": False,
        "signedArtifactsPresent": False,
        "releaseApproved": False,
    }


def main(argv: list[str] | None = None) -> int:
    parser = argparse.ArgumentParser(description="Audit REL-03 CycloneDX 1.5 partial SBOM, ad isolation & signing prechecks.")
    parser.add_argument("--repo", default=".", help="Path to repository root")
    parser.add_argument("--output", help="Optional JSON output path")
    args = parser.parse_args(argv)

    result = audit_repo(Path(args.repo).resolve())
    payload = json.dumps(result, indent=2)
    if args.output:
        Path(args.output).write_text(payload + "\n", encoding="utf-8")
    else:
        print(payload)
    return 0 if result["isolationScan"]["coreOfflineIsolated"] else 1


if __name__ == "__main__":
    sys.exit(main())
