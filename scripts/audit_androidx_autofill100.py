#!/usr/bin/env python3
"""Observe exact Autofill 1.0.0 published bytes; never approve redistribution."""
import argparse
import hashlib
import io
import json
from pathlib import Path
import re
import stat
import tempfile
import unittest
from urllib import request
import xml.etree.ElementTree as ET
import zipfile

GAV = ('androidx.autofill', 'autofill', '1.0.0')
PURL = 'pkg:maven/androidx.autofill/autofill@1.0.0'
BASE = 'https://dl.google.com/dl/android/maven2/androidx/autofill/autofill/1.0.0/autofill-1.0.0'
FILES = {'pom': '.pom', 'aar': '.aar', 'sources': '-sources.jar'}
LIMIT = 4_000_000
NS = '{http://maven.apache.org/POM/4.0.0}'


def sha(raw):
    return hashlib.sha256(raw).hexdigest()


class NoRedirect(request.HTTPRedirectHandler):
    def redirect_request(self, *args, **kwargs):
        raise ValueError('unexpected redirect')


def fetch(kind):
    with request.build_opener(NoRedirect).open(BASE + FILES[kind], timeout=25) as response:
        if response.status != 200:
            raise ValueError('unexpected HTTP status')
        raw = response.read(LIMIT + 1)
    return bounded(raw)


def bounded(raw):
    if not 0 < len(raw) <= LIMIT:
        raise ValueError('invalid input size')
    return raw


def pom_info(raw):
    bounded(raw)
    if b'\x00' in raw or b'<!DOCTYPE' in raw.upper() or b'<!ENTITY' in raw.upper():
        raise ValueError('unsafe XML')
    root = ET.fromstring(raw.decode('utf-8'))
    if root.tag != NS + 'project':
        raise ValueError('wrong POM namespace')
    def field(node, name):
        found = node.findall(NS + name)
        if len(found) != 1 or list(found[0]) or not found[0].text:
            raise ValueError('ambiguous POM field: ' + name)
        return found[0].text.strip()
    if tuple(field(root, key) for key in ('groupId', 'artifactId', 'version')) != GAV:
        raise ValueError('wrong coordinate')
    if field(root, 'packaging') != 'aar':
        raise ValueError('wrong packaging')
    licenses = root.findall(NS + 'licenses')
    if len(licenses) != 1 or len(licenses[0]) != 1 or licenses[0][0].tag != NS + 'license':
        raise ValueError('ambiguous licenses')
    label = field(licenses[0][0], 'name')
    if label not in ('Apache License, Version 2.0', 'The Apache Software License, Version 2.0', 'Apache 2.0', 'Apache-2.0'):
        raise ValueError('unreviewed license label: ' + label)
    return label


def archive_info(raw, kind):
    bounded(raw)
    with zipfile.ZipFile(io.BytesIO(raw)) as z:
        entries = z.infolist()
        names = [x.filename for x in entries]
        if not 1 <= len(entries) <= 2000 or sum(x.file_size for x in entries) > 16_000_000 or len(set(names)) != len(names):
            raise ValueError('archive budget or duplicates')
        for x in entries:
            if (x.filename.startswith('/') or '\\' in x.filename or '..' in x.filename.split('/') or ':' in x.filename or stat.S_ISLNK(x.external_attr >> 16) or x.flag_bits & 1):
                raise ValueError('unsafe archive member')
        if z.testzip() is not None:
            raise ValueError('CRC mismatch')
        legal = [{'path': n, 'bytes': len(z.read(n)), 'sha256': sha(z.read(n))} for n in names
                 if not n.endswith('/') and re.match(r'^(license|notice|copying|copyright)([._-].*)?$', n.rsplit('/', 1)[-1], re.I)]
        result = {'entries': len(names), 'legalEntries': legal}
        if kind == 'aar':
            if not z.read('AndroidManifest.xml').strip():
                raise ValueError('empty AAR manifest')
            nested = z.read('classes.jar')
            result['classesJarSha256'] = sha(nested)
            result['classesJar'] = archive_info(nested, 'jar')
        else:
            suffix = '.class' if kind == 'jar' else '.java'
            markers = [n for n in names if n.startswith('androidx/autofill/') and n.endswith(suffix)]
            if not markers:
                raise ValueError('missing Autofill namespace')
            for n in markers:
                content = z.read(n)
                if kind == 'jar' and not content.startswith(b'\xca\xfe\xba\xbe'):
                    raise ValueError('bad class header')
            result['namespaceEntries'] = len(markers)
            if kind == 'sources':
                result['apacheHeaderEntries'] = sum(b'Licensed under the Apache License, Version 2.0' in z.read(n) for n in markers)
                if not result['apacheHeaderEntries']:
                    raise ValueError('source license headers absent')
        return result


def cache_bytes(cache, kind):
    folder = cache
    for part in GAV:
        if folder.is_symlink():
            raise ValueError('symlink cache')
        folder = folder / part
    if folder.is_symlink():
        raise ValueError('symlink cache')
    candidates = list(folder.glob('*/autofill-1.0.0' + FILES[kind]))
    if len(candidates) != 1 or candidates[0].is_symlink() or candidates[0].parent.is_symlink():
        raise ValueError('missing or ambiguous cache artifact')
    with candidates[0].open('rb') as stream:
        return bounded(stream.read(LIMIT + 1))


def compare(raw, cached):
    if raw != cached:
        raise ValueError('Gradle byte mismatch')


