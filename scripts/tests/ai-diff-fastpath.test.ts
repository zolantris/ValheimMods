import assert from "node:assert/strict";
import fs from "node:fs";
import os from "node:os";
import path from "node:path";
import { describe, it } from "vitest";
import {
  appendFileSummaryCacheEntry,
  buildModuleReduceBuckets,
  classifyMechanicalAndFastPathDiffs,
  compactDiffStat,
  compactLargeFileDiff,
  computeFilePatchHash,
  FILE_SUMMARY_CACHE_VERSION,
  getModuleKeyForPath,
  groupFileDiffsByModule,
  isMechanicalNamespaceOrImportOnlyDiff,
  loadFileSummaryCache,
  packModuleReduceChunks,
  resolveFileSummaryCachePath,
  summarizeDocsOrManifestDiff,
  summarizeTestFileDiff,
  summarizeTranslationDiff,
} from "../ai-diff-fastpath.ts";
import type { FileDiff, FileSummaryEntry } from "../ai-ollama-tier.ts";

function makeEntry(
  filePath: string,
  overrides: Partial<FileSummaryEntry> = {},
): FileSummaryEntry {
  return {
    ChangeType: "refactor",
    Line: `- \`${filePath}\` [refactor]: updated ${path.posix.basename(filePath)}`,
    Path: filePath,
    RiskArea: "",
    RiskLevel: "None",
    RiskText: "",
    Summary: `updated ${path.posix.basename(filePath)}`,
    UserImpact: "",
    ...overrides,
  };
}

