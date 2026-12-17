{
  "ciPassRateNote": "CI workflow pass rate (e.g. 6/7 = 85.7%) is NOT product completion.",
  "earnedPoints": 75.0,
  "openHardGateCount": 11,
  "openHardGates": [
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
    "REL-03"
  ],
  "overallCompletionPercent": 75.0,
  "releaseApproved": false,
  "releaseDecision": "RELEASE HARD NO-GO",
  "requirements": [
    {
      "evidence": "CameraCaptureContract, CapturePrivateStageBridge & CrossPlatformCaptureExportParityContract (<=8000px/24MP, EXIF stage bridge, 12+16 golden traces) coded; physical CameraX hardware QA open",
      "hardGate": true,
      "id": "AND-01",
      "score": 0.75,
      "title": "CameraX Document Capture",
      "track": "android_core",
      "weight": 5
    },
    {
      "evidence": "ExifBitmapNormalizer, PrivateImageStageCache & CrossPlatformCaptureExportParityContract (EXIF 1..8 axis-swap/bijection + original SHA preservation) coded; physical DocumentsProvider JPEG/PNG QA open",
      "hardGate": false,
      "id": "AND-02",
      "score": 0.75,
      "title": "Image Import, EXIF Normalize & Private Originals",
      "track": "android_core",
      "weight": 5
    },
    {
      "evidence": "PageQuadRecipe, PageImageExporter & CrossPlatformCaptureExportParityContract (PNG alpha parity, JPEG white matte, bounds/MIME guard) coded; device UI QA open",
      "hardGate": false,
      "id": "AND-03",
      "score": 0.75,
      "title": "Workspace Ordering, Rotation, 4-Corner Crop & JPEG/PNG Export",
      "track": "android_core",
      "weight": 5
    },
    {
      "evidence": "Staged PDF, VerifiedSafPdfTransfer & StorageAndPdfFaultInjectionContract (stale readback, 16-zero spin, close error, OOM rollback & 1..1000p budget, 14 golden traces) coded; physical DocumentsProvider device QA open",
      "hardGate": true,
      "id": "AND-04",
      "score": 0.75,
      "title": "Staged Raster PDF Export & Verified SAF Transfer",
      "track": "android_core",
      "weight": 5
    },
    {
      "evidence": "MainWindow import, ExifOrientationRecipe & CrossPlatformCaptureExportParityContract (EXIF 1..8 pixel parity + original SHA invariance) coded; hostile rename & GUI QA open",
      "hardGate": false,
      "id": "WIN-01",
      "score": 0.75,
      "title": "WinUI 3 Image Import, EXIF Normalize & Private Workspace",
      "track": "windows_core",
      "weight": 5
    },
    {
      "evidence": "PageImageExporter, PageImageOutputPlan & CrossPlatformCaptureExportParityContract (PNG alpha + JPEG white matte 0/90/180/270 BGRA parity) coded; WinUI 3 runtime QA open",
      "hardGate": false,
      "id": "WIN-02",
      "score": 0.75,
      "title": "WinUI 3 Non-Destructive Rotation, 4-Corner Crop & JPEG/PNG Export",
      "track": "windows_core",
      "weight": 5
    },
    {
      "evidence": "RasterPdfWriter & CrossPlatformCaptureExportParityContract (%PDF-1.4 /Count/A4/xref/%%EOF structural reopen & truncation guard) coded; WinRT render/reopen acceptance open",
      "hardGate": true,
      "id": "WIN-03",
      "score": 0.75,
      "title": "WinUI 3 Staged Raster PDF Export & Reopen Verification",
      "track": "windows_core",
      "weight": 5
    },
    {
      "evidence": "DurableReceiveJournalSelfTest & StorageAndPdfFaultInjectionContract (hostile rename poison, owner-kill fail-closed recovery, reparse rejection & 1..1000p budget, 14 golden traces) coded; physical NTFS hardware QA open",
      "hardGate": true,
      "id": "WIN-04",
      "score": 0.75,
      "title": "Windows Durable Journal & Crash Recovery Acceptance",
      "track": "windows_core",
      "weight": 5
    },
    {
      "evidence": "Pure RGBA Sobel/Laplacian DocumentEdgeDetector + 4-corner quad/bowtie/tiny/OOB & 6000px/12MP crop stress contract across Android+Windows (6+15 golden cases); physical camera visual QA open",
      "hardGate": false,
      "id": "IMG-01",
      "score": 0.75,
      "title": "Automatic Document Edge/Contour Detection & Quality Score",
      "track": "imaging_ocr_pdf",
      "weight": 5
    },
    {
      "evidence": "Deterministic PageFilterRecipe & PageFilterPipeline (Color/Gray/BW/Document/Receipt/Whiteboard) + RGBA alpha & edge-filter stress matrix across Android+Windows (42+15 golden rows); device visual QA open",
      "hardGate": false,
      "id": "IMG-02",
      "score": 0.75,
      "title": "Enhancement Filters (Color, Gray, B&W, Document, Receipt, Whiteboard)",
      "track": "imaging_ocr_pdf",
      "weight": 5
    },
    {
      "evidence": "Clean-room OfflineOcrContract + TR/EN WinAnsi folding, 55%/65% exact low-confidence boundaries & strictMode stress across Android+Windows (12+15 golden cases); native ML Kit/WinRT OCR runtime QA open",
      "hardGate": true,
      "id": "IMG-03",
      "score": 0.75,
      "title": "Offline Local OCR Engine & Low-Confidence Guard",
      "track": "imaging_ocr_pdf",
      "weight": 5
    },
    {
      "evidence": "Clean-room SearchablePdfTextLayerContract + 1/20/100/500/1000p O(1) working-set streaming, 6000-word Tr 3 emission & 512MB/128MB cap rejection across Android+Windows (12+15 golden traces); physical device benchmark QA open",
      "hardGate": true,
      "id": "IMG-04",
      "score": 0.75,
      "title": "Searchable PDF Text Layer & 1/20/100/500/1000p Benchmarks",
      "track": "imaging_ocr_pdf",
      "weight": 5
    },
    {
      "evidence": "Clean-room WireProtocolCrossStressContract + malformed frame, SHA-256 tamper, reread recovery & 1000p cap parity across Android+Windows (16 golden traces); live LAN Wi-Fi QA open",
      "hardGate": false,
      "id": "NET-01",
      "score": 0.75,
      "title": "Shared Wire, Transfer Integrity & Receive Gate Contracts",
      "track": "pairing_security",
      "weight": 5
    },
    {
      "evidence": "Clean-room QrPairingSession & QrPairingCoordinator + 16-thread concurrent race, MITM pre-nonce guard & burned-nonce replay stress contract across Android+Windows (10+15 golden traces); live LAN QR scanner QA open",
      "hardGate": true,
      "id": "NET-02",
      "score": 0.75,
      "title": "QR Pairing Session & Ephemeral Token / Nonce Generation",
      "track": "pairing_security",
      "weight": 5
    },
    {
      "evidence": "Clean-room SPKI/DER constant-time SHA-256 TlsFingerprintPinVerifier + cert renewal vs key-rotation pinning, wildcard SAN & validity stress across Android+Windows (10+15 golden traces); live LAN socket QA open",
      "hardGate": true,
      "id": "NET-03",
      "score": 0.75,
      "title": "HTTPS/WSS Transport with Certificate Fingerprint Pinning",
      "track": "pairing_security",
      "weight": 5
    },
    {
      "evidence": "WorkspaceHistoryStack + 65-mutation 20-page depth-50 Undo/Redo stress & out-of-range drag guard across Android+Windows (golden + JUnit + SelfTest + Python); interactive GUI drag-drop QA open",
      "hardGate": false,
      "id": "UX-01",
      "score": 0.75,
      "title": "Multi-Select, Drag-and-Drop Reorder & Undo/Redo Stack",
      "track": "parity_ux",
      "weight": 5
    },
    {
      "evidence": "Shared 34-key TR/EN localization, WCAG AAA Light/Dark ThemeColorTokens & UiLocalizationThemeStressContract (100-cycle roundtrip, <=3.0x expansion, control/placeholder guards, 16 golden traces) wired into MainActivity & MainWindow; interactive UI QA open",
      "hardGate": false,
      "id": "UX-02",
      "score": 0.75,
      "title": "TR/EN Localization & Light/Dark Theme Switching",
      "track": "parity_ux",
      "weight": 5
    },
    {
      "evidence": "8-file third_party SHA-256, SPDX-2.3 NOASSERTION, 23-script cross-audit & deterministic clustering for 85 NOTICE (1+13+47+24), 42 POM (12+5+25) & Windows BuildTools REDIST coded (17 golden traces); human counsel sign-off & root LICENSE open",
      "hardGate": true,
      "id": "REL-01",
      "score": 0.75,
      "title": "Dependency Provenance, 85 NOTICE & 42 POM Legal Closure",
      "track": "legal_release",
      "weight": 5
    },
    {
      "evidence": "10-probe PhysicalDeviceAcceptanceContract + ReleaseClosureAndBundleValidatorContract + PhysicalDeviceEvidenceGeneratorContract (preflight, bundle sealer, sanitized failure-log schema & dry-run template CLI, 12+16+16 golden traces) coded; 0/10 physical hardware runs executed",
      "hardGate": true,
      "id": "REL-02",
      "score": 0.75,
      "title": "Physical Android & Windows Device Acceptance Smoke",
      "track": "legal_release",
      "weight": 5
    },
    {
      "evidence": "Dual CycloneDX 1.5 + SPDX 2.3 SBOM parity, live AndroidManifest offline isolation scan & APK v2/v3 / MSIX Authenticode non-test cert precheck coded (8+16 golden traces); production signing keys & packages open",
      "hardGate": true,
      "id": "REL-03",
      "score": 0.75,
      "title": "SBOM, Privacy/Ad Isolation & Signed APK/AAB + Windows Installer",
      "track": "legal_release",
      "weight": 5
    }
  ],
  "schemaVersion": 1,
  "scope": "embasic-product-readiness-matrix",
  "totalWeight": 100,
  "tracks": [
    {
      "completionPercent": 75.0,
      "earnedPoints": 15.0,
      "id": "android_core",
      "name": "Android Core & Workspace",
      "weight": 20
    },
    {
      "completionPercent": 75.0,
      "earnedPoints": 15.0,
      "id": "windows_core",
      "name": "Windows WinUI 3 Core & Workspace",
      "weight": 20
    },
    {
      "completionPercent": 75.0,
      "earnedPoints": 15.0,
      "id": "imaging_ocr_pdf",
      "name": "Image Processing, Filters, OCR & Searchable PDF",
      "weight": 20
    },
    {
      "completionPercent": 75.0,
      "earnedPoints": 11.25,
      "id": "pairing_security",
      "name": "QR/TLS Wireless Pairing & Security",
      "weight": 15
    },
    {
      "completionPercent": 75.0,
      "earnedPoints": 7.5,
      "id": "parity_ux",
      "name": "Cross-Platform Parity, Undo/Redo, Locale & Theme",
      "weight": 10
    },
    {
      "completionPercent": 75.0,
      "earnedPoints": 11.25,
      "id": "legal_release",
      "name": "Licensing, NOTICE/SBOM, Physical Smoke & Signed Release",
      "weight": 15
    }
  ]
}
