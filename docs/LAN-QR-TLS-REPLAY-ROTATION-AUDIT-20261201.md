# NET-02 / NET-03 Concurrent QR Race, Nonce Replay & SPKI/DER Rotation Audit (2026-12-01)

- **Decision**: `SOFTWARE_SECURITY_STRESS_VERIFIED_LAN_HARDWARE_QA_OPEN` (`releaseApproved = false`)
- **Scope**:
  - `NET-02`: Multi-threaded concurrent QR session race (`8` and `16` barrier-synchronized threads yielding strictly `1` winner and `N-1` `REJECTED_REPLAY`), pre-nonce MITM isolation, burned-nonce replay & re-registration blocking, and clock rollback / TTL expiry rejection.
  - `NET-03`: SPKI key-continuity survival across leaf certificate renewal (`RENEW_SAME_SPKI_NEW_DER`), fail-closed rejection on unpinned SPKI key rotation (`ROTATE_NEW_KEY_SPKI`) or broken DER leaf pin (`DER_LEAF_PIN_BROKEN`), wildcard SAN bypass rejection, and certificate validity window rejection.
- **Shared Fixtures & Artifacts**:
  - `tests/golden/lan-qr-tls-replay-rotation-v1.tsv` (15 golden traces `NETR-01`..`NETR-15`)
  - `android/app/src/main/kotlin/com/embasic/escanner/android/LanQrTlsReplayAndRotationContract.kt`
  - `android/app/src/test/kotlin/com/embasic/escanner/android/LanQrTlsReplayAndRotationContractTest.kt`
  - `windows/Embasic.EScanner.Contracts/LanQrTlsReplayAndRotationContract.cs`
  - `windows/Embasic.EScanner.SelfTest/Program.cs`
  - `scripts/audit_lan_qr_tls_replay_rotation.py` & `tests/test_lan_qr_tls_replay_rotation.py`
