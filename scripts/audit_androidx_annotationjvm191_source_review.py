#!/usr/bin/env python3
"""Exact annotation-jvm 1.9.1 published artifacts; never legal/release approval."""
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

GAV = "androidx.annotation:annotation-jvm:1.9.1"
PURL = "pkg:maven/androidx.annotation/annotation-jvm@1.9.1"
BASE = "https://dl.google.com/dl/android/maven2/androidx/annotation/annotation-jvm/1.9.1/annotation-jvm-1.9.1"
URLS = {"pom": BASE + ".pom", "jar": BASE + ".jar", "sources": BASE + "-sources.jar",
        "license": "https://raw.githubusercontent.com/androidx/androidx/4a63db244f62d809948bc2fb6676d62710c72609/LICENSE.txt"}
LIMITS = {"pom": 65536, "jar": 2000000, "sources": 2000000, "license": 20000}
ROOT_LICENSE_SHA = "809fa1ed21450f59827d1e9aec720bbc4b687434fa22283c6cb5dd82a47ab9c0"
# First observation only; pin only after genuine hosted receipt.
PUBLISHED_SHA256 = {}
CLASS = "androidx/annotation/NonNull.class"
SOURCE = "androidx/annotation/NonNull.kt"
# Exact layouts only. The published JVM archive uses the platform suffix.
PUBLISHED_JVM_SOURCE = "jvmMain/androidx/annotation/NonNull.jvm.kt"
SOURCE_PATHS = tuple(prefix + "androidx/annotation/NonNull." + suffix
                     for prefix in ("", "commonMain/", "jvmMain/", "androidMain/", "jvmAndAndroidMain/")
                     for suffix in ("kt", "java")) + (PUBLISHED_JVM_SOURCE,)

NONNULL_BASENAMES = {"NonNull.kt", "NonNull.java", "NonNull.jvm.kt"}


class SourceLayoutError(AuditError):
    """Retain bounded metadata, not source content, on marker failure."""
    def __init__(self, names, found, raw):
        reason = "MISSING" if not found else "AMBIGUOUS"
        super().__init__("missing or ambiguous NonNull source: " + reason)
        # Report only paths with a conservative printable grammar, bounded
        # independently of the archive limits. JSON serialization escapes text.
        def safe_path(name):
            return len(name) <= 240 and re.fullmatch(r"[A-Za-z0-9_.$/+-]+", name)
        candidates = sorted(n for n in names if n.rsplit("/", 1)[-1] in
                            NONNULL_BASENAMES and safe_path(n))
        source_paths = sorted(n for n in names if n.endswith((".kt", ".java")) and safe_path(n))
        self.details = {
            "reason": reason, "configuredMatches": found,
            "nonNullCandidates": candidates[:40],
            "nonNullCandidateCount": len(candidates),
            "sourcePaths": source_paths[:200],
            "sourcePathCount": len(source_paths),
            "sourcePathsTruncated": len(source_paths) > 200,
            "archiveEntries": len(names), "sourcesSha256": sha(raw),
            "sourcesBytes": len(raw),
        }

def sha(raw):
    return hashlib.sha256(raw).hexdigest()

def fetch(kind):
    req = request.Request(URLS[kind], headers={"User-Agent": "Embasic-AnnotationJvm191-Audit/1"})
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
    checked(kind, raw)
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
        required = CLASS if kind == "jar" else SOURCE
        if kind == "sources":
            found = [name for name in SOURCE_PATHS if name in names]
            marker_count = sum(name.rsplit("/", 1)[-1] in NONNULL_BASENAMES for name in names)
            if len(found) != 1 or marker_count != 1:
                raise SourceLayoutError(names, found, raw)
            required = found[0]
        if required not in names:
            raise AuditError("expected class/source missing")
        marker = z.read(required)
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
        return {"entries": len(entries), "legalEntries": legal,
                "marker": required, "markerSha256": sha(marker)}

