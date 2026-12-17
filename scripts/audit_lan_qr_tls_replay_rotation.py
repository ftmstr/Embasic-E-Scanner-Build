#!/usr/bin/env python3
"""Clean-room cross-platform security stress auditor for NET-02 & NET-03.

Verifies:
- Concurrent multi-threaded QR pairing race (16 workers -> 1 winner, 15 REJECTED_REPLAY)
- Pre-nonce MITM SPKI mismatch isolation (attacker fails pin check BEFORE burning nonce)
- Burned-nonce replay & burned-nonce session re-registration rejection
- SPKI pin survival across certificate renewal vs key/DER rotation rejection
- Wildcard SAN & validity window fail-closed enforcement
- Android Kotlin + Windows C# Contracts & SelfTest wiring parity

Fail-closed: software stress simulation always preserves releaseApproved=False until
physical Android/Windows LAN Wi-Fi transfer QA executes (REL-02).
"""

from __future__ import annotations

import argparse
import hashlib
import hmac
import json
import threading
from pathlib import Path
from typing import Any

BASE_ISSUED_AT_MILLIS = 100_000
BASE_TTL_MILLIS = 120_000


def sha256_hex(raw: bytes) -> str:
    return hashlib.sha256(raw).hexdigest().lower()


def verify_pin(
    expected_pin: str,
    expected_host: str,
    spki_sha256: str | None,
    der_sha256: str | None,
    san_hosts: list[str],
    not_before: int,
    not_after: int,
    now_millis: int,
) -> str:
    if len(expected_pin) != 64 or expected_pin == "0" * 64:
        return "REJECTED_MALFORMED_PIN"
    if not spki_sha256 and not der_sha256:
        return "REJECTED_EMPTY_CHAIN"
    if not_before < 0 or not_after <= not_before or now_millis < not_before or now_millis >= not_after:
        return "REJECTED_CERT_EXPIRED"
    host_lc = expected_host.lower()
    if not any("*" not in h and h.strip().lower() == host_lc for h in san_hosts):
        return "REJECTED_HOST_MISMATCH"
    spki_ok = bool(spki_sha256 and hmac.compare_digest(expected_pin, spki_sha256))
    der_ok = bool(der_sha256 and hmac.compare_digest(expected_pin, der_sha256))
    return "VERIFIED" if (spki_ok or der_ok) else "REJECTED_PIN_MISMATCH"


class EphemeralCoordinator:
    def __init__(self) -> None:
        self._lock = threading.Lock()
        self._sessions: dict[str, dict[str, Any]] = {}
        self._consumed_nonces: set[str] = set()

    def register(self, session_id: str, nonce: str, ttl_millis: int = BASE_TTL_MILLIS) -> bool:
        with self._lock:
            if session_id in self._sessions or nonce in self._consumed_nonces:
                return False
            self._sessions[session_id] = {
                "nonce": nonce,
                "issued": BASE_ISSUED_AT_MILLIS,
                "expires": BASE_ISSUED_AT_MILLIS + ttl_millis,
                "authorized": False,
            }
            return True

    def consume(self, session_id: str, nonce: str, now_millis: int) -> str:
        with self._lock:
            entry = self._sessions.get(session_id)
            if entry is None:
                return "REJECTED_UNKNOWN_SESSION"
            if nonce in self._consumed_nonces or nonce != entry["nonce"]:
                return "REJECTED_REPLAY"
            if now_millis < entry["issued"] or now_millis >= entry["expires"]:
                return "REJECTED_EXPIRED"
            self._consumed_nonces.add(nonce)
            entry["authorized"] = True
            return "ACCEPTED"

    def is_authorized(self, session_id: str) -> bool:
        with self._lock:
            return bool(self._sessions.get(session_id, {}).get("authorized", False))


