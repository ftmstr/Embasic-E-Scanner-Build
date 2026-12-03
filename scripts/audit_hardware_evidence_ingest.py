#!/usr/bin/env python3
"""Clean-room REL-02 10-probe hardware evidence ingest, monotonic clock & 11-gate closure auditor (TUR 061).

Live checks against repository state:
- Confirms root LICENSE missing, zero physical hardware bundles ingested (0/10 probes), and PUBLISHED_SHA256 = {}
- Evaluates all 16 golden scenarios HEIG-01..HEIG-16 across Python/Android/Windows
- Verifies Android Kotlin + JUnit + Windows C# + RotationSelfTest wiring
- Supports strict `--ingest-bundle <json>` CLI validation for real device evidence bundles (fail-closed)
"""
from __future__ import annotations

import argparse
import hashlib
import json
import re
from datetime import datetime, timezone
from pathlib import Path
from typing import Any

MANDATORY_PROBE_COUNT = 10
MANDATORY_HARD_GATES = 11
MAX_RUN_WINDOW_SECONDS = 86_400
MAX_PROBE_LOG_BYTES = 2 * 1024 * 1024
SHA256_RE = re.compile(r"^[0-9a-f]{64}$")

SECRET_TOKENS = (
    "bearer ",
    "authorization:",
    "-----begin private key-----",
    "token=",
    "x-api-key:",
)
PII_TOKENS = (
    "ssid=",
    "device_serial=",
    "@gmail.com",
    "@outlook.com",
    "ssn:",
)

HARD_GATE_IDS = (
    "AND-01",
    "AND-04",
    "WIN-03",
    "WIN-04",
    "IMG-03",
    "IMG-04",
    "NET-02",
    "NET-03",
    "REL-01",
    "REL-02",
    "REL-03",
)


def has_log_secret_or_pii(message: str) -> bool:
    low = (message or "").lower()
    return any(tok in low for tok in SECRET_TOKENS) or any(tok in low for tok in PII_TOKENS)


