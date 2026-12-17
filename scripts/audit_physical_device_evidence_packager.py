#!/usr/bin/env python3
"""Clean-room auditor and dry-run bundle template generator for REL-02:
Physical Android CameraX/SAF & Windows WinUI3/WinRT 10-probe acceptance
preflight checker, evidence packager & sanitized failure-log schema.

Fail-closed: sandbox dry-run template ALWAYS emits probesExecuted=0,
physicalHardwareExecuted=False, releaseApproved=False.
"""
from __future__ import annotations

import argparse
import hashlib
import json
from pathlib import Path
from typing import Any

MANDATORY_PROBES: list[tuple[str, str, str, int]] = [
    ("AND_CAMERAX_CAPTURE", "ANDROID", "AND-01", 500),
    ("AND_SAF_ATOMIC_REPLACE", "ANDROID", "AND-04", 1000),
    ("AND_PDF_1000P_MEMORY", "ANDROID", "IMG-04", 256),
    ("AND_OFFLINE_OCR_LATENCY", "ANDROID", "IMG-03", 2500),
    ("AND_LAN_QR_TLS_CLIENT", "ANDROID", "NET-02", 1500),
    ("WIN_WINUI3_WORKSPACE_UI", "WINDOWS", "WIN-01", 300),
    ("WIN_WINRT_PDF_REOPEN", "WINDOWS", "WIN-03", 1500),
    ("WIN_HOSTILE_RENAME_OWNER_KILL", "WINDOWS", "WIN-04", 2000),
    ("WIN_PDF_1000P_MEMORY", "WINDOWS", "IMG-04", 256),
    ("WIN_LAN_QR_TLS_HOST", "WINDOWS", "NET-03", 1500),
]

SECRET_PATTERNS = ("bearer ", "token=", "authorization:", "private_key", "ssn:")


def contains_sensitive_secret_token(message: str) -> bool:
    lower = (message or "").lower()
    return any(tok in lower for tok in SECRET_PATTERNS)


def build_dry_run_bundle_template(head_sha: str) -> dict[str, Any]:
    probes = [
        {
            "probeId": probe_id,
            "platform": platform,
            "targetGateId": gate_id,
            "metricLimit": limit,
            "deviceModelPresent": False,
            "osBuildPresent": False,
            "isPhysicalHardware": False,
            "probePassed": False,
            "evidenceSha256": "",
            "metricValue": 0,
            "status": "OPEN_NOT_EXECUTED_IN_SANDBOX",
            "failureLog": {
                "stepCode": "",
                "severity": "NONE",
                "sanitizedSummary": "",
                "stackDigestSha256": "",
                "monotonicTimestampMs": 0,
            },
        }
        for probe_id, platform, gate_id, limit in MANDATORY_PROBES
    ]
    canonical = json.dumps(probes, sort_keys=True, separators=(",", ":")).encode("utf-8")
    return {
        "schemaVersion": 1,
        "headCommitSha": head_sha,
        "mandatoryProbeCount": len(MANDATORY_PROBES),
        "probesExecuted": 0,
        "physicalHardwareExecuted": False,
        "bundleSealed": False,
        "manifestSha256": hashlib.sha256(canonical).hexdigest(),
        "failureSchemaSlots": len(MANDATORY_PROBES),
        "probes": probes,
        "releaseApproved": False,
        "releaseDecision": "RELEASE HARD NO-GO",
    }


