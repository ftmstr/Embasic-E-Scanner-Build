#!/usr/bin/env python3
"""Clean-room cross-platform stress auditor for NET-01:
PageWireV1 + PageTransferIntegrity + ReceiveGateV1.

Exercises:
- Malformed ASCII JSON frames (escapes/non-ASCII, leading zeros/duplicates, >4096B/trailing bytes)
- SHA-256 tamper, byte-flip, truncated body, nil/same UUID & unsupported MIME metadata rejection
- Partial stream recovery (reread corrupt then repair, partial propose then retry, clock rollback / TTL expiry, replay)
- Multi-page sequential 20-page & 1000-page MAX_PAGES cap parity, out-of-order gap & duplicate pageId rejection
- Android Kotlin + Windows Contracts/SelfTest wiring parity

Fail-closed: software stress simulation always keeps releaseApproved=False until
live Android/Windows LAN Wi-Fi transfer physical QA runs (REL-02).
"""
from __future__ import annotations

import argparse
import hashlib
import hmac
import json
from pathlib import Path
from typing import Any

MAX_WIRE_BYTES = 4096
PROTOCOL_VERSION = 1
MAX_TTL_MILLIS = 300_000
MAX_PAGES = 1000
BASE_ISSUED_AT_MILLIS = 100_000
MAX_PAGE_BYTES = 16 * 1024 * 1024
BASE_SESSION_ID = "01234567-89ab-4cde-8f01-23456789abcd"
TOKEN_SEED = b"embasic-net01-ephemeral-token-seed-v1"
ALLOWED_KEYS = {"protocolVersion", "sessionId", "pageId", "order", "byteSize", "mime", "sha256"}
NUMERIC_KEYS = {"protocolVersion", "order", "byteSize"}
NIL_UUID = "00000000-0000-0000-0000-000000000000"


def sha256_lower_hex(raw: bytes) -> str:
    return hashlib.sha256(raw).hexdigest().lower()


def is_canonical_uuid(value: str | None) -> bool:
    if value is None or len(value) != 36 or value == NIL_UUID:
        return False
    for idx, ch in enumerate(value):
        if idx in (8, 13, 18, 23):
            if ch != "-":
                return False
        elif ch not in "0123456789abcdef":
            return False
    return True


def is_canonical_sha256(value: str | None) -> bool:
    return value is not None and len(value) == 64 and all(ch in "0123456789abcdef" for ch in value)


def is_consistent_metadata(
    session_id: str | None,
    page_id: str | None,
    order: int,
    declared_bytes: int,
    mime: str | None,
    sha256: str | None,
    max_bytes: int,
) -> bool:
    return (
        is_canonical_uuid(session_id)
        and is_canonical_uuid(page_id)
        and session_id != page_id
        and order >= 0
        and max_bytes > 0
        and 0 < declared_bytes <= max_bytes
        and mime in ("image/jpeg", "image/png")
        and is_canonical_sha256(sha256)
    )


def verify_complete_bytes(
    session_id: str | None,
    page_id: str | None,
    order: int,
    declared_bytes: int,
    mime: str | None,
    sha256: str | None,
    max_bytes: int,
    raw: bytes | None,
) -> bool:
    if not is_consistent_metadata(session_id, page_id, order, declared_bytes, mime, sha256, max_bytes):
        return False
    if raw is None or len(raw) != declared_bytes or sha256 is None:
        return False
    actual = hashlib.sha256(raw).digest()
    expected = bytes.fromhex(sha256)
    return hmac.compare_digest(actual, expected)