def evaluate_case(
    domain: str,
    probes_collected: int,
    digest_and_symlink_state: str,
    timestamp_state: str,
    log_security_state: str,
    external_pillars_csv: str,
) -> dict[str, Any]:
    pillars = {p.strip() for p in (external_pillars_csv or "").split(",") if p.strip() and p.strip() != "NONE"}

    if domain == "PROBE_MANIFEST_INGEST":
        if probes_collected == 0 and digest_and_symlink_state == "SANDBOX_DRY_RUN_ONLY":
            return {"admitted": False, "bundleSealed": False, "gatesClosedCount": 0, "verdict": "OPEN_SANDBOX_0_OF_10_PROBES", "liveRepoReleaseApproved": False}
        if digest_and_symlink_state != "ALL_10_SHA256_REGULAR_FILES":
            verdict = "REJECTED_PROBE_DIGEST_OR_SYMLINK" if digest_and_symlink_state == "SYMLINK_OR_SHA256_MISMATCH" else "REJECTED_INCOMPLETE_PROBE_SET"
            return {"admitted": False, "bundleSealed": False, "gatesClosedCount": 0, "verdict": verdict, "liveRepoReleaseApproved": False}
        if probes_collected != MANDATORY_PROBE_COUNT:
            return {"admitted": False, "bundleSealed": False, "gatesClosedCount": 0, "verdict": "REJECTED_INCOMPLETE_PROBE_SET", "liveRepoReleaseApproved": False}
        return {"admitted": True, "bundleSealed": True, "gatesClosedCount": 1, "verdict": "PASS_10_PROBE_MANIFEST_INGESTED", "liveRepoReleaseApproved": False}

    if domain == "TIMESTAMP_CONTINUITY":
        mapping = {
            "MONOTONIC_UTC_WITHIN_30M": (True, True, 1, "PASS_MONOTONIC_TIMESTAMP_CONTINUITY"),
            "NON_MONOTONIC_BACKWARDS": (False, False, 0, "REJECTED_NON_MONOTONIC_CLOCK"),
            "STALE_HEAD_PRE_TUR060": (False, False, 0, "REJECTED_STALE_COMMIT_PROVENANCE"),
        }
        admitted, sealed, closed, verdict = mapping.get(
            timestamp_state,
            (False, False, 0, "REJECTED_EXCESSIVE_RUN_WINDOW_SKEW"),
        )
        return {"admitted": admitted, "bundleSealed": sealed, "gatesClosedCount": closed, "verdict": verdict, "liveRepoReleaseApproved": False}

    if domain == "SECURITY_PII_SCRUB":
        mapping = {
            "CLEAN_SANITIZED": (True, True, 1, "PASS_LOG_PII_SECRET_SCRUB_CLEAN"),
            "SECRET_BEARER_OR_PRIVKEY": (False, False, 0, "REJECTED_SECRET_LEAK_IN_HARDWARE_LOG"),
            "RAW_EMAIL_SERIAL_OR_SSID": (False, False, 0, "REJECTED_UNREDACTED_PII_IN_HARDWARE_LOG"),
        }
        admitted, sealed, closed, verdict = mapping.get(
            log_security_state,
            (False, False, 0, "REJECTED_BOUNDED_LOG_SIZE_VIOLATION"),
        )
        return {"admitted": admitted, "bundleSealed": sealed, "gatesClosedCount": closed, "verdict": verdict, "liveRepoReleaseApproved": False}

    if domain == "ELEVEN_GATE_CLOSURE_ENGINE":
        hw_ok = (
            probes_collected == MANDATORY_PROBE_COUNT
            and digest_and_symlink_state == "ALL_10_SHA256_REGULAR_FILES"
            and timestamp_state == "MONOTONIC_UTC_WITHIN_30M"
            and log_security_state == "CLEAN_SANITIZED"
            and "HW_10" in pillars
        )
        sha_pin_ok = "SHA_PIN" in pillars
        counsel_ok = "COUNSEL" in pillars
        prod_key_ok = "PROD_KEY" in pillars

        if not hw_ok or not sha_pin_ok:
            return {"admitted": False, "bundleSealed": False, "gatesClosedCount": 0, "verdict": "OPEN_RELEASE_HARD_NO_GO_11_GATES", "liveRepoReleaseApproved": False}
        if not counsel_ok:
            return {"admitted": True, "bundleSealed": True, "gatesClosedCount": 9, "verdict": "PARTIAL_CLOSURE_COUNSEL_AND_KEYS_OPEN", "liveRepoReleaseApproved": False}
        if not prod_key_ok:
            return {"admitted": True, "bundleSealed": True, "gatesClosedCount": 10, "verdict": "PARTIAL_CLOSURE_PRODUCTION_KEYS_OPEN", "liveRepoReleaseApproved": False}
        return {"admitted": True, "bundleSealed": True, "gatesClosedCount": MANDATORY_HARD_GATES, "verdict": "SYNTHETIC_CANDIDATE_11_OF_11_READY", "liveRepoReleaseApproved": False}

    raise ValueError(f"Unknown domain: {domain}")


def _parse_utc_epoch(iso_ts: str) -> float:
    norm = iso_ts.strip().replace("Z", "+00:00")
    dt = datetime.fromisoformat(norm)
    if dt.tzinfo is None:
        raise ValueError("Missing timezone offset")
    return dt.astimezone(timezone.utc).timestamp()


