import unittest
from pathlib import Path

REPO_ROOT = Path(__file__).resolve().parents[1]
OCR_TSV = REPO_ROOT / "tests/golden/offline-ocr-v1.tsv"
BAND_TSV = REPO_ROOT / "tests/golden/ocr-text-bands-v1.tsv"
KT_OCR = REPO_ROOT / "android/app/src/main/kotlin/com/embasic/escanner/android/OfflineOcrContract.kt"
CS_OCR = REPO_ROOT / "windows/Embasic.EScanner.Desktop/OfflineOcrContract.cs"
KT_TEST = REPO_ROOT / "android/app/src/test/kotlin/com/embasic/escanner/android/OfflineOcrContractTest.kt"


def _make_band_frame(w: int, h: int, pattern: str) -> bytes:
    buf = bytearray(w * h * 4)
    for y in range(h):
        for x in range(w):
            if pattern == "BLANK_WHITE":
                r = g = b = 248
            elif pattern == "SOLID_DARK":
                r = g = b = 22
            elif pattern == "TWO_TEXT_LINES":
                in_ink = (4 <= x <= 27) and ((6 <= y <= 9) or (18 <= y <= 21))
                r = g = b = 20 if in_ink else 245
            elif pattern == "SINGLE_HEADER_LINE":
                in_ink = (4 <= x <= 27) and (4 <= y <= 7)
                r = g = b = 20 if in_ink else 245
            else:
                raise ValueError(pattern)
            i = (y * w + x) * 4
            buf[i : i + 4] = bytes((r, g, b, 255))
    return bytes(buf)


def _estimate_bands(rgba: bytes, w: int, h: int):
    lum = []
    for i in range(0, len(rgba), 4):
        lum.append((299 * rgba[i] + 587 * rgba[i + 1] + 114 * rgba[i + 2]) // 1000)
    mean_lum = sum(lum) // (w * h)
    active = []
    counts = []
    for y in range(h):
        ink = sum(1 for x in range(w) if lum[y * w + x] + 40 <= mean_lum)
        counts.append(ink)
        pct = (ink * 100) // w
        active.append(15 <= pct <= 85)
    bands = []
    y = 0
    while y < h:
        if not active[y]:
            y += 1
            continue
        start = y
        ink_sum = 0
        while y < h and active[y]:
            ink_sum += counts[y]
            y += 1
        end = y - 1
        rows = end - start + 1
        if rows >= 2:
            bands.append(f"{start}-{end}:{(start * 1000) // h}-{((end + 1) * 1000) // h}:{(ink_sum * 100) // (rows * w)}")
    return bands


def _eval_ocr(page_id: str, verdict: str, strict: bool, spec: str):
    if verdict in ("BLURRY", "LOW_CONTRAST"):
        return ("REJECTED_BLURRY_INPUT", 0, 0, 0, "")
    if not spec.strip():
        return ("REJECTED_EMPTY_TEXT", 0, 0, 0, "")
    words = []
    for item in spec.split(";"):
        text, rest = item.rsplit("@", 1)
        coords_s, conf_s = rest.rsplit(":", 1)
        l, t, r, b = (int(v) for v in coords_s.split(","))
        words.append((text.strip(), l, t, r, b, int(conf_s)))
    admitted = [w for w in words if w[5] >= 55]
    rejected = len(words) - len(admitted)
    if not admitted or (strict and rejected > 0):
        return ("REJECTED_LOW_CONFIDENCE", 0, 0, rejected, "")
    mean_conf = sum(w[5] for w in admitted) // len(admitted)
    if mean_conf < 65:
        return ("REJECTED_LOW_CONFIDENCE", 0, 0, len(words), "")
    sorted_words = sorted(admitted, key=lambda w: (w[2], w[1], w[0]))
    buckets = []
    for w in sorted_words:
        if buckets and abs(w[2] - buckets[-1][0][2]) <= 12:
            buckets[-1].append(w)
        else:
            buckets.append([w])
    lines_txt = []
    for b in buckets:
        bw = sorted(b, key=lambda w: (w[1], w[2], w[0]))
        lines_txt.append(" ".join(w[0] for w in bw))
    status = "ACCEPTED_WITH_WARNINGS" if rejected > 0 else "ACCEPTED"
    return (status, mean_conf, len(admitted), rejected, "\n".join(lines_txt))


class OfflineOcrContractTests(unittest.TestCase):
    def test_offline_ocr_golden_cases_and_fail_closed_guard(self):
        rows = [
            l.split("\t")
            for l in OCR_TSV.read_text(encoding="utf-8").splitlines()
            if l.strip() and not l.lstrip().startswith("#")
        ]
        self.assertEqual(len(rows), 8)
        for cols in rows:
            case_id, page_id, _lang, verdict, strict_s, spec, exp_st, exp_m, exp_a, exp_r, exp_txt = cols
            res = _eval_ocr(page_id, verdict, strict_s == "true", spec)
            self.assertEqual(res, (exp_st, int(exp_m), int(exp_a), int(exp_r), exp_txt.replace("\\n", "\n")), case_id)

    def test_text_band_projection_golden_cases(self):
        rows = [
            l.split("\t")
            for l in BAND_TSV.read_text(encoding="utf-8").splitlines()
            if l.strip() and not l.lstrip().startswith("#")
        ]
        self.assertEqual(len(rows), 4)
        for case_id, w_s, h_s, pat, exp_cnt, exp_spec in rows:
            bands = _estimate_bands(_make_band_frame(int(w_s), int(h_s), pat), int(w_s), int(h_s))
            self.assertEqual(len(bands), int(exp_cnt), case_id)
            self.assertEqual(";".join(bands), exp_spec, case_id)

    def test_kotlin_and_csharp_contracts_and_tests_present_with_zero_external_deps(self):
        kt = KT_OCR.read_text(encoding="utf-8")
        cs = CS_OCR.read_text(encoding="utf-8")
        kt_t = KT_TEST.read_text(encoding="utf-8")
        for sym in ["DEFAULT_MIN_WORD_CONFIDENCE_PERCENT: Int = 55", "DEFAULT_MIN_PAGE_CONFIDENCE_PERCENT: Int = 65", "REJECTED_BLURRY_INPUT", "REJECTED_LOW_CONFIDENCE", "estimateCandidateTextBands"]:
            self.assertIn(sym, kt)
        for sym in ["DefaultMinWordConfidencePercent = 55", "DefaultMinPageConfidencePercent = 65", "RejectedBlurryInput", "RejectedLowConfidence", "EstimateCandidateTextBands"]:
            self.assertIn(sym, cs)
        self.assertIn("offline-ocr-v1.tsv", kt_t)
        self.assertIn("ocr-text-bands-v1.tsv", kt_t)


if __name__ == "__main__":
    unittest.main()
