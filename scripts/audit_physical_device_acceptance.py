#!/usr/bin/env python3
"""Physical Android & Windows device acceptance protocol & evidence auditor (REL-02).

Clean-room, fail-closed:
- Verifies that all 10 mandatory physical hardware acceptance probes have wired
  code targets in the repository.
- Rejects emulator/CI claims masquerading as physical device QA.
- Defaults to OPEN_PHYSICAL_HARDWARE_QA_REQUIRED (0/10 executed) when no physical
  hardware run evidence ledger exists, and keeps releaseApproved=False even if 10/10
  probes pass because legal 85 NOTICE / 42 POM and signed installers are separate gates.
"""

from __future__ import annotations

import argparse
import json
import re
import sys
from pathlib import Path

SHA256_RE = re.compile(r"^[0-9a-f]{64}$")

PROBE_SPECS = [
    {
        "probeId": "AND_CAMERAX_CAPTURE",
        "platform": "ANDROID",
        "targetGateId": "AND-01",
        "metricUnit": "ms",
        "defaultLimit": 500,
        "codeTarget": "android/app/src/main/kotlin/com/embasic/escanner/android/CameraCaptureContract.kt",
        "description": "Physical Android CameraX capture + flash + EXIF + private stage write",
    },
    {
        "probeId": "AND_SAF_ATOMIC_REPLACE",
        "platform": "ANDROID",
        "targetGateId": "AND-04",
        "metricUnit": "ms",
        "defaultLimit": 1000,
        "codeTarget": "android/app/src/main/kotlin/com/embasic/escanner/android/MainActivity.kt",
        "description": "Physical Android DocumentsProvider SAF pick, atomic replace & readback",
    },
    {
        "probeId": "AND_PDF_1000P_MEMORY",
        "platform": "ANDROID",
        "targetGateId": "IMG-04",
        "metricUnit": "MB",
        "defaultLimit": 256,
        "codeTarget": "android/app/src/main/kotlin/com/embasic/escanner/android/SearchablePdfTextLayerContract.kt",
        "description": "Physical Android 1/20/100/500/1000p searchable PDF streaming memory cap",
    },
    {
        "probeId": "AND_OFFLINE_OCR_LATENCY",
        "platform": "ANDROID",
        "targetGateId": "IMG-03",
        "metricUnit": "ms",
        "defaultLimit": 2500,
        "codeTarget": "android/app/src/main/kotlin/com/embasic/escanner/android/OfflineOcrContract.kt",
        "description": "Physical Android offline OCR pass with airplane mode / zero network calls",
    },
    {
        "probeId": "AND_LAN_QR_TLS_CLIENT",
        "platform": "ANDROID",
        "targetGateId": "NET-02",
        "metricUnit": "ms",
        "defaultLimit": 1500,
        "codeTarget": "android/app/src/main/kotlin/com/embasic/escanner/android/TlsFingerprintPinVerifier.kt",
        "description": "Physical Android camera QR scan + SPKI SHA-256 pinned LAN transfer to Windows",
    },
    {
        "probeId": "WIN_WINUI3_WORKSPACE_UI",
        "platform": "WINDOWS",
        "targetGateId": "WIN-01",
        "metricUnit": "ms",
        "defaultLimit": 300,
        "codeTarget": "windows/Embasic.EScanner.Desktop/MainWindow.xaml.cs",
        "description": "Physical Windows 11 WinUI 3 live window, crop, TR/EN & Light/Dark switch",
    },
    {
        "probeId": "WIN_WINRT_PDF_REOPEN",
        "platform": "WINDOWS",
        "targetGateId": "WIN-03",
        "metricUnit": "ms",
        "defaultLimit": 1500,
        "codeTarget": "windows/Embasic.EScanner.Desktop/RasterPdfWriter.cs",
        "description": "Physical Windows WinRT PdfDocument save, reopen & page raster verification",
    },
    {
        "probeId": "WIN_HOSTILE_RENAME_OWNER_KILL",
        "platform": "WINDOWS",
        "targetGateId": "WIN-04",
        "metricUnit": "ms",
        "defaultLimit": 2000,
        "codeTarget": "windows/Embasic.EScanner.SelfTest/Program.cs",
        "description": "Physical Windows NTFS hostile rename & child writer owner-kill recovery",
    },
    {
        "probeId": "WIN_PDF_1000P_MEMORY",
        "platform": "WINDOWS",
        "targetGateId": "IMG-04",
        "metricUnit": "MB",
        "defaultLimit": 512,
        "codeTarget": "windows/Embasic.EScanner.Desktop/SearchablePdfTextLayerContract.cs",
        "description": "Physical Windows 1/20/100/500/1000p searchable PDF peak working set cap",
    },
    {
        "probeId": "WIN_LAN_QR_TLS_HOST",
        "platform": "WINDOWS",
        "targetGateId": "NET-03",
        "metricUnit": "ms",
        "defaultLimit": 1500,
        "codeTarget": "windows/Embasic.EScanner.Contracts/TlsFingerprintPinVerifier.cs",
        "description": "Physical Windows pinned HTTPS/WSS host + QR nonce/replay rejection smoke",
    },
]

PROBE_INDEX = {spec["probeId"]: spec for spec in PROBE_SPECS}