def collect(output, cache, runtime, testing):
    from audit_android_dependency_graph import read_report, resolved_graph
    output.mkdir(exist_ok=False)
    receipt = {'purl': PURL, 'status': 'BLOCKED', 'official': {}, 'gradleParity': {},
               'hashPinsVerified': False, 'exactUpstreamLicenseVerified': False,
               'exactUpstreamNoticeVerified': False, 'publisherSignatureVerified': False,
               'licenseClosure': 'NOT_VERIFIED', 'noticeClosure': 'NOT_VERIFIED',
               'sbomComplete': False, 'releaseApproved': False}
    try:
        receipt['graphs'] = {label: GAV in resolved_graph(read_report(path), label) for label, path in
                             (('debugRuntimeClasspath', runtime), ('debugUnitTestRuntimeClasspath', testing))}
        if not any(receipt['graphs'].values()):
            raise ValueError('exact coordinate absent')
        for kind in FILES:
            raw = fetch(kind)
            detail = pom_info(raw) if kind == 'pom' else archive_info(raw, kind)
            (output / ('autofill-1.0.0' + FILES[kind])).write_bytes(raw)
            receipt['official'][kind] = {'url': BASE + FILES[kind], 'bytes': len(raw), 'sha256': sha(raw), 'detail': detail}
            if kind in ('pom', 'aar'):
                compare(raw, cache_bytes(cache, kind))
                receipt['gradleParity'][kind] = True
        receipt['status'] = 'OBSERVED_PUBLISHED_BYTES_LEGAL_OPEN'
    except (OSError, ValueError, KeyError, ET.ParseError, zipfile.BadZipFile, RuntimeError) as exc:
        receipt['reason'] = str(exc)[:250]
    (output / 'receipt.json').write_text(json.dumps(receipt, indent=2, sort_keys=True) + '\n', encoding='utf-8')
    print('AUTOFILL100_RECEIPT', json.dumps(receipt, sort_keys=True))
    return 0 if receipt['status'] == 'OBSERVED_PUBLISHED_BYTES_LEGAL_OPEN' else 2


def archive(items):
    stream = io.BytesIO()
    with zipfile.ZipFile(stream, 'w') as z:
        for name, raw in items:
            z.writestr(name, raw)
    return stream.getvalue()


class Tests(unittest.TestCase):
    POM = b'<project xmlns="http://maven.apache.org/POM/4.0.0"><groupId>androidx.autofill</groupId><artifactId>autofill</artifactId><version>1.0.0</version><packaging>aar</packaging><licenses><license><name>Apache-2.0</name></license></licenses></project>'
    def test_pom(self): self.assertEqual(pom_info(self.POM), 'Apache-2.0')
    def test_version(self):
        with self.assertRaises(ValueError): pom_info(self.POM.replace(b'1.0.0', b'1.0.1'))
    def test_packaging(self):
        with self.assertRaises(ValueError): pom_info(self.POM.replace(b'>aar<', b'>jar<'))
    def test_license(self):
        with self.assertRaises(ValueError): pom_info(self.POM.replace(b'Apache-2.0', b'unknown'))
    def test_xml(self):
        with self.assertRaises(ValueError): pom_info(b'<!DOCTYPE project>' + self.POM)
    def test_aar(self):
        jar = archive([('androidx/autofill/X.class', b'\xca\xfe\xba\xbe')])
        raw = archive([('classes.jar', jar), ('AndroidManifest.xml', b'manifest'), ('META-INF/NOTICE', b'notice')])
        self.assertEqual(archive_info(raw, 'aar')['legalEntries'][0]['sha256'], sha(b'notice'))
    def test_bad_class(self):
        with self.assertRaises(ValueError): archive_info(archive([('androidx/autofill/X.class', b'bad')]), 'jar')
    def test_sources(self):
        raw = archive([('androidx/autofill/X.java', b'Licensed under the Apache License, Version 2.0')])
        self.assertEqual(archive_info(raw, 'sources')['apacheHeaderEntries'], 1)
    def test_no_header(self):
        with self.assertRaises(ValueError): archive_info(archive([('androidx/autofill/X.java', b'none')]), 'sources')
    def test_traversal(self):
        with self.assertRaises(ValueError): archive_info(archive([('../bad', b'x')]), 'sources')
    def test_mismatch(self):
        with self.assertRaises(ValueError): compare(b'a', b'b')
    def test_cache(self):
        with tempfile.TemporaryDirectory() as tmp:
            root = Path(tmp)
            folder = root.joinpath(*GAV)
            (folder / 'a').mkdir(parents=True)
            (folder / 'a/autofill-1.0.0.pom').write_bytes(self.POM)
            self.assertEqual(cache_bytes(root, 'pom'), self.POM)
            (folder / 'b').mkdir()
            (folder / 'b/autofill-1.0.0.pom').write_bytes(self.POM)
            with self.assertRaises(ValueError): cache_bytes(root, 'pom')


if __name__ == '__main__':
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument('--self-test', action='store_true')
    for name in ('output', 'cache', 'runtime', 'test'):
        parser.add_argument('--' + name, type=Path)
    args = parser.parse_args()
    if args.self_test:
        result = unittest.TextTestRunner(verbosity=2).run(unittest.defaultTestLoader.loadTestsFromTestCase(Tests))
        raise SystemExit(0 if result.wasSuccessful() else 2)
    if any(x is None for x in (args.output, args.cache, args.runtime, args.test)):
        parser.error('evidence paths required')
    raise SystemExit(collect(args.output, args.cache, args.runtime, args.test))
