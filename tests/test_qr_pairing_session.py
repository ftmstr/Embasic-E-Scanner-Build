import unittest
from pathlib import Path

REPO = Path(__file__).resolve().parents[1]
GOLDEN = REPO / "tests/golden/qr-pairing-v1.tsv"
URI_PREFIX = "embasic://pair/v1?"
MAX_TTL_MILLIS = 300_000


def is_lower_hex(val: str, length: int) -> bool:
    return len(val) == length and all(c in "0123456789abcdef" for c in val)


def is_canonical_uuid(val: str) -> bool:
    if len(val) != 36 or val == "00000000-0000-0000-0000-000000000000":
        return False
    for idx, ch in enumerate(val):
        if idx in (8, 13, 18, 23):
            if ch != "-":
                return False
        elif ch not in "0123456789abcdef":
            return False
    return True


def is_valid_host_port(val: str) -> bool:
    if not val or len(val) > 128 or any(c.isspace() or c in "@/?#\\" for c in val):
        return False
    if val.count(":") != 1:
        return False
    host, port_s = val.split(":", 1)
    if not host or host.startswith(".") or host.endswith("."):
        return False
    if not all(c.isalnum() or c in ".-" for c in host):
        return False
    if not port_s.isdigit() or (len(port_s) > 1 and port_s[0] == "0"):
        return False
    port = int(port_s)
    return 1024 <= port <= 65535


def ref_parse(uri: str) -> str:
    if len(uri) > 512 or not uri.startswith(URI_PREFIX) or any(c.isspace() or c == "#" for c in uri):
        return "REJECT"
    parts = uri[len(URI_PREFIX) :].split("&")
    if len(parts) != 7:
        return "REJECT"
    fields = {}
    for part in parts:
        if "=" not in part:
            return "REJECT"
        k, v = part.split("=", 1)
        if not k or not v or k in fields:
            return "REJECT"
        fields[k] = v
    if set(fields.keys()) != {"s", "t", "n", "h", "p", "iat", "exp"}:
        return "REJECT"
    if not (fields["iat"].isdigit() and fields["exp"].isdigit()):
        return "REJECT"
    iat, exp = int(fields["iat"]), int(fields["exp"])
    if not (
        is_canonical_uuid(fields["s"])
        and is_lower_hex(fields["t"], 64)
        and is_lower_hex(fields["n"], 32)
        and is_valid_host_port(fields["h"])
        and is_lower_hex(fields["p"], 64)
        and iat >= 0
        and exp > iat
        and exp - iat <= MAX_TTL_MILLIS
    ):
        return "REJECT"
    return "ALLOW"


class QrPairingSessionTests(unittest.TestCase):
    def test_golden_fixture_10_traces_match_reference(self):
        rows = [
            line.split("\t")
            for line in GOLDEN.read_text(encoding="utf-8").splitlines()
            if line.strip() and not line.startswith("#")
        ]
        self.assertEqual(len(rows), 10)
        for p in rows:
            self.assertEqual(len(p), 3)
            self.assertEqual(ref_parse(p[1]), p[2], msg=f"Mismatch on {p[0]}")

    def test_cross_platform_qr_pairing_and_replay_guards_present(self):
        kt = REPO / "android/app/src/main/kotlin/com/embasic/escanner/android/QrPairingSession.kt"
        kt_test = REPO / "android/app/src/test/kotlin/com/embasic/escanner/android/QrPairingSessionTest.kt"
        cs = REPO / "windows/Embasic.EScanner.Contracts/QrPairingSession.cs"
        st_csproj = REPO / "windows/Embasic.EScanner.SelfTest/Embasic.EScanner.SelfTest.csproj"
        st_prog = REPO / "windows/Embasic.EScanner.SelfTest/Program.cs"
        gradle = REPO / "android/app/build.gradle.kts"

        for p in (kt, kt_test, cs, st_csproj, st_prog, gradle):
            self.assertTrue(p.is_file(), msg=f"Missing {p}")

        kt_text = kt.read_text(encoding="utf-8")
        cs_text = cs.read_text(encoding="utf-8")
        self.assertIn("SecureRandom", kt_text)
        self.assertIn("consumedNonces", kt_text)
        self.assertIn("ReceiveGateV1.open", kt_text)
        self.assertIn("RandomNumberGenerator", cs_text)
        self.assertIn("_consumedNonces", cs_text)
        self.assertIn("ReceiveGateV1.Open", cs_text)
        self.assertIn("qr-pairing-v1.tsv", st_csproj.read_text(encoding="utf-8"))
        self.assertIn("QrPairingCoordinator", st_prog.read_text(encoding="utf-8"))
        self.assertNotIn("zxing", gradle.read_text(encoding="utf-8").lower())


if __name__ == "__main__":
    unittest.main()
