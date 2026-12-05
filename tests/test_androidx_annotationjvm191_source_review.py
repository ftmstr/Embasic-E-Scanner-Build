import io
import sys
import tempfile
import unittest
import zipfile
from pathlib import Path
sys.path.insert(0, str(Path(__file__).resolve().parents[1] / "scripts"))
import audit_androidx_annotationjvm191_source_review as a

def archive(name, data, extra=None):
    f = io.BytesIO()
    with zipfile.ZipFile(f, "w") as z:
        z.writestr(name, data)
        if extra:
            z.writestr(extra, b"fixture")
    return f.getvalue()

class AnnotationJvmTests(unittest.TestCase):
    def setUp(self):
        self.t = tempfile.TemporaryDirectory()
        self.addCleanup(self.t.cleanup)
        self.root = Path(self.t.name)
        self.cache = self.root / "cache"
        self.jar = self.cache / "androidx.annotation/annotation-jvm/1.9.1/hash/annotation-jvm-1.9.1.jar"
        self.jar.parent.mkdir(parents=True)
        self.runtime = self.root / "runtime"
        self.test = self.root / "test"
        self.runtime.write_text("+--- " + a.GAV + "\nBUILD SUCCESSFUL\n")
        self.test.write_text("+--- " + a.GAV + "\nBUILD SUCCESSFUL\n")
        self.data = {"pom": b"<project><groupId>androidx.annotation</groupId><artifactId>annotation-jvm</artifactId><version>1.9.1</version><licenses><license><name>Apache 2.0</name></license></licenses></project>",
                     "jar": archive(a.CLASS, b"\xca\xfe\xba\xbe"),
                     "sources": archive(a.SOURCE, b"Licensed under the Apache License, Version 2.0"),
                     "license": b"synthetic license"}
        self.jar.write_bytes(self.data["jar"])
    def run_audit(self):
        return a.audit(self.cache, self.runtime, self.test, self.data.__getitem__,
                       license_pin=a.sha(b"synthetic license"),
                       published_pins={k: a.sha(self.data[k]) for k in ("pom", "jar", "sources")})
    def test_scope(self):
        result = self.run_audit()
        self.assertTrue(result["gradleByteParity"])
        self.assertFalse(result["releaseApproved"])
        self.assertFalse(result["hashPinsVerified"])
        self.assertEqual(result["releaseNoticeClosure"], "NOT_VERIFIED")
    def test_initial_observation_not_pinned(self):
        result = a.audit(self.cache, self.runtime, self.test, self.data.__getitem__,
                         license_pin=a.sha(b"synthetic license"))
        self.assertFalse(result["hashPinsVerified"])
        self.assertFalse(result["releaseApproved"])
    def test_both_graphs_required(self):
        self.test.write_text("BUILD SUCCESSFUL\n")
        with self.assertRaises(a.AuditError):
            self.run_audit()
    def test_explicit_empty_pins_rejected(self):
        with self.assertRaisesRegex(a.AuditError, "incomplete"):
            a.audit(self.cache, self.runtime, self.test, self.data.__getitem__,
                    license_pin=a.sha(b"synthetic license"), published_pins={})
    def test_supported_source_layouts(self):
        for path in a.SOURCE_PATHS:
            with self.subTest(path=path):
                self.data["sources"] = archive(path, b"Licensed under the Apache License, Version 2.0")
                self.assertEqual(self.run_audit()["publishedSources"]["marker"], path)
    def test_published_jvm_filename(self):
        path = "jvmMain/androidx/annotation/NonNull.jvm.kt"
        self.data["sources"] = archive(path, b"Licensed under the Apache License, Version 2.0")
        self.assertEqual(self.run_audit()["publishedSources"]["marker"], path)

    def test_published_and_legacy_markers_are_ambiguous(self):
        path = "jvmMain/androidx/annotation/NonNull.jvm.kt"
        self.data["sources"] = archive(path, b"fixture", a.SOURCE)
        with self.assertRaises(a.SourceLayoutError) as ctx:
            self.run_audit()
        self.assertEqual(ctx.exception.details["reason"], "AMBIGUOUS")
        self.assertCountEqual(ctx.exception.details["nonNullCandidates"], [path, a.SOURCE])

    def test_jvm_filename_in_unobserved_layout_is_diagnostic_only(self):
        path = "commonMain/androidx/annotation/NonNull.jvm.kt"
        self.data["sources"] = archive(path, b"Licensed under the Apache License, Version 2.0")
        with self.assertRaises(a.SourceLayoutError) as ctx:
            self.run_audit()
        self.assertEqual(ctx.exception.details["reason"], "MISSING")
        self.assertEqual(ctx.exception.details["nonNullCandidates"], [path])

    def test_additional_unconfigured_marker_is_ambiguous(self):
        path = "other/androidx/annotation/NonNull.jvm.kt"
        self.data["sources"] = archive(a.PUBLISHED_JVM_SOURCE, b"Licensed under the Apache License, Version 2.0", path)
        with self.assertRaises(a.SourceLayoutError) as ctx:
            self.run_audit()
        self.assertEqual(ctx.exception.details["reason"], "AMBIGUOUS")
        self.assertEqual(ctx.exception.details["configuredMatches"], [a.PUBLISHED_JVM_SOURCE])
        self.assertCountEqual(ctx.exception.details["nonNullCandidates"], [a.PUBLISHED_JVM_SOURCE, path])

    def test_ambiguous_source_rejected(self):
        self.data["sources"] = archive(a.SOURCE, b"Licensed under the Apache License, Version 2.0", a.SOURCE_PATHS[1])
        with self.assertRaisesRegex(a.AuditError, "ambiguous NonNull source"):
            self.run_audit()
    def test_missing_source_rejected(self):
        self.data["sources"] = archive("unrelated.kt", b"Licensed under the Apache License, Version 2.0")
        with self.assertRaisesRegex(a.AuditError, "NonNull source"):
            self.run_audit()
    def test_missing_layout_diagnostic(self):
        raw = archive("unexpected/kotlin/androidx/annotation/NonNull.kt",
                      b"Licensed under the Apache License, Version 2.0")
        self.data["sources"] = raw
        with self.assertRaises(a.SourceLayoutError) as ctx:
            self.run_audit()
        d = ctx.exception.details
        self.assertEqual(d["reason"], "MISSING")
        self.assertEqual(d["configuredMatches"], [])
        self.assertEqual(d["nonNullCandidates"], ["unexpected/kotlin/androidx/annotation/NonNull.kt"])
        self.assertEqual(d["sourcesSha256"], a.sha(raw))
        self.assertTrue(d["gradleByteParity"])
        self.assertFalse(d["hashPinsVerified"])
        self.assertFalse(d["releaseApproved"])
        self.assertEqual(d["status"], "SOURCE_LAYOUT_NOT_VERIFIED")
    def test_ambiguous_layout_diagnostic(self):
        self.data["sources"] = archive(a.SOURCE, b"fixture", a.SOURCE_PATHS[1])
        with self.assertRaises(a.SourceLayoutError) as ctx:
            self.run_audit()
        self.assertEqual(ctx.exception.details["reason"], "AMBIGUOUS")
        self.assertEqual(len(ctx.exception.details["configuredMatches"]), 2)
    def test_diagnostic_metadata_bounded(self):
        f = io.BytesIO()
        with zipfile.ZipFile(f, "w") as z:
            for i in range(250):
                z.writestr("example/F%d.kt" % i, b"fixture")
            z.writestr("unsafe\nname.kt", b"fixture")
        with self.assertRaises(a.SourceLayoutError) as ctx:
            a.archive_info("sources", f.getvalue())
        d = ctx.exception.details
        self.assertEqual(len(d["sourcePaths"]), 200)
        self.assertEqual(d["sourcePathCount"], 250)
        self.assertTrue(d["sourcePathsTruncated"])
        self.assertFalse(any("\n" in path for path in d["sourcePaths"]))
    def test_diagnostic_not_emitted_for_unsafe_archive(self):
        self.data["sources"] = archive("../NonNull.kt", b"fixture")
        with self.assertRaises(a.AuditError) as ctx:
            self.run_audit()
        self.assertNotIsInstance(ctx.exception, a.SourceLayoutError)
    def test_wrong_class_header(self):
        self.data["jar"] = archive(a.CLASS, b"not a class")
        self.jar.write_bytes(self.data["jar"])
        with self.assertRaisesRegex(a.AuditError, "class header"):
            self.run_audit()
    def test_missing_class_rejected(self):
        self.data["jar"] = archive("unrelated.class", b"\xca\xfe\xba\xbe")
        self.jar.write_bytes(self.data["jar"])
        with self.assertRaisesRegex(a.AuditError, "class/source missing"):
            self.run_audit()
    def test_published_pin_drift(self):
        pins = {k: a.sha(self.data[k]) for k in ("pom", "jar", "sources")}
        for kind in pins:
            changed = dict(self.data)
            changed[kind] += b"changed"
            with self.subTest(kind=kind), self.assertRaisesRegex(a.AuditError, "pin mismatch"):
                a.verify_published_pins(changed, pins)
        with self.assertRaisesRegex(a.AuditError, "incomplete"):
            a.verify_published_pins(self.data, {"pom": pins["pom"]})

    def test_mismatch(self):
        self.jar.write_bytes(b"wrong")
        with self.assertRaises(a.AuditError):
            self.run_audit()
    def test_wrong_gav(self):
        self.data["pom"] = self.data["pom"].replace(b"1.9.1", b"1.9.0")
        with self.assertRaises(a.AuditError):
            self.run_audit()
    def test_redirected_graph(self):
        self.runtime.write_text(a.GAV + " -> 2.3.0\nBUILD SUCCESSFUL\n")
        with self.assertRaises(a.AuditError):
            self.run_audit()
    def test_traversal(self):
        self.data["sources"] = archive(a.SOURCE, b"Licensed under the Apache License, Version 2.0", "../bad")
        with self.assertRaises(a.AuditError):
            self.run_audit()
    def test_wrong_license(self):
        self.data["license"] = b"different"
        with self.assertRaises(a.AuditError):
            self.run_audit()
    def test_ambiguous_cache(self):
        other = self.jar.parent.parent / "other" / self.jar.name
        other.parent.mkdir()
        other.write_bytes(self.data["jar"])
        with self.assertRaises(a.AuditError):
            self.run_audit()

if __name__ == "__main__":
    unittest.main()
