#!/usr/bin/env python3
"""Exact annotation-experimental 1.4.1 published artifacts; never legal/release approval."""
import argparse
import base64
from urllib import error
import hashlib
import io
import json
from pathlib import Path
import re
import stat
from urllib import request
import xml.etree.ElementTree as ET
import zipfile
from audit_androidx_futures110_source_review import AuditError, RefuseRedirect, children, one

GAV = "androidx.annotation:annotation-experimental:1.4.1"
PURL = "pkg:maven/androidx.annotation/annotation-experimental@1.4.1"
BASE = "https://dl.google.com/dl/android/maven2/androidx/annotation/annotation-experimental/1.4.1/annotation-experimental-1.4.1"
URLS = {"pom": BASE + ".pom", "aar": BASE + ".aar", "sources": BASE + "-sources.jar",
        "license": "https://raw.githubusercontent.com/androidx/androidx/4a63db244f62d809948bc2fb6676d62710c72609/LICENSE.txt"}
LIMITS = {"pom": 65536, "aar": 2000000, "sources": 2000000, "license": 20000}
ROOT_LICENSE_SHA = "809fa1ed21450f59827d1e9aec720bbc4b687434fa22283c6cb5dd82a47ab9c0"
# Observed in hosted PR run 46237420949, job 141266426436, step 59.
PUBLISHED_SHA256 = {
    "pom": "fe57b228417f4d7c677903dc61fb4a7cf993d603499de26d8d8113e477cc4f1b",
    "aar": "6bd4c7c7476f8260cd3bdbb81183583e93fc9f790c27dea7dc314181cbf87aa0",
    "sources": "783a221a7c1093ff8932053998a69a24489f7930806a32b55366108146d29c1d"
}
CLASS = "androidx/annotation/RequiresOptIn.class"
SOURCE = "androidx/annotation/RequiresOptIn.kt"
SOURCE_ALTERNATIVE = "androidx/annotation/RequiresOptIn.java"
SOURCE_PATHS = (SOURCE, "commonMain/" + SOURCE, "androidMain/" + SOURCE, "jvmMain/" + SOURCE)

def sha(raw):
    return hashlib.sha256(raw).hexdigest()

def fetch(kind):
    req = request.Request(URLS[kind], headers={"User-Agent": "Embasic-AnnotationExperimental141-Audit/1"})
    with request.build_opener(RefuseRedirect).open(req, timeout=25) as resp:
        if resp.status != 200:
            raise AuditError("non-200 response")
        return resp.read(LIMITS[kind] + 1)

def checked(kind, raw):
    if not isinstance(raw, bytes) or not 0 < len(raw) <= LIMITS[kind]:
        raise AuditError("invalid size: " + kind)
    return raw

def pom_info(raw):
    checked("pom", raw)
    if b"<!DOCTYPE" in raw.upper() or b"<!ENTITY" in raw.upper():
        raise AuditError("unsafe POM")
    root = ET.fromstring(raw)
    if root.tag.rsplit("}", 1)[-1] != "project":
        raise AuditError("invalid project")
    if ":".join(one(root, x) for x in ("groupId", "artifactId", "version")) != GAV:
        raise AuditError("wrong POM GAV")
    licenses = children(root, "licenses")
    if len(licenses) > 1:
        raise AuditError("ambiguous license metadata")
    claims = [one(x, "name") for x in children(licenses[0], "license")] if licenses else []
    if not claims or any("apache" not in c.lower() or "2.0" not in c for c in claims):
        raise AuditError("unexpected or missing direct license claim")
    return claims

