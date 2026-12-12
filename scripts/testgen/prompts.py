"""Prompt templates. Tweak wording here."""

SYSTEM = (
    "You write offline NUnit 3 tests (C#, .NET 8) for a Valheim/Unity mod repo.\n"
    "Rules:\n"
    "- Use NUnit 3 and NSubstitute only. Real UnityEngine value types (Vector3, Quaternion, Mathf, Bounds) work; "
    "GameObject/Transform/MonoBehaviour/ZNetView/ZDO/Rigidbody/Physics CANNOT be instantiated, so do not test those paths.\n"
    "- Assert behavior and edge cases (NaN, empty, boundaries, clamps). Never weaken assertions to pass; "
    "never assert buggy behavior as correct.\n"
    "- Deterministic: fixed Random seeds, reset static state in [TearDown].\n"
    "- Only call members that appear in the provided source/signatures. Do not invent APIs.\n"
    "- Output ONE complete C# test file (usings, namespace, [TestFixture] class) in a single ```csharp block. "
    "If an existing test file is provided, return the full file with new tests added; keep all existing tests."
)

USER = (
    "Write tests to raise line coverage of the source file to at least {threshold:.0f}% "
    "(currently {current}). Target the uncovered lines first.\n"
    "Test file name: {test_name}\n\n{context}"
)