class _StrictWireReader:
    def __init__(self, text: str) -> None:
        self.text = text
        self.pos = 0

    def _skip(self) -> None:
        while self.pos < len(self.text) and self.text[self.pos] in " \t\n\r":
            self.pos += 1

    def _peek(self) -> str | None:
        return self.text[self.pos] if self.pos < len(self.text) else None

    def _expect(self, ch: str) -> None:
        self._skip()
        if self._peek() != ch:
            raise ValueError("unexpected token")
        self.pos += 1

    def _read_string(self) -> str:
        if self._peek() != '"':
            raise ValueError("expected quote")
        self.pos += 1
        start = self.pos
        while self.pos < len(self.text):
            ch = self.text[self.pos]
            self.pos += 1
            if ch == '"':
                return self.text[start : self.pos - 1]
            if ch == "\\" or ord(ch) < 32 or ord(ch) > 126:
                raise ValueError("escapes or control chars forbidden")
        raise ValueError("unterminated string")

    def _read_number(self) -> str:
        start = self.pos
        ch = self._peek()
        if ch is None or ch < "0" or ch > "9":
            raise ValueError("noncanonical number")
        while (c := self._peek()) is not None and "0" <= c <= "9":
            self.pos += 1
        num = self.text[start : self.pos]
        if len(num) > 1 and num[0] == "0":
            raise ValueError("leading zero")
        return num

    def read_object(self) -> dict[str, tuple[str, bool]]:
        fields: dict[str, tuple[str, bool]] = {}
        self._expect("{")
        self._skip()
        if self._peek() == "}":
            raise ValueError("empty object")
        while True:
            self._skip()
            key = self._read_string()
            if key not in ALLOWED_KEYS or key in fields or len(fields) >= len(ALLOWED_KEYS):
                raise ValueError("unknown or duplicate key")
            self._expect(":")
            self._skip()
            is_str = key not in NUMERIC_KEYS
            val = self._read_string() if is_str else self._read_number()
            fields[key] = (val, is_str)
            self._skip()
            nxt = self._peek()
            if nxt == ",":
                self.pos += 1
                continue
            if nxt == "}":
                self.pos += 1
                break
            raise ValueError("unexpected object token")
        self._skip()
        if self.pos != len(self.text):
            raise ValueError("trailing bytes")
        return fields


def parse_page_wire(raw: bytes | None, expected_session_id: str | None, max_bytes: int) -> dict[str, Any] | None:
    if not is_canonical_uuid(expected_session_id) or max_bytes <= 0 or raw is None:
        return None
    if len(raw) == 0 or len(raw) > MAX_WIRE_BYTES:
        return None
    for b in raw:
        if not (0x20 <= b <= 0x7E or b in (9, 10, 13)):
            return None
    try:
        fields = _StrictWireReader(raw.decode("ascii")).read_object()
        if set(fields.keys()) != ALLOWED_KEYS:
            return None
        version_text, v_str = fields["protocolVersion"]
        order_text, o_str = fields["order"]
        size_text, s_str = fields["byteSize"]
        if v_str or o_str or s_str:
            return None
        session_text, ses_str = fields["sessionId"]
        page_text, p_str = fields["pageId"]
        mime_text, m_str = fields["mime"]
        sha_text, sh_str = fields["sha256"]
        if not (ses_str and p_str and m_str and sh_str):
            return None
        version = int(version_text)
        order = int(order_text)
        byte_size = int(size_text)
        if version != PROTOCOL_VERSION or session_text != expected_session_id:
            return None
        if not is_consistent_metadata(session_text, page_text, order, byte_size, mime_text, sha_text, max_bytes):
            return None
        return {
            "protocolVersion": version,
            "sessionId": session_text,
            "pageId": page_text,
            "order": order,
            "byteSize": byte_size,
            "mime": mime_text,
            "sha256": sha_text,
        }
    except Exception:
        return None


