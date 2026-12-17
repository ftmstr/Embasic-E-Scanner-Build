import unittest
from pathlib import Path

REPO = Path(__file__).resolve().parents[1]
GOLDEN = REPO / "tests/golden/tls-pinning-v1.tsv"
ZERO_PIN = "0" * 64


def is_canonical_pin(val: str) -> bool:
    return len(val) == 64 and val != ZERO_PIN and all(c in "0123456789abcdef" for c in val)


def is_valid_host(host: str) -> bool:
    if not host or len(host) > 120 or "*" in host or host.startswith(".") or host.endswith("."):
        return False
    return all(c.isalnum() or c in ".-" for c in host)


def ref_verify(expected_pin: str, expected_host: str, spki: str, der: str, sans: str, not_before: int, not_after: int, now: int) -> str:
    if not is_canonical_pin(expected_pin) or not is_valid_host(expected_host):
        return "REJECTED_MALFORMED_PIN"
    has_spki = is_canonical_pin(spki)
    has_der = is_canonical_pin(der)
    if not has_spki and not has_der:
        return "REJECTED_EMPTY_CHAIN"
    if not_before < 0 or not_after <= not_before or now < not_before or now >= not_after:
        return "REJECTED_CERT_EXPIRED"
    host_l = expected_host.lower()
    san_list = [s.strip().lower() for s in sans.split(";") if s.strip()] if sans else []
    if not any("*" not in s and s == host_l for s in san_list):
        return "REJECTED_HOST_MISMATCH"
    if (has_spki and spki == expected_pin) or (has_der and der == expected_pin):
        return "VERIFIED"
    return "REJECTED_PIN_MISMATCH"


class TlsFingerprintPinVerifierTests(unittest.TestCase):
    def test_golden_fixture_10_traces_match_reference(self):
        rows = [
            line.split("\t")
            for line in GOLDEN.read_text(encoding="utf-8").splitlines()
            if line.strip() and not line.startswith("#")
        ]
        self.assertEqual(len(rows), 10)
        for p in rows:
            self.assertEqual(len(p), 10)
            actual = ref_verify(p[1], p[2], p[3], p[4], p[5], int(p[6]), int(p[7]), int(p[8]))
            self.assertEqual(actual, p[9], msg=f"Mismatch on {p[0]}")

    def test_cross_platform_pin_verifier_guards_present(self):
        kt = REPO / "android/app/src/main/kotlin/com/embasic/escanner/android/TlsFingerprintPinVerifier.kt"
        kt_test = REPO / "android/app/src/test/kotlin/com/embasic/escanner/android/TlsFingerprintPinVerifierTest.kt"
        cs = REPO / "windows/Embasic.EScanner.Contracts/TlsFingerprintPinVerifier.cs"
        st_csproj = REPO / "windows/Embasic.EScanner.SelfTest/Embasic.EScanner.SelfTest.csproj"
        st_prog = REPO / "windows/Embasic.EScanner.SelfTest/Program.cs"
        gradle = REPO / "android/app/build.gradle.kts"

        for p in (kt, kt_test, cs, st_csproj, st_prog, gradle):
            self.assertTrue(p.is_file(), msg=f"Missing {p}")

        kt_text = kt.read_text(encoding="utf-8")
        cs_text = cs.read_text(encoding="utf-8")
        self.assertIn("MessageDigest.isEqual", kt_text)
        self.assertIn("authorizePinnedSession", kt_text)
        self.assertIn("CryptographicOperations.FixedTimeEquals", cs_text)
        self.assertIn("AuthorizePinnedSession", cs_text)
        self.assertIn("tls-pinning-v1.tsv", st_csproj.read_text(encoding="utf-8"))
        self.assertIn("TlsFingerprintPinVerifier.AuthorizePinnedSession", st_prog.read_text(encoding="utf-8"))
        self.assertNotIn("okhttp", gradle.read_text(encoding="utf-8").lower())


if __name__ == "__main__":
    unittest.main()
