#!/usr/bin/env python3
"""Observe exact BOM POM/cache parity; never approve a license or release."""
import argparse
import hashlib
import json
from pathlib import Path
import tempfile
import unittest
from urllib import request
import xml.etree.ElementTree as ET

COORD = ('org.jetbrains.kotlinx', 'kotlinx-coroutines-bom', '1.8.1')
PURL = 'pkg:maven/org.jetbrains.kotlinx/kotlinx-coroutines-bom@1.8.1'
NAME = 'kotlinx-coroutines-bom-1.8.1.pom'
URL = 'https://repo.maven.apache.org/maven2/org/jetbrains/kotlinx/kotlinx-coroutines-bom/1.8.1/' + NAME
NS = '{http://maven.apache.org/POM/4.0.0}'
LIMIT = 64000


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


def observe(runtime, testing, cache, legal_dir):
    from audit_android_dependency_graph import resolved_graph, read_report
    for path, config in ((runtime, 'debugRuntimeClasspath'), (testing, 'debugUnitTestRuntimeClasspath')):
        graph = resolved_graph(read_report(path), config)
        if COORD not in graph:
            raise ValueError('exact BOM missing in ' + config)
    for name, expected in (('LICENSE.txt', 'b1febe6399dffb10d19d35e7663ab16300c93cb0476a94115df1cc0097a8ffd8'),
                           ('NOTICE.txt', '421d45acbd92670b4131621a28fcbb41ba0b747d3a336cb13fca38c0685426c4')):
        if sha(read_bounded(legal_dir / name)) != expected:
            raise ValueError('tagged legal bytes mismatch')
    with request.build_opener(NoRedirect).open(URL, timeout=15) as conn:
        if conn.status != 200:
            raise ValueError('unexpected HTTP status')
        raw = conn.read(LIMIT + 1)
    return inspect(raw, cached_pom(cache))


FIXTURE = b'<project xmlns="http://maven.apache.org/POM/4.0.0"><groupId>org.jetbrains.kotlinx</groupId><artifactId>kotlinx-coroutines-bom</artifactId><version>1.8.1</version><packaging>pom</packaging><licenses><license><name>Apache-2.0</name></license></licenses></project>'


class Tests(unittest.TestCase):
    def test_match(self):
        self.assertEqual(inspect(FIXTURE, FIXTURE)['sha256'], sha(FIXTURE))
    def test_mismatch(self):
        with self.assertRaises(ValueError): inspect(FIXTURE, FIXTURE + b' ')
    def test_version(self):
        with self.assertRaises(ValueError): inspect(FIXTURE.replace(b'1.8.1', b'1.8.2'), FIXTURE)
    def test_packaging(self):
        with self.assertRaises(ValueError): inspect(FIXTURE.replace(b'>pom<', b'>jar<'), FIXTURE)
    def test_license(self):
        with self.assertRaises(ValueError): inspect(FIXTURE.replace(b'Apache-2.0', b'Unknown'), FIXTURE)
    def test_duplicate(self):
        with self.assertRaises(ValueError): inspect(FIXTURE.replace(b'<version>', b'<version>1.8.1</version><version>'), FIXTURE)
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


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument('--self-test', action='store_true')
    for arg in ('runtime', 'test', 'cache', 'legal-dir'):
        parser.add_argument('--' + arg, type=Path)
    args = parser.parse_args()
    if args.self_test:
        result = unittest.TextTestRunner(verbosity=2).run(unittest.defaultTestLoader.loadTestsFromTestCase(Tests))
        return 0 if result.wasSuccessful() else 2
    if any(x is None for x in (args.runtime, args.test, args.cache, args.legal_dir)):
        parser.error('all evidence paths are required')
    report = {'purl': PURL, 'officialUrl': URL, 'status': 'BLOCKED',
              'licenseClosure': 'NOT_VERIFIED', 'noticeClosure': 'NOT_VERIFIED',
              'releaseApproved': False, 'sbomComplete': False, 'publisherSignatureVerified': False,
              'independentPomHashPinVerified': False}
    try:
        report.update(observe(args.runtime, args.test, args.cache, args.legal_dir))
        report['status'] = 'OBSERVED_POM_CACHE_MATCH_LEGAL_OPEN'
    except (ValueError, OSError, ET.ParseError, UnicodeError) as exc:
        report['reason'] = str(exc)[:200]
    print('COROUTINES_BOM181_EVIDENCE ' + json.dumps(report, sort_keys=True))
    return 0 if report['status'] == 'OBSERVED_POM_CACHE_MATCH_LEGAL_OPEN' else 2


if __name__ == '__main__':
    raise SystemExit(main())
