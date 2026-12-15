#!/usr/bin/env python3
"""Observe release-linked Gitiles and repository sidecars; never legal approval."""
import argparse
import base64
import hashlib
import json
from pathlib import Path
import re
import tempfile
import unittest
from urllib import request
from urllib.error import HTTPError

COMMIT = '34328d238b2999f231e824d2a9149acdbe3d5c00'
GIT = 'https://android.googlesource.com/platform/frameworks/support/+/' + COMMIT + '/'
MAVEN = 'https://dl.google.com/dl/android/maven2/androidx/autofill/autofill/1.0.0/autofill-1.0.0'
PINS = {
    'pom': '3677abead5d4e06cf76cbacb954151e051779c2274494451fb424e375aa9e450',
    'aar': 'c9468f56e05006ea151a426c54957cd0799b8b83a579d2846dd22061f33e5ecd',
    'sources': '05d18219a30b897f96b2eed2480329ce48da34cfba6416ecfde1289674a1f35f',
}
SOURCE_PIN = '50116ea52d9682fe1adf505d87fbb8e0315a1d1a63be4f7a808b146f4293093b'
URLS = {k: MAVEN + v + '.sha256' for k, v in
        {'pom': '.pom', 'aar': '.aar', 'sources': '-sources.jar'}.items()}
URLS.update({k: GIT + v + '?format=TEXT' for k, v in {
    'source': 'autofill/autofill/src/main/java/androidx/autofill/HintConstants.java',
    'license': 'LICENSE.txt', 'root_notice': 'NOTICE', 'root_notice_txt': 'NOTICE.txt',
    'module_notice': 'autofill/autofill/NOTICE', 'module_notice_txt': 'autofill/autofill/NOTICE.txt',
    'module_license': 'autofill/autofill/LICENSE.txt',
}.items()})


def sha(raw):
    return hashlib.sha256(raw).hexdigest()


class NoRedirect(request.HTTPRedirectHandler):
    def redirect_request(self, *args, **kwargs):
        raise ValueError('unexpected redirect')


def fetch(kind):
    limit = 128 if kind in PINS else 160_000
    with request.build_opener(NoRedirect).open(URLS[kind], timeout=10) as response:
        if response.status != 200:
            raise ValueError('unexpected HTTP status')
        raw = response.read(limit + 1)
    if not 0 < len(raw) <= limit:
        raise ValueError('response outside bounds')
    return raw


def verify(kind, raw):
    if kind in PINS:
        if not re.fullmatch(rb'[0-9a-fA-F]{64}(?:\r?\n)?', raw):
            raise ValueError('invalid SHA256 sidecar')
        if raw.strip().decode('ascii').lower() != PINS[kind]:
            raise ValueError('repository checksum differs from observation')
        return raw
    if not 0 < len(raw) <= 160_000:
        raise ValueError('Gitiles response outside bounds')
    decoded = base64.b64decode(raw, validate=True)
    if not 0 < len(decoded) <= 120_000:
        raise ValueError('decoded source outside bounds')
    if kind == 'source' and sha(decoded) != SOURCE_PIN:
        raise ValueError('release endpoint source differs from published source')
    if kind.endswith('license') and (b'Apache License' not in decoded or b'Version 2.0' not in decoded):
        raise ValueError('unreviewed license text')
    return decoded


def collect(output, getter=fetch):
    output.mkdir(exist_ok=False)
    result = {'purl': 'pkg:maven/androidx.autofill/autofill@1.0.0', 'releaseRangeEnd': COMMIT,
              'entries': {}, 'publisherSignatureVerified': False, 'licenseClosure': 'NOT_VERIFIED',
              'noticeClosure': 'NOT_VERIFIED', 'releaseApproved': False, 'sbomComplete': False}
    for kind, url in URLS.items():
        item = {'url': url, 'status': 'BLOCKED'}
        result['entries'][kind] = item
        try:
            raw = getter(kind)
            data = verify(kind, raw)
            (output / (kind + '.evidence')).write_bytes(data)
            item.update(status='OBSERVED_MATCH' if kind in PINS or kind == 'source' else 'TEXT_OBSERVED_REVIEW_OPEN',
                        bytes=len(data), sha256=sha(data))
        except (OSError, ValueError) as exc:
            item['reason'] = str(exc)[:200]
            if isinstance(exc, HTTPError):
                item['httpStatus'] = exc.code
    result['repositoryChecksumVerified'] = all(result['entries'][k]['status'] == 'OBSERVED_MATCH' for k in PINS)
    result['publishedSourceByteMatch'] = result['entries']['source']['status'] == 'OBSERVED_MATCH'
    result['rootLicenseTextObserved'] = result['entries']['license']['status'] == 'TEXT_OBSERVED_REVIEW_OPEN'
    result['status'] = 'OBSERVED_CORE_PROVENANCE_LEGAL_OPEN' if all(result[k] for k in ('repositoryChecksumVerified', 'publishedSourceByteMatch', 'rootLicenseTextObserved')) else 'PARTIAL_OR_BLOCKED'
    (output / 'receipt.json').write_text(json.dumps(result, indent=2, sort_keys=True) + '\n', encoding='utf-8')
    print('AUTOFILL100_PROVENANCE', json.dumps(result, sort_keys=True))
    return 0 if result['status'] == 'OBSERVED_CORE_PROVENANCE_LEGAL_OPEN' else 2


class Tests(unittest.TestCase):
    def test_sidecars(self):
        for kind, pin in PINS.items():
            self.assertEqual(verify(kind, pin.encode()), pin.encode())
    def test_mismatch(self):
        with self.assertRaises(ValueError): verify('pom', b'0' * 64)
    def test_malformed(self):
        with self.assertRaises(ValueError): verify('pom', b'0' * 65)
    def test_source_mismatch(self):
        with self.assertRaises(ValueError): verify('source', base64.b64encode(b'other'))
    def test_license(self):
        raw = b'Apache License Version 2.0'
        self.assertEqual(verify('license', base64.b64encode(raw)), raw)
    def test_wrong_license(self):
        with self.assertRaises(ValueError): verify('license', base64.b64encode(b'other'))
    def test_invalid_base64(self):
        with self.assertRaises(ValueError): verify('root_notice', b'!!')
    def test_partial(self):
        def getter(kind):
            if kind == 'pom': return PINS[kind].encode()
            raise OSError('fixture unavailable')
        with tempfile.TemporaryDirectory() as tmp:
            out = Path(tmp) / 'evidence'
            self.assertEqual(collect(out, getter), 2)
            result = json.loads((out / 'receipt.json').read_text())
            self.assertEqual(result['entries']['pom']['status'], 'OBSERVED_MATCH')
            self.assertFalse(result['repositoryChecksumVerified'])
            self.assertFalse(result['releaseApproved'])
            self.assertEqual(len(result['entries']), len(URLS))


if __name__ == '__main__':
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument('--self-test', action='store_true')
    parser.add_argument('--output', type=Path)
    args = parser.parse_args()
    if args.self_test:
        result = unittest.TextTestRunner(verbosity=2).run(unittest.defaultTestLoader.loadTestsFromTestCase(Tests))
        raise SystemExit(0 if result.wasSuccessful() else 2)
    if args.output is None:
        parser.error('--output required')
    raise SystemExit(collect(args.output))
