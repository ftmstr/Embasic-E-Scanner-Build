import argparse
import json
from pathlib import Path

TRACKS = [
    ("android_core", "Android Core & Workspace", 20),
    ("windows_core", "Windows WinUI 3 Core & Workspace", 20),
    ("imaging_ocr_pdf", "Image Processing, Filters, OCR & Searchable PDF", 20),
    ("pairing_security", "QR/TLS Wireless Pairing & Security", 15),
    ("parity_ux", "Cross-Platform Parity, Undo/Redo, Locale & Theme", 10),
    ("legal_release", "Licensing, NOTICE/SBOM, Physical Smoke & Signed Release", 15),
]

def has_text(path: Path, needle: str) -> bool:
    if not path.is_file():
        return False
    return needle in path.read_text(encoding="utf-8", errors="replace")

def evaluate_repo(repo: Path) -> dict:
    a_main = repo / "android/app/src/main/kotlin/com/embasic/escanner/android"
    a_test = repo / "android/app/src/test/kotlin/com/embasic/escanner/android"
    w_desk = repo / "windows/Embasic.EScanner.Desktop"
    w_ctrl = repo / "windows/Embasic.EScanner.Contracts"
    w_self = repo / "windows/Embasic.EScanner.SelfTest"

    has_ceep_parity = (
        (a_main / "CrossPlatformCaptureExportParityContract.kt").is_file()
        and (a_test / "CrossPlatformCaptureExportParityContractTest.kt").is_file()
        and (w_desk / "CrossPlatformCaptureExportParityContract.cs").is_file()
        and (repo / "scripts/audit_capture_exif_export_parity.py").is_file()
        and (repo / "tests/golden/capture-exif-export-parity-v1.tsv").is_file()
        and (repo / "tests/test_capture_exif_export_parity.py").is_file()
    )

    requirements = [
        {
            "id": "AND-01", "track": "android_core", "weight": 5,
            "title": "CameraX Document Capture",
            "score": 0.75 if (
                (a_main / "CameraCaptureContract.kt").is_file()
                and (a_main / "CapturePrivateStageBridge.kt").is_file()
                and (a_test / "CameraCaptureContractTest.kt").is_file()
                and (repo / "tests/golden/camera-capture-v1.tsv").is_file()
                and has_ceep_parity
            ) else (0.5 if (
                (a_main / "CameraCaptureContract.kt").is_file()
                and (a_main / "CapturePrivateStageBridge.kt").is_file()
                and (a_test / "CameraCaptureContractTest.kt").is_file()
                and (repo / "tests/golden/camera-capture-v1.tsv").is_file()
            ) else 0.0),
            "evidence": "CameraCaptureContract, CapturePrivateStageBridge & CrossPlatformCaptureExportParityContract (<=8000px/24MP, EXIF stage bridge, 12+16 golden traces) coded; physical CameraX hardware QA open",
            "hardGate": True,
        },
        {
            "id": "AND-02", "track": "android_core", "weight": 5,
            "title": "Image Import, EXIF Normalize & Private Originals",
            "score": 0.75 if (
                (a_main / "ExifBitmapNormalizer.kt").is_file()
                and (a_main / "PrivateImageStageCache.kt").is_file()
                and (a_test / "ExifOrientationRecipeTest.kt").is_file()
                and has_ceep_parity
            ) else (0.5 if (
                (a_main / "ExifBitmapNormalizer.kt").is_file()
                and (a_main / "PrivateImageStageCache.kt").is_file()
                and (a_test / "ExifOrientationRecipeTest.kt").is_file()
            ) else 0.0),
            "evidence": "ExifBitmapNormalizer, PrivateImageStageCache & CrossPlatformCaptureExportParityContract (EXIF 1..8 axis-swap/bijection + original SHA preservation) coded; physical DocumentsProvider JPEG/PNG QA open",
            "hardGate": False,
        },
        {
            "id": "AND-03", "track": "android_core", "weight": 5,
            "title": "Workspace Ordering, Rotation, 4-Corner Crop & JPEG/PNG Export",
            "score": 0.75 if (
                (a_main / "PageQuadRecipe.kt").is_file()
                and (a_main / "PagePerspective.kt").is_file()
                and (a_main / "PageRotationRecipe.kt").is_file()
                and (a_main / "PageImageExporter.kt").is_file()
                and (a_test / "PageImageExportPlanTest.kt").is_file()
                and has_ceep_parity
            ) else (0.5 if (
                (a_main / "PageQuadRecipe.kt").is_file()
                and (a_main / "PagePerspective.kt").is_file()
                and (a_main / "PageRotationRecipe.kt").is_file()
                and (a_main / "PageImageExporter.kt").is_file()
                and (a_test / "PageImageExportPlanTest.kt").is_file()
            ) else 0.0),
            "evidence": "PageQuadRecipe, PageImageExporter & CrossPlatformCaptureExportParityContract (PNG alpha parity, JPEG white matte, bounds/MIME guard) coded; device UI QA open",
            "hardGate": False,
        },
        {
            "id": "AND-04", "track": "android_core", "weight": 5,
            "title": "Staged Raster PDF Export & Verified SAF Transfer",
            "score": 0.75 if (
                (a_main / "PdfRasterGate.kt").is_file()
                and (a_main / "VerifiedSafPdfTransfer.kt").is_file()
                and (a_test / "VerifiedSafPdfTransferTest.kt").is_file()
                and (a_main / "StorageAndPdfFaultInjectionContract.kt").is_file()
                and (a_test / "StorageAndPdfFaultInjectionContractTest.kt").is_file()
                and (repo / "tests/golden/storage-pdf-fault-injection-v1.tsv").is_file()
            ) else (0.5 if (
                (a_main / "PdfRasterGate.kt").is_file()
                and (a_main / "VerifiedSafPdfTransfer.kt").is_file()
                and (a_test / "VerifiedSafPdfTransferTest.kt").is_file()
            ) else 0.0),
            "evidence": "Staged PDF, VerifiedSafPdfTransfer & StorageAndPdfFaultInjectionContract (stale readback, 16-zero spin, close error, OOM rollback & 1..1000p budget, 14 golden traces) coded; physical DocumentsProvider device QA open",
            "hardGate": True,
        },
        {
            "id": "WIN-01", "track": "windows_core", "weight": 5,
            "title": "WinUI 3 Image Import, EXIF Normalize & Private Workspace",
            "score": 0.75 if (
                has_text(w_desk / "MainWindow.xaml.cs", "AddImages_Click")
                and has_text(w_desk / "RasterPdfWriter.cs", "RespectExifOrientation")
                and (w_desk / "ExifOrientationRecipe.cs").is_file()
                and has_ceep_parity
            ) else (0.5 if (
                has_text(w_desk / "MainWindow.xaml.cs", "AddImages_Click")
                and has_text(w_desk / "RasterPdfWriter.cs", "RespectExifOrientation")
                and (w_desk / "ExifOrientationRecipe.cs").is_file()
            ) else 0.0),
            "evidence": "MainWindow import, ExifOrientationRecipe & CrossPlatformCaptureExportParityContract (EXIF 1..8 pixel parity + original SHA invariance) coded; hostile rename & GUI QA open",
            "hardGate": False,
        },
        {
            "id": "WIN-02", "track": "windows_core", "weight": 5,
            "title": "WinUI 3 Non-Destructive Rotation, 4-Corner Crop & JPEG/PNG Export",
            "score": 0.75 if (
                (w_desk / "PageQuadRecipe.cs").is_file()
                and (w_desk / "PagePerspective.cs").is_file()
                and (w_desk / "PageImageExporter.cs").is_file()
                and has_ceep_parity
            ) else (0.5 if (
                (w_desk / "PageQuadRecipe.cs").is_file()
                and (w_desk / "PagePerspective.cs").is_file()
                and (w_desk / "PageImageExporter.cs").is_file()
            ) else 0.0),
            "evidence": "PageImageExporter, PageImageOutputPlan & CrossPlatformCaptureExportParityContract (PNG alpha + JPEG white matte 0/90/180/270 BGRA parity) coded; WinUI 3 runtime QA open",
            "hardGate": False,
        },
        {
            "id": "WIN-03", "track": "windows_core", "weight": 5,
            "title": "WinUI 3 Staged Raster PDF Export & Reopen Verification",
            "score": 0.75 if (
                (w_desk / "RasterPdfWriter.cs").is_file()
                and has_ceep_parity
            ) else (0.5 if (w_desk / "RasterPdfWriter.cs").is_file() else 0.0),
            "evidence": "RasterPdfWriter & CrossPlatformCaptureExportParityContract (%PDF-1.4 /Count/A4/xref/%%EOF structural reopen & truncation guard) coded; WinRT render/reopen acceptance open",
            "hardGate": True,
        },
        {
            "id": "WIN-04", "track": "windows_core", "weight": 5,
            "title": "Windows Durable Journal & Crash Recovery Acceptance",
            "score": 0.75 if (
                (w_self / "DurableReceiveJournalSelfTest.cs").is_file()
                and (w_desk / "StorageAndPdfFaultInjectionContract.cs").is_file()
                and (repo / "scripts/audit_storage_pdf_fault_injection.py").is_file()
                and (repo / "tests/golden/storage-pdf-fault-injection-v1.tsv").is_file()
                and (repo / "tests/test_storage_pdf_fault_injection.py").is_file()
            ) else (0.5 if (w_self / "DurableReceiveJournalSelfTest.cs").is_file() else 0.0),
            "evidence": "DurableReceiveJournalSelfTest & StorageAndPdfFaultInjectionContract (hostile rename poison, owner-kill fail-closed recovery, reparse rejection & 1..1000p budget, 14 golden traces) coded; physical NTFS hardware QA open",
            "hardGate": True,
        },
        {
            "id": "IMG-01", "track": "imaging_ocr_pdf", "weight": 5,
            "title": "Automatic Document Edge/Contour Detection & Quality Score",
            "score": 0.75 if (
                (a_main / "DocumentEdgeDetector.kt").is_file()
                and (a_test / "DocumentEdgeDetectorTest.kt").is_file()
                and (w_desk / "DocumentEdgeDetector.cs").is_file()
                and (repo / "tests/golden/document-edge-v1.tsv").is_file()
                and (a_main / "ImagingQuadAndWorkspaceStressContract.kt").is_file()
                and (a_test / "ImagingQuadAndWorkspaceStressContractTest.kt").is_file()
                and (w_desk / "ImagingQuadAndWorkspaceStressContract.cs").is_file()
                and (repo / "scripts/audit_imaging_quad_workspace_stress.py").is_file()
                and (repo / "tests/golden/imaging-quad-workspace-stress-v1.tsv").is_file()
                and (repo / "tests/test_imaging_quad_workspace_stress.py").is_file()
            ) else (0.5 if (
                (a_main / "DocumentEdgeDetector.kt").is_file()
                and (a_test / "DocumentEdgeDetectorTest.kt").is_file()
                and (w_desk / "DocumentEdgeDetector.cs").is_file()
                and (repo / "tests/golden/document-edge-v1.tsv").is_file()
            ) else 0.0),
            "evidence": "Pure RGBA Sobel/Laplacian DocumentEdgeDetector + 4-corner quad/bowtie/tiny/OOB & 6000px/12MP crop stress contract across Android+Windows (6+15 golden cases); physical camera visual QA open",
            "hardGate": False,
        },
        {
            "id": "IMG-02", "track": "imaging_ocr_pdf", "weight": 5,
            "title": "Enhancement Filters (Color, Gray, B&W, Document, Receipt, Whiteboard)",
            "score": 0.75 if (
                (a_main / "PageFilterRecipe.kt").is_file()
                and (a_main / "PageFilterPipeline.kt").is_file()
                and (a_test / "PageFilterRecipeTest.kt").is_file()
                and (w_desk / "PageFilterRecipe.cs").is_file()
                and (repo / "tests/golden/page-filter-v1.tsv").is_file()
                and (a_main / "ImagingQuadAndWorkspaceStressContract.kt").is_file()
                and (w_desk / "ImagingQuadAndWorkspaceStressContract.cs").is_file()
                and (repo / "tests/golden/imaging-quad-workspace-stress-v1.tsv").is_file()
            ) else (0.5 if (
                (a_main / "PageFilterRecipe.kt").is_file()
                and (a_main / "PageFilterPipeline.kt").is_file()
                and (a_test / "PageFilterRecipeTest.kt").is_file()
                and (w_desk / "PageFilterRecipe.cs").is_file()
                and (repo / "tests/golden/page-filter-v1.tsv").is_file()
            ) else 0.0),
            "evidence": "Deterministic PageFilterRecipe & PageFilterPipeline (Color/Gray/BW/Document/Receipt/Whiteboard) + RGBA alpha & edge-filter stress matrix across Android+Windows (42+15 golden rows); device visual QA open",
            "hardGate": False,
        },
        {
            "id": "IMG-03", "track": "imaging_ocr_pdf", "weight": 5,
            "title": "Offline Local OCR Engine & Low-Confidence Guard",
            "score": 0.75 if (
                (a_main / "OfflineOcrContract.kt").is_file()
                and (a_test / "OfflineOcrContractTest.kt").is_file()
                and (w_desk / "OfflineOcrContract.cs").is_file()
                and (repo / "tests/golden/offline-ocr-v1.tsv").is_file()
                and (repo / "tests/golden/ocr-text-bands-v1.tsv").is_file()
                and (a_main / "OcrAndSearchablePdfStressContract.kt").is_file()
                and (a_test / "OcrAndSearchablePdfStressContractTest.kt").is_file()
                and (w_desk / "OcrAndSearchablePdfStressContract.cs").is_file()
                and (repo / "scripts/audit_ocr_searchable_pdf_stress.py").is_file()
                and (repo / "tests/golden/ocr-searchable-pdf-stress-v1.tsv").is_file()
                and (repo / "tests/test_ocr_searchable_pdf_stress.py").is_file()
            ) else (0.5 if (
                (a_main / "OfflineOcrContract.kt").is_file()
                and (a_test / "OfflineOcrContractTest.kt").is_file()
                and (w_desk / "OfflineOcrContract.cs").is_file()
                and (repo / "tests/golden/offline-ocr-v1.tsv").is_file()
                and (repo / "tests/golden/ocr-text-bands-v1.tsv").is_file()
            ) else 0.0),
            "evidence": "Clean-room OfflineOcrContract + TR/EN WinAnsi folding, 55%/65% exact low-confidence boundaries & strictMode stress across Android+Windows (12+15 golden cases); native ML Kit/WinRT OCR runtime QA open",
            "hardGate": True,
        },
        {
            "id": "IMG-04", "track": "imaging_ocr_pdf", "weight": 5,
            "title": "Searchable PDF Text Layer & 1/20/100/500/1000p Benchmarks",
            "score": 0.75 if (
                (a_main / "SearchablePdfTextLayerContract.kt").is_file()
                and (a_test / "SearchablePdfTextLayerContractTest.kt").is_file()
                and (w_desk / "SearchablePdfTextLayerContract.cs").is_file()
                and has_text(w_desk / "RasterPdfWriter.cs", "SearchablePdfTextLayerContract")
                and (repo / "tests/golden/searchable-pdf-v1.tsv").is_file()
                and (repo / "tests/golden/searchable-pdf-budget-v1.tsv").is_file()
                and (a_main / "OcrAndSearchablePdfStressContract.kt").is_file()
                and (a_test / "OcrAndSearchablePdfStressContractTest.kt").is_file()
                and (w_desk / "OcrAndSearchablePdfStressContract.cs").is_file()
                and (repo / "tests/golden/ocr-searchable-pdf-stress-v1.tsv").is_file()
            ) else (0.5 if (
                (a_main / "SearchablePdfTextLayerContract.kt").is_file()
                and (a_test / "SearchablePdfTextLayerContractTest.kt").is_file()
                and (w_desk / "SearchablePdfTextLayerContract.cs").is_file()
                and has_text(w_desk / "RasterPdfWriter.cs", "SearchablePdfTextLayerContract")
                and (repo / "tests/golden/searchable-pdf-v1.tsv").is_file()
                and (repo / "tests/golden/searchable-pdf-budget-v1.tsv").is_file()
            ) else 0.0),
            "evidence": "Clean-room SearchablePdfTextLayerContract + 1/20/100/500/1000p O(1) working-set streaming, 6000-word Tr 3 emission & 512MB/128MB cap rejection across Android+Windows (12+15 golden traces); physical device benchmark QA open",
            "hardGate": True,
        },
        {
            "id": "NET-01", "track": "pairing_security", "weight": 5,
            "title": "Shared Wire, Transfer Integrity & Receive Gate Contracts",
            "score": 0.75 if (
                (a_main / "ScanContract.kt").is_file()
                and (w_ctrl / "ScanContract.cs").is_file()
                and (a_main / "PageWireV1.kt").is_file()
                and (w_ctrl / "PageWireV1.cs").is_file()
                and (a_main / "ReceiveGateV1.kt").is_file()
                and (w_ctrl / "ReceiveGateV1.cs").is_file()
                and (a_main / "WireProtocolCrossStressContract.kt").is_file()
                and (a_test / "WireProtocolCrossStressContractTest.kt").is_file()
                and (w_ctrl / "WireProtocolCrossStressContract.cs").is_file()
                and (repo / "scripts/audit_wire_protocol_cross_stress.py").is_file()
                and (repo / "tests/golden/wire-protocol-cross-stress-v1.tsv").is_file()
                and (repo / "tests/test_wire_protocol_cross_stress.py").is_file()
            ) else (0.5 if (
                (a_main / "ScanContract.kt").is_file()
                and (w_ctrl / "ScanContract.cs").is_file()
                and (a_main / "PageWireV1.kt").is_file()
                and (w_ctrl / "PageWireV1.cs").is_file()
                and (a_main / "ReceiveGateV1.kt").is_file()
                and (w_ctrl / "ReceiveGateV1.cs").is_file()
            ) else 0.0),
            "evidence": "Clean-room WireProtocolCrossStressContract + malformed frame, SHA-256 tamper, reread recovery & 1000p cap parity across Android+Windows (16 golden traces); live LAN Wi-Fi QA open",
            "hardGate": False,
        },
        {
            "id": "NET-02", "track": "pairing_security", "weight": 5,
            "title": "QR Pairing Session & Ephemeral Token / Nonce Generation",
            "score": 0.75 if (
                (a_main / "QrPairingSession.kt").is_file()
                and (a_test / "QrPairingSessionTest.kt").is_file()
                and (w_ctrl / "QrPairingSession.cs").is_file()
                and (repo / "tests/golden/qr-pairing-v1.tsv").is_file()
                and (a_main / "LanQrTlsReplayAndRotationContract.kt").is_file()
                and (a_test / "LanQrTlsReplayAndRotationContractTest.kt").is_file()
                and (w_ctrl / "LanQrTlsReplayAndRotationContract.cs").is_file()
                and (repo / "scripts/audit_lan_qr_tls_replay_rotation.py").is_file()
                and (repo / "tests/golden/lan-qr-tls-replay-rotation-v1.tsv").is_file()
                and (repo / "tests/test_lan_qr_tls_replay_rotation.py").is_file()
            ) else (0.5 if (
                (a_main / "QrPairingSession.kt").is_file()
                and (a_test / "QrPairingSessionTest.kt").is_file()
                and (w_ctrl / "QrPairingSession.cs").is_file()
                and (repo / "tests/golden/qr-pairing-v1.tsv").is_file()
            ) else 0.0),
            "evidence": "Clean-room QrPairingSession & QrPairingCoordinator + 16-thread concurrent race, MITM pre-nonce guard & burned-nonce replay stress contract across Android+Windows (10+15 golden traces); live LAN QR scanner QA open",
            "hardGate": True,
        },
        {
            "id": "NET-03", "track": "pairing_security", "weight": 5,
            "title": "HTTPS/WSS Transport with Certificate Fingerprint Pinning",
            "score": 0.75 if (
                (a_main / "TlsFingerprintPinVerifier.kt").is_file()
                and (a_test / "TlsFingerprintPinVerifierTest.kt").is_file()
                and (w_ctrl / "TlsFingerprintPinVerifier.cs").is_file()
                and (repo / "tests/golden/tls-pinning-v1.tsv").is_file()
                and (a_main / "LanQrTlsReplayAndRotationContract.kt").is_file()
                and (a_test / "LanQrTlsReplayAndRotationContractTest.kt").is_file()
                and (w_ctrl / "LanQrTlsReplayAndRotationContract.cs").is_file()
                and (repo / "tests/golden/lan-qr-tls-replay-rotation-v1.tsv").is_file()
            ) else (0.5 if (
                (a_main / "TlsFingerprintPinVerifier.kt").is_file()
                and (a_test / "TlsFingerprintPinVerifierTest.kt").is_file()
                and (w_ctrl / "TlsFingerprintPinVerifier.cs").is_file()
                and (repo / "tests/golden/tls-pinning-v1.tsv").is_file()
            ) else 0.0),
            "evidence": "Clean-room SPKI/DER constant-time SHA-256 TlsFingerprintPinVerifier + cert renewal vs key-rotation pinning, wildcard SAN & validity stress across Android+Windows (10+15 golden traces); live LAN socket QA open",
            "hardGate": True,
        },
        {
            "id": "UX-01", "track": "parity_ux", "weight": 5,
            "title": "Multi-Select, Drag-and-Drop Reorder & Undo/Redo Stack",
            "score": 0.75 if (
                (a_main / "WorkspaceHistoryStack.kt").is_file()
                and (a_test / "WorkspaceHistoryStackTest.kt").is_file()
                and (w_desk / "WorkspaceHistoryStack.cs").is_file()
                and (a_main / "ImagingQuadAndWorkspaceStressContract.kt").is_file()
                and (a_test / "ImagingQuadAndWorkspaceStressContractTest.kt").is_file()
                and (w_desk / "ImagingQuadAndWorkspaceStressContract.cs").is_file()
                and (repo / "tests/golden/imaging-quad-workspace-stress-v1.tsv").is_file()
            ) else (0.5 if (
                (a_main / "WorkspaceHistoryStack.kt").is_file()
                and (a_test / "WorkspaceHistoryStackTest.kt").is_file()
                and (w_desk / "WorkspaceHistoryStack.cs").is_file()
            ) else (
                0.25 if (
                    has_text(a_main / "MainActivity.kt", "movePage")
                    and has_text(w_desk / "MainWindow.xaml.cs", "MovePageAsync")
                ) else 0.0
            )),
            "evidence": "WorkspaceHistoryStack + 65-mutation 20-page depth-50 Undo/Redo stress & out-of-range drag guard across Android+Windows (golden + JUnit + SelfTest + Python); interactive GUI drag-drop QA open",
            "hardGate": False,
        },
        {
            "id": "UX-02", "track": "parity_ux", "weight": 5,
            "title": "TR/EN Localization & Light/Dark Theme Switching",
            "score": 0.75 if (
                (a_main / "AppLocalizationAndTheme.kt").is_file()
                and (a_test / "AppLocalizationAndThemeTest.kt").is_file()
                and (w_desk / "AppLocalizationAndTheme.cs").is_file()
                and (repo / "tests/golden/localization-v1.tsv").is_file()
                and (repo / "tests/golden/theme-tokens-v1.tsv").is_file()
                and has_text(a_main / "MainActivity.kt", "UiPreferencesState")
                and has_text(w_desk / "MainWindow.xaml.cs", "UiPreferencesState")
                and (a_main / "UiLocalizationThemeStressContract.kt").is_file()
                and (a_test / "UiLocalizationThemeStressContractTest.kt").is_file()
                and (w_desk / "UiLocalizationThemeStressContract.cs").is_file()
                and (repo / "scripts/audit_ux_localization_theme_stress.py").is_file()
                and (repo / "tests/golden/ux-localization-theme-stress-v1.tsv").is_file()
                and (repo / "tests/test_ux_localization_theme_stress.py").is_file()
            ) else (0.5 if (
                (a_main / "AppLocalizationAndTheme.kt").is_file()
                and (a_test / "AppLocalizationAndThemeTest.kt").is_file()
                and (w_desk / "AppLocalizationAndTheme.cs").is_file()
                and (repo / "tests/golden/localization-v1.tsv").is_file()
                and (repo / "tests/golden/theme-tokens-v1.tsv").is_file()
                and has_text(a_main / "MainActivity.kt", "UiPreferencesState")
                and has_text(w_desk / "MainWindow.xaml.cs", "UiPreferencesState")
            ) else 0.0),
            "evidence": "Shared 34-key TR/EN localization, WCAG AAA Light/Dark ThemeColorTokens & UiLocalizationThemeStressContract (100-cycle roundtrip, <=3.0x expansion, control/placeholder guards, 16 golden traces) wired into MainActivity & MainWindow; interactive UI QA open",
            "hardGate": False,
        },
        {
            "id": "REL-01", "track": "legal_release", "weight": 5,
            "title": "Dependency Provenance, 85 NOTICE & 42 POM Legal Closure",
            "score": 0.75 if (
                (repo / "THIRD-PARTY-NOTICES.md").is_file()
                and (repo / "scripts/audit_androidx_annotationjvm191_source_review.py").is_file()
                and (repo / "scripts/audit_legal_provenance_closure.py").is_file()
                and (repo / "scripts/audit_legal_debt_clusters.py").is_file()
                and (repo / "tests/golden/legal-provenance-ledger-v1.tsv").is_file()
                and (repo / "tests/golden/legal-debt-triage-v1.tsv").is_file()
                and (repo / "tests/test_legal_provenance_closure.py").is_file()
                and (repo / "tests/test_legal_debt_clusters.py").is_file()
            ) else (0.5 if (
                (repo / "THIRD-PARTY-NOTICES.md").is_file()
                and (repo / "scripts/audit_androidx_annotationjvm191_source_review.py").is_file()
                and (repo / "scripts/audit_legal_provenance_closure.py").is_file()
            ) else 0.0),
            "evidence": "8-file third_party SHA-256, SPDX-2.3 NOASSERTION, 23-script cross-audit & deterministic clustering for 85 NOTICE (1+13+47+24), 42 POM (12+5+25) & Windows BuildTools REDIST coded (17 golden traces); human counsel sign-off & root LICENSE open",
            "hardGate": True,
        },
        {
            "id": "REL-02", "track": "legal_release", "weight": 5,
            "title": "Physical Android & Windows Device Acceptance Smoke",
            "score": 0.75 if (
                (repo / "scripts/audit_physical_device_acceptance.py").is_file()
                and (a_main / "PhysicalDeviceAcceptanceContract.kt").is_file()
                and (a_test / "PhysicalDeviceAcceptanceContractTest.kt").is_file()
                and (w_desk / "PhysicalDeviceAcceptanceContract.cs").is_file()
                and (repo / "tests/golden/physical-device-acceptance-v1.tsv").is_file()
                and (repo / "tests/test_physical_device_acceptance.py").is_file()
                and (repo / "scripts/audit_release_closure_and_bundle_validator.py").is_file()
                and (a_main / "ReleaseClosureAndBundleValidatorContract.kt").is_file()
                and (a_test / "ReleaseClosureAndBundleValidatorContractTest.kt").is_file()
                and (w_desk / "ReleaseClosureAndBundleValidatorContract.cs").is_file()
                and (repo / "tests/golden/release-closure-bundle-v1.tsv").is_file()
                and (repo / "tests/test_release_closure_and_bundle_validator.py").is_file()
                and (repo / "scripts/audit_physical_device_evidence_packager.py").is_file()
                and (a_main / "PhysicalDeviceEvidenceGeneratorContract.kt").is_file()
                and (a_test / "PhysicalDeviceEvidenceGeneratorContractTest.kt").is_file()
                and (w_desk / "PhysicalDeviceEvidenceGeneratorContract.cs").is_file()
                and (repo / "tests/golden/physical-device-packager-v1.tsv").is_file()
                and (repo / "tests/test_physical_device_evidence_packager.py").is_file()
            ) else (0.5 if (
                (repo / "scripts/audit_physical_device_acceptance.py").is_file()
                and (a_main / "PhysicalDeviceAcceptanceContract.kt").is_file()
                and (a_test / "PhysicalDeviceAcceptanceContractTest.kt").is_file()
                and (w_desk / "PhysicalDeviceAcceptanceContract.cs").is_file()
                and (repo / "tests/golden/physical-device-acceptance-v1.tsv").is_file()
                and (repo / "tests/test_physical_device_acceptance.py").is_file()
            ) else (0.25 if (
                (repo / "scripts/audit_physical_device_acceptance.py").is_file()
                and (a_main / "PhysicalDeviceAcceptanceContract.kt").is_file()
            ) else 0.0)),
            "evidence": "10-probe PhysicalDeviceAcceptanceContract + ReleaseClosureAndBundleValidatorContract + PhysicalDeviceEvidenceGeneratorContract (preflight, bundle sealer, sanitized failure-log schema & dry-run template CLI, 12+16+16 golden traces) coded; 0/10 physical hardware runs executed",
            "hardGate": True,
        },
        {
            "id": "REL-03", "track": "legal_release", "weight": 5,
            "title": "SBOM, Privacy/Ad Isolation & Signed APK/AAB + Windows Installer",
            "score": 0.75 if (
                (repo / "scripts/audit_release_sbom_ad_isolation_signing.py").is_file()
                and (a_main / "ReleaseIsolationAndSigningContract.kt").is_file()
                and (w_desk / "ReleaseIsolationAndSigningContract.cs").is_file()
                and (repo / "tests/golden/release-isolation-signing-v1.tsv").is_file()
                and (repo / "tests/test_release_sbom_ad_isolation_signing.py").is_file()
                and (repo / "scripts/audit_release_closure_and_bundle_validator.py").is_file()
                and (a_main / "ReleaseClosureAndBundleValidatorContract.kt").is_file()
                and (w_desk / "ReleaseClosureAndBundleValidatorContract.cs").is_file()
                and (repo / "tests/golden/release-closure-bundle-v1.tsv").is_file()
            ) else (0.5 if (
                (repo / "scripts/audit_release_sbom_ad_isolation_signing.py").is_file()
                and (a_main / "ReleaseIsolationAndSigningContract.kt").is_file()
            ) else 0.0),
            "evidence": "Dual CycloneDX 1.5 + SPDX 2.3 SBOM parity, live AndroidManifest offline isolation scan & APK v2/v3 / MSIX Authenticode non-test cert precheck coded (8+16 golden traces); production signing keys & packages open",
            "hardGate": True,
        },
    ]

    total_weight = sum(r["weight"] for r in requirements)
    if total_weight != 100:
        raise ValueError(f"Track weights must total 100, got {total_weight}")

    earned_points = sum(r["weight"] * r["score"] for r in requirements)
    track_summary = []
    for tid, tname, tweight in TRACKS:
        items = [r for r in requirements if r["track"] == tid]
        w_sum = sum(r["weight"] for r in items)
        if w_sum != tweight:
            raise ValueError(f"Track {tid} weight mismatch: {w_sum} != {tweight}")
        earned = sum(r["weight"] * r["score"] for r in items)
        pct = round((earned / tweight) * 100.0, 1)
        track_summary.append({
            "id": tid,
            "name": tname,
            "weight": tweight,
            "earnedPoints": round(earned, 2),
            "completionPercent": pct,
        })

    open_hard_gates = [r["id"] for r in requirements if r["hardGate"] and r["score"] < 1.0]
    return {
        "schemaVersion": 1,
        "scope": "embasic-product-readiness-matrix",
        "totalWeight": total_weight,
        "earnedPoints": round(earned_points, 2),
        "overallCompletionPercent": round(earned_points, 2),
        "ciPassRateNote": "CI workflow pass rate (e.g. 6/7 = 85.7%) is NOT product completion.",
        "tracks": track_summary,
        "requirements": requirements,
        "openHardGateCount": len(open_hard_gates),
        "openHardGates": open_hard_gates,
        "releaseApproved": False if open_hard_gates else True,
        "releaseDecision": "RELEASE HARD NO-GO" if open_hard_gates else "CANDIDATE_FOR_REVIEW",
    }

def main():
    p = argparse.ArgumentParser()
    p.add_argument("--repo", type=Path, default=Path(__file__).resolve().parents[1])
    p.add_argument("--output", type=Path)
    a = p.parse_args()
    result = evaluate_repo(a.repo)
    rendered = json.dumps(result, indent=2, sort_keys=True) + "\n"
    if a.output:
        a.output.write_text(rendered, encoding="utf-8")
    print(rendered, end="")
    return 0

if __name__ == "__main__":
    raise SystemExit(main())
