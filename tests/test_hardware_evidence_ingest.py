import hashlib
import json
import sys
import tempfile
import unittest
from pathlib import Path

sys.path.insert(0, str(Path(__file__).resolve().parents[1] / "scripts"))
import audit_hardware_evidence_ingest as m

REPO_ROOT = Path(__file__).resolve().parents[1]


def _make_probe_bundle(tmpdir: Path, reverse_clock: bool = False, leak_secret: bool = False, sandbox_dry_run: bool = False) -> Path:
    head = "02e3fc98849c66f6c8fcc0d3960d0176028a69f4"
    probes = []
    for idx in range(10):
        platform = "ANDROID" if idx < 5 else "WINDOWS"
        art = tmpdir / f"probe-{idx+1:02d}.json"
        art.write_text(f'{{"probe": {idx+1}}}\n', encoding="utf-8")
        digest = hashlib.sha256(art.read_bytes()).hexdigest()
        minute = 10 + idx
        if reverse_clock and idx == 6:
            minute = 12
        log_msg = f"probe={platform}-{idx+1:02d} status=PASS"
        if leak_secret and idx == 3:
            log_msg = "Authorization: Bearer secret-token-value"
        probes.append({
            "probeId": f"{platform[:3]}-{idx+1:02d}",
            "platform": platform,
            "status": "PASS",
            "artifactPath": art.name,
            "artifactSha256": digest,
            "sanitizedLog": log_msg,
            "completedAtUtc": f"2026-12-02T12:{minute:02d}:00Z",
        })
    bundle = {
        "schemaVersion": 1,
        "commitSha": head,
        "physicalHardwareExecuted": not sandbox_dry_run,
        "sandboxDryRunOnly": sandbox_dry_run,
        "externalPillarsSatisfied": ["HW_10"],
        "probes": [] if sandbox_dry_run else probes,
    }
    out = tmpdir / "bundle.json"
    out.write_text(json.dumps(bundle), encoding="utf-8")
    return out


class HardwareEvidenceIngestTests(unittest.TestCase):
    def test_16_golden_traces_and_wiring_pass(self):
        res = m.run_audit(REPO_ROOT)
        self.assertEqual(res["status"], "HARDWARE_INGEST_AND_GATE_CLOSURE_AUTOMATION_VERIFIED_0_OF_10_HW_OPEN")
        self.assertEqual(res["traceCount"], 16)
        self.assertEqual(res["missingFiles"], [])
        self.assertEqual(res["mismatches"], [])
        self.assertFalse(res["releaseApproved"])

    def test_live_repo_baseline_stays_0_of_10_and_hard_no_go(self):
        res = m.run_audit(REPO_ROOT)
        live = res["liveRepoState"]
        self.assertEqual(live["mandatoryProbes"], 10)
        self.assertEqual(live["probesCollected"], 0)
        self.assertEqual(live["hardGateCount"], 11)
        self.assertEqual(live["openGateCount"], 11)
        self.assertFalse(live["hashPinsVerified"])
        self.assertFalse(live["rootLicensePresent"])
        self.assertEqual(live["releaseDecision"], "RELEASE HARD NO-GO")
        self.assertFalse(live["releaseApproved"])

    def test_ingest_cli_rejects_dry_run_non_monotonic_and_secret_leak_while_sealing_valid_bundle(self):
        head = "02e3fc98849c66f6c8fcc0d3960d0176028a69f4"
        with tempfile.TemporaryDirectory() as td:
            d = Path(td)
            valid = _make_probe_bundle(d)
            r_ok = m.ingest_hardware_bundle(valid, expected_head_sha=head)
            self.assertTrue(r_ok["admitted"])
            self.assertTrue(r_ok["bundleSealed"])
            self.assertEqual(r_ok["probesCollected"], 10)
            self.assertEqual(r_ok["verdict"], "PASS_10_PROBE_BUNDLE_SEALED_AWAITING_SHA_PIN")
            self.assertFalse(r_ok["releaseApproved"])

            dry = _make_probe_bundle(d, sandbox_dry_run=True)
            r_dry = m.ingest_hardware_bundle(dry, expected_head_sha=head)
            self.assertFalse(r_dry["admitted"])
            self.assertEqual(r_dry["verdict"], "OPEN_SANDBOX_0_OF_10_PROBES")

            bad_clock = _make_probe_bundle(d, reverse_clock=True)
            r_clk = m.ingest_hardware_bundle(bad_clock, expected_head_sha=head)
            self.assertFalse(r_clk["admitted"])
            self.assertEqual(r_clk["verdict"], "REJECTED_NON_MONOTONIC_CLOCK")

            leaked = _make_probe_bundle(d, leak_secret=True)
            r_sec = m.ingest_hardware_bundle(leaked, expected_head_sha=head)
            self.assertFalse(r_sec["admitted"])
            self.assertEqual(r_sec["verdict"], "REJECTED_SECRET_LEAK_IN_HARDWARE_LOG")


if __name__ == "__main__":
    unittest.main()