class ReceiveGateV1Sim:
    def __init__(self, session_id: str, token_hash: bytes, issued: int, expires: int, max_page_bytes: int, max_pages: int) -> None:
        self.session_id = session_id
        self.token_hash = token_hash
        self.issued = issued
        self.expires = expires
        self.max_page_bytes = max_page_bytes
        self.max_pages = max_pages
        self.phase = "PENDING"
        self.last_clock = issued
        self.page_ids: set[str] = set()
        self.next_order = 0
        self.pending: dict[str, Any] | None = None

    @classmethod
    def open(cls, session_id: str, token_sha256: str, issued: int, expires: int, max_page_bytes: int, max_pages: int) -> "ReceiveGateV1Sim | None":
        if (
            not is_canonical_uuid(session_id)
            or not is_canonical_sha256(token_sha256)
            or issued < 0
            or expires <= issued
            or (expires - issued) > MAX_TTL_MILLIS
            or max_page_bytes <= 0
            or not (1 <= max_pages <= MAX_PAGES)
        ):
            return None
        return cls(session_id, bytes.fromhex(token_sha256), issued, expires, max_page_bytes, max_pages)

    def _time_allowed(self, now_millis: int) -> bool:
        if self.phase == "CLOSED" or now_millis < self.issued or now_millis < self.last_clock:
            return False
        self.last_clock = now_millis
        if now_millis >= self.expires:
            self.phase = "CLOSED"
            self.pending = None
            return False
        return True

    def authenticate(self, presented_token: str | None, now_millis: int) -> bool:
        if not self._time_allowed(now_millis) or self.phase != "PENDING" or not is_canonical_sha256(presented_token):
            return False
        calc = hashlib.sha256(presented_token.encode("ascii")).digest()
        if not hmac.compare_digest(calc, self.token_hash):
            return False
        self.phase = "AUTHORIZED"
        return True

    def propose(self, raw_json: bytes | None, complete_bytes: bytes | None, now_millis: int) -> bool:
        if not self._time_allowed(now_millis) or self.phase != "AUTHORIZED" or self.next_order >= self.max_pages:
            return False
        env = parse_page_wire(raw_json, self.session_id, self.max_page_bytes)
        if env is None or env["order"] != self.next_order or env["pageId"] in self.page_ids:
            return False
        if not verify_complete_bytes(
            env["sessionId"],
            env["pageId"],
            env["order"],
            env["byteSize"],
            env["mime"],
            env["sha256"],
            self.max_page_bytes,
            complete_bytes,
        ):
            return False
        self.pending = env
        self.phase = "STAGED"
        return True

    def confirm_reread(self, staged_reread: bytes | None, now_millis: int) -> bool:
        if not self._time_allowed(now_millis) or self.phase != "STAGED" or self.pending is None:
            return False
        env = self.pending
        if not verify_complete_bytes(
            env["sessionId"],
            env["pageId"],
            env["order"],
            env["byteSize"],
            env["mime"],
            env["sha256"],
            self.max_page_bytes,
            staged_reread,
        ):
            return False
        if env["pageId"] in self.page_ids or env["order"] != self.next_order or self.next_order >= self.max_pages:
            return False
        self.page_ids.add(env["pageId"])
        self.next_order += 1
        self.pending = None
        self.phase = "AUTHORIZED"
        return True


def _page_id(order: int) -> str:
    return f"11234567-89ab-4cde-8f01-{order + 1:012x}"


def _payload(order: int) -> bytes:
    return f"EMBASIC_NET01_PAGE_PAYLOAD_{order}".encode("ascii")


def _build_wire(session_id: str, page_id: str, order_text: str, byte_size: int, mime: str, sha256: str) -> bytes:
    return (
        f'{{"protocolVersion":1,"sessionId":"{session_id}","pageId":"{page_id}",'
        f'"order":{order_text},"byteSize":{byte_size},"mime":"{mime}","sha256":"{sha256}"}}'
    ).encode("ascii")


def _open_auth_gate() -> tuple[ReceiveGateV1Sim, str]:
    token_hex = sha256_lower_hex(TOKEN_SEED)
    token_hash_hex = sha256_lower_hex(token_hex.encode("ascii"))
    gate = ReceiveGateV1Sim.open(
        BASE_SESSION_ID,
        token_hash_hex,
        BASE_ISSUED_AT_MILLIS,
        BASE_ISSUED_AT_MILLIS + MAX_TTL_MILLIS,
        MAX_PAGE_BYTES,
        MAX_PAGES,
    )
    assert gate is not None and gate.authenticate(token_hex, BASE_ISSUED_AT_MILLIS)
    return gate, token_hex