def archive_info(kind, raw):
    checked("aar" if kind in ("aar", "jar", "lint") else kind, raw)
    with zipfile.ZipFile(io.BytesIO(raw)) as z:
        entries = z.infolist()
        names = [x.filename for x in entries]
        if not 1 <= len(entries) <= 2000 or sum(x.file_size for x in entries) > 16000000:
            raise AuditError("archive budget")
        if len(set(names)) != len(names):
            raise AuditError("duplicate archive path")
        for x in entries:
            if (x.filename.startswith("/") or "\\" in x.filename
                    or ".." in x.filename.split("/") or ":" in x.filename
                    or stat.S_ISLNK(x.external_attr >> 16) or x.flag_bits & 1):
                raise AuditError("unsafe archive member")
        if z.testzip() is not None:
            raise AuditError("bad CRC")
        required = "classes.jar" if kind == "aar" else CLASS if kind == "jar" else SOURCE
        if kind == "sources":
            found = [path for path in SOURCE_PATHS if path in names]
            if found != [SOURCE] or any(name.endswith("/RequiresOptIn.java") for name in names):
                raise AuditError("expected exact Kotlin RequiresOptIn source")
            required = found[0]
        if kind == "lint":
            required = None
        if required is not None and required not in names:
            raise AuditError("expected archive/class/source missing")
        marker = z.read(required) if required is not None else raw
        if kind == "aar" and "AndroidManifest.xml" not in names:
            raise AuditError("AAR manifest missing")
        if kind == "aar" and not z.read("AndroidManifest.xml").strip():
            raise AuditError("empty AAR manifest")
        if kind == "jar" and not marker.startswith(b"\xca\xfe\xba\xbe"):
            raise AuditError("bad class header")
        if kind == "sources" and b"Licensed under the Apache License, Version 2.0" not in marker:
            raise AuditError("expected published source license header missing")
        legal = []
        for x in entries:
            name = x.filename.rsplit("/", 1)[-1].lower()
            if not x.is_dir() and re.match(r"^(license|notice|copying|copyright)([._-].*)?$", name):
                data = z.read(x)
                legal.append({"path": x.filename, "sha256": sha(data), "bytes": len(data)})
        result = {"entries": len(entries), "legalEntries": legal,
                  "marker": required, "markerSha256": sha(marker)}
        if kind == "aar":
            result["classesJar"] = archive_info("jar", marker)
            result["lintJar"] = (archive_info("lint", z.read("lint.jar"))
                                 if "lint.jar" in names else None)
        return result

def verify_published_pins(data, pins):
    if set(pins) != {"pom", "aar", "sources"}:
        raise AuditError("incomplete published SHA-256 pins")
    for kind, expected in pins.items():
        if not re.fullmatch(r"[0-9a-f]{64}", expected) or sha(data[kind]) != expected:
            raise AuditError("published SHA-256 pin mismatch: " + kind)


def audit(cache, runtime, test, getter=fetch, license_pin=ROOT_LICENSE_SHA, *, published_pins=None):
    pins = PUBLISHED_SHA256 if published_pins is None else published_pins
    graphs = {}
    pattern = re.compile(r"(?<![\w.-])" + re.escape(GAV) + r"(?![\w.-])")
    for label, path in (("debugRuntimeClasspath", runtime), ("debugUnitTestRuntimeClasspath", test)):
        if path.is_symlink() or not path.is_file() or not 0 < path.stat().st_size <= 2000000:
            raise AuditError("unsafe graph")
        content = path.read_text(encoding="utf-8")
        if "BUILD SUCCESSFUL" not in content:
            raise AuditError("unsuccessful graph")
        graphs[label] = any(pattern.search(line) and not re.search(re.escape(GAV) + r"\s+->", line)
                            for line in content.splitlines())
    if not all(graphs.values()):
        raise AuditError("exact selected coordinate missing")
    folder = cache
    for part in ("androidx.annotation", "annotation-experimental", "1.4.1"):
        if folder.is_symlink():
            raise AuditError("symlink cache")
        folder = folder / part
    if folder.is_symlink():
        raise AuditError("symlink cache")
    candidates = list(folder.glob("*/annotation-experimental-1.4.1.aar"))
    if len(candidates) != 1 or candidates[0].is_symlink() or candidates[0].parent.is_symlink():
        raise AuditError("missing/ambiguous cache AAR")
    if not candidates[0].is_file() or not 0 < candidates[0].stat().st_size <= LIMITS["aar"]:
        raise AuditError("unsafe cached AAR")
    data = {k: checked(k, getter(k)) for k in URLS}
    verify_published_pins(data, pins)
    claims = pom_info(data["pom"])
    binary = archive_info("aar", data["aar"])
    source = archive_info("sources", data["sources"])
    if candidates[0].read_bytes() != data["aar"]:
        raise AuditError("Gradle AAR bytes differ")
    if sha(data["license"]) != license_pin:
        raise AuditError("later root license hash differs")
    return {"schemaVersion": 1, "purl": PURL, "status": "PUBLISHED_BYTES_MATCH_LEGAL_OPEN",
            "graphs": graphs, "directPomLicenseClaims": claims,
            "official": {k: {"url": URLS[k], "sha256": sha(v), "bytes": len(v)}
                         for k, v in data.items()},
            "binary": binary, "publishedSources": source, "gradleByteParity": True,
            "rootLicenseScope": "LATER_SNAPSHOT_ONLY", "releaseNoticeClosure": "NOT_VERIFIED",
            "licenseClosure": "NOT_VERIFIED", "sourceToBinaryReproducibility": "NOT_VERIFIED",
            "publisherSignatureVerified": False,
            "hashPinsVerified": bool(PUBLISHED_SHA256) and pins == PUBLISHED_SHA256 and license_pin == ROOT_LICENSE_SHA,
            "android85MissingNoticeRowsOpen": True, "gradle42PomGapsOpen": True,
            "sbomComplete": False, "releaseApproved": False}

