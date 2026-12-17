import unittest
from pathlib import Path

REPO = Path(__file__).resolve().parents[1]
GOLDEN = REPO / "tests/golden/document-edge-v1.tsv"


def clamp(v: int, lo: int, hi: int) -> int:
    return lo if v < lo else (hi if v > hi else v)


def make_frame(w: int, h: int, pattern: str) -> bytes:
    buf = bytearray(w * h * 4)
    for y in range(h):
        for x in range(w):
            if pattern == "CRISP_DOC":
                in_doc = 4 <= x <= w - 5 and 4 <= y <= h - 5
                is_text = in_doc and (y in (9, 10, 14, 15, 19, 20) and 8 <= x <= w - 9 and (x % 3 != 0))
                if is_text:
                    r, g, b = 30, 32, 36
                elif in_doc:
                    r, g, b = 238, 238, 240
                else:
                    r, g, b = 24, 28, 34
            elif pattern == "BLURRY_DOC":
                dx = min(x - 3, (w - 4) - x) if 3 <= x <= w - 4 else -1
                dy = min(y - 3, (h - 4) - y) if 3 <= y <= h - 4 else -1
                d = min(dx, dy)
                v = 40 if d < 0 else (80 if d == 0 else (120 if d == 1 else (160 if d == 2 else 200)))
                r, g, b = v, v, v
            elif pattern == "CLIPPED_GLARE":
                r, g, b = (210, 210, 210) if (10 <= x <= 21 and 10 <= y <= 21) else (252, 252, 252)
            elif pattern == "FLAT_GRAY":
                r, g, b = 128, 128, 128
            elif pattern == "SMALL_INSET":
                in_doc = 6 <= x <= w - 7 and 7 <= y <= h - 6
                is_text = in_doc and (y % 4 == 0 and 9 <= x <= w - 10)
                if is_text:
                    r, g, b = 25, 25, 25
                elif in_doc:
                    r, g, b = 240, 240, 240
                else:
                    r, g, b = 30, 35, 40
            else:
                raise ValueError(pattern)
            idx = (y * w + x) * 4
            buf[idx : idx + 4] = bytes((r, g, b, 255))
    return bytes(buf)


