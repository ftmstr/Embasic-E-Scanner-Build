#!/usr/bin/env python3
"""Observe exact BOM POM/cache parity; never approve a license or release."""
import argparse
import hashlib
import json
import re
from unittest.mock import patch
from pathlib import Path
import tempfile
import unittest
from urllib import request
import xml.etree.ElementTree as ET

COORD = ('org.jetbrains.kotlinx', 'kotlinx-serialization-bom', '1.7.3')
PURL = 'pkg:maven/org.jetbrains.kotlinx/kotlinx-serialization-bom@1.7.3'
NAME = 'kotlinx-serialization-bom-1.7.3.pom'
URL = 'https://repo.maven.apache.org/maven2/org/jetbrains/kotlinx/kotlinx-serialization-bom/1.7.3/' + NAME
NS = '{http://maven.apache.org/POM/4.0.0}'
LIMIT = 64000
PIN = '4226a491c5b59ce909f73b65aa98944191c8dcac3825637c6be1069e6b589a46'
SIZE = 4037
TAG_COMMIT = 'd4d066d72a9f92f06c640be5a36a22f75d0d7659'


def sha(data):
    return hashlib.sha256(data).hexdigest()


def read_bounded(path):
    if path.is_symlink() or not path.is_file():
        raise ValueError('missing or symlinked input')
    with path.open('rb') as stream:
        data = stream.read(LIMIT + 1)
    if not 0 < len(data) <= LIMIT:
        raise ValueError('input outside bounds')
    return data


def cached_pom(cache):
    if cache.is_symlink() or not cache.is_dir():
        raise ValueError('missing or symlinked cache root')
    folder = cache
    for segment in COORD:
        folder = folder / segment
        if folder.is_symlink() or not folder.is_dir():
            raise ValueError('missing or symlinked cache boundary')
    candidates = sorted(folder.glob('*/' + NAME))
    if len(candidates) != 1 or candidates[0].parent.is_symlink():
        raise ValueError('missing or ambiguous cached POM')
    return read_bounded(candidates[0])


def field(root, name):
    nodes = root.findall(NS + name)
    if len(nodes) != 1 or list(nodes[0]) or not nodes[0].text:
        raise ValueError('missing or ambiguous ' + name)
    return nodes[0].text.strip()


def inspect(raw, cached):
    if not 0 < len(raw) <= LIMIT or b'\x00' in raw:
        raise ValueError('invalid XML size or encoding')
    if b'<!DOCTYPE' in raw.upper() or b'<!ENTITY' in raw.upper():
        raise ValueError('unsafe XML declarations')
    root = ET.fromstring(raw.decode('utf-8'))
    if root.tag != NS + 'project':
        raise ValueError('unexpected Maven namespace')
    if tuple(field(root, k) for k in ('groupId', 'artifactId', 'version')) != COORD:
        raise ValueError('coordinate mismatch')
    if field(root, 'packaging') != 'pom':
        raise ValueError('not POM packaging')
    licenses = root.findall(NS + 'licenses')
    if len(licenses) != 1 or len(licenses[0]) != 1 or licenses[0][0].tag != NS + 'license':
        raise ValueError('missing or ambiguous direct license')
    label = field(licenses[0][0], 'name')
    if label not in ('The Apache Software License, Version 2.0', 'Apache-2.0', 'Apache License, Version 2.0'):
        raise ValueError('unreviewed license label')
    if raw != cached:
        raise ValueError('official/cache POM mismatch')
    return {'byteSize': len(raw), 'sha256': sha(raw), 'supplierLabel': label,
            'packaging': 'pom', 'gradleCacheByteParity': True}


class NoRedirect(request.HTTPRedirectHandler):
    def redirect_request(self, *args, **kwargs):
        raise ValueError('unexpected source redirect')


def fetch(url):
    limits = {URL: LIMIT, URL + '.sha256': 128}
    if url not in limits:
        raise ValueError('unexpected URL')
    with request.build_opener(NoRedirect).open(url, timeout=15) as conn:
        if conn.status != 200:
            raise ValueError('unexpected HTTP status')
        raw = conn.read(limits[url] + 1)
    if not 0 < len(raw) <= limits[url]:
        raise ValueError('remote input outside bounds')
    return raw


def check_pin(raw, pin=PIN, size=SIZE):
    if len(raw) != size or sha(raw) != pin:
        raise ValueError('observed POM pin mismatch')


def check_checksum(raw, sidecar):
    if not re.fullmatch(rb'[0-9a-fA-F]{64}(?:\r?\n)?', sidecar):
        raise ValueError('malformed repository SHA256')
    if sidecar.strip().decode('ascii').lower() != sha(raw):
        raise ValueError('repository SHA256 mismatch')


def check_graph(graph):
    if COORD not in graph or any(x[:2] == COORD[:2] and x != COORD for x in graph):
        raise ValueError('exact BOM missing or version drift')


