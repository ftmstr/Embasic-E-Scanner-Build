import unittest
from pathlib import Path

REPO = Path(__file__).resolve().parents[1]
GOLDEN = REPO / "tests/golden/page-filter-v1.tsv"

def clamp(v: int) -> int:
    return 0 if v < 0 else (255 if v > 255 else v)

def trunc_div(a: int, b: int) -> int:
    return int(a / b)

def ref_apply(r: int, g: int, b: int, a: int, mode: str):
    l = (77 * r + 150 * g + 29 * b + 128) >> 8
    if mode == "ORIGINAL":
        return r, g, b, a
    if mode == "COLOR":
        r1 = l + trunc_div((r - l) * 120, 100)
        g1 = l + trunc_div((g - l) * 120, 100)
        b1 = l + trunc_div((b - l) * 120, 100)
        return (
            clamp(trunc_div((r1 - 128) * 115, 100) + 134),
            clamp(trunc_div((g1 - 128) * 115, 100) + 134),
            clamp(trunc_div((b1 - 128) * 115, 100) + 134),
            a,
        )
    if mode == "GRAY":
        gl = clamp(trunc_div((l - 128) * 115, 100) + 132)
        return gl, gl, gl, a
    if mode == "BW":
        bw = 0 if l < 145 else 255
        return bw, bw, bw, a
    if mode == "DOCUMENT":
        if l >= 188:
            return 255, 255, 255, a
        return (
            clamp(trunc_div((r - 128) * 145, 100) + 136),
            clamp(trunc_div((g - 128) * 145, 100) + 136),
            clamp(trunc_div((b - 128) * 145, 100) + 136),
            a,
        )
    if mode == "RECEIPT":
        if l >= 176:
            return 255, 255, 255, a
        v = clamp(trunc_div((l - 128) * 175, 100) + 112)
        return v, v, v, a
    if mode == "WHITEBOARD":
        chroma = max(r, g, b) - min(r, g, b)
        if l >= 165 and chroma < 28:
            return 255, 255, 255, a
        return (
            clamp(l + trunc_div((r - l) * 150, 100) + 12),
            clamp(l + trunc_div((g - l) * 150, 100) + 12),
            clamp(l + trunc_div((b - l) * 150, 100) + 12),
            a,
        )
    raise ValueError(mode)

class CrossPlatformFilterAndHistoryParityTests(unittest.TestCase):
    def test_golden_fixture_42_rows_match_reference(self):
        rows = [
            line.split("\t")
            for line in GOLDEN.read_text(encoding="utf-8").splitlines()
            if line.strip() and not line.startswith("#")
        ]
        self.assertEqual(len(rows), 42)
        for p in rows:
            self.assertEqual(len(p), 10)
            actual = ref_apply(int(p[2]), int(p[3]), int(p[4]), int(p[5]), p[1])
            expected = (int(p[6]), int(p[7]), int(p[8]), int(p[9]))
            self.assertEqual(actual, expected, msg=f"{p[0]} / {p[1]}")

    def test_android_and_windows_files_and_csproj_links_present(self):
        required = [
            "android/app/src/main/kotlin/com/embasic/escanner/android/PageFilterRecipe.kt",
            "android/app/src/main/kotlin/com/embasic/escanner/android/PageFilterPipeline.kt",
            "android/app/src/main/kotlin/com/embasic/escanner/android/WorkspaceHistoryStack.kt",
            "android/app/src/test/kotlin/com/embasic/escanner/android/PageFilterRecipeTest.kt",
            "android/app/src/test/kotlin/com/embasic/escanner/android/WorkspaceHistoryStackTest.kt",
            "windows/Embasic.EScanner.Desktop/PageFilterRecipe.cs",
            "windows/Embasic.EScanner.Desktop/WorkspaceHistoryStack.cs",
        ]
        for rel in required:
            self.assertTrue((REPO / rel).is_file(), msg=f"Missing {rel}")
        csproj = (REPO / "windows/Embasic.EScanner.RotationSelfTest/Embasic.EScanner.RotationSelfTest.csproj").read_text(encoding="utf-8")
        self.assertIn("PageFilterRecipe.cs", csproj)
        self.assertIn("WorkspaceHistoryStack.cs", csproj)
        self.assertIn("page-filter-v1.tsv", csproj)

if __name__ == "__main__":
    unittest.main()