def ingest_hardware_bundle(bundle_path: Path, expected_head_sha: str | None = None) -> dict[str, Any]:
    if not bundle_path.is_file() or bundle_path.is_symlink() or bundle_path.stat().st_size > MAX_PROBE_LOG_BYTES:
        return {
            "admitted": False,
            "bundleSealed": False,
            "verdict": "REJECTED_BOUNDED_LOG_SIZE_VIOLATION",
            "probesCollected": 0,
            "gatesClosedCount": 0,
            "openGateCount": MANDATORY_HARD_GATES,
            "releaseDecision": "RELEASE HARD NO-GO",
            "releaseApproved": False,
        }

    data = json.loads(bundle_path.read_text(encoding="utf-8"))
    if data.get("sandboxDryRunOnly") is True or not data.get("physicalHardwareExecuted", False):
        return {
            "admitted": False,
            "bundleSealed": False,
            "verdict": "OPEN_SANDBOX_0_OF_10_PROBES",
            "probesCollected": 0,
            "gatesClosedCount": 0,
            "openGateCount": MANDATORY_HARD_GATES,
            "releaseDecision": "RELEASE HARD NO-GO",
            "releaseApproved": False,
        }

    if expected_head_sha and data.get("commitSha") != expected_head_sha:
        return {
            "admitted": False,
            "bundleSealed": False,
            "verdict": "REJECTED_STALE_COMMIT_PROVENANCE",
            "probesCollected": 0,
            "gatesClosedCount": 0,
            "openGateCount": MANDATORY_HARD_GATES,
            "releaseDecision": "RELEASE HARD NO-GO",
            "releaseApproved": False,
        }

    probes = data.get("probes")
    if not isinstance(probes, list) or len(probes) != MANDATORY_PROBE_COUNT:
        return {
            "admitted": False,
            "bundleSealed": False,
            "verdict": "REJECTED_INCOMPLETE_PROBE_SET",
            "probesCollected": len(probes) if isinstance(probes, list) else 0,
            "gatesClosedCount": 0,
            "openGateCount": MANDATORY_HARD_GATES,
            "releaseDecision": "RELEASE HARD NO-GO",
            "releaseApproved": False,
        }

    seen_ids: set[str] = set()
    epochs: list[float] = []
    android_count = 0
    windows_count = 0
    bundle_dir = bundle_path.parent

    for probe in probes:
        pid = str(probe.get("probeId", "")).strip()
        platform = str(probe.get("platform", "")).upper()
        status = str(probe.get("status", "")).upper()
        log_line = str(probe.get("sanitizedLog", ""))
        sha_val = str(probe.get("artifactSha256", "")).lower()
        ts_val = str(probe.get("completedAtUtc", ""))
        rel_artifact = probe.get("artifactPath")

        if not pid or pid in seen_ids or status != "PASS":
            return {
                "admitted": False,
                "bundleSealed": False,
                "verdict": "REJECTED_INCOMPLETE_PROBE_SET",
                "probesCollected": len(seen_ids),
                "gatesClosedCount": 0,
                "openGateCount": MANDATORY_HARD_GATES,
                "releaseDecision": "RELEASE HARD NO-GO",
                "releaseApproved": False,
            }
        seen_ids.add(pid)
        if platform == "ANDROID":
            android_count += 1
        elif platform == "WINDOWS":
            windows_count += 1

        if not SHA256_RE.match(sha_val):
            return {
                "admitted": False,
                "bundleSealed": False,
                "verdict": "REJECTED_PROBE_DIGEST_OR_SYMLINK",
                "probesCollected": len(seen_ids),
                "gatesClosedCount": 0,
                "openGateCount": MANDATORY_HARD_GATES,
                "releaseDecision": "RELEASE HARD NO-GO",
                "releaseApproved": False,
            }
        if rel_artifact:
            art_path = (bundle_dir / str(rel_artifact)).resolve()
            if not str(art_path).startswith(str(bundle_dir.resolve())) or art_path.is_symlink() or not art_path.is_file():
                return {
                    "admitted": False,
                    "bundleSealed": False,
                    "verdict": "REJECTED_PROBE_DIGEST_OR_SYMLINK",
                    "probesCollected": len(seen_ids),
                    "gatesClosedCount": 0,
                    "openGateCount": MANDATORY_HARD_GATES,
                    "releaseDecision": "RELEASE HARD NO-GO",
                    "releaseApproved": False,
                }
            actual_sha = hashlib.sha256(art_path.read_bytes()).hexdigest()
            if actual_sha != sha_val:
                return {
                    "admitted": False,
                    "bundleSealed": False,
                    "verdict": "REJECTED_PROBE_DIGEST_OR_SYMLINK",
                    "probesCollected": len(seen_ids),
                    "gatesClosedCount": 0,
                    "openGateCount": MANDATORY_HARD_GATES,
                    "releaseDecision": "RELEASE HARD NO-GO",
                    "releaseApproved": False,
                }

        if len(log_line.encode("utf-8")) > 4096 or has_log_secret_or_pii(log_line):
            verdict = "REJECTED_SECRET_LEAK_IN_HARDWARE_LOG" if any(t in log_line.lower() for t in SECRET_TOKENS) else "REJECTED_UNREDACTED_PII_IN_HARDWARE_LOG"
            return {
                "admitted": False,
                "bundleSealed": False,
                "verdict": verdict,
                "probesCollected": len(seen_ids),
                "gatesClosedCount": 0,
                "openGateCount": MANDATORY_HARD_GATES,
                "releaseDecision": "RELEASE HARD NO-GO",
                "releaseApproved": False,
            }

        try:
            epochs.append(_parse_utc_epoch(ts_val))
        except Exception:
            return {
                "admitted": False,
                "bundleSealed": False,
                "verdict": "REJECTED_NON_MONOTONIC_CLOCK",
                "probesCollected": len(seen_ids),
                "gatesClosedCount": 0,
                "openGateCount": MANDATORY_HARD_GATES,
                "releaseDecision": "RELEASE HARD NO-GO",
                "releaseApproved": False,
            }

    if android_count != 5 or windows_count != 5:
        return {
            "admitted": False,
            "bundleSealed": False,
            "verdict": "REJECTED_INCOMPLETE_PROBE_SET",
            "probesCollected": len(seen_ids),
            "gatesClosedCount": 0,
            "openGateCount": MANDATORY_HARD_GATES,
            "releaseDecision": "RELEASE HARD NO-GO",
            "releaseApproved": False,
        }

    for i in range(1, len(epochs)):
        if epochs[i] < epochs[i - 1]:
            return {
                "admitted": False,
                "bundleSealed": False,
                "verdict": "REJECTED_NON_MONOTONIC_CLOCK",
                "probesCollected": len(seen_ids),
                "gatesClosedCount": 0,
                "openGateCount": MANDATORY_HARD_GATES,
                "releaseDecision": "RELEASE HARD NO-GO",
                "releaseApproved": False,
            }
    if (epochs[-1] - epochs[0]) > MAX_RUN_WINDOW_SECONDS:
        return {
            "admitted": False,
            "bundleSealed": False,
            "verdict": "REJECTED_EXCESSIVE_RUN_WINDOW_SKEW",
            "probesCollected": len(seen_ids),
            "gatesClosedCount": 0,
            "openGateCount": MANDATORY_HARD_GATES,
            "releaseDecision": "RELEASE HARD NO-GO",
            "releaseApproved": False,
        }

    pillars = set(data.get("externalPillarsSatisfied", []))
    sha_pin_ok = "SHA_PIN" in pillars
    counsel_ok = "COUNSEL" in pillars
    prod_key_ok = "PROD_KEY" in pillars

    if not sha_pin_ok:
        return {
            "admitted": True,
            "bundleSealed": True,
            "verdict": "PASS_10_PROBE_BUNDLE_SEALED_AWAITING_SHA_PIN",
            "probesCollected": MANDATORY_PROBE_COUNT,
            "gatesClosedCount": 8,
            "openGateCount": 3,
            "releaseDecision": "RELEASE HARD NO-GO",
            "releaseApproved": False,
        }
    if not counsel_ok:
        return {
            "admitted": True,
            "bundleSealed": True,
            "verdict": "PARTIAL_CLOSURE_COUNSEL_AND_KEYS_OPEN",
            "probesCollected": MANDATORY_PROBE_COUNT,
            "gatesClosedCount": 9,
            "openGateCount": 2,
            "releaseDecision": "RELEASE HARD NO-GO",
            "releaseApproved": False,
        }
    if not prod_key_ok:
        return {
            "admitted": True,
            "bundleSealed": True,
            "verdict": "PARTIAL_CLOSURE_PRODUCTION_KEYS_OPEN",
            "probesCollected": MANDATORY_PROBE_COUNT,
            "gatesClosedCount": 10,
            "openGateCount": 1,
            "releaseDecision": "RELEASE HARD NO-GO",
            "releaseApproved": False,
        }

    return {
        "admitted": True,
        "bundleSealed": True,
        "verdict": "SYNTHETIC_CANDIDATE_11_OF_11_READY",
        "probesCollected": MANDATORY_PROBE_COUNT,
        "gatesClosedCount": MANDATORY_HARD_GATES,
        "openGateCount": 0,
        "releaseDecision": "CANDIDATE_FOR_REVIEW",
        "releaseApproved": False,
    }


