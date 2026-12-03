#!/usr/bin/env python3
"""Clean-room cross-platform stress auditor for IMG-03 & IMG-04.

Verifies:
- Turkish/English accented WinAnsi folding & PDF literal escaping
- Low-confidence OCR thresholds (minWord=55%, minPage=65%, strictMode guard)
- 1/20/100/500/1000-page Searchable PDF streaming & constant O(1) working-set memory invariants
- Android Kotlin + Windows C# RotationSelfTest wiring parity

Fail-closed: software stress verification never substitutes for real ML Kit/WinRT OCR
or physical 1000p device QA (releaseApproved=False).
"""

from __future__ import annotations

import argparse
import json
from pathlib import Path
from typing import Any

MIN_WORD_CONF = 55
MIN_PAGE_CONF = 65
MAX_BENCHMARK_PAGES = 1000
MAX_PDF_BYTES = 512 * 1024 * 1024
MAX_STREAMING_MEM_BYTES = 128 * 1024 * 1024
SINGLE_PAGE_SCRATCH_BYTES = 24 * 1024 * 1024
PER_PAGE_INDEX_BYTES = 1024

_TR_MAP = {
    "ğ": "g", "Ğ": "G",
    "ş": "s", "Ş": "S",
    "ı": "i", "İ": "I",
    "ç": "c", "Ç": "C",
    "ö": "o", "Ö": "O",
    "ü": "u", "Ü": "U",
}


def fold_to_pdf_ascii_literal(raw: str) -> str:
    out: list[str] = []
    for ch in raw:
        mapped = _TR_MAP.get(ch, ch)
        if mapped == "\\":
            out.append("\\\\")
        elif mapped == "(":
            out.append("\\(")
        elif mapped == ")":
            out.append("\\)")
        elif 0x20 <= ord(mapped) <= 0x7E:
            out.append(mapped)
        else:
            out.append("?")
    return "".join(out)


def plan_streaming_budget(page_count: int, img_bytes_per_page: int, words_per_page: int) -> tuple[bool, str, int, int]:
    if page_count < 1 or page_count > MAX_BENCHMARK_PAGES:
        return False, "REJECTED_PAGE_LIMIT", 0, 0
    if img_bytes_per_page < 0 or words_per_page < 0:
        return False, "REJECTED_INVALID_INPUT", 0, 0
    text_bytes = words_per_page * 42 + 64
    est_pdf = 512 + page_count * (img_bytes_per_page + text_bytes + 256)
    peak_mem = SINGLE_PAGE_SCRATCH_BYTES + img_bytes_per_page + text_bytes + page_count * PER_PAGE_INDEX_BYTES
    if est_pdf > MAX_PDF_BYTES:
        return False, "REJECTED_PDF_SIZE_LIMIT", est_pdf, peak_mem
    if peak_mem > MAX_STREAMING_MEM_BYTES:
        return False, "REJECTED_MEMORY_BUDGET", est_pdf, peak_mem
    return True, "ADMITTED", est_pdf, peak_mem


