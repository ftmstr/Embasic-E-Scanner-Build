# Embasic E-Scanner — NET-01 Wire, Transfer Integrity & Receive Gate Cross Stress Audit (2026-12-02)

- **Scope**: Shared `PageWireV1`, `PageTransferIntegrity`, and `ReceiveGateV1` cross-platform stress suite (`WPCS-01`..`WPCS-16`).
- **Platforms Covered**:
  - Android: `WireProtocolCrossStressContract.kt` + `WireProtocolCrossStressContractTest.kt`
  - Windows: `windows/Embasic.EScanner.Contracts/WireProtocolCrossStressContract.cs` + `windows/Embasic.EScanner.SelfTest/Program.cs`
  - Python CI / Auditor: `scripts/audit_wire_protocol_cross_stress.py` + `tests/test_wire_protocol_cross_stress.py`
  - Shared Golden Fixture: `tests/golden/wire-protocol-cross-stress-v1.tsv` (`16` traces)
- **Stress Coverage**:
  1. Malformed Wire Frame: JSON escape / non-ASCII, leading-zero numbers, duplicate keys, oversize / trailing bytes rejected fail-closed.
  2. SHA-256 & Metadata Invariants: Hex tampering, single-bit payload flips, truncated payload length, nil/duplicate UUIDs, unsupported MIME rejected fail-closed.
  3. Partial Stream Recovery: Corrupt reread followed by clean reread preserves `Phase.STAGED` and commits deterministically; partial `propose` preserves `Phase.AUTHORIZED`; clock rollback and TTL expiry fail closed; auth/confirm replay blocked.
  4. Multi-Page Batch Cap: Sequential `20`-page and `1000`-page batches commit in strict order, page `1001` rejected fail-closed, out-of-order gaps & duplicate `pageId`s rejected.
- **Release Gate Discipline**: Software stress verification advances `NET-01` to `0.75`; live Android-to-Windows LAN Wi-Fi transfer physical QA (`REL-02`) remains mandatory (`releaseApproved = false`, `RELEASE HARD NO-GO`).