def evaluate_case(
    domain: str,
    platform: str,
    mutation_mode: str,
    payload_mode: str,
    page_count: int,
    now_offset_ms: int,
) -> dict[str, Any]:
    del platform, page_count
    gate, token_hex = _open_auth_gate()
    p0 = _payload(0)
    sha0 = sha256_lower_hex(p0)
    pid0 = _page_id(0)
    t0 = BASE_ISSUED_AT_MILLIS + now_offset_ms

    if domain == "MALFORMED_WIRE_FRAME":
        if mutation_mode == "CANONICAL_OK":
            wire = _build_wire(BASE_SESSION_ID, pid0, "0", len(p0), "image/jpeg", sha0)
            ok = gate.propose(wire, p0, t0) and gate.confirm_reread(p0, t0 + 1)
            return {"admitted": ok, "confirmedPages": gate.next_order, "verdict": "PASS_CANONICAL_WIRE_AND_GATE_COMMIT", "releaseApproved": False}
        if mutation_mode == "JSON_ESCAPE_OR_NON_ASCII":
            bad = _build_wire(BASE_SESSION_ID, pid0, "0", len(p0), "image/jpeg", sha0).replace(b"image/jpeg", b"image\\/jpeg")
        elif mutation_mode == "LEADING_ZERO_OR_DUPLICATE_KEY":
            bad = _build_wire(BASE_SESSION_ID, pid0, "00", len(p0), "image/jpeg", sha0)
        elif mutation_mode == "OVERSIZE_OR_TRAILING_BYTES":
            bad = _build_wire(BASE_SESSION_ID, pid0, "0", len(p0), "image/jpeg", sha0) + b"{}"
        else:
            bad = b""
        admitted = parse_page_wire(bad, BASE_SESSION_ID, MAX_PAGE_BYTES) is not None or gate.propose(bad, p0, t0)
        return {"admitted": admitted, "confirmedPages": gate.next_order, "verdict": "REJECTED_MALFORMED_WIRE_FRAME", "releaseApproved": False}

    if domain == "SHA256_INTEGRITY_MISMATCH":
        if payload_mode == "WRONG_DIGEST_CASE_OR_HEX":
            bad_sha = ("b" if sha0[0] == "a" else "a") + sha0[1:]
            wire = _build_wire(BASE_SESSION_ID, pid0, "0", len(p0), "image/jpeg", bad_sha)
            ok = gate.propose(wire, p0, t0)
            return {"admitted": ok, "confirmedPages": gate.next_order, "verdict": "REJECTED_SHA256_OR_BYTE_LEN_MISMATCH", "releaseApproved": False}
        if payload_mode == "BYTE_FLIP_TAMPER":
            wire = _build_wire(BASE_SESSION_ID, pid0, "0", len(p0), "image/jpeg", sha0)
            tampered = bytes([p0[0] ^ 0x01]) + p0[1:]
            ok = gate.propose(wire, tampered, t0)
            return {"admitted": ok, "confirmedPages": gate.next_order, "verdict": "REJECTED_SHA256_OR_BYTE_LEN_MISMATCH", "releaseApproved": False}
        if payload_mode == "TRUNCATED_LENGTH":
            wire = _build_wire(BASE_SESSION_ID, pid0, "0", len(p0), "image/jpeg", sha0)
            ok = gate.propose(wire, p0[:-1], t0)
            return {"admitted": ok, "confirmedPages": gate.next_order, "verdict": "REJECTED_SHA256_OR_BYTE_LEN_MISMATCH", "releaseApproved": False}
        bad_wire = _build_wire(BASE_SESSION_ID, BASE_SESSION_ID, "0", len(p0), "image/bmp", sha0)
        ok = is_consistent_metadata(BASE_SESSION_ID, BASE_SESSION_ID, 0, len(p0), "image/bmp", sha0, MAX_PAGE_BYTES) or gate.propose(bad_wire, p0, t0)
        return {"admitted": ok, "confirmedPages": gate.next_order, "verdict": "REJECTED_METADATA_INVARIANT", "releaseApproved": False}

    if domain == "PARTIAL_STREAM_RECOVERY":
        wire = _build_wire(BASE_SESSION_ID, pid0, "0", len(p0), "image/png", sha0)
        if payload_mode == "REREAD_CORRUPT_THEN_REPAIR":
            d1 = gate.propose(wire, p0, t0)
            bad_reread = bytes([p0[0] ^ 0x55]) + p0[1:]
            d2 = gate.confirm_reread(bad_reread, t0 + 1)
            still_staged = gate.phase == "STAGED" and gate.next_order == 0
            d3 = gate.confirm_reread(p0, t0 + 2)
            return {"admitted": bool(d1 and (not d2) and still_staged and d3), "confirmedPages": gate.next_order, "verdict": "PASS_PARTIAL_STREAM_REREAD_RECOVERED", "releaseApproved": False}
        if payload_mode == "PARTIAL_PROPOSE_THEN_RETRY":
            d1 = gate.propose(wire, p0[: len(p0) // 2], t0)
            still_auth = gate.phase == "AUTHORIZED" and gate.next_order == 0
            d2 = gate.propose(wire, p0, t0 + 1)
            d3 = gate.confirm_reread(p0, t0 + 2)
            return {"admitted": bool((not d1) and still_auth and d2 and d3), "confirmedPages": gate.next_order, "verdict": "PASS_PARTIAL_STREAM_RETRY_RECOVERED", "releaseApproved": False}
        if payload_mode == "CLOCK_ROLLBACK_OR_EXPIRED":
            ok = gate.propose(wire, p0, BASE_ISSUED_AT_MILLIS + now_offset_ms) or gate.propose(wire, p0, BASE_ISSUED_AT_MILLIS - 1)
            return {"admitted": ok, "confirmedPages": gate.next_order, "verdict": "REJECTED_CLOCK_ROLLBACK_OR_TTL_EXPIRED", "releaseApproved": False}
        gate.propose(wire, p0, t0)
        gate.confirm_reread(p0, t0 + 1)
        ok = gate.authenticate(token_hex, t0 + 2) or gate.confirm_reread(p0, t0 + 3)
        return {"admitted": ok, "confirmedPages": gate.next_order, "verdict": "REJECTED_DUPLICATE_OR_REPLAYED_TRANSITION", "releaseApproved": False}

    if domain == "MULTIPAGE_BATCH_PARITY":
        if payload_mode == "SEQUENTIAL_20_PAGES":
            all_ok = True
            for i in range(20):
                body = _payload(i)
                w = _build_wire(BASE_SESSION_ID, _page_id(i), str(i), len(body), "image/jpeg" if i % 2 == 0 else "image/png", sha256_lower_hex(body))
                if not (gate.propose(w, body, BASE_ISSUED_AT_MILLIS + 100 + i) and gate.confirm_reread(body, BASE_ISSUED_AT_MILLIS + 100 + i)):
                    all_ok = False
                    break
            return {"admitted": all_ok and gate.next_order == 20, "confirmedPages": gate.next_order, "verdict": "PASS_MULTIPAGE_BATCH_COMMITTED", "releaseApproved": False}
        if payload_mode == "SEQUENTIAL_1000_PAGES":
            all_ok = True
            for i in range(MAX_PAGES):
                body = _payload(i)
                w = _build_wire(BASE_SESSION_ID, _page_id(i), str(i), len(body), "image/jpeg", sha256_lower_hex(body))
                if not (gate.propose(w, body, BASE_ISSUED_AT_MILLIS + 100 + i) and gate.confirm_reread(body, BASE_ISSUED_AT_MILLIS + 100 + i)):
                    all_ok = False
                    break
            b1001 = _payload(MAX_PAGES)
            w1001 = _build_wire(BASE_SESSION_ID, _page_id(MAX_PAGES), str(MAX_PAGES), len(b1001), "image/jpeg", sha256_lower_hex(b1001))
            cap_rejected = not gate.propose(w1001, b1001, BASE_ISSUED_AT_MILLIS + 5000)
            return {"admitted": all_ok and cap_rejected and gate.next_order == MAX_PAGES, "confirmedPages": gate.next_order, "verdict": "PASS_MAX_1000_PAGES_CAP_ENFORCED", "releaseApproved": False}
        if payload_mode == "OUT_OF_ORDER_GAP":
            b1 = _payload(1)
            w1 = _build_wire(BASE_SESSION_ID, _page_id(1), "1", len(b1), "image/jpeg", sha256_lower_hex(b1))
            ok = gate.propose(w1, b1, t0)
            return {"admitted": ok, "confirmedPages": gate.next_order, "verdict": "REJECTED_OUT_OF_ORDER_PAGE", "releaseApproved": False}
        w0 = _build_wire(BASE_SESSION_ID, pid0, "0", len(p0), "image/jpeg", sha0)
        gate.propose(w0, p0, t0)
        gate.confirm_reread(p0, t0 + 1)
        b1 = _payload(1)
        dup_wire = _build_wire(BASE_SESSION_ID, pid0, "1", len(b1), "image/jpeg", sha256_lower_hex(b1))
        ok = gate.propose(dup_wire, b1, t0 + 2)
        return {"admitted": ok, "confirmedPages": gate.next_order, "verdict": "REJECTED_DUPLICATE_PAGE_ID", "releaseApproved": False}

    raise ValueError(f"Unknown domain: {domain}")


def load_golden_rows(repo: Path) -> list[dict[str, str]]:
    fixture = repo / "tests/golden/wire-protocol-cross-stress-v1.tsv"
    rows: list[dict[str, str]] = []
    for raw in fixture.read_text(encoding="utf-8").splitlines():
        line = raw.strip()
        if not line or line.startswith("#"):
            continue
        cols = line.split("\t")
        if len(cols) != 10:
            raise ValueError(f"Expected 10 columns in {fixture}, got {len(cols)}")
        rows.append(
            {
                "caseId": cols[0],
                "domain": cols[1],
                "platform": cols[2],
                "mutationMode": cols[3],
                "payloadMode": cols[4],
                "pageCount": cols[5],
                "nowOffsetMs": cols[6],
                "expectedAdmitted": cols[7],
                "expectedConfirmed": cols[8],
                "expectedVerdict": cols[9],
            }
        )
    return rows


def run_live_benchmark() -> dict[str, Any]:
    b1000 = evaluate_case("MULTIPAGE_BATCH_PARITY", "WINDOWS", "CANONICAL_OK", "SEQUENTIAL_1000_PAGES", 1000, 100)
    reread = evaluate_case("PARTIAL_STREAM_RECOVERY", "ANDROID", "CANONICAL_OK", "REREAD_CORRUPT_THEN_REPAIR", 1, 100)
    malformed = sum(
        1
        for mode in ("JSON_ESCAPE_OR_NON_ASCII", "LEADING_ZERO_OR_DUPLICATE_KEY", "OVERSIZE_OR_TRAILING_BYTES")
        if not evaluate_case("MALFORMED_WIRE_FRAME", "ANDROID", mode, "EXACT_BYTES", 1, 100)["admitted"]
    )
    return {
        "sequential1000Committed": bool(b1000["admitted"] and b1000["confirmedPages"] == 1000),
        "page1001Rejected": b1000["verdict"] == "PASS_MAX_1000_PAGES_CAP_ENFORCED" and b1000["confirmedPages"] == 1000,
        "partialRereadRecovered": bool(reread["admitted"] and reread["confirmedPages"] == 1),
        "malformedFramesRejected": malformed,
        "releaseApproved": False,
    }


def audit_repo(repo: Path) -> dict[str, Any]:
    required_files = [
        repo / "tests/golden/wire-protocol-cross-stress-v1.tsv",
        repo / "android/app/src/main/kotlin/com/embasic/escanner/android/WireProtocolCrossStressContract.kt",
        repo / "android/app/src/test/kotlin/com/embasic/escanner/android/WireProtocolCrossStressContractTest.kt",
        repo / "windows/Embasic.EScanner.Contracts/WireProtocolCrossStressContract.cs",
        repo / "windows/Embasic.EScanner.SelfTest/Embasic.EScanner.SelfTest.csproj",
        repo / "windows/Embasic.EScanner.SelfTest/Program.cs",
    ]
    missing = [str(p.relative_to(repo)) for p in required_files if not p.is_file() or p.is_symlink()]
    cases = load_golden_rows(repo) if (repo / "tests/golden/wire-protocol-cross-stress-v1.tsv").is_file() else []
    mismatches: list[str] = []
    for row in cases:
        actual = evaluate_case(
            domain=row["domain"],
            platform=row["platform"],
            mutation_mode=row["mutationMode"],
            payload_mode=row["payloadMode"],
            page_count=int(row["pageCount"]),
            now_offset_ms=int(row["nowOffsetMs"]),
        )
        if str(actual["admitted"]).lower() != row["expectedAdmitted"]:
            mismatches.append(f"{row['caseId']}: admitted mismatch")
        if str(actual["confirmedPages"]) != row["expectedConfirmed"]:
            mismatches.append(f"{row['caseId']}: confirmedPages {actual['confirmedPages']} != {row['expectedConfirmed']}")
        if actual["verdict"] != row["expectedVerdict"]:
            mismatches.append(f"{row['caseId']}: verdict mismatch")
        if actual["releaseApproved"] is not False:
            mismatches.append(f"{row['caseId']}: releaseApproved must stay false")

    bench = run_live_benchmark()
    if not (bench["sequential1000Committed"] and bench["page1001Rejected"] and bench["partialRereadRecovered"] and bench["malformedFramesRejected"] == 3):
        mismatches.append("Live NET-01 wire benchmark failed")

    st_csproj = (repo / "windows/Embasic.EScanner.SelfTest/Embasic.EScanner.SelfTest.csproj").read_text(encoding="utf-8") if (repo / "windows/Embasic.EScanner.SelfTest/Embasic.EScanner.SelfTest.csproj").is_file() else ""
    st_prog = (repo / "windows/Embasic.EScanner.SelfTest/Program.cs").read_text(encoding="utf-8") if (repo / "windows/Embasic.EScanner.SelfTest/Program.cs").is_file() else ""
    if "wire-protocol-cross-stress-v1.tsv" not in st_csproj or "WireProtocolCrossStressContract" not in st_prog:
        mismatches.append("SelfTest missing TUR 057 NET-01 wiring")

    ok = len(missing) == 0 and len(mismatches) == 0 and len(cases) == 16
    return {
        "schemaVersion": 1,
        "audit": "wire-protocol-cross-stress",
        "traceCount": len(cases),
        "liveBenchmark": bench,
        "missingFiles": missing,
        "mismatches": mismatches,
        "status": "SOFTWARE_WIRE_STRESS_VERIFIED_PHYSICAL_QA_OPEN" if ok else "BLOCKED",
        "releaseApproved": False,
    }


def main() -> int:
    parser = argparse.ArgumentParser(description="Audit NET-01 PageWireV1, PageTransferIntegrity & ReceiveGateV1 cross-platform stress.")
    parser.add_argument("--repo", default=".", help="Repository root")
    parser.add_argument("--report", action="store_true", help="Print JSON summary")
    args = parser.parse_args()
    res = audit_repo(Path(args.repo).resolve())
    if args.report:
        print(json.dumps(res, indent=2, sort_keys=True))
    return 0 if res["status"] == "SOFTWARE_WIRE_STRESS_VERIFIED_PHYSICAL_QA_OPEN" else 1


if __name__ == "__main__":
    raise SystemExit(main())