def ref_analyze(rgba: bytes, w: int, h: int):
    sx = max(1, w // 128)
    sy = max(1, h // 128)
    gw = (w + sx - 1) // sx
    gh = (h + sy - 1) // sy
    lum = [[0] * gw for _ in range(gh)]
    clipped = 0
    for gy in range(gh):
        py = gy * sy
        for gx in range(gw):
            px = gx * sx
            i = (py * w + px) * 4
            l = (77 * rgba[i] + 150 * rgba[i + 1] + 29 * rgba[i + 2] + 128) >> 8
            lum[gy][gx] = l
            if l >= 248:
                clipped += 1
    clip_pct = (clipped * 100) // (gw * gh)
    if gw < 3 or gh < 3:
        return ("false", "0,0;1000,0;1000,1000;0,1000", 0, 0, clip_pct, 0, "CLIPPED" if clip_pct >= 75 else "LOW_CONTRAST")
    interior = (gw - 2) * (gh - 2)
    mags = [[0] * gw for _ in range(gh)]
    max_sobel = 0
    sum_lap = 0
    for gy in range(1, gh - 1):
        for gx in range(1, gw - 1):
            l00, l01, l02 = lum[gy - 1][gx - 1], lum[gy - 1][gx], lum[gy - 1][gx + 1]
            l10, l11, l12 = lum[gy][gx - 1], lum[gy][gx], lum[gy][gx + 1]
            l20, l21, l22 = lum[gy + 1][gx - 1], lum[gy + 1][gx], lum[gy + 1][gx + 1]
            sxv = -l00 + l02 - 2 * l10 + 2 * l12 - l20 + l22
            syv = -l00 - 2 * l01 - l02 + l20 + 2 * l21 + l22
            mag = abs(sxv) + abs(syv)
            mags[gy][gx] = mag
            if mag > max_sobel:
                max_sobel = mag
            sum_lap += abs(4 * l11 - l01 - l21 - l10 - l12)
    edge_contrast = clamp((max_sobel * 100) // 600, 0, 100)
    sharpness = clamp((sum_lap * 100) // (interior * 80), 0, 100)
    thresh = max(64, max_sobel // 4)
    min_x, max_x, min_y, max_y, count = gw, -1, gh, -1, 0
    for gy in range(1, gh - 1):
        for gx in range(1, gw - 1):
            if mags[gy][gx] >= thresh:
                count += 1
                min_x = min(min_x, gx)
                max_x = max(max_x, gx)
                min_y = min(min_y, gy)
                max_y = max(max_y, gy)
    quad_str = "80,80;920,80;920,920;80,920"
    detected = "false"
    if max_sobel >= 64 and count >= 4 and edge_contrast >= 20:
        l_n = clamp((min_x * 1000) // (gw - 1), 0, 1000)
        r_n = clamp((max_x * 1000) // (gw - 1), 0, 1000)
        t_n = clamp((min_y * 1000) // (gh - 1), 0, 1000)
        b_n = clamp((max_y * 1000) // (gh - 1), 0, 1000)
        if r_n - l_n >= 20 and b_n - t_n >= 20 and ((r_n - l_n) * (b_n - t_n) * 2) >= 100_000:
            quad_str = f"{l_n},{t_n};{r_n},{t_n};{r_n},{b_n};{l_n},{b_n}"
            detected = "true"
    quality = clamp((sharpness * 60 + edge_contrast * 40) // 100 - max(0, clip_pct - 35), 0, 100)
    if clip_pct >= 75:
        verdict = "CLIPPED"
    elif edge_contrast < 20 or detected == "false":
        verdict = "LOW_CONTRAST"
    elif sharpness < 30:
        verdict = "BLURRY"
    else:
        verdict = "ACCEPTABLE"
    return (detected, quad_str, sharpness, edge_contrast, clip_pct, quality, verdict)


class DocumentEdgeDetectorTests(unittest.TestCase):
    def test_golden_fixture_6_rows_match_reference(self):
        rows = [
            line.split("\t")
            for line in GOLDEN.read_text(encoding="utf-8").splitlines()
            if line.strip() and not line.startswith("#")
        ]
        self.assertEqual(len(rows), 6)
        for p in rows:
            self.assertEqual(len(p), 11)
            w, h = int(p[1]), int(p[2])
            actual = ref_analyze(make_frame(w, h, p[3]), w, h)
            expected = (p[4], p[5], int(p[6]), int(p[7]), int(p[8]), int(p[9]), p[10])
            self.assertEqual(actual, expected, msg=f"Mismatch on {p[0]}")

    def test_cross_platform_edge_files_and_csproj_wiring_present(self):
        required = [
            "android/app/src/main/kotlin/com/embasic/escanner/android/DocumentEdgeDetector.kt",
            "android/app/src/test/kotlin/com/embasic/escanner/android/DocumentEdgeDetectorTest.kt",
            "windows/Embasic.EScanner.Desktop/DocumentEdgeDetector.cs",
            "tests/golden/document-edge-v1.tsv",
        ]
        for rel in required:
            self.assertTrue((REPO / rel).is_file(), msg=f"Missing {rel}")

        kt = (REPO / required[0]).read_text(encoding="utf-8")
        cs = (REPO / required[2]).read_text(encoding="utf-8")
        csproj = (REPO / "windows/Embasic.EScanner.RotationSelfTest/Embasic.EScanner.RotationSelfTest.csproj").read_text(encoding="utf-8")
        prog = (REPO / "windows/Embasic.EScanner.RotationSelfTest/Program.cs").read_text(encoding="utf-8")
        gradle = (REPO / "android/app/build.gradle.kts").read_text(encoding="utf-8")

        self.assertIn("PageQuadRecipe.parse", kt)
        self.assertIn("PageQuadRecipe.TryParse", cs)
        self.assertIn("DocumentEdgeDetector.cs", csproj)
        self.assertIn("document-edge-v1.tsv", csproj)
        self.assertIn("DocumentEdgeDetector.AnalyzeRgba", prog)
        self.assertNotIn("opencv", gradle.lower())


if __name__ == "__main__":
    unittest.main()
