#!/usr/bin/env python3
"""Bounded historical tree and legacy checksum evidence, not release approval."""
import argparse
import base64
import hashlib
import json
from pathlib import Path
import re
import unittest
from urllib import request
from audit_autofill100_provenance import GIT, MAVEN, PINS, SOURCE_PIN, NoRedirect

LEAF = 'autofill/src/main/java/androidx/autofill/'
NAMES = {'pom': '.pom', 'aar': '.aar', 'sources': '-sources.jar'}


def fetch(url, limit):
    with request.build_opener(NoRedirect).open(url, timeout=10) as response:
        if response.status != 200:
            raise ValueError('unexpected HTTP status')
        raw = response.read(limit + 1)
    if not 0 < len(raw) <= limit:
        raise ValueError('response outside bounds')
    return raw


def tree(raw):
    if len(raw) > 128000 or not raw.startswith(b")]}'\n"):
        raise ValueError('invalid Gitiles tree response')
    data = json.loads(raw[5:])
    entries = data['entries']
    if not isinstance(entries, list) or len(entries) > 512:
        raise ValueError('tree budget')
    result = {}
    for entry in entries:
        name, oid, kind = entry['name'], entry['id'], entry['type']
        if not re.fullmatch(r'[A-Za-z0-9_.-]{1,255}', name) or name in ('.', '..') or name in result:
            raise ValueError('invalid or duplicate tree name')
        if not re.fullmatch(r'[0-9a-f]{40}', oid) or kind not in ('blob', 'tree', 'commit'):
            raise ValueError('invalid tree entry')
        result[name] = (kind, oid)
    return result


def source(raw, oid):
    data = base64.b64decode(raw, validate=True)
    if not 0 < len(data) <= 120000:
        raise ValueError('source budget')
    blob = hashlib.sha1(b'blob ' + str(len(data)).encode() + b'\x00' + data).hexdigest()
    if blob != oid or hashlib.sha256(data).hexdigest() != SOURCE_PIN:
        raise ValueError('source or tree blob mismatch')
    return data


def legacy(raw, sidecar, pin):
    if hashlib.sha256(raw).hexdigest() != pin:
        raise ValueError('observed SHA256 pin mismatch')
    if not re.fullmatch(rb'[0-9a-fA-F]{40}(?:\r?\n)?', sidecar):
        raise ValueError('malformed SHA1')
    if hashlib.sha1(raw).hexdigest() != sidecar.strip().decode().lower():
        raise ValueError('legacy checksum mismatch')


def collect(output, artifacts):
    output.mkdir(exist_ok=False)
    r = {'entries': {}, 'publisherSignatureVerified': False, 'independentSha256Verified': False,
         'noticeClosure': 'NOT_VERIFIED', 'licenseClosure': 'NOT_VERIFIED', 'releaseApproved': False}
    def observe(key, action):
        try:
            data = action()
            (output / (key + '.evidence')).write_bytes(data)
            r['entries'][key] = {'status': 'OBSERVED', 'bytes': len(data), 'sha256': hashlib.sha256(data).hexdigest()}
        except (OSError, ValueError, KeyError, TypeError) as exc:
            r['entries'][key] = {'status': 'BLOCKED', 'reason': str(exc)[:220]}
    def listing(path):
        raw = fetch(GIT + path + '?format=JSON', 128000)
        tree(raw)
        return raw
    observe('module_tree', lambda: listing('autofill/'))
    observe('source_tree', lambda: listing(LEAF))
    def source_action():
        kind, oid = tree((output / 'source_tree.evidence').read_bytes())['HintConstants.java']
        if kind != 'blob':
            raise ValueError('not a source blob')
        return source(fetch(GIT + LEAF + 'HintConstants.java?format=TEXT', 160000), oid)
    observe('source', source_action)
    for key, suffix in NAMES.items():
        def check(key=key, suffix=suffix):
            with (artifacts / ('autofill-1.0.0' + suffix)).open('rb') as stream:
                raw = stream.read(4000001)
            if not 0 < len(raw) <= 4000000:
                raise ValueError('artifact budget')
            sidecar = fetch(MAVEN + suffix + '.sha1', 128)
            legacy(raw, sidecar, PINS[key])
            return sidecar
        observe(key + '_sha1', check)
    r['publishedSourceByteMatch'] = r['entries']['source']['status'] == 'OBSERVED'
    r['legacySha1Match'] = all(r['entries'][k + '_sha1']['status'] == 'OBSERVED' for k in NAMES)
    r['status'] = 'OBSERVED_LEGACY_LEGAL_OPEN' if r['publishedSourceByteMatch'] and r['legacySha1Match'] else 'PARTIAL_OR_BLOCKED'
    (output / 'receipt.json').write_text(json.dumps(r, indent=2, sort_keys=True) + '\n')
    print('AUTOFILL100_HISTORICAL', json.dumps(r, sort_keys=True))
    return 0 if r['status'] == 'OBSERVED_LEGACY_LEGAL_OPEN' else 2


class Tests(unittest.TestCase):
    def fixture(self, names):
        return b")]}'\n" + json.dumps({'entries': [{'name': n, 'id': 'a' * 40, 'type': 'blob'} for n in names]}).encode()
    def test_tree(self):
        self.assertEqual(tree(self.fixture(['HintConstants.java']))['HintConstants.java'], ('blob', 'a' * 40))
    def test_duplicate(self):
        with self.assertRaises(ValueError): tree(self.fixture(['x', 'x']))
    def test_path(self):
        with self.assertRaises(ValueError): tree(self.fixture(['../x']))
    def test_budget(self):
        with self.assertRaises(ValueError): tree(self.fixture(['a' + str(i) for i in range(513)]))
    def test_legacy(self):
        raw = b'abc'
        legacy(raw, hashlib.sha1(raw).hexdigest().encode(), hashlib.sha256(raw).hexdigest())
    def test_legacy_mismatch(self):
        with self.assertRaises(ValueError): legacy(b'abc', b'0' * 40, hashlib.sha256(b'abc').hexdigest())
    def test_pin_mismatch(self):
        with self.assertRaises(ValueError): legacy(b'abc', hashlib.sha1(b'abc').hexdigest().encode(), '0' * 64)
    def test_source_mismatch(self):
        with self.assertRaises(ValueError): source(base64.b64encode(b'abc'), '0' * 40)


if __name__ == '__main__':
    p = argparse.ArgumentParser(description=__doc__)
    p.add_argument('--self-test', action='store_true')
    p.add_argument('--output', type=Path)
    p.add_argument('--artifacts', type=Path)
    a = p.parse_args()
    if a.self_test:
        result = unittest.TextTestRunner(verbosity=2).run(unittest.defaultTestLoader.loadTestsFromTestCase(Tests))
        raise SystemExit(0 if result.wasSuccessful() else 2)
    if a.output is None or a.artifacts is None:
        p.error('evidence paths required')
    raise SystemExit(collect(a.output, a.artifacts))