def verify_published_pins(data, pins):
    if set(pins) != {"pom", "jar", "sources"}:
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
    for part in ("androidx.annotation", "annotation-jvm", "1.9.1"):
        if folder.is_symlink():
            raise AuditError("symlink cache")
        folder = folder / part
    if folder.is_symlink():
        raise AuditError("symlink cache")
    candidates = list(folder.glob("*/annotation-jvm-1.9.1.jar"))
    if len(candidates) != 1 or candidates[0].is_symlink() or candidates[0].parent.is_symlink():
        raise AuditError("missing/ambiguous cache JAR")
    if not candidates[0].is_file() or not 0 < candidates[0].stat().st_size <= LIMITS["jar"]:
        raise AuditError("unsafe cached JAR")
    data = {k: checked(k, getter(k)) for k in URLS}
    if pins or published_pins is not None:
        verify_published_pins(data, pins)
    claims = pom_info(data["pom"])
    binary = archive_info("jar", data["jar"])
    if candidates[0].read_bytes() != data["jar"]:
        raise AuditError("Gradle JAR bytes differ")
    if sha(data["license"]) != license_pin:
        raise AuditError("later root license hash differs")
    try:
        source = archive_info("sources", data["sources"])
    except SourceLayoutError as exc:
        exc.details.update({
            "purl": PURL, "status": "SOURCE_LAYOUT_NOT_VERIFIED",
            "graphs": graphs, "gradleByteParity": True,
            "officialObserved": {k: {"sha256": sha(v), "bytes": len(v)}
                                 for k, v in data.items()},
            "binary": binary, "hashPinsVerified": False,
            "releaseApproved": False, "sbomComplete": False,
            "licenseClosure": "NOT_VERIFIED", "releaseNoticeClosure": "NOT_VERIFIED",
            "android85MissingNoticeRowsOpen": True, "gradle42PomGapsOpen": True,
        })
        raise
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

# Candidate release-range endpoint from Android Developers Annotation 1.9.1 release notes.
# Source correspondence to the binary and legal closure remain unverified.
RELEASE_END = "87b88ad088cc9b18d4ab75611fc8b74e8b01c24a"
RELEASE_ROOT = "https://android.googlesource.com/platform/frameworks/support/+/" + RELEASE_END + "/"
RELEASE_PATHS = ("LICENSE.txt", "NOTICE.txt",
                 "annotation/annotation/src/main/resources/META-INF/NOTICE.txt",
                 "annotation/annotation/NOTICE.txt")

def release_source_probe():
    result = {}
    for path in RELEASE_PATHS:
        url = RELEASE_ROOT + path + "?format=TEXT"
        try:
            req = request.Request(url, headers={"User-Agent": "Embasic-AnnotationJvm191-Audit/1"})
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
    p.add_argument("--diagnostic", type=Path, required=True)
    a = p.parse_args()
    try:
        receipt = audit(a.cache, a.runtime, a.test)
        receipt["releaseRangeSourceProbe"] = release_source_probe()
    except SourceLayoutError as exc:
        a.diagnostic.write_text(json.dumps(exc.details, indent=2, sort_keys=True) + "\n",
                                encoding="utf-8")
        print("ANNOTATIONJVM191_LAYOUT_DIAGNOSTIC", json.dumps(exc.details, sort_keys=True))
        print("BLOCKED ANNOTATIONJVM191:", exc)
        return 2
    except (AuditError, OSError, ValueError, ET.ParseError, zipfile.BadZipFile, RuntimeError) as exc:
        print("BLOCKED ANNOTATIONJVM191:", exc)
        return 2
    a.output.write_text(json.dumps(receipt, indent=2, sort_keys=True) + "\n", encoding="utf-8")
    print("ANNOTATIONJVM191_RECEIPT", json.dumps(receipt, sort_keys=True))
    return 0

if __name__ == "__main__":
    raise SystemExit(main())