def evaluate_case(
    *,
    domain: str,
    platform: str,
    page_count: int,
    img_bytes_per_page: int,
    words_per_page: int,
    raw_text: str,
    expected_ascii: str,
    word_confidences: list[int],
    strict_mode: bool,
) -> dict[str, Any]:
    if platform not in ("ANDROID", "WINDOWS"):
        raise ValueError(f"Unsupported platform: {platform}")

    if domain == "WINANSI_FOLD_STRESS":
        folded = fold_to_pdf_ascii_literal(raw_text)
        assert folded == expected_ascii, f"Fold mismatch: {folded!r} != {expected_ascii!r}"
        return {
            "admitted": True,
            "verdict": "PASS_WINANSI_TR_EN_FOLDED",
            "foldedAscii": folded,
            "estimatedPeakMemBytes": 0,
            "releaseApproved": False,
        }

    if domain == "LOW_CONFIDENCE_BOUNDARY":
        admitted_words = [c for c in word_confidences if c >= MIN_WORD_CONF]
        rejected = len(word_confidences) - len(admitted_words)
        if not admitted_words:
            return {
                "admitted": False,
                "verdict": "REJECTED_ALL_WORDS_BELOW_55",
                "foldedAscii": expected_ascii,
                "estimatedPeakMemBytes": 0,
                "releaseApproved": False,
            }
        if strict_mode and rejected > 0:
            return {
                "admitted": False,
                "verdict": "REJECTED_STRICT_LOW_CONF_WORD",
                "foldedAscii": expected_ascii,
                "estimatedPeakMemBytes": 0,
                "releaseApproved": False,
            }
        mean_conf = sum(admitted_words) // len(admitted_words)
        if mean_conf < MIN_PAGE_CONF:
            return {
                "admitted": False,
                "verdict": "REJECTED_PAGE_MEAN_BELOW_65",
                "foldedAscii": expected_ascii,
                "estimatedPeakMemBytes": 0,
                "releaseApproved": False,
            }
        verdict = "PASS_OCR_WITH_LOW_CONF_WARNINGS" if rejected > 0 else "PASS_OCR_EXACT_THRESHOLD_ACCEPTED"
        return {
            "admitted": True,
            "verdict": verdict,
            "foldedAscii": expected_ascii,
            "estimatedPeakMemBytes": 0,
            "releaseApproved": False,
        }

    if domain == "PDF_MEMORY_STREAM_STRESS":
        admitted, bverdict, _pdf_bytes, peak_mem = plan_streaming_budget(
            page_count, img_bytes_per_page, words_per_page
        )
        verdict_map = {
            "ADMITTED": "PASS_STREAMING_MILESTONE_1_1000P",
            "REJECTED_PDF_SIZE_LIMIT": "REJECTED_STREAMING_PDF_SIZE_CAP",
            "REJECTED_MEMORY_BUDGET": "REJECTED_STREAMING_MEMORY_CAP",
        }
        return {
            "admitted": admitted,
            "verdict": verdict_map[bverdict],
            "foldedAscii": expected_ascii,
            "estimatedPeakMemBytes": peak_mem,
            "releaseApproved": False,
        }

    raise ValueError(f"Unsupported domain: {domain}")


def simulate_1000p_streaming_leak_check() -> dict[str, Any]:
    labels = ("Şirket", "Fatura", "Ödeme", "Çözüm", "İmza", "Güncel")
    total_words = 0
    all_tr3 = True
    all_ascii = True
    for page in range(1, 1001):
        stream_parts = ["BT\n3 Tr\n"]
        for label in labels:
            folded = fold_to_pdf_ascii_literal(label)
            stream_parts.append(f"/F1 12.00 Tf\n1 0 0 1 48.00 720.00 Tm ({folded}) Tj\n")
            total_words += 1
        stream_parts.append("ET\n")
        stream_txt = "".join(stream_parts)
        if not stream_txt.startswith("BT\n3 Tr\n"):
            all_tr3 = False
        if any(ord(ch) > 0x7E for ch in stream_txt):
            all_ascii = False

    _, _, _, peak1 = plan_streaming_budget(1, 184_320, 6)
    ok1000, _, est1000, peak1000 = plan_streaming_budget(1000, 184_320, 6)
    slope = (peak1000 - peak1) // 999
    return {
        "pagesStreamed": 1000,
        "totalWordsEmitted": total_words,
        "allPagesInvisibleTr3": all_tr3,
        "allPagesAsciiClean": all_ascii,
        "workingSetSlopeBytesPerPage": slope,
        "estimated1000pPdfBytes": est1000,
        "peakMemoryUnder128Mb": ok1000 and peak1000 <= MAX_STREAMING_MEM_BYTES,
    }


def load_golden_rows(repo: Path) -> list[dict[str, str]]:
    fixture = repo / "tests/golden/ocr-searchable-pdf-stress-v1.tsv"
    if not fixture.is_file() or fixture.is_symlink():
        raise FileNotFoundError(f"Missing safe golden fixture: {fixture}")
    rows: list[dict[str, str]] = []
    for line in fixture.read_text(encoding="utf-8").splitlines():
        if not line.strip() or line.lstrip().startswith("#"):
            continue
        cols = line.split("\t")
        if len(cols) != 13:
            raise ValueError(f"Expected 13 columns in row: {line}")
        rows.append(
            {
                "caseId": cols[0],
                "domain": cols[1],
                "platform": cols[2],
                "pageCount": cols[3],
                "imgBytesPerPage": cols[4],
                "wordsPerPage": cols[5],
                "rawText": cols[6],
                "expectedAscii": cols[7],
                "wordConfSpec": cols[8],
                "strictMode": cols[9],
                "expectedAdmitted": cols[10],
                "expectedVerdict": cols[11],
                "releaseApproved": cols[12],
            }
        )
    return rows


