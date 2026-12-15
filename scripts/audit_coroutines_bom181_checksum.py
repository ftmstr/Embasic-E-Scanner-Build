#!/usr/bin/env python3
"""Replay one observed BOM pin; retain separately fetched repository evidence."""
import argparse
import hashlib
import json
from pathlib import Path
import re
import tempfile
import unittest
from unittest.mock import patch
from urllib import request

NAME = 'kotlinx-coroutines-bom-1.8.1.pom'
URL = 'https://repo.maven.apache.org/maven2/org/jetbrains/kotlinx/kotlinx-coroutines-bom/1.8.1/' + NAME
PIN = '563e4aa29fa8fe09a6e1746d0a5b51308f7c7dedc468dc5a0ca810a485877030'
SIZE = 4291


def digest(raw):
    return hashlib.sha256(raw).hexdigest()


def check_pin(raw, expected=PIN, size=SIZE):
    if len(raw) != size or digest(raw) != expected:
        raise ValueError('observed POM pin mismatch')


def parse_checksum(raw):
    if not re.fullmatch(rb'[0-9a-fA-F]{64}(?:\r?\n)?', raw):
        raise ValueError('malformed repository SHA-256 sidecar')
    return raw.strip().decode('ascii').lower()


def check_checksum(raw, sidecar):
    if parse_checksum(sidecar) != digest(raw):
        raise ValueError('repository checksum mismatch')


class NoRedirect(request.HTTPRedirectHandler):
    def redirect_request(self, *args, **kwargs):
        raise ValueError('unexpected redirect')


def fetch(url):
    limits = {URL: 64000, URL + '.sha256': 128}
    if url not in limits:
        raise ValueError('unexpected URL')
    limit = limits[url]
    with request.build_opener(NoRedirect).open(url, timeout=15) as response:
        if response.status != 200:
            raise ValueError('unexpected HTTP status')
        raw = response.read(limit + 1)
    if not 0 < len(raw) <= limit:
        raise ValueError('source outside bounds')
    return raw


def collect(output):
    output.mkdir(exist_ok=False)
    report = {'status': 'BLOCKED', 'purl': 'pkg:maven/org.jetbrains.kotlinx/kotlinx-coroutines-bom@1.8.1',
              'pomUrl': URL, 'checksumUrl': URL + '.sha256', 'observationPinVerified': False,
              'repositoryChecksumVerified': False, 'publisherSignatureVerified': False,
              'independentPublisherAttestationVerified': False, 'licenseClosure': 'NOT_VERIFIED',
              'noticeClosure': 'NOT_VERIFIED', 'releaseApproved': False, 'sbomComplete': False}
    try:
        raw = fetch(URL)
        check_pin(raw)
        (output / NAME).write_bytes(raw)
        report.update(observationPinVerified=True, byteSize=len(raw), sha256=digest(raw))
        sidecar = fetch(URL + '.sha256')
        (output / (NAME + '.sha256')).write_bytes(sidecar)
        check_checksum(raw, sidecar)
        report.update(repositoryChecksumVerified=True, status='REPOSITORY_CHECKSUM_MATCH_LEGAL_OPEN')
    except (OSError, ValueError) as exc:
        report['reason'] = str(exc)[:200]
    (output / 'receipt.json').write_text(json.dumps(report, sort_keys=True, indent=2) + '\n', encoding='utf-8')
    print('COROUTINES_BOM181_CHECKSUM ' + json.dumps(report, sort_keys=True))
    return 0 if report['repositoryChecksumVerified'] else 2


class Tests(unittest.TestCase):
    def test_pin(self):
        check_pin(b'abc', digest(b'abc'), 3)
    def test_wrong_pin(self):
        with self.assertRaises(ValueError): check_pin(b'abc', '0' * 64, 3)
    def test_wrong_size(self):
        with self.assertRaises(ValueError): check_pin(b'abc', digest(b'abc'), 4)
    def test_checksum(self):
        check_checksum(b'abc', digest(b'abc').upper().encode() + b'\r\n')
    def test_wrong_checksum(self):
        with self.assertRaises(ValueError): check_checksum(b'abc', b'0' * 64)
    def test_invalid_sidecars(self):
        for raw in (b'', b'0' * 63, b'0' * 65, b'g' * 64, b'0' * 64 + b' x', b'0' * 64 + b'\n\n'):
            with self.subTest(raw=raw), self.assertRaises(ValueError): parse_checksum(raw)
    def test_unapproved_url(self):
        with self.assertRaises(ValueError): fetch(URL + '.asc')


    def test_collection_unavailable_checksum(self):
        with tempfile.TemporaryDirectory() as tmp, patch(__name__ + '.fetch', side_effect=[b'abc', OSError('unavailable')]), patch(__name__ + '.check_pin'):
            output = Path(tmp) / 'evidence'
            self.assertEqual(collect(output), 2)
            receipt = json.loads((output / 'receipt.json').read_text())
            self.assertTrue(receipt['observationPinVerified'])
            self.assertFalse(receipt['repositoryChecksumVerified'])
            self.assertFalse(receipt['releaseApproved'])
            self.assertEqual((output / NAME).read_bytes(), b'abc')
    def test_collection_matching_checksum(self):
        with tempfile.TemporaryDirectory() as tmp, patch(__name__ + '.fetch', side_effect=[b'abc', digest(b'abc').encode()]), patch(__name__ + '.check_pin'):
            output = Path(tmp) / 'evidence'
            self.assertEqual(collect(output), 0)
            receipt = json.loads((output / 'receipt.json').read_text())
            self.assertTrue(receipt['repositoryChecksumVerified'])
            self.assertFalse(receipt['independentPublisherAttestationVerified'])
            self.assertFalse(receipt['releaseApproved'])


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument('--self-test', action='store_true')
    parser.add_argument('--output', type=Path)
    args = parser.parse_args()
    if args.self_test:
        result = unittest.TextTestRunner(verbosity=2).run(unittest.defaultTestLoader.loadTestsFromTestCase(Tests))
        return 0 if result.wasSuccessful() else 2
    if args.output is None:
        parser.error('--output required')
    return collect(args.output)


if __name__ == '__main__':
    raise SystemExit(main())