def check_legal(legal_dir):
    for name, expected in (('LICENSE.txt', 'c5accbbd8546e94c34aed24afe689a617627d18eed5a6c48277e48db57c23851'),
                           ('NOTICE.txt', 'ec77bba5c852830abfdefcdefbf4a22577ff4df79ec323a898d5100ca1d6f8d6')):
        if sha(read_bounded(legal_dir / name)) != expected:
            raise ValueError('tagged legal bytes mismatch')


def collect(runtime, testing, cache, legal_dir, output):
    from audit_android_dependency_graph import resolved_graph, read_report
    output.mkdir(exist_ok=False)
    report = {'purl': PURL, 'officialUrl': URL, 'checksumUrl': URL + '.sha256',
              'tagCommit': TAG_COMMIT, 'status': 'BLOCKED',
              'licenseClosure': 'NOT_VERIFIED', 'noticeClosure': 'NOT_VERIFIED',
              'releaseApproved': False, 'sbomComplete': False, 'publisherSignatureVerified': False,
              'independentPublisherAttestationVerified': False, 'apkPackagingVerified': False,
              'observationPinVerified': False, 'repositoryChecksumVerified': False,
              'taggedLegalBytesVerified': False, 'gradleCacheByteParity': False,
              'bothResolvedGraphsVerified': False}
    try:
        raw = fetch(URL)
        (output / NAME).write_bytes(raw)
        check_pin(raw)
        report.update(observationPinVerified=True, byteSize=len(raw), sha256=sha(raw))
        sidecar = fetch(URL + '.sha256')
        (output / (NAME + '.sha256')).write_bytes(sidecar)
        check_checksum(raw, sidecar)
        report['repositoryChecksumVerified'] = True
        # Inspect POM independently before checking the actual selected cache.
        details = inspect(raw, raw)
        report.update(packaging=details['packaging'], supplierLabel=details['supplierLabel'])
        check_legal(legal_dir)
        report['taggedLegalBytesVerified'] = True
        for path, config in ((runtime, 'debugRuntimeClasspath'), (testing, 'debugUnitTestRuntimeClasspath')):
            check_graph(resolved_graph(read_report(path), config))
        report['bothResolvedGraphsVerified'] = True
        cached = cached_pom(cache)
        inspect(raw, cached)
        (output / 'gradle-cache.pom').write_bytes(cached)
        report.update(gradleCacheByteParity=True, status='POM_CACHE_CHECKSUM_MATCH_LEGAL_OPEN')
    except (ValueError, OSError, ET.ParseError, UnicodeError) as exc:
        report['reason'] = str(exc)[:200]
    (output / 'receipt.json').write_text(json.dumps(report, sort_keys=True, indent=2) + '\n', encoding='utf-8')
    print('SERIALIZATION_BOM173_EVIDENCE ' + json.dumps(report, sort_keys=True))
    return 0 if report['status'] == 'POM_CACHE_CHECKSUM_MATCH_LEGAL_OPEN' else 2


FIXTURE = b'<project xmlns="http://maven.apache.org/POM/4.0.0"><groupId>org.jetbrains.kotlinx</groupId><artifactId>kotlinx-serialization-bom</artifactId><version>1.7.3</version><packaging>pom</packaging><licenses><license><name>Apache-2.0</name></license></licenses></project>'


