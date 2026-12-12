"""Unit tests for scripts/testgen splice and feedback helpers."""
from __future__ import annotations

import sys
import unittest
from pathlib import Path

sys.path.insert(0, str(Path(__file__).resolve().parents[1]))

from testgen import coverage, pipeline, splice


class TestSpliceAndDelta(unittest.TestCase):
    def test_splice_into_fresh_skeleton_passes_delta_ok(self) -> None:
        before = splice.skeleton("ValheimVehicles.Tests.AiGenerated", "ZdoVarControllerTests")
        method = "[Test]\npublic void Sample_Works()\n{\n    Assert.That(1 + 1, Is.EqualTo(2));\n}"
        after = splice.splice_methods(before, ["using ZdoWatcher;"], [method])
        ok, why = splice.delta_ok(before, after, ["using ZdoWatcher;"])
        self.assertTrue(ok, f"Expected delta_ok to pass, got: {why}")
        self.assertIn("using ZdoWatcher;\n", after)
        self.assertIn("public void Sample_Works()", after)
        self.assertTrue(splice.balanced(after))

    def test_splice_second_method_into_existing_file_passes_delta_ok(self) -> None:
        first = splice.skeleton("ValheimVehicles.Tests.AiGenerated", "SampleTests")
        m1 = "[Test]\npublic void First()\n{\n    Assert.Pass();\n}"
        mid = splice.splice_methods(first, [], [m1])
        m2 = "    [Test]\n    public void Second()\n    {\n        Assert.Pass();\n    }"
        after = splice.splice_methods(mid, ["using NUnit.Framework;"], [m2])
        ok, why = splice.delta_ok(mid, after, ["using NUnit.Framework;"])
        self.assertTrue(ok, f"Expected delta_ok to pass, got: {why}")
        # Duplicate using should not be inserted twice
        self.assertEqual(after.count("using NUnit.Framework;"), 1)

    def test_splice_file_scoped_namespace_passes_delta_ok(self) -> None:
        before = (
            "using NUnit.Framework;\n\n"
            "namespace ValheimVehicles.Tests;\n\n"
            "[TestFixture]\n"
            "public class FileScopedTests\n"
            "{\n"
            "}\n"
        )
        method = "[Test]\npublic void Works()\n{\n    Assert.Pass();\n}"
        after = splice.splice_methods(before, [], [method])
        ok, why = splice.delta_ok(before, after, [])
        self.assertTrue(ok, f"Expected delta_ok to pass, got: {why}")


class TestExtractFeedback(unittest.TestCase):
    def test_extracts_cs_and_msb_compile_errors(self) -> None:
        run = coverage.TestRun(
            ok_build=False,
            output="Build started...\nFoo.cs(10,5): error CS0103: The name 'Bar' does not exist\nBuild FAILED.\n",
        )
        fb = pipeline.extract_feedback(run)
        self.assertIn("error CS0103", fb)
        self.assertIn("Build FAILED.", fb)

    def test_falls_back_to_tail_when_no_error_cs_token(self) -> None:
        run = coverage.TestRun(
            ok_build=False,
            output="Restore failed\nUnable to resolve package Foo\n",
        )
        fb = pipeline.extract_feedback(run)
        self.assertIn("Unable to resolve package Foo", fb)

    def test_extracts_failed_test_assertions(self) -> None:
        run = coverage.TestRun(
            ok_build=True,
            failed_tests=True,
            output="  Failed MyTest [1 ms]\n  Error Message:\n   Expected: 2\n   But was:  1\n",
        )
        fb = pipeline.extract_feedback(run)
        self.assertIn("Failed MyTest", fb)
        self.assertIn("Expected: 2", fb)
        self.assertIn("But was:  1", fb)


class TestReviewProposal(unittest.TestCase):
    def test_accepts_pure_method_even_if_name_mentions_unity_type(self) -> None:
        method = (
            "[Test]\n"
            "public void NameToVar_WithBaseUnityPlugin_FormatsName()\n"
            "{\n"
            "    var result = ZdoVarController.NameToVar(\"plug\", \"k\");\n"
            "    Assert.That(result, Is.EqualTo(\"plug_k\"));\n"
            "}"
        )
        ok, why = splice.review_proposal([method])
        self.assertTrue(ok, f"Expected accept, got reject: {why}")

    def test_rejects_substitute_for_banned_unity_type(self) -> None:
        method = (
            "[Test]\n"
            "public void BadTest()\n"
            "{\n"
            "    var p = Substitute.For<BaseUnityPlugin>();\n"
            "    Assert.That(p, Is.Not.Null);\n"
            "}"
        )
        ok, why = splice.review_proposal([method])
        self.assertFalse(ok)
        self.assertIn("BaseUnityPlugin", why)

    def test_rejects_class_wrapper(self) -> None:
        method = "[TestFixture]\npublic class FooTests\n{\n    [Test]\n    public void A() { Assert.Pass(); }\n}"
        ok, why = splice.review_proposal([method])
        self.assertFalse(ok)
        self.assertIn("class/namespace", why)

    def test_rejects_smoke_only_without_assertions(self) -> None:
        method = "[Test]\npublic void Smoke()\n{\n    var x = 1 + 1;\n}"
        ok, why = splice.review_proposal([method])
        self.assertFalse(ok)
        self.assertIn("smoke-only", why)


class TestApplySourceEdits(unittest.TestCase):
    def test_applies_exact_behavior_preserving_edit(self) -> None:
        src = "public class A\n{\n  public string Foo(BaseUnityPlugin p) => p.name;\n}\n"
        edits = [{
            "target": "  public string Foo(BaseUnityPlugin p) => p.name;",
            "replacement": "  public string Foo(BaseUnityPlugin p) => FooName(p.name);\n  internal static string FooName(string name) => name;",
        }]
        ok, updated, why = splice.apply_source_edits(src, edits)
        self.assertTrue(ok, why)
        self.assertIn("internal static string FooName(string name)", updated)
        self.assertTrue(splice.balanced(updated))

    def test_rejects_missing_target(self) -> None:
        ok, _, why = splice.apply_source_edits("class A {}", [{"target": "nope", "replacement": "x"}])
        self.assertFalse(ok)
        self.assertIn("not found", why)

    def test_rejects_unbalanced_replacement(self) -> None:
        ok, _, why = splice.apply_source_edits("class A { }", [{"target": "{ }", "replacement": "{ "}])
        self.assertFalse(ok)
        self.assertIn("unbalanced", why)


if __name__ == "__main__":
    unittest.main()