def evaluate_case(
    domain: str,
    platform: str,
    probes_collected: int,
    preflight_flags: str,
    failure_severity: str,
    manifest_sha_ok: bool,
    emulator_detected: bool,
) -> dict[str, Any]:
    flags = {f.strip() for f in (preflight_flags or "").split("|") if f.strip()}

    if domain == "PREFLIGHT_CHECKLIST":
        if emulator_detected or "EMULATOR_FLAG" in flags:
            return {"admitted": False, "bundleReady": False, "verdict": "REJECTED_EMULATOR_OR_VM_ENVIRONMENT", "releaseApproved": False}
        if platform == "ANDROID":
            ok = {"USB_DEBUG_OK", "STORAGE_FREE_OK", "BATTERY_OK"}.issubset(flags)
            return {
                "admitted": ok,
                "bundleReady": ok,
                "verdict": "PASS_ANDROID_PREFLIGHT_READY" if ok else "REJECTED_PREFLIGHT_PREREQUISITE_MISSING",
                "releaseApproved": False,
            }
        win_ok = {"WINUI3_OK", "NTFS_FREE_OK", "CERT_TRUST_OK"}.issubset(flags)
        return {
            "admitted": win_ok,
            "bundleReady": win_ok,
            "verdict": "PASS_WINDOWS_PREFLIGHT_READY" if win_ok else "REJECTED_PREFLIGHT_PREREQUISITE_MISSING",
            "releaseApproved": False,
        }

    if domain == "EVIDENCE_PACKAGER_MANIFEST":
        if probes_collected == 0 and "SANDBOX_TEMPLATE_ONLY" in flags:
            return {"admitted": False, "bundleReady": False, "verdict": "OPEN_SANDBOX_DRY_RUN_ONLY", "releaseApproved": False}
        if (not manifest_sha_ok) or "TAMPERED_BUNDLE_SHA" in flags:
            return {"admitted": False, "bundleReady": False, "verdict": "REJECTED_BUNDLE_MANIFEST_SHA_MISMATCH", "releaseApproved": False}
        if probes_collected != len(MANDATORY_PROBES) or "MISSING_ONE_PROBE" in flags:
            return {"admitted": False, "bundleReady": False, "verdict": "REJECTED_INCOMPLETE_10_PROBE_BUNDLE", "releaseApproved": False}
        return {"admitted": True, "bundleReady": True, "verdict": "PASS_10_PROBE_BUNDLE_SEALED", "releaseApproved": False}

    if domain == "FAILURE_LOG_SCHEMA":
        if failure_severity == "SECURITY_LEAK" or "PII_OR_SECRET_LEAK_IN_LOG" in flags:
            return {"admitted": False, "bundleReady": False, "verdict": "REJECTED_UNSANITIZED_FAILURE_LOG_SECRET", "releaseApproved": False}
        if failure_severity == "MALFORMED_LOG" or "MISSING_STACK_DIGEST" in flags:
            return {"admitted": False, "bundleReady": False, "verdict": "REJECTED_MALFORMED_FAILURE_LOG_SCHEMA", "releaseApproved": False}
        return {"admitted": True, "bundleReady": False, "verdict": "PASS_FAILURE_LOG_CAPTURED_FAIL_CLOSED", "releaseApproved": False}

    if domain == "RELEASE_CLOSURE_HANDOFF":
        if "CLOCK_SKEW_IN_BUNDLE" in flags or failure_severity == "TIMESTAMP_BACKWARD":
            return {"admitted": False, "bundleReady": False, "verdict": "REJECTED_NON_MONOTONIC_PROBE_CLOCK", "releaseApproved": False}
        if "REUSED_STALE_RUN_ID" in flags or failure_severity == "STALE_COMMIT_SHA":
            return {"admitted": False, "bundleReady": False, "verdict": "REJECTED_STALE_HEAD_COMMIT_EVIDENCE", "releaseApproved": False}
        verdict = "PASS_HARDWARE_EVIDENCE_READY_COUNSEL_PENDING" if platform == "ANDROID" else "PASS_HARDWARE_EVIDENCE_READY_SIGNING_PENDING"
        return {"admitted": True, "bundleReady": False, "verdict": verdict, "releaseApproved": False}

    raise ValueError(f"Unknown domain: {domain}")


def load_golden_rows(repo: Path) -> list[dict[str, str]]:
    fixture = repo / "tests/golden/physical-device-packager-v1.tsv"
    rows: list[dict[str, str]] = []
    for raw in fixture.read_text(encoding="utf-8").splitlines():
        line = raw.strip()
        if not line or line.startswith("#"):
            continue
        cols = line.split("\t")
        if len(cols) != 11:
            raise ValueError(f"Expected 11 columns in {fixture}, got {len(cols)}")
        rows.append(
            {
                "caseId": cols[0],
                "domain": cols[1],
                "platform": cols[2],
                "probesCollected": cols[3],
                "preflightFlags": cols[4],
                "failureSeverity": cols[5],
                "manifestShaOk": cols[6],
                "emulatorDetected": cols[7],
                "expectedAdmitted": cols[8],
                "expectedBundleReady": cols[9],
                "expectedVerdict": cols[10],
            }
        )
    return rows