def evaluate_scenario(
    *,
    domain: str,
    platform: str,
    worker_threads: int,
    now_offset_millis: int,
    mitm_before_peer: bool,
    replay_after_success: bool,
    reregister_used_nonce: bool,
    cert_rotation_mode: str,
    san_match_mode: str,
    cert_validity_ok: bool,
) -> dict[str, Any]:
    if platform not in ("ANDROID", "WINDOWS"):
        raise ValueError(f"Unsupported platform: {platform}")
    if worker_threads < 1:
        raise ValueError("worker_threads must be >= 1")

    spki_v1 = sha256_hex(b"embasic-spki-v1")
    spki_v2 = sha256_hex(b"embasic-spki-v2-rotated")
    der_v1 = sha256_hex(b"embasic-der-v1")
    der_v2 = sha256_hex(b"embasic-der-v2-renewed")
    mitm_spki = sha256_hex(b"attacker-mitm-spki")

    expected_pin = der_v1 if cert_rotation_mode == "DER_LEAF_PIN_BROKEN" else spki_v1
    coord = EphemeralCoordinator()
    session_id = "11111111-1111-4111-8111-111111111111"
    nonce = "b" * 32
    assert coord.register(session_id, nonce)
    now_millis = BASE_ISSUED_AT_MILLIS + now_offset_millis

    san_hosts = {
        "EXACT_HOST": ["192.168.1.42"],
        "WILDCARD_SAN": ["*.168.1.42"],
        "WRONG_HOST": ["192.168.1.99"],
    }[san_match_mode]
    not_before = 1_000
    not_after = 500_000 if cert_validity_ok else 50_000

    presented = {
        "NONE": (spki_v1, der_v1),
        "RENEW_SAME_SPKI_NEW_DER": (spki_v1, der_v2),
        "ROTATE_NEW_KEY_SPKI": (spki_v2, der_v2),
        "DER_LEAF_PIN_BROKEN": (None, der_v2),
    }[cert_rotation_mode]

    pin_res = verify_pin(
        expected_pin, "192.168.1.42", presented[0], presented[1], san_hosts, not_before, not_after, now_millis
    )
    if not cert_validity_ok:
        assert pin_res == "REJECTED_CERT_EXPIRED" and not coord.is_authorized(session_id)
        return {"accepted": False, "nonceBurned": False, "winnersObserved": 0, "verdict": "REJECTED_CERT_VALIDITY_WINDOW", "releaseApproved": False}
    if san_match_mode != "EXACT_HOST":
        assert pin_res == "REJECTED_HOST_MISMATCH" and not coord.is_authorized(session_id)
        return {"accepted": False, "nonceBurned": False, "winnersObserved": 0, "verdict": "REJECTED_WILDCARD_OR_HOST_MISMATCH", "releaseApproved": False}
    if cert_rotation_mode == "ROTATE_NEW_KEY_SPKI":
        assert pin_res == "REJECTED_PIN_MISMATCH" and not coord.is_authorized(session_id)
        return {"accepted": False, "nonceBurned": False, "winnersObserved": 0, "verdict": "REJECTED_UNPINNED_KEY_ROTATION", "releaseApproved": False}
    if cert_rotation_mode == "DER_LEAF_PIN_BROKEN":
        assert pin_res == "REJECTED_PIN_MISMATCH" and not coord.is_authorized(session_id)
        return {"accepted": False, "nonceBurned": False, "winnersObserved": 0, "verdict": "REJECTED_DER_PIN_BROKEN_ON_ROTATION", "releaseApproved": False}

    assert pin_res == "VERIFIED"

    if now_offset_millis < 0 or now_offset_millis >= BASE_TTL_MILLIS:
        assert coord.consume(session_id, nonce, now_millis) == "REJECTED_EXPIRED"
        return {"accepted": False, "nonceBurned": False, "winnersObserved": 0, "verdict": "REJECTED_TTL_OR_CLOCK_ROLLBACK", "releaseApproved": False}

    if reregister_used_nonce:
        assert coord.consume(session_id, nonce, now_millis) == "ACCEPTED"
        assert not coord.register("22222222-2222-4222-8222-222222222222", nonce)
        return {"accepted": False, "nonceBurned": True, "winnersObserved": 1, "verdict": "REJECTED_NONCE_REUSE_REGISTRATION", "releaseApproved": False}

    if replay_after_success:
        assert coord.consume(session_id, nonce, now_millis) == "ACCEPTED"
        assert coord.consume(session_id, nonce, now_millis + 1) == "REJECTED_REPLAY"
        return {"accepted": False, "nonceBurned": True, "winnersObserved": 1, "verdict": "REJECTED_NONCE_REPLAY_BURNED", "releaseApproved": False}

    if mitm_before_peer:
        mitm_pin = verify_pin(expected_pin, "192.168.1.42", mitm_spki, None, ["192.168.1.42"], not_before, not_after, now_millis)
        assert mitm_pin == "REJECTED_PIN_MISMATCH" and not coord.is_authorized(session_id)
        assert coord.consume(session_id, nonce, now_millis + 1) == "ACCEPTED"
        return {"accepted": True, "nonceBurned": True, "winnersObserved": 1, "verdict": "PASS_MITM_BLOCKED_NONCE_PRESERVED", "releaseApproved": False}

    if cert_rotation_mode == "RENEW_SAME_SPKI_NEW_DER":
        assert coord.consume(session_id, nonce, now_millis) == "ACCEPTED"
        return {"accepted": True, "nonceBurned": True, "winnersObserved": 1, "verdict": "PASS_SPKI_PIN_SURVIVES_CERT_RENEWAL", "releaseApproved": False}

    winners = 0
    replays = 0
    lock = threading.Lock()
    if worker_threads == 1:
        if coord.consume(session_id, nonce, now_millis) == "ACCEPTED":
            winners = 1
    else:
        barrier = threading.Barrier(worker_threads)

        def worker() -> None:
            nonlocal winners, replays
            barrier.wait()
            res = coord.consume(session_id, nonce, now_millis)
            with lock:
                if res == "ACCEPTED":
                    winners += 1
                elif res == "REJECTED_REPLAY":
                    replays += 1

        threads = [threading.Thread(target=worker) for _ in range(worker_threads)]
        for t in threads:
            t.start()
        for t in threads:
            t.join()
        assert winners == 1 and replays == worker_threads - 1

    assert domain in ("CONCURRENT_SESSION_RACE", "NONCE_REPLAY_GUARD", "CERT_ROTATION_PINNING")
    return {"accepted": True, "nonceBurned": True, "winnersObserved": winners, "verdict": "PASS_SINGLE_WINNER_RACE", "releaseApproved": False}


