# Physical Android & Windows Device Acceptance Protocol (TUR 048 — REL-02)

- **Scope (`REL-02`)**:
  - Machine-verifiable 10-probe hardware acceptance suite split across physical **Android** (`AND_CAMERAX_CAPTURE`, `AND_SAF_ATOMIC_REPLACE`, `AND_PDF_1000P_MEMORY`, `AND_OFFLINE_OCR_LATENCY`, `AND_LAN_QR_TLS_CLIENT`) and physical **Windows 11 WinUI 3** (`WIN_WINUI3_WORKSPACE_UI`, `WIN_WINRT_PDF_REOPEN`, `WIN_HOSTILE_RENAME_OWNER_KILL`, `WIN_PDF_1000P_MEMORY`, `WIN_LAN_QR_TLS_HOST`).
  - Zero-dependency cross-platform enforcement (`PhysicalDeviceAcceptanceContract.kt`, `PhysicalDeviceAcceptanceContract.cs`, `audit_physical_device_acceptance.py`) validated against 12 golden traces in `tests/golden/physical-device-acceptance-v1.tsv`.
  - Anti-spoofing fail-closed rule: emulator/CI runs (`isPhysicalHardware=false`) or missing SHA-256 device evidence logs are deterministically rejected (`REJECTED_EMULATOR_OR_VIRTUAL`, `REJECTED_INVALID_EVIDENCE_OR_BUDGET`).
- **Honest Execution Status**:
  - Protocol, schemas, code-target wiring (`10/10` targets wired), and validators raise `REL-02` readiness score from `0.00 -> 0.25` (**`48.75%`** overall product completion).
  - **0 / 10 physical device runs have been executed in this sandbox** (`OPEN_PHYSICAL_HARDWARE_QA_REQUIRED`, `releaseApproved=false`, **`RELEASE HARD NO-GO`**).