def evaluate_probe(
    *,
    platform: str,
    probe_id: str,
    device_model_present: bool,
    os_build_present: bool,
    is_physical_hardware: bool,
    target_gate_id: str,
    probe_passed: bool,
    evidence_sha256: str,
    metric_value: int,
    metric_limit: int,
) -> dict:
    spec = PROBE_INDEX.get(probe_id)
    sha_norm = (evidence_sha256 or "").strip().lower()
    has_sha = bool(SHA256_RE.match(sha_norm))
    has_any_attempt = (
        probe_passed
        or len(sha_norm) > 0
        or device_model_present
        or os_build_present
    )

    if not is_physical_hardware and not has_any_attempt:
        verdict = "OPEN_NOT_EXECUTED_IN_SANDBOX"
    elif not is_physical_hardware:
        verdict = "REJECTED_EMULATOR_OR_VIRTUAL"
    elif not probe_passed:
        verdict = "REJECTED_PROBE_FAILED"
    elif (
        spec is None
        or platform != spec["platform"]
        or not device_model_present
        or not os_build_present
        or not has_sha
        or metric_limit <= 0
        or metric_value < 0
        or metric_value > metric_limit
        or not target_gate_id.strip()
    ):
        verdict = "REJECTED_INVALID_EVIDENCE_OR_BUDGET"
    else:
        verdict = "ACCEPTED_PHYSICAL_PROBE"

    return {
        "probeId": probe_id,
        "platform": platform,
        "accepted": verdict == "ACCEPTED_PHYSICAL_PROBE",
        "verdict": verdict,
        "releaseApproved": False,
    }


def evaluate_suite(probes: list[dict]) -> dict:
    accepted_ids: set[str] = set()
    results = []
    for item in probes:
        ev = evaluate_probe(
            platform=str(item.get("platform", "")),
            probe_id=str(item.get("probeId", "")),
            device_model_present=bool(item.get("deviceModelPresent", False)),
            os_build_present=bool(item.get("osBuildPresent", False)),
            is_physical_hardware=bool(item.get("isPhysicalHardware", False)),
            target_gate_id=str(item.get("targetGateId", "")),
            probe_passed=bool(item.get("probePassed", False)),
            evidence_sha256=str(item.get("evidenceSha256", "")),
            metric_value=int(item.get("metricValue", 0)),
            metric_limit=int(item.get("metricLimit", 0)),
        )
        results.append(ev)
        if ev["accepted"]:
            accepted_ids.add(ev["probeId"])

    missing = [spec["probeId"] for spec in PROBE_SPECS if spec["probeId"] not in accepted_ids]
    complete = len(missing) == 0
    return {
        "mandatoryProbeCount": len(PROBE_SPECS),
        "acceptedProbeCount": len(accepted_ids),
        "physicalQaComplete": complete,
        "status": "PHYSICAL_QA_EVIDENCE_COMPLETE_PENDING_RELEASE" if complete else "OPEN_PHYSICAL_HARDWARE_QA_REQUIRED",
        "missingProbes": missing,
        "probeResults": results,
        "releaseApproved": False,
    }


def audit_repo(repo: Path, evidence_path: Path | None = None) -> dict:
    wired_targets = []
    missing_targets = []
    for spec in PROBE_SPECS:
        rel = spec["codeTarget"]
        if (repo / rel).is_file():
            wired_targets.append(rel)
        else:
            missing_targets.append(rel)

    if evidence_path is not None and evidence_path.is_file():
        loaded = json.loads(evidence_path.read_text(encoding="utf-8"))
        probes_input = loaded.get("probes", [])
    else:
        probes_input = [
            {
                "platform": spec["platform"],
                "probeId": spec["probeId"],
                "deviceModelPresent": False,
                "osBuildPresent": False,
                "isPhysicalHardware": False,
                "targetGateId": spec["targetGateId"],
                "probePassed": False,
                "evidenceSha256": "",
                "metricValue": 0,
                "metricLimit": spec["defaultLimit"],
            }
            for spec in PROBE_SPECS
        ]

    suite = evaluate_suite(probes_input)
    return {
        "schemaVersion": 1,
        "scope": "physical-device-acceptance-protocol",
        "harnessCodeTargetsWired": len(missing_targets) == 0,
        "wiredTargetCount": len(wired_targets),
        "missingCodeTargets": missing_targets,
        **suite,
    }


def main(argv: list[str] | None = None) -> int:
    parser = argparse.ArgumentParser(description="Audit REL-02 physical Android & Windows acceptance protocol.")
    parser.add_argument("--repo", default=".", help="Path to repository root")
    parser.add_argument("--evidence", help="Optional JSON ledger from physical Android/Windows QA runs")
    parser.add_argument("--output", help="Optional JSON output path")
    args = parser.parse_args(argv)

    ev_path = Path(args.evidence).resolve() if args.evidence else None
    result = audit_repo(Path(args.repo).resolve(), ev_path)
    payload = json.dumps(result, indent=2)
    if args.output:
        Path(args.output).write_text(payload + "\n", encoding="utf-8")
    else:
        print(payload)
    return 0 if result["harnessCodeTargetsWired"] else 1


if __name__ == "__main__":
    sys.exit(main())