class Tests(unittest.TestCase):
    def test_match(self):
        self.assertEqual(inspect(FIXTURE, FIXTURE)['sha256'], sha(FIXTURE))
    def test_mismatch(self):
        with self.assertRaises(ValueError): inspect(FIXTURE, FIXTURE + b' ')
    def test_version(self):
        with self.assertRaises(ValueError): inspect(FIXTURE.replace(b'1.7.3', b'1.7.4'), FIXTURE)
    def test_packaging(self):
        with self.assertRaises(ValueError): inspect(FIXTURE.replace(b'>pom<', b'>jar<'), FIXTURE)
    def test_license(self):
        with self.assertRaises(ValueError): inspect(FIXTURE.replace(b'Apache-2.0', b'Unknown'), FIXTURE)
    def test_duplicate(self):
        with self.assertRaises(ValueError): inspect(FIXTURE.replace(b'<version>', b'<version>1.7.3</version><version>'), FIXTURE)
    def test_xml_declarations(self):
        with self.assertRaises(ValueError): inspect(b'<!DOCTYPE project>' + FIXTURE, FIXTURE)
    def test_bound(self):
        with self.assertRaises(ValueError): inspect(b' ' * (LIMIT + 1), b'')
    def test_cache_unique(self):
        with tempfile.TemporaryDirectory() as tmp:
            cache = Path(tmp)
            folder = cache.joinpath(*COORD)
            (folder / 'a').mkdir(parents=True)
            (folder / 'a' / NAME).write_bytes(FIXTURE)
            self.assertEqual(cached_pom(cache), FIXTURE)
            (folder / 'b').mkdir()
            (folder / 'b' / NAME).write_bytes(FIXTURE)
            with self.assertRaises(ValueError): cached_pom(cache)

    def test_pin(self):
        check_pin(FIXTURE, sha(FIXTURE), len(FIXTURE))
    def test_bad_pin(self):
        with self.assertRaises(ValueError): check_pin(FIXTURE, '0'*64, len(FIXTURE))
    def test_bad_size(self):
        with self.assertRaises(ValueError): check_pin(FIXTURE, sha(FIXTURE), len(FIXTURE)+1)
    def test_checksum_match(self):
        check_checksum(FIXTURE, sha(FIXTURE).upper().encode() + b'\r\n')
    def test_checksum_mismatch(self):
        with self.assertRaises(ValueError): check_checksum(FIXTURE, b'0'*64)
    def test_checksum_format(self):
        for raw in (b'', b'0'*63, b'g'*64, b'0'*64+b' x', b'0'*64+b'\n\n'):
            with self.subTest(raw=raw), self.assertRaises(ValueError): check_checksum(FIXTURE, raw)
    def test_reject_unapproved_url(self):
        with self.assertRaises(ValueError): fetch(URL + '.asc')
    def test_graph_drift(self):
        check_graph([COORD])
        for graph in ([], [COORD[:2]+('1.7.4',)], [COORD, COORD[:2]+('1.7.4',)]):
            with self.subTest(graph=graph), self.assertRaises(ValueError): check_graph(graph)
    def test_receipt_sidecar_unavailable(self):
        with tempfile.TemporaryDirectory() as tmp, patch(__name__+'.fetch', side_effect=[FIXTURE, OSError('missing sidecar')]), patch(__name__+'.check_pin'):
            p = Path(tmp)
            self.assertEqual(collect(p, p, p, p, p/'result'), 2)
            receipt = json.loads((p/'result'/'receipt.json').read_text())
            self.assertTrue(receipt['observationPinVerified'])
            self.assertFalse(receipt['repositoryChecksumVerified'])
            self.assertFalse(receipt['releaseApproved'])
            self.assertEqual((p/'result'/NAME).read_bytes(), FIXTURE)
    def test_full_synthetic_collection(self):
        # Only the source fetch, observed pin and tagged legal check are mocked.
        # Real graph parsing, cache path discovery, XML and checksum checks run.
        for variant in ('match', 'cache_mismatch', 'missing_scope'):
            with self.subTest(variant=variant), tempfile.TemporaryDirectory() as tmp:
                p = Path(tmp)
                cache = p/'cache'
                folder = cache.joinpath(*COORD, 'hash')
                folder.mkdir(parents=True)
                (folder/NAME).write_bytes(FIXTURE + (b' ' if variant == 'cache_mismatch' else b''))
                for filename, config in (('runtime', 'debugRuntimeClasspath'), ('test', 'debugUnitTestRuntimeClasspath')):
                    edge = '+--- ' + ':'.join(COORD) + '\n'
                    if variant == 'missing_scope' and filename == 'test':
                        edge = ''
                    (p/filename).write_text(config + ' - synthetic\n' + edge + 'BUILD SUCCESSFUL\n')
                with patch(__name__+'.fetch', side_effect=[FIXTURE, sha(FIXTURE).encode()]), patch(__name__+'.check_pin'), patch(__name__+'.check_legal'):
                    status = collect(p/'runtime', p/'test', cache, p, p/'result')
                receipt = json.loads((p/'result'/'receipt.json').read_text())
                self.assertEqual(status, 0 if variant == 'match' else 2)
                self.assertEqual(receipt['gradleCacheByteParity'], variant == 'match')
                self.assertFalse(receipt['releaseApproved'])
                self.assertFalse(receipt['publisherSignatureVerified'])
                self.assertEqual((p/'result'/'gradle-cache.pom').exists(), variant == 'match')

    def test_receipt_cache_unavailable(self):
        with tempfile.TemporaryDirectory() as tmp, patch(__name__+'.fetch', side_effect=[FIXTURE, sha(FIXTURE).encode()]), patch(__name__+'.check_pin'):
            p = Path(tmp)
            self.assertEqual(collect(p, p, p, p, p/'result'), 2)
            receipt = json.loads((p/'result'/'receipt.json').read_text())
            self.assertTrue(receipt['repositoryChecksumVerified'])
            self.assertFalse(receipt['gradleCacheByteParity'])
            self.assertFalse(receipt['releaseApproved'])


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument('--self-test', action='store_true')
    for arg in ('runtime', 'test', 'cache', 'legal-dir', 'output'):
        parser.add_argument('--' + arg, type=Path)
    args = parser.parse_args()
    if args.self_test:
        result = unittest.TextTestRunner(verbosity=2).run(unittest.defaultTestLoader.loadTestsFromTestCase(Tests))
        return 0 if result.wasSuccessful() else 2
    if any(x is None for x in (args.runtime, args.test, args.cache, args.legal_dir, args.output)):
        parser.error('all evidence paths are required')
    return collect(args.runtime, args.test, args.cache, args.legal_dir, args.output)


if __name__ == '__main__':
    raise SystemExit(main())