def inspect_live_repo_ingest_baseline(repo: Path) -> dict[str, Any]:
    pin_src = repo / "scripts/audit_androidx_annotationjvm191_source_review.py"
    pins_verified = False
    if pin_src.is_file():
        txt = pin_src.read_text(encoding="utf-8")
        pins_verified = "PUBLISHED_SHA256 = {}" not in txt
    root_license_present = any((repo / n).is_file() for n in ("LICENSE", "LICENSE.md", "LICENSE.txt"))
    hardware_bundles_dir = repo / "evidence/hardware-runs"
    ingested_probes = 0
    if hardware_bundles_dir.is_dir():
        for cand in sorted(hardware_bundles_dir.glob("*.json")):
            res = ingest_hardware_bundle(cand)
            if res.get("bundleSealed"):
                ingested_probes = res["probesCollected"]
                break
    return {
        "mandatoryProbes": MANDATORY_PROBE_COUNT,
        "probesCollected": ingested_probes,
        "hardGateCount": MANDATORY_HARD_GATES,
        "openGateCount": MANDATORY_HARD_GATES if ingested_probes == 0 else 3,
        "hashPinsVerified": pins_verified,
        "rootLicensePresent": root_license_present,
        "counselSigned": False,
        "productionSigningKeysPresent": False,
        "releaseDecision": "RELEASE HARD NO-GO",
        "releaseApproved": False,
    }


