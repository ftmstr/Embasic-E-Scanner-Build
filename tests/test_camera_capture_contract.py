import unittest
from pathlib import Path

REPO = Path(__file__).resolve().parents[1]
GOLDEN = REPO / "tests/golden/camera-capture-v1.tsv"

MAX_DIMENSION_PX = 8_000
MAX_PIXELS = 24_000_000
MAX_CAPTURE_BYTES = 32 * 1024 * 1024


def ref_admit(fmt: str, flash: str, nonce: str, width: int, height: int, rotation: int, byte_len: int, magic_hex: str) -> str:
    if fmt not in ("JPEG", "PNG") or flash not in ("OFF", "AUTO", "TORCH"):
        return "REJECT"
    n = nonce.strip()
    if not n or len(n) > 64 or not all(c.isalnum() or c in "-_" for c in n):
        return "REJECT"
    if rotation not in (0, 90, 180, 270):
        return "REJECT"
    if width <= 0 or height <= 0 or width > MAX_DIMENSION_PX or height > MAX_DIMENSION_PX:
        return "REJECT"
    if width * height > MAX_PIXELS:
        return "REJECT"
    if byte_len <= 0 or byte_len > MAX_CAPTURE_BYTES:
        return "REJECT"
    raw = bytes.fromhex(magic_hex)
    if fmt == "JPEG":
        if not (len(raw) >= 3 and raw[:3] == b"\xff\xd8\xff"):
            return "REJECT"
    else:
        if not (len(raw) >= 8 and raw[:8] == b"\x89PNG\r\n\x1a\n"):
            return "REJECT"
    return "ALLOW"


class CameraCaptureContractTests(unittest.TestCase):
    def test_golden_fixture_12_rows_match_reference(self):
        rows = [
            line.split("\t")
            for line in GOLDEN.read_text(encoding="utf-8").splitlines()
            if line.strip() and not line.startswith("#")
        ]
        self.assertEqual(len(rows), 12)
        for p in rows:
            self.assertEqual(len(p), 10)
            actual = ref_admit(p[1], p[2], p[3], int(p[4]), int(p[5]), int(p[6]), int(p[7]), p[8])
            self.assertEqual(actual, p[9], msg=f"Mismatch on {p[0]}")

    def test_android_clean_room_capture_files_and_stage_guards_present(self):
        contract = REPO / "android/app/src/main/kotlin/com/embasic/escanner/android/CameraCaptureContract.kt"
        bridge = REPO / "android/app/src/main/kotlin/com/embasic/escanner/android/CapturePrivateStageBridge.kt"
        junit = REPO / "android/app/src/test/kotlin/com/embasic/escanner/android/CameraCaptureContractTest.kt"
        gradle = REPO / "android/app/build.gradle.kts"

        for p in (contract, bridge, junit, gradle):
            self.assertTrue(p.is_file(), msg=f"Missing {p}")

        contract_text = contract.read_text(encoding="utf-8")
        bridge_text = bridge.read_text(encoding="utf-8")
        gradle_text = gradle.read_text(encoding="utf-8")

        self.assertIn("MAX_PIXELS", contract_text)
        self.assertIn("hasValidMagicHeader", contract_text)
        self.assertIn("PrivateImageStageCache.create", bridge_text)
        self.assertIn("PrivateImageStageCache.finish", bridge_text)
        self.assertIn("LinkOption.NOFOLLOW_LINKS", bridge_text)
        self.assertNotIn("androidx.camera", gradle_text)


if __name__ == "__main__":
    unittest.main()