describe("ai-diff-fastpath.ts", () => {
  it("maps file paths to stable module keys", () => {
    assert.equal(getModuleKeyForPath(""), "root");
    assert.equal(
      getModuleKeyForPath(
        "src/ValheimRAFT.Unity/Assets/ValheimVehicles/SharedScripts/Rails/RailNode.cs",
      ),
      "SharedScripts/Rails",
    );
    assert.equal(
      getModuleKeyForPath("src/ValheimRAFT.Unity/Assets/Prefabs/Ship.prefab"),
      "ValheimRAFT.Unity",
    );
    assert.equal(
      getModuleKeyForPath("src\\VehicleCore\\Controllers\\Ship.cs"),
      "src/VehicleCore",
    );
    assert.equal(
      getModuleKeyForPath("tests/VehicleCore.Tests/ShipTests.cs"),
      "tests/VehicleCore.Tests",
    );
    assert.equal(
      getModuleKeyForPath("scripts/tests/foo.test.ts"),
      "scripts/tests",
    );
    assert.equal(getModuleKeyForPath("scripts/create-pr.ts"), "scripts");
    assert.equal(getModuleKeyForPath("docs/plans/foo.md"), "docs/plans");
    assert.equal(getModuleKeyForPath("docs/README.md"), "docs");
    assert.equal(getModuleKeyForPath("AGENTS.md"), "AGENTS.md");
    assert.equal(getModuleKeyForPath("assets/icons/ship.png"), "assets/icons");
  });

  it("detects mechanical namespace/using/whitespace/csproj diffs and rejects logic edits", () => {
    const mechRenameCs = `diff --git a/src/ValheimVehicles/Foo.cs b/src/VehicleCore/Foo.cs
similarity index 94%
rename from src/ValheimVehicles/Foo.cs
rename to src/VehicleCore/Foo.cs
--- a/src/ValheimVehicles/Foo.cs
+++ b/src/VehicleCore/Foo.cs
@@ -1,6 +1,7 @@
-using ValheimVehicles.Old;
+using VehicleCore.New;
+global using System;
-namespace ValheimVehicles
+namespace VehicleCore
 {
+// moved
 }`;
    const r1 = isMechanicalNamespaceOrImportOnlyDiff(
      "src/VehicleCore/Foo.cs",
      mechRenameCs,
    );
    assert.equal(r1.mechanical, true);
    assert.equal(r1.isRename, true);
    assert.equal(r1.fromPath, "src/ValheimVehicles/Foo.cs");
    assert.equal(r1.toPath, "src/VehicleCore/Foo.cs");
    assert.equal(r1.reason, "namespace/using only");

    const whitespaceOnlyCs = `diff --git a/src/VehicleCore/Indent.cs b/src/VehicleCore/Indent.cs
@@ -1,3 +1,3 @@
-    var x = 1;
+        var x = 1;`;
    assert.equal(
      isMechanicalNamespaceOrImportOnlyDiff(
        "src/VehicleCore/Indent.cs",
        whitespaceOnlyCs,
      ).mechanical,
      true,
    );

    const logicChangeCs = `diff --git a/src/ValheimVehicles/Bar.cs b/src/VehicleCore/Bar.cs
similarity index 92%
rename from src/ValheimVehicles/Bar.cs
rename to src/VehicleCore/Bar.cs
@@ -1,5 +1,6 @@
-namespace ValheimVehicles
+namespace VehicleCore
 {
+  public void BreakStuff() { return; }
 }`;
    const r2 = isMechanicalNamespaceOrImportOnlyDiff(
      "src/VehicleCore/Bar.cs",
      logicChangeCs,
    );
    assert.equal(r2.mechanical, false);
    assert.equal(r2.isRename, true);

    const deletedCs = `diff --git a/src/Old/Dead.cs b/src/Old/Dead.cs
deleted file mode 100644
@@ -1,2 +0,0 @@
-namespace Old {}`;
    assert.equal(
      isMechanicalNamespaceOrImportOnlyDiff("src/Old/Dead.cs", deletedCs)
        .mechanical,
      false,
    );

    const mechCsproj = `diff --git a/src/A/A.csproj b/src/A/A.csproj
@@ -1,4 +1,4 @@
 <!-- updated refs -->
-<ProjectReference Include="..\\ValheimVehicles\\ValheimVehicles.csproj" />
+<ProjectReference Include="..\\VehicleCore\\VehicleCore.csproj" />
-<RootNamespace>ValheimVehicles</RootNamespace>
+<RootNamespace>VehicleCore</RootNamespace>`;
    assert.equal(
      isMechanicalNamespaceOrImportOnlyDiff("src/A/A.csproj", mechCsproj)
        .mechanical,
      true,
    );

    const nonMechCsproj = `diff --git a/src/A/A.csproj b/src/A/A.csproj
@@ -1,2 +1,2 @@
-<TargetFramework>net48</TargetFramework>
+<TargetFramework>net8.0</TargetFramework>`;
    assert.equal(
      isMechanicalNamespaceOrImportOnlyDiff("src/A/A.csproj", nonMechCsproj)
        .mechanical,
      false,
    );

    assert.equal(
      isMechanicalNamespaceOrImportOnlyDiff(
        "src/A/Foo.txt",
        "@@ -1 +1 @@\n-a\n+b",
      ).mechanical,
      false,
    );
    assert.equal(
      isMechanicalNamespaceOrImportOnlyDiff("src/A/Empty.cs", "").mechanical,
      false,
    );
  });

  it("summarizes English and non-English translation JSON diffs", () => {
    assert.equal(
      summarizeTranslationDiff("src/Foo.json", "").isTranslation,
      false,
    );

    const enDiff = `diff --git a/src/ValheimRAFT/Assets/Translations/English/valheimraft.json b/src/ValheimRAFT/Assets/Translations/English/valheimraft.json
@@ -1,5 +1,8 @@
-  "old_key": "Old",
-  "changed_key": "Before",
+  "changed_key": "After",
+  "new_a": "A",
+  "new_b": "B",
+  "new_c": "C",
+  "new_d": "D",
+  "new_e": "E"`;
    const enRes = summarizeTranslationDiff(
      "src/ValheimRAFT/Assets/Translations/English/valheimraft.json",
      enDiff,
    );
    assert.equal(enRes.isTranslation, true);
    assert.equal(enRes.isEnglish, true);
    assert.equal(enRes.locale, "English");
    assert.deepEqual(enRes.addedKeys, [
      "new_a",
      "new_b",
      "new_c",
      "new_d",
      "new_e",
    ]);
    assert.deepEqual(enRes.removedKeys, ["old_key"]);
  });

  it("summarizes test files and flags deleted tests or assertions", () => {
    assert.equal(summarizeTestFileDiff("src/Ship.cs", "").isTest, false);

    const safeTestDiff = `diff --git a/tests/VehicleCore.Tests/ShipTests.cs b/tests/VehicleCore.Tests/ShipTests.cs
@@ -1,2 +1,6 @@
+[Test]
+public void MovesForward()
+{
+  Assert.That(1, Is.EqualTo(1));
+}`;
    const safe = summarizeTestFileDiff(
      "tests/VehicleCore.Tests/ShipTests.cs",
      safeTestDiff,
    );
    assert.equal(safe.isTest, true);
    assert.equal(safe.hasDeletedTestsOrAssertions, false);
    assert.equal(safe.addedTests, 1);

    const weakenedDiff = `diff --git a/tests/VehicleCore.Tests/ShipTests.cs b/tests/VehicleCore.Tests/ShipTests.cs
@@ -1,4 +1,1 @@
-[Test]
-public void OldTest() {
-  Assert.That(true, Is.True);
-}`;
    const weakened = summarizeTestFileDiff(
      "tests/VehicleCore.Tests/ShipTests.cs",
      weakenedDiff,
    );
    assert.equal(weakened.hasDeletedTestsOrAssertions, true);
    assert.equal(weakened.removedTests, 1);
  });

  it("summarizes docs and manifest JSON diffs", () => {
    assert.equal(summarizeDocsOrManifestDiff("src/Ship.cs", "").matched, false);

    const docWithHeadings = summarizeDocsOrManifestDiff(
      "docs/plans/migration.md",
      "@@ -1 +1,4 @@\n+# Migration Plan\n+## Phase 1\n+text\n+## Phase 1\n",
    );
    assert.equal(docWithHeadings.matched, true);
    assert.equal(docWithHeadings.kind, "docs");
    assert.match(docWithHeadings.summary, /Migration Plan, Phase 1/);

    const docNoHeadings = summarizeDocsOrManifestDiff(
      "src/Mod/README.md",
      "@@ -1 +1,2 @@\n+plain paragraph\n",
    );
    assert.match(docNoHeadings.summary, /Updated documentation/);

    const manifest = summarizeDocsOrManifestDiff(
      "src/VehicleCore/manifest.json",
      `@@ -1,3 +1,3 @@
-  "version_number": "1.0.0",
+  "version_number": "2.0.0",
+  "dependencies": []`,
    );
    assert.equal(manifest.matched, true);
    assert.equal(manifest.kind, "manifest");
    assert.match(manifest.summary, /version 1\.0\.0 -> 2\.0\.0/);
    assert.match(manifest.summary, /keys:/);
  });

  it("classifies mechanical moves, translations, large test suites, and docs/manifests", () => {
    const diffs: FileDiff[] = [
      {
        Diff: `diff --git a/src/Old/A.cs b/src/New/A.cs
rename from src/Old/A.cs
rename to src/New/A.cs
@@ -1 +1 @@
-namespace Old;
+namespace New;`,
        Path: "src/New/A.cs",
      },
      {
        Diff: `diff --git a/src/Old/B.cs b/src/Old/B.cs
@@ -1 +1 @@
-using Old;
+using New;`,
        Path: "src/Old/B.cs",
      },
      {
        Diff: `@@ -1 +1,2 @@
+  "k1": "v1",
+  "k2": "v2"`,
        Path: "src/ValheimRAFT/Assets/Translations/English/mod.json",
      },
      {
        Diff: `@@ -1 +1 @@
+  "k1": "v1fr"`,
        Path: "src/ValheimRAFT/Assets/Translations/French/mod.json",
      },
      {
        Diff: `@@ -1 +1 @@
+  "k1": "v1de"`,
        Path: "src/ValheimRAFT/Assets/Translations/German/mod.json",
      },
      {
        Diff: `@@ -1 +1,2 @@
+# Guide
+details`,
        Path: "docs/plans/guide.md",
      },
      {
        Diff: `@@ -1 +1,2 @@
+[Test]
+Assert.Pass();`,
        Path: "tests/Core.Tests/SafeTests.cs",
      },
      {
        Diff: `@@ -1 +1,2 @@
-[Test]
-Assert.Pass();`,
        Path: "tests/Core.Tests/DeletedTests.cs",
      },
      {
        Diff: `@@ -1 +1 @@
-public int Speed => 1;
+public int Speed => 2;`,
        Path: "src/VehicleCore/Engine.cs",
      },
    ];

    const disabled = classifyMechanicalAndFastPathDiffs(diffs, {
      enableFastPath: false,
    });
    assert.equal(disabled.llmFiles.length, diffs.length);

    const classified = classifyMechanicalAndFastPathDiffs(diffs, {
      docsManifestFastPathMinFiles: 5,
      testFastPathMinFiles: 2,
    });
    assert.equal(classified.stats.mechanicalMoves, 2);
    assert.equal(classified.stats.translations, 3);
    assert.equal(classified.stats.tests, 1);
    assert.equal(classified.stats.docsManifests, 1);
    assert.deepEqual(
      classified.llmFiles.map((f) => f.Path),
      ["tests/Core.Tests/DeletedTests.cs", "src/VehicleCore/Engine.cs"],
    );
    assert.ok(
      classified.fastPathGroupLines.some((l) =>
        l.includes("2 non-English locale(s)"),
      ),
    );
    assert.ok(
      classified.fastPathGroupLines.some((l) =>
        l.includes("Moved & updated (namespace/using only)"),
      ),
    );
  });

  it("compacts large file diffs while preserving hunk headers", () => {
    const small = "diff --git a/a.cs b/a.cs\n@@ -1 +1 @@\n+line\n";
    assert.deepEqual(compactLargeFileDiff(small, 500), {
      patch: small,
      truncated: false,
    });

    const noHunk = `diff --git a/a.cs b/a.cs\n${"x".repeat(600)}`;
    const noHunkRes = compactLargeFileDiff(noHunk, 300);
    assert.equal(noHunkRes.truncated, true);
    assert.match(noHunkRes.patch, /truncated at 300 chars/);

    const unchanged = Array.from({ length: 40 }, (_, i) => ` ctx ${i}`).join(
      "\n",
    );
    const largeMultiHunk = [
      "diff --git a/src/Big.cs b/src/Big.cs",
      "@@ -1,50 +1,50 @@",
      unchanged,
      "+added alpha",
      unchanged,
      "@@ -200,50 +200,50 @@",
      unchanged,
      "+added beta",
      unchanged,
    ].join("\n");
    const trimFit = compactLargeFileDiff(largeMultiHunk, 800);
    assert.equal(trimFit.truncated, false);
    assert.match(trimFit.patch, /\+added alpha/);
    assert.match(trimFit.patch, /\+added beta/);

    const huge = [
      "diff --git a/src/Huge.cs b/src/Huge.cs",
      "@@ -1,200 +1,200 @@",
      ...Array.from({ length: 100 }, (_, i) => `+alpha line ${i}`),
      "@@ -300,200 +300,200 @@",
      ...Array.from({ length: 100 }, (_, i) => `+beta line ${i}`),
    ].join("\n");
    const compacted = compactLargeFileDiff(huge, 700);
    assert.equal(compacted.truncated, true);
    assert.match(compacted.patch, /@@ -1,200 \+1,200 @@/);
    assert.match(compacted.patch, /@@ -300,200 \+300,200 @@/);
    assert.match(compacted.patch, /file diff compacted from/);
  });

  it("compacts oversized diff stats with module breakdown and preserves footer", () => {
    assert.equal(compactDiffStat(""), "");
    const smallStat = "src/A.cs | 2 +-\n 1 file changed, 1 insertion(+)";
    assert.equal(compactDiffStat(smallStat), smallStat);

    const lines = [
      ...Array.from(
        { length: 40 },
        (_, i) => ` src/VehicleCore/File${i}.cs | ${100 - i} +++---`,
      ),
      ...Array.from(
        { length: 30 },
        (_, i) => ` tests/VehicleCore.Tests/T${i}.cs | ${500 - i} +++`,
      ),
      " src/{Old => New}/Renamed.cs | 2 +-",
      " src/Bin.png | Bin 0 -> 1024 bytes",
      " 72 files changed, 10000 insertions(+), 500 deletions(-)",
    ].join("\n");
    const compacted = compactDiffStat(lines, {
      maxChars: 1500,
      maxFileLines: 10,
    });
    assert.match(compacted, /By module\/directory/);
    assert.match(compacted, /src\/VehicleCore:/);
    assert.match(compacted, /72 files changed, 10000 insertions/);
    assert.ok(compacted.length <= 1500);

    const unparseable = Array.from(
      { length: 80 },
      (_, i) => `weird line ${i}`,
    ).join("\n");
    assert.match(
      compactDiffStat(unparseable, { maxChars: 200, maxFileLines: 5 }),
      /diff stat truncated/,
    );
  });

  it("groups files by module and handles incremental JSONL cache safely", () => {
    const grouped = groupFileDiffsByModule([
      { Path: "src/VehicleCore/A.cs" },
      { Path: "src/VehicleRails/B.cs" },
      { Path: "src/VehicleCore/C.cs" },
    ]);
    assert.equal(grouped.get("src/VehicleCore")?.length, 2);
    assert.equal(grouped.get("src/VehicleRails")?.length, 1);

    assert.equal(
      resolveFileSummaryCachePath({
        AI_FILE_SUMMARY_CACHE: "off",
      }),
      "",
    );
    assert.equal(
      resolveFileSummaryCachePath({
        AI_NO_FILE_CACHE: "1",
      }),
      "",
    );
    assert.equal(
      resolveFileSummaryCachePath({
        VITEST: "true",
      }),
      "",
    );
    assert.ok(
      resolveFileSummaryCachePath({
        AI_FILE_SUMMARY_CACHE: "./tmp-cache.jsonl",
      }).endsWith("tmp-cache.jsonl"),
    );

    const tmpDir = fs.mkdtempSync(path.join(os.tmpdir(), "ai-fastpath-cache-"));
    try {
      const cachePath = path.join(tmpDir, "sub", "cache.jsonl");
      assert.equal(loadFileSummaryCache(cachePath).size, 0);

      const h1 = computeFilePatchHash("src/A.cs", "@@ +1");
      const h2 = computeFilePatchHash("src/A.cs", "@@ +2");
      const h1Small = computeFilePatchHash("src/A.cs", "@@ +1", "small");
      const h1Std = computeFilePatchHash("src/A.cs", "@@ +1", "standard");
      assert.notEqual(h1, h2);
      assert.equal(h1, h1Std);
      assert.notEqual(h1, h1Small);

      appendFileSummaryCacheEntry(cachePath, h1, makeEntry("src/A.cs"), {
        model: "qwen",
        nowMs: 1_000_000,
      });
      appendFileSummaryCacheEntry(cachePath, h2, makeEntry("src/B.cs"), {
        model: "qwen",
        nowMs: 2_000_000,
      });
      fs.appendFileSync(
        cachePath,
        `{bad json\n${JSON.stringify({ entry: makeEntry("src/C.cs"), hash: "wrongver", ts: 2_000_000, version: FILE_SUMMARY_CACHE_VERSION + 1 })}\n`,
        "utf8",
      );

      const loaded = loadFileSummaryCache(cachePath, {
        maxAgeMs: 500_000,
        nowMs: 2_100_000,
      });
      assert.equal(loaded.size, 1);
      assert.equal(loaded.has(h1), false);
      assert.equal(loaded.get(h2)?.Path, "src/B.cs");
    } finally {
      fs.rmSync(tmpDir, { force: true, recursive: true });
    }
  });

  it("builds module reduce buckets only when summaries exceed budget", () => {
    const entries = [
      ...Array.from({ length: 5 }, (_, i) =>
        makeEntry(`src/VehicleCore/F${i}.cs`),
      ),
      makeEntry("src/SmallMod/One.cs"),
    ];
    const smallPlan = buildModuleReduceBuckets(entries, 10_000);
    assert.equal(smallPlan.needsReduce, false);
    assert.equal(smallPlan.moduleBuckets.length, 0);

    const bigPlan = buildModuleReduceBuckets(entries, 100);
    assert.equal(bigPlan.needsReduce, true);
    assert.equal(bigPlan.moduleBuckets.length, 1);
    assert.equal(bigPlan.moduleBuckets[0].moduleKey, "src/VehicleCore");
    assert.equal(bigPlan.passthroughLines.length, 1);
  });

  it("packs multiple small modules into bounded reduce chunks", () => {
    const entries = Array.from({ length: 12 }, (_, i) =>
      makeEntry(`src/Mod${i}/File.cs`, {
        Line: `- \`src/Mod${i}/File.cs\` [fix]: ${"summary text ".repeat(8)}`,
      }),
    );

    const smallPlan = packModuleReduceChunks(entries, {
      maxChunkChars: 2000,
      maxFinalChars: 50_000,
    });
    assert.equal(smallPlan.needsReduce, false);
    assert.equal(smallPlan.chunks.length, 0);

    const packed = packModuleReduceChunks(entries, {
      maxChunkChars: 1200,
      maxFinalChars: 100,
    });
    assert.equal(packed.needsReduce, true);
    assert.ok(packed.chunks.length >= 2 && packed.chunks.length < 12);
    for (const chunk of packed.chunks) {
      assert.ok(chunk.text.length <= 1250);
      assert.ok(chunk.moduleKeys.length >= 1);
    }

    const hugeModule = Array.from({ length: 40 }, (_, i) =>
      makeEntry(`src/Huge/F${i}.cs`, {
        Line: `- \`src/Huge/F${i}.cs\` [fix]: ${"detail ".repeat(15)}`,
      }),
    );
    const capped = packModuleReduceChunks(hugeModule, {
      maxChunkChars: 800,
      maxFinalChars: 100,
    });
    assert.equal(capped.chunks.length, 1);
    assert.match(capped.chunks[0].text, /module entries truncated/);
  });
});
