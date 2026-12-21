---
name: csharp-coverage-audit
description: >-
  Audit and raise C# NUnit test coverage (90% minimum, 95%+ target) while verifying
  real intended behavior instead of cementing bugs. Use when increasing test coverage,
  writing tests for uncovered lines, or auditing existing tests for weak or bug-confirming assertions.
---

# C# Behavioral Test Coverage Audit

This skill guides you through raising line coverage to **100% ideally** (with a **95%+ bailout** only for genuinely unreachable defensive guards, and a **90% hard physical guard**) using `.\mod.ps1 test -CoverageDetails` **without** writing shallow coverage-padding tests or asserting buggy behavior as "expected". **Do not skip or exclude Unity Components or `MonoBehaviour` lifecycle methods—test them with `NUnity` (`src/NUnity/`), and improve `NUnity` if a required Unity API is not yet supported.**

> **Core Principle:** Coverage is a signal of *unverified behavior*, not a quota to game. A test that asserts a bug is worse than an uncovered line because it locks the bug into CI.

---

## Step 1: Collect Baseline Coverage & Missed Ranges

Run the centralized test runner with line-level details:

```powershell
.\mod.ps1 test -CoverageDetails
```

For PR / branch work, also check the changed-file gate:

```powershell
.\mod.ps1 test -CoverageDetails -BaseRef origin/main
```

Identify:
- Files below `90%` (hard minimum) or `95%` (target).
- Exact `missed:` line ranges for each target file.

---

## Step 2: Determine Intended Behavior *Before* Writing Assertions

For every uncovered method, branch, or edge case, **do not blindly mirror what the code currently returns**. First establish what the code *should* do by checking:

1. **Public contract**: method name, parameter names, return type, and XML doc comments.
2. **Real call sites**: search `src/` to see how Valheim/Unity controllers actually call the method and what they assume about its return value or side effects.
3. **Domain invariants**:
   - **Geometry / Math**: finite outputs (no `NaN`/`Infinity`), positive enclosed volume, unit-length normals, deterministic results, preserving previous valid state on failure.
   - **Power / Resource Simulation**: conservation of energy/fuel, non-negative storage/fuel/Eitr, capacity clamps, consumers turning off when supply is exhausted.
   - **State Machines / Validation**: reversible transitions, idempotency where expected, rejecting invalid inputs without corrupting live state.

---

## Step 3: Triage Every Discrepancy (The Bug Gate)

Compare **intended behavior** against **actual implementation** for every uncovered branch:

### A. Confirmed Bug or Broken Invariant
Examples:
- Method uses the wrong variable/formula (e.g., computing remaining capacity instead of available supply).
- Off-by-one error, inverted sign/comparison, or missing clamp that allows negative energy/fuel or `NaN`.
- Failure path silently corrupts or overwrites previous valid output instead of rolling back.
- Null/empty collection throws `NullReferenceException` or `ArgumentOutOfRangeException` unexpectedly.

**Required action:**
1. **NEVER** write a test that asserts the buggy behavior just to turn the line green.
2. Record it in your **Behavioral Findings** table (`File:Line`, `Observed`, `Expected`, `Impact`).
3. If fixing the bug is within scope of the user's request, fix the production code and write a regression test asserting the **correct** behavior.
4. If changing production behavior could affect existing game balance/saves or is outside the requested scope, **stop and flag it to the user** (or mark the failing regression test `[Explicit("Blocked by bug: <summary>")]` only if explicitly requested) before cementing any assertion.

### B. Ambiguous / Undocumented Behavior
If a branch's intent is unclear (could be intentional game design OR a bug):
- Do **not** guess and lock it in with a brittle assertion.
- Flag it to the user as **Needs Clarification** with the exact file/lines and both interpretations.

### C. Dead or Unreachable Code
If a branch cannot be reached through valid inputs (e.g., redundant guard, unreachable `switch` arm, or legacy unused helper):
- Do **not** hack around it with reflection or invalid internal state just to hit the line.
- Flag it as dead/unreachable code for cleanup (or leave it uncovered if the file already meets 95%+).

### D. Verified Intended Behavior
Write a focused NUnit `[Test]` or `[TestCase]` that asserts the exact behavioral contract, post-conditions, and edge cases.

---

## Step 4: Anti-Gaming Quality Audit

Before finishing, review every test you added or modified and reject these anti-patterns:

| Anti-Pattern | Why It Fails | What to Do Instead |
| :--- | :--- | :--- |
| **Bug-cementing test** | Asserts a broken return value (e.g. "currently returns 0") to hit 95%. | Flag the bug, fix it (or ask the user), and assert the *correct* behavior. |
| **Smoke-only / assertion-free test** | Calls a method without verifying outputs or state changes. | Assert concrete outputs, mutated state, and invariants (`Assert.That(...)`). |
| **Tautological test** | Copies the exact implementation formula into the expected value calculation. | Use independent hand-calculated values or invariant checks (conservation, bounds, round-trip). |
| **Over-mocking / mocking the SUT** | Mocks the class under test instead of only external Unity/Valheim seams. | Call the real C# class; use `NSubstitute` only for engine/IO seam interfaces. |
| **Silent weakening** | Loosening tolerances or deleting failing assertions to make CI pass. | Investigate why it failed; fix the root cause or escalate to the user. |

**Mutation check:** For each new test, ask: *"If I flipped a `<` to `<=`, negated a condition, or removed a line in the covered branch, would this test actually fail?"* If not, strengthen the assertions.

---

## Step 5: Verify & Report

1. Run the full suite and changed-file coverage gate:
   ```powershell
   .\mod.ps1 test -CoverageDetails
   ```
2. Report back to the user with two distinct sections:
   - **Coverage Progress**: Per-file before → after line coverage (noting any files between 90% and 95% or still below 90%).
   - **Behavioral Findings & Flagged Bugs**: Every bug, unexpected behavior, or ambiguous edge case discovered during the audit—clearly separated into **Fixed (with regression test)** vs **Flagged for Review (not cemented)**.