# Candidate release-range endpoint from Android Developers Annotation Experimental 1.4.1 release notes.
# Source correspondence to the binary and legal closure remain unverified.
RELEASE_END = "cb993e8594b035615bb12e0cb8294769eb7c10d1"
RELEASE_ROOT = "https://android.googlesource.com/platform/frameworks/support/+/" + RELEASE_END + "/"
RELEASE_PATHS = ("LICENSE.txt", "NOTICE.txt",
                 "annotation/annotation-experimental/src/main/resources/META-INF/NOTICE.txt",
                 "annotation/annotation-experimental/NOTICE.txt")

def release_source_probe():
    result = {}
    for path in RELEASE_PATHS:
        url = RELEASE_ROOT + path + "?format=TEXT"
        try:
            req = request.Request(url, headers={"User-Agent": "Embasic-AnnotationExperimental141-Audit/1"})
            with request.build_opener(RefuseRedirect).open(req, timeout=15) as resp:
                if resp.status != 200:
                    raise AuditError("non-200 source response")
                encoded = resp.read(100001)
            if not 0 < len(encoded) <= 100000:
                raise AuditError("source probe budget")
            raw = base64.b64decode(b"".join(encoded.split()), validate=True)
            if not 0 < len(raw) <= 75000:
                raise AuditError("source text budget")
            result[path] = {"status": "OBSERVED_SOURCE_BYTES", "sha256": sha(raw), "bytes": len(raw)}
        except error.HTTPError as exc:
            result[path] = {"status": "NOT_VERIFIED", "httpStatus": exc.code}
        except (OSError, ValueError) as exc:
            result[path] = {"status": "NOT_VERIFIED", "errorType": type(exc).__name__}
    observed = result["LICENSE.txt"]
    if observed["status"] == "OBSERVED_SOURCE_BYTES" and observed["sha256"] != ROOT_LICENSE_SHA:
        raise AuditError("release-range root license hash differs")
    return {"commit": RELEASE_END, "files": result, "noticeClosure": "NOT_VERIFIED"}

def main():
    p = argparse.ArgumentParser()
    for name in ("cache", "runtime", "test", "output"):
        p.add_argument("--" + name, required=True, type=Path)
    a = p.parse_args()
    try:
        receipt = audit(a.cache, a.runtime, a.test)
        receipt["releaseRangeSourceProbe"] = release_source_probe()
    except (AuditError, OSError, ValueError, ET.ParseError, zipfile.BadZipFile, RuntimeError) as exc:
        print("BLOCKED ANNOTATIONEXPERIMENTAL141:", exc)
        return 2
    a.output.write_text(json.dumps(receipt, indent=2, sort_keys=True) + "\n", encoding="utf-8")
    print("ANNOTATIONEXPERIMENTAL141_RECEIPT", json.dumps(receipt, sort_keys=True))
    return 0

if __name__ == "__main__":
    raise SystemExit(main())