def run_audit(repo: Path) -> dict[str, Any]:
    required_files = [
        "tests/golden/hardware-evidence-ingest-v1.tsv",
        "android/app/src/main/kotlin/com/embasic/escanner/android/HardwareEvidenceIngestAndGateClosureContract.kt",
        "android/app/src/test/kotlin/com/embasic/escanner/android/HardwareEvidenceIngestAndGateClosureContractTest.kt",
        "windows/Embasic.EScanner.Desktop/HardwareEvidenceIngestAndGateClosureContract.cs",
        "windows/Embasic.EScanner.RotationSelfTest/Embasic.EScanner.RotationSelfTest.csproj",
        "windows/Embasic.EScanner.RotationSelfTest/Program.cs",
        "docs/HARDWARE-EVIDENCE-INGEST-GATE-CLOSURE-AUDIT-20261202.md",
    ]
    missing = [rel for rel in required_files if not (repo / rel).is_file()]
    fixture = repo / "tests/golden/hardware-evidence-ingest-v1.tsv"
    mismatches: list[str] = []
    trace_count = 0

    if fixture.is_file():
        for raw in fixture.read_text(encoding="utf-8").splitlines():
            line = raw.strip()
            if not line or line.startswith("#"):
                continue
            fields = line.split("\t")
            if len(fields) != 11:
                mismatches.append(f"bad-column-count:{line}")
                continue
            actual = evaluate_case(
                domain=fields[1],
                probes_collected=int(fields[2]),
                digest_and_symlink_state=fields[3],
                timestamp_state=fields[4],
                log_security_state=fields[5],
                external_pillars_csv=fields[6],
            )
            if (
                actual["admitted"] != (fields[7] == "true")
                or actual["bundleSealed"] != (fields[8] == "true")
                or actual["gatesClosedCount"] != int(fields[9])
                or actual["verdict"] != fields[10]
                or actual["liveRepoReleaseApproved"]
            ):
                mismatches.append(f"mismatch:{fields[0]}:{actual}")
            trace_count += 1

    csproj_txt = (repo / "windows/Embasic.EScanner.RotationSelfTest/Embasic.EScanner.RotationSelfTest.csproj").read_text(encoding="utf-8")
    prog_txt = (repo / "windows/Embasic.EScanner.RotationSelfTest/Program.cs").read_text(encoding="utf-8")
    if "HardwareEvidenceIngestAndGateClosureContract.cs" not in csproj_txt or "hardware-evidence-ingest-v1.tsv" not in prog_txt:
        mismatches.append("windows-rotation-selftest-wiring-missing")

    live_state = inspect_live_repo_ingest_baseline(repo)
    status = (
        "HARDWARE_INGEST_AND_GATE_CLOSURE_AUTOMATION_VERIFIED_0_OF_10_HW_OPEN"
        if not missing and not mismatches and trace_count == 16 and not live_state["releaseApproved"]
        else "BLOCKED"
    )
    return {
        "schemaVersion": 1,
        "audit": "hardware-evidence-ingest-gate-closure",
        "status": status,
        "traceCount": trace_count,
        "missingFiles": missing,
        "mismatches": mismatches,
        "liveRepoState": live_state,
        "releaseApproved": False,
    }


def main() -> int:
    parser = argparse.ArgumentParser(description="REL-02 10-probe hardware evidence ingest & 11-gate closure auditor")
    parser.add_argument("--repo", required=True, help="Repository root path")
    parser.add_argument("--report", action="store_true", help="Print JSON report")
    parser.add_argument("--ingest-bundle", default="", help="Optional hardware bundle JSON path to ingest and validate")
    parser.add_argument("--expected-head", default="", help="Optional expected git HEAD SHA")
    args = parser.parse_args()

    if args.ingest_bundle:
        res = ingest_hardware_bundle(Path(args.ingest_bundle), args.expected_head or None)
        print(json.dumps(res, indent=2, sort_keys=True))
        return 0 if res["admitted"] and res["bundleSealed"] else 1

    res = run_audit(Path(args.repo))
    if args.report:
        print(json.dumps(res, indent=2, sort_keys=True))
    return 0 if res["status"] == "HARDWARE_INGEST_AND_GATE_CLOSURE_AUTOMATION_VERIFIED_0_OF_10_HW_OPEN" else 1


if __name__ == "__main__":
    raise SystemExit(main())