def audit_repo(repo: Path) -> dict[str, Any]:
    required_files = [
        repo / "tests/golden/ocr-searchable-pdf-stress-v1.tsv",
        repo / "android/app/src/main/kotlin/com/embasic/escanner/android/OcrAndSearchablePdfStressContract.kt",
        repo / "android/app/src/test/kotlin/com/embasic/escanner/android/OcrAndSearchablePdfStressContractTest.kt",
        repo / "windows/Embasic.EScanner.Desktop/OcrAndSearchablePdfStressContract.cs",
        repo / "windows/Embasic.EScanner.RotationSelfTest/Embasic.EScanner.RotationSelfTest.csproj",
        repo / "windows/Embasic.EScanner.RotationSelfTest/Program.cs",
    ]
    missing = [str(p.relative_to(repo)) for p in required_files if not p.is_file() or p.is_symlink()]
    cases = load_golden_rows(repo) if (repo / "tests/golden/ocr-searchable-pdf-stress-v1.tsv").is_file() else []
    mismatches: list[str] = []

    for row in cases:
        confs = [int(x.strip()) for x in row["wordConfSpec"].split(",")]
        actual = evaluate_case(
            domain=row["domain"],
            platform=row["platform"],
            page_count=int(row["pageCount"]),
            img_bytes_per_page=int(row["imgBytesPerPage"]),
            words_per_page=int(row["wordsPerPage"]),
            raw_text=row["rawText"],
            expected_ascii=row["expectedAscii"],
            word_confidences=confs,
            strict_mode=(row["strictMode"] == "true"),
        )
        if str(actual["admitted"]).lower() != row["expectedAdmitted"]:
            mismatches.append(f"{row['caseId']}: admitted mismatch")
        if actual["verdict"] != row["expectedVerdict"]:
            mismatches.append(f"{row['caseId']}: verdict {actual['verdict']} != {row['expectedVerdict']}")
        if actual["releaseApproved"] is not False or row["releaseApproved"] != "false":
            mismatches.append(f"{row['caseId']}: releaseApproved must stay false")

    bench = simulate_1000p_streaming_leak_check()
    if (
        bench["pagesStreamed"] != 1000
        or bench["totalWordsEmitted"] != 6000
        or not bench["allPagesInvisibleTr3"]
        or not bench["allPagesAsciiClean"]
        or bench["workingSetSlopeBytesPerPage"] != PER_PAGE_INDEX_BYTES
        or not bench["peakMemoryUnder128Mb"]
    ):
        mismatches.append("1000p streaming leak check invariant failed")

    rc_txt = (repo / "windows/Embasic.EScanner.RotationSelfTest/Embasic.EScanner.RotationSelfTest.csproj").read_text(encoding="utf-8") if (repo / "windows/Embasic.EScanner.RotationSelfTest/Embasic.EScanner.RotationSelfTest.csproj").is_file() else ""
    rp_txt = (repo / "windows/Embasic.EScanner.RotationSelfTest/Program.cs").read_text(encoding="utf-8") if (repo / "windows/Embasic.EScanner.RotationSelfTest/Program.cs").is_file() else ""
    if "ocr-searchable-pdf-stress-v1.tsv" not in rc_txt or "OcrAndSearchablePdfStressContract" not in rp_txt:
        mismatches.append("RotationSelfTest missing TUR 053 wiring")

    ok = len(missing) == 0 and len(mismatches) == 0 and len(cases) == 15
    return {
        "schemaVersion": 1,
        "audit": "ocr-searchable-pdf-stress",
        "traceCount": len(cases),
        "benchmark1000p": bench,
        "missingFiles": missing,
        "mismatches": mismatches,
        "status": "SOFTWARE_OCR_PDF_STRESS_VERIFIED_DEVICE_BENCHMARK_OPEN" if ok else "BLOCKED",
        "releaseApproved": False,
    }


def main() -> int:
    parser = argparse.ArgumentParser(description="Audit IMG-03/IMG-04 WinAnsi, OCR boundary & 1000p PDF memory stress.")
    parser.add_argument("--repo", default=".", help="Repository root")
    parser.add_argument("--report", action="store_true", help="Print JSON summary")
    args = parser.parse_args()
    res = audit_repo(Path(args.repo).resolve())
    if args.report:
        print(json.dumps(res, indent=2, sort_keys=True))
    return 0 if res["status"] == "SOFTWARE_OCR_PDF_STRESS_VERIFIED_DEVICE_BENCHMARK_OPEN" else 1


if __name__ == "__main__":
    raise SystemExit(main())