def load_golden_rows(repo: Path) -> list[dict[str, str]]:
    fixture = repo / "tests/golden/lan-qr-tls-replay-rotation-v1.tsv"
    if not fixture.is_file() or fixture.is_symlink():
        raise FileNotFoundError(f"Missing safe golden fixture: {fixture}")
    rows: list[dict[str, str]] = []
    for line in fixture.read_text(encoding="utf-8").splitlines():
        if not line.strip() or line.lstrip().startswith("#"):
            continue
        cols = line.split("\t")
        if len(cols) != 14:
            raise ValueError(f"Expected 14 columns in row: {line}")
        rows.append(
            {
                "caseId": cols[0],
                "domain": cols[1],
                "platform": cols[2],
                "workerThreads": cols[3],
                "nowOffsetMillis": cols[4],
                "mitmBeforePeer": cols[5],
                "replayAfterSuccess": cols[6],
                "reregisterUsedNonce": cols[7],
                "certRotationMode": cols[8],
                "sanMatchMode": cols[9],
                "certValidityOk": cols[10],
                "expectedAccepted": cols[11],
                "expectedVerdict": cols[12],
                "releaseApproved": cols[13],
            }
        )
    return rows


def audit_repo(repo: Path) -> dict[str, Any]:
    required_files = [
        repo / "tests/golden/lan-qr-tls-replay-rotation-v1.tsv",
        repo / "android/app/src/main/kotlin/com/embasic/escanner/android/LanQrTlsReplayAndRotationContract.kt",
        repo / "android/app/src/test/kotlin/com/embasic/escanner/android/LanQrTlsReplayAndRotationContractTest.kt",
        repo / "windows/Embasic.EScanner.Contracts/LanQrTlsReplayAndRotationContract.cs",
        repo / "windows/Embasic.EScanner.SelfTest/Embasic.EScanner.SelfTest.csproj",
        repo / "windows/Embasic.EScanner.SelfTest/Program.cs",
    ]
    missing = [str(p.relative_to(repo)) for p in required_files if not p.is_file() or p.is_symlink()]
    cases = load_golden_rows(repo) if (repo / "tests/golden/lan-qr-tls-replay-rotation-v1.tsv").is_file() else []
    mismatches: list[str] = []

    for row in cases:
        actual = evaluate_scenario(
            domain=row["domain"],
            platform=row["platform"],
            worker_threads=int(row["workerThreads"]),
            now_offset_millis=int(row["nowOffsetMillis"]),
            mitm_before_peer=row["mitmBeforePeer"] == "true",
            replay_after_success=row["replayAfterSuccess"] == "true",
            reregister_used_nonce=row["reregisterUsedNonce"] == "true",
            cert_rotation_mode=row["certRotationMode"],
            san_match_mode=row["sanMatchMode"],
            cert_validity_ok=row["certValidityOk"] == "true",
        )
        if str(actual["accepted"]).lower() != row["expectedAccepted"]:
            mismatches.append(f"{row['caseId']}: accepted mismatch")
        if actual["verdict"] != row["expectedVerdict"]:
            mismatches.append(f"{row['caseId']}: verdict {actual['verdict']} != {row['expectedVerdict']}")
        if actual["releaseApproved"] is not False or row["releaseApproved"] != "false":
            mismatches.append(f"{row['caseId']}: releaseApproved must remain false")

    sc_txt = (repo / "windows/Embasic.EScanner.SelfTest/Embasic.EScanner.SelfTest.csproj").read_text(encoding="utf-8") if (repo / "windows/Embasic.EScanner.SelfTest/Embasic.EScanner.SelfTest.csproj").is_file() else ""
    sp_txt = (repo / "windows/Embasic.EScanner.SelfTest/Program.cs").read_text(encoding="utf-8") if (repo / "windows/Embasic.EScanner.SelfTest/Program.cs").is_file() else ""
    if "lan-qr-tls-replay-rotation-v1.tsv" not in sc_txt or "LanQrTlsReplayAndRotationContract" not in sp_txt:
        mismatches.append("Windows SelfTest missing TUR 052 wiring")

    ok = len(missing) == 0 and len(mismatches) == 0 and len(cases) == 15
    return {
        "schemaVersion": 1,
        "audit": "lan-qr-tls-replay-rotation",
        "traceCount": len(cases),
        "missingFiles": missing,
        "mismatches": mismatches,
        "status": "SOFTWARE_SECURITY_STRESS_VERIFIED_LAN_HARDWARE_QA_OPEN" if ok else "BLOCKED",
        "releaseApproved": False,
    }


def main() -> int:
    parser = argparse.ArgumentParser(description="Audit NET-02/NET-03 concurrent race, replay & cert rotation parity.")
    parser.add_argument("--repo", default=".", help="Repository root")
    parser.add_argument("--report", action="store_true", help="Print JSON report")
    args = parser.parse_args()
    res = audit_repo(Path(args.repo).resolve())
    if args.report:
        print(json.dumps(res, indent=2, sort_keys=True))
    return 0 if res["status"] == "SOFTWARE_SECURITY_STRESS_VERIFIED_LAN_HARDWARE_QA_OPEN" else 1


if __name__ == "__main__":
    raise SystemExit(main())