def audit_repo(repo: Path) -> dict[str, Any]:
    required_files = [
        repo / "tests/golden/physical-device-packager-v1.tsv",
        repo / "android/app/src/main/kotlin/com/embasic/escanner/android/PhysicalDeviceEvidenceGeneratorContract.kt",
        repo / "android/app/src/test/kotlin/com/embasic/escanner/android/PhysicalDeviceEvidenceGeneratorContractTest.kt",
        repo / "windows/Embasic.EScanner.Desktop/PhysicalDeviceEvidenceGeneratorContract.cs",
        repo / "windows/Embasic.EScanner.RotationSelfTest/Embasic.EScanner.RotationSelfTest.csproj",
        repo / "windows/Embasic.EScanner.RotationSelfTest/Program.cs",
    ]
    missing = [str(p.relative_to(repo)) for p in required_files if not p.is_file() or p.is_symlink()]
    cases = load_golden_rows(repo) if (repo / "tests/golden/physical-device-packager-v1.tsv").is_file() else []
    mismatches: list[str] = []
    for row in cases:
        actual = evaluate_case(
            domain=row["domain"],
            platform=row["platform"],
            probes_collected=int(row["probesCollected"]),
            preflight_flags=row["preflightFlags"],
            failure_severity=row["failureSeverity"],
            manifest_sha_ok=(row["manifestShaOk"] == "true"),
            emulator_detected=(row["emulatorDetected"] == "true"),
        )
        if str(actual["admitted"]).lower() != row["expectedAdmitted"]:
            mismatches.append(f"{row['caseId']}: admitted mismatch")
        if str(actual["bundleReady"]).lower() != row["expectedBundleReady"]:
            mismatches.append(f"{row['caseId']}: bundleReady mismatch")
        if actual["verdict"] != row["expectedVerdict"]:
            mismatches.append(f"{row['caseId']}: verdict mismatch")
        if actual["releaseApproved"] is not False:
            mismatches.append(f"{row['caseId']}: releaseApproved must stay false")

    tpl = build_dry_run_bundle_template("02e3fc98849c66f6c8fcc0d3960d0176028a69f4")
    if tpl["mandatoryProbeCount"] != 10 or tpl["probesExecuted"] != 0 or tpl["physicalHardwareExecuted"] or tpl["releaseApproved"]:
        mismatches.append("Dry-run template invariant failed")

    rc_txt = (repo / "windows/Embasic.EScanner.RotationSelfTest/Embasic.EScanner.RotationSelfTest.csproj").read_text(encoding="utf-8") if (repo / "windows/Embasic.EScanner.RotationSelfTest/Embasic.EScanner.RotationSelfTest.csproj").is_file() else ""
    rp_txt = (repo / "windows/Embasic.EScanner.RotationSelfTest/Program.cs").read_text(encoding="utf-8") if (repo / "windows/Embasic.EScanner.RotationSelfTest/Program.cs").is_file() else ""
    if "physical-device-packager-v1.tsv" not in rc_txt or "PhysicalDeviceEvidenceGeneratorContract" not in rp_txt:
        mismatches.append("RotationSelfTest missing TUR 058 wiring")

    ok = len(missing) == 0 and len(mismatches) == 0 and len(cases) == 16
    return {
        "schemaVersion": 1,
        "audit": "physical-device-evidence-packager",
        "traceCount": len(cases),
        "mandatoryProbeCount": tpl["mandatoryProbeCount"],
        "probesExecutedInSandbox": 0,
        "failureSchemaSlots": tpl["failureSchemaSlots"],
        "manifestTemplateSha256": tpl["manifestSha256"],
        "missingFiles": missing,
        "mismatches": mismatches,
        "status": "SOFTWARE_PACKAGER_VERIFIED_PHYSICAL_QA_OPEN" if ok else "BLOCKED",
        "releaseApproved": False,
    }


def main() -> int:
    parser = argparse.ArgumentParser(description="Audit REL-02 physical device evidence packager, preflight & failure-log schema.")
    parser.add_argument("--repo", default=".", help="Repository root")
    parser.add_argument("--report", action="store_true", help="Print JSON summary")
    parser.add_argument("--generate-template", type=Path, help="Write fail-closed 0/10 dry-run physical probe bundle template JSON")
    args = parser.parse_args()
    if args.generate_template is not None:
        tpl = build_dry_run_bundle_template("02e3fc98849c66f6c8fcc0d3960d0176028a69f4")
        args.generate_template.write_text(json.dumps(tpl, indent=2, sort_keys=True) + "\n", encoding="utf-8")
    res = audit_repo(Path(args.repo).resolve())
    if args.report:
        print(json.dumps(res, indent=2, sort_keys=True))
    return 0 if res["status"] == "SOFTWARE_PACKAGER_VERIFIED_PHYSICAL_QA_OPEN" else 1


if __name__ == "__main__":
    raise SystemExit(main())
