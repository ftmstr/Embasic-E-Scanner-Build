import unittest
from pathlib import Path

REPO_ROOT = Path(__file__).resolve().parents[1]
SPDF_TSV = REPO_ROOT / "tests/golden/searchable-pdf-v1.tsv"
BUDGET_TSV = REPO_ROOT / "tests/golden/searchable-pdf-budget-v1.tsv"
KT_SPDF = REPO_ROOT / "android/app/src/main/kotlin/com/embasic/escanner/android/SearchablePdfTextLayerContract.kt"
CS_SPDF = REPO_ROOT / "windows/Embasic.EScanner.Desktop/SearchablePdfTextLayerContract.cs"
RPW_CS = REPO_ROOT / "windows/Embasic.EScanner.Desktop/RasterPdfWriter.cs"
KT_TEST = REPO_ROOT / "android/app/src/test/kotlin/com/embasic/escanner/android/SearchablePdfTextLayerContractTest.kt"


def _fold_ascii(s: str) -> str:
    trans = str.maketrans({
        "ğ": "g", "Ğ": "G", "ş": "s", "Ş": "S",
        "ı": "i", "İ": "I", "ç": "c", "Ç": "C",
        "ö": "o", "Ö": "O", "ü": "u", "Ü": "U",
    })
    s = s.translate(trans)
    out = []
    for ch in s:
        o = ord(ch)
        if ch == "\\":
            out.append("\\\\")
        elif ch == "(":
            out.append("\\(")
        elif ch == ")":
            out.append("\\)")
        elif 0x20 <= o <= 0x7E:
            out.append(ch)
        else:
            out.append("?")
    return "".join(out)


def _fmt(c: int) -> str:
    sign = "-" if c < 0 else ""
    av = abs(c)
    return f"{sign}{av // 100}.{av % 100:02d}"


def _build_stream(verdict: str, strict: bool, spec: str):
    if verdict in ("BLURRY", "LOW_CONTRAST") or not spec.strip():
        return (False, 0, "")
    words = []
    for item in spec.split(";"):
        txt, rest = item.rsplit("@", 1)
        coords_s, conf_s = rest.rsplit(":", 1)
        l, t, r, b = (int(v) for v in coords_s.split(","))
        if int(conf_s) >= 55:
            words.append((txt.strip(), l, t, r, b, int(conf_s)))
        elif strict:
            return (False, 0, "")
    if not words or (sum(w[5] for w in words) // len(words)) < 65:
        return (False, 0, "")
    words.sort(key=lambda w: (w[2], w[1], w[0]))
    sb = ["BT\n3 Tr\n"]
    for txt, l, t, _r, b, _c in words:
        x_c = (l * 595 * 100) // 1000
        y_bot_c = (842 * 100) - ((b * 842 * 100) // 1000)
        h_c = max(100, ((b - t) * 842 * 100) // 1000)
        f_c = min(7200, max(400, (h_c * 80) // 100))
        y_base_c = min(842 * 100, max(0, y_bot_c + (h_c * 15) // 100))
        sb.append(f"/F1 {_fmt(f_c)} Tf\n1 0 0 1 {_fmt(x_c)} {_fmt(y_base_c)} Tm ({_fold_ascii(txt)}) Tj\n")
    sb.append("ET\n")
    return (True, len(words), "".join(sb))


def _eval_budget(pages: int, img_b: int, words_p: int):
    if pages < 1 or pages > 1000:
        return (False, "REJECTED_PAGE_LIMIT", 0, 0)
    if img_b < 0 or words_p < 0:
        return (False, "REJECTED_INVALID_INPUT", 0, 0)
    tb = words_p * 42 + 64
    pdf_b = 512 + pages * (img_b + tb + 256)
    mem_b = 24 * 1024 * 1024 + img_b + tb + pages * 1024
    if pdf_b > 512 * 1024 * 1024:
        return (False, "REJECTED_PDF_SIZE_LIMIT", pdf_b, mem_b)
    if mem_b > 128 * 1024 * 1024:
        return (False, "REJECTED_MEMORY_BUDGET", pdf_b, mem_b)
    return (True, "ADMITTED", pdf_b, mem_b)


class SearchablePdfContractTests(unittest.TestCase):
    def test_searchable_pdf_text_layer_golden_traces(self):
        rows = [
            l.split("\t")
            for l in SPDF_TSV.read_text(encoding="utf-8").splitlines()
            if l.strip() and not l.lstrip().startswith("#")
        ]
        self.assertEqual(len(rows), 5)
        for cols in rows:
            cid, _pid, _lang, verdict, strict_s, spec, exp_emit_s, exp_cnt_s, sub1, sub2, mat = cols
            emitted, cnt, stream = _build_stream(verdict, strict_s == "true", spec)
            self.assertEqual(emitted, exp_emit_s == "true", cid)
            self.assertEqual(cnt, int(exp_cnt_s), cid)
            if emitted:
                self.assertTrue(stream.startswith("BT\n3 Tr\n"), cid)
                self.assertTrue(stream.endswith("ET\n"), cid)
                if sub1:
                    self.assertIn(sub1, stream, cid)
                if sub2:
                    self.assertIn(sub2, stream, cid)
                if mat:
                    self.assertIn(mat, stream, cid)
            else:
                self.assertEqual(stream, "", cid)

    def test_searchable_pdf_1_to_1000p_streaming_budget_traces(self):
        rows = [
            l.split("\t")
            for l in BUDGET_TSV.read_text(encoding="utf-8").splitlines()
            if l.strip() and not l.lstrip().startswith("#")
        ]
        self.assertEqual(len(rows), 7)
        for cid, pc_s, ib_s, wp_s, exp_adm_s, exp_verd, exp_pdf_s, exp_mem_s in rows:
            res = _eval_budget(int(pc_s), int(ib_s), int(wp_s))
            self.assertEqual(res, (exp_adm_s == "true", exp_verd, int(exp_pdf_s), int(exp_mem_s)), cid)

    def test_kotlin_csharp_and_raster_pdf_writer_integration_present(self):
        kt = KT_SPDF.read_text(encoding="utf-8")
        cs = CS_SPDF.read_text(encoding="utf-8")
        rpw = RPW_CS.read_text(encoding="utf-8")
        kt_t = KT_TEST.read_text(encoding="utf-8")
        self.assertIn("MAX_BENCHMARK_PAGES: Int = 1_000", kt)
        self.assertIn("MaxBenchmarkPages = 1_000", cs)
        self.assertIn("SearchablePdfTextLayerContract.BuildInvisibleTextContentStream", rpw)
        self.assertIn("searchable-pdf-v1.tsv", kt_t)
        self.assertIn("searchable-pdf-budget-v1.tsv", kt_t)


if __name__ == "__main__":
    unittest.main()
