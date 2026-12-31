import assert from "node:assert/strict";
import fs from "node:fs";
import os from "node:os";
import path from "node:path";
import { fileURLToPath } from "node:url";
import { afterEach, beforeEach, describe, it, vi } from "vitest";

const { spawnSyncMock } = vi.hoisted(() => ({
  spawnSyncMock: vi.fn(),
}));

vi.mock("node:child_process", () => ({
  execFileSync: vi.fn(),
  spawnSync: spawnSyncMock,
}));

import {
  buildProjectsInParallel,
  buildTestInvocationArgs,
  canSkipRestore,
  cleanupOrphanedRunDirs,
  clearFailuresReport,
  collectProjectStubbedUnityAssemblies,
  computeProjectCacheKey,
  computeShardCount,
  convertGlobToRegex,
  convertToRepoRelativePath,
  evaluateAbusiveCoverageExclusions,
  evaluateChangedFileCoverageGate,
  evaluateUnityCSharpCompatibility,
  extractFailureOutput,
  findUnityCSharp9Violations,
  formatCoverageBar,
  formatFailureReport,
  formatLineRanges,
  formatTruncatedRanges,
  getGitChangedCsFiles,
  getModuleGroupName,
  getRepoRoot,
  isNonExecutableCSharpFile,
  isUnityCSharpSourcePath,
  main,
  normalizeDefineConstants,
  parseArgs,
  parseCoberturaCoverage,
  parseGitNameStatusCsFiles,
  readTestCacheEntry,
  resolveConfigurations,
  resolveDefaultBaseRef,
  resolveDotnetExe,
  resolvePathTestFilter,
  stripAnsi,
  testGlobMatch,
  testPathMatchesCoveragePolicy,
  warmStubbedUnityCache,
  withBuildLock,
  writeFailuresReport,
  writeTestCacheEntry,
} from "../test-mods.mjs";

const __filename = fileURLToPath(import.meta.url);
const __dirname = path.dirname(__filename);
const repoRoot = path.resolve(__dirname, "..", "..");

describe("Glob matching", () => {
  it("matches ** directly inside directory and nested paths", () => {
    assert.equal(
      testGlobMatch(
        "src/ValheimRAFT.Unity/Assets/ValheimVehicles/SharedScripts/ConvexHullCalculator.cs",
        "src/ValheimRAFT.Unity/Assets/ValheimVehicles/SharedScripts/**/*.cs",
      ),
      true,
    );
    assert.equal(
      testGlobMatch(
        "src/ValheimRAFT.Unity/Assets/ValheimVehicles/SharedScripts/PowerSystem/Foo.cs",
        "src/ValheimRAFT.Unity/Assets/ValheimVehicles/SharedScripts/**/*.cs",
      ),
      true,
    );
  });

  it("matches nested helpers and excludes non-matching paths", () => {
    assert.equal(
      testGlobMatch(
        "src/ValheimVehicles/Helpers/MathHelper.cs",
        "src/**/Helpers/**/*.cs",
      ),
      true,
    );
    assert.equal(
      testGlobMatch(
        "src/ValheimVehicles/Controllers/VehicleMovementController.cs",
        "src/**/Helpers/**/*.cs",
      ),
      false,
    );
    assert.equal(
      testGlobMatch("src/Shared/Generated/Version.cs", "**/Generated/**"),
      true,
    );
  });
});

describe("Policy matching", () => {
  const includes = ["src/Shared/**/*.cs", "src/**/Helpers/**/*.cs"];
  const excludes = ["**/Generated/**", "**/*Stub*.cs"];

  it("enforces include, exclude, and .cs extension checks", () => {
    assert.equal(
      testPathMatchesCoveragePolicy(
        "src/Shared/MathHelper.cs",
        includes,
        excludes,
      ),
      true,
    );
    assert.equal(
      testPathMatchesCoveragePolicy(
        "src/Shared/Generated/Auto.cs",
        includes,
        excludes,
      ),
      false,
    );
    assert.equal(
      testPathMatchesCoveragePolicy(
        "src/Shared/LoggerStub.cs",
        includes,
        excludes,
      ),
      false,
    );
    assert.equal(
      testPathMatchesCoveragePolicy("src/Shared/README.md", includes, excludes),
      false,
    );
    assert.equal(
      testPathMatchesCoveragePolicy(
        "src/ValheimRAFT/Patch.cs",
        includes,
        excludes,
      ),
      false,
    );
  });

  it("repo tests/test-coverage.json enforces all src/**/*.cs files", () => {
    const repoPolicy = JSON.parse(
      fs.readFileSync(
        path.join(repoRoot, "tests", "test-coverage.json"),
        "utf8",
      ),
    );
    assert.equal(
      testPathMatchesCoveragePolicy(
        "src/ValheimVehicles/ValheimVehicles.UI/RailUIPanel.cs",
        repoPolicy.includePatterns,
        repoPolicy.excludePatterns,
      ),
      true,
    );
    assert.equal(
      testPathMatchesCoveragePolicy(
        "src/ValheimVehicles/ValheimVehicles.Controllers/VehiclePiecesController.cs",
        repoPolicy.includePatterns,
        repoPolicy.excludePatterns,
      ),
      true,
    );
    assert.equal(
      testPathMatchesCoveragePolicy(
        "src/ValheimVehicles/obj/Debug/Auto.cs",
        repoPolicy.includePatterns,
        repoPolicy.excludePatterns,
      ),
      false,
    );
    assert.equal(
      testPathMatchesCoveragePolicy(
        "tests/ValheimVehicles.Tests/FooTests.cs",
        repoPolicy.includePatterns,
        repoPolicy.excludePatterns,
      ),
      false,
    );
  });
});

describe("Line range formatting", () => {
  it("formats contiguous and single line numbers", () => {
    assert.equal(
      formatLineRanges([10, 11, 12, 15, 20, 21]),
      "10-12, 15, 20-21",
    );
    assert.equal(formatLineRanges([]), "");
  });
});

describe("Cobertura XML parsing & multi-report merging", () => {
  it("merges max hits across multiple Cobertura reports", () => {
    const tempDir = fs.mkdtempSync(path.join(os.tmpdir(), "valheim-cov-test-"));
    try {
      const xml1 = path.join(tempDir, "cov1.xml");
      const xml2 = path.join(tempDir, "cov2.xml");
      const fakeRoot = repoRoot.replace(/\\/g, "/");

      fs.writeFileSync(
        xml1,
        `<?xml version="1.0" encoding="utf-8"?>
<coverage>
  <sources><source>${fakeRoot}/</source></sources>
  <packages>
    <package name="Test">
      <classes>
        <class name="Foo" filename="src/Shared/Foo.cs">
          <lines>
            <line number="1" hits="1" />
            <line number="2" hits="0" />
            <line number="3" hits="1" />
            <line number="4" hits="1" />
          </lines>
        </class>
      </classes>
    </package>
  </packages>
</coverage>`,
        "utf8",
      );

      fs.writeFileSync(
        xml2,
        `<?xml version="1.0" encoding="utf-8"?>
<coverage>
  <sources><source>${fakeRoot}/</source></sources>
  <packages>
    <package name="Test2">
      <classes>
        <class name="Foo" filename="src/Shared/Foo.cs">
          <lines>
            <line number="1" hits="0" />
            <line number="2" hits="2" />
            <line number="3" hits="1" />
            <line number="4" hits="0" />
          </lines>
        </class>
      </classes>
    </package>
  </packages>
</coverage>`,
        "utf8",
      );

      const parsed = parseCoberturaCoverage([xml1, xml2], repoRoot);
      assert.equal(parsed.TotalLines, 4);
      assert.equal(parsed.TotalCovered, 4);
      assert.equal(parsed.TotalPercent, 100.0);
    } finally {
      fs.rmSync(tempDir, { force: true, recursive: true });
    }
  });
});

describe("Changed-file coverage gate", () => {
  const includes = ["src/Shared/**/*.cs", "src/**/Helpers/**/*.cs"];
  const excludes = ["**/Generated/**", "**/*Stub*.cs"];
  const covMap = {
    "src/Shared/High.cs": {
      CoveredLines: 96,
      File: "src/Shared/High.cs",
      Percent: 96.0,
      TotalLines: 100,
      UncoveredRanges: "10-13",
    },
    "src/Shared/Low.cs": {
      CoveredLines: 80,
      File: "src/Shared/Low.cs",
      Percent: 80.0,
      TotalLines: 100,
      UncoveredRanges: "1-20",
    },
    "src/Shared/Mid.cs": {
      CoveredLines: 92,
      File: "src/Shared/Mid.cs",
      Percent: 92.0,
      TotalLines: 100,
      UncoveredRanges: "1-8",
    },
  };

  it("passes when all matched changed files >= 90% and warns below 95%", () => {
    const res = evaluateChangedFileCoverageGate({
      changedFiles: [
        "src/Shared/High.cs",
        "src/Shared/Mid.cs",
        "src/ValheimRAFT/Ignored.cs",
      ],
      coverageByFile: covMap,
      excludePatterns: excludes,
      includePatterns: includes,
      minCoverage: 90,
      targetCoverage: 95,
    });
    assert.equal(res.Passed, true);
    assert.equal(res.EvaluatedFiles.length, 2);
    assert.equal(res.Warnings, 1);
  });

  it("fails when matched changed file is below minimum", () => {
    const res = evaluateChangedFileCoverageGate({
      changedFiles: ["src/Shared/Low.cs"],
      coverageByFile: covMap,
      excludePatterns: excludes,
      includePatterns: includes,
      minCoverage: 90,
      targetCoverage: 95,
    });
    assert.equal(res.Passed, false);
    assert.equal(res.EvaluatedFiles[0].Status, "FAIL_BELOW_MIN");
  });

  it("fails when matched changed file has no coverage entry", () => {
    const res = evaluateChangedFileCoverageGate({
      changedFiles: ["src/Shared/BrandNewUntested.cs"],
      coverageByFile: covMap,
      excludePatterns: excludes,
      includePatterns: includes,
      minCoverage: 90,
      targetCoverage: 95,
    });
    assert.equal(res.Passed, false);
    assert.equal(res.EvaluatedFiles[0].Status, "FAIL_UNCOVERED");
  });

  it("skips files marked with [ExcludeFromCodeCoverage] when uninstrumented", () => {
    const tempDir = fs.mkdtempSync(
      path.join(os.tmpdir(), "valheim-excl-test-"),
    );
    try {
      const uiDir = path.join(tempDir, "src", "Shared");
      fs.mkdirSync(uiDir, { recursive: true });
      fs.writeFileSync(
        path.join(uiDir, "UnityAdapter.cs"),
        "using System.Diagnostics.CodeAnalysis;\n[ExcludeFromCodeCoverage]\npublic class UnityAdapter {}\n",
        "utf8",
      );
      const res = evaluateChangedFileCoverageGate({
        changedFiles: ["src/Shared/UnityAdapter.cs"],
        coverageByFile: covMap,
        excludePatterns: excludes,
        includePatterns: includes,
        minCoverage: 90,
        repoRoot: tempDir,
        targetCoverage: 95,
      });
      assert.equal(res.Passed, true);
      assert.equal(res.EvaluatedFiles[0].Status, "EXCLUDED");
    } finally {
      fs.rmSync(tempDir, { force: true, recursive: true });
    }
  });
});

describe("Path-scoped test filter resolution", () => {
  const vvTestsDir = path.join(repoRoot, "tests", "ValheimVehicles.Tests");

  it("resolves directory, source file, untested file, and test file scopes", () => {
    const zdoDirRes = resolvePathTestFilter(
      path.join(repoRoot, "src", "ZdoWatcher"),
      repoRoot,
      vvTestsDir,
    );
    assert.equal(zdoDirRes.IsTestPath, false);
    assert.ok(zdoDirRes.MatchedTestFiles.length >= 6);
    assert.ok(zdoDirRes.Filter.includes("ZdoUtilsTests"));

    const zdoFileRes = resolvePathTestFilter(
      path.join(
        repoRoot,
        "src",
        "ZdoWatcher",
        "ZdoWatcher.Utils",
        "ZdoUtils.cs",
      ),
      repoRoot,
      vvTestsDir,
    );
    assert.ok(zdoFileRes.MatchedTestFiles.length >= 1);
    assert.ok(zdoFileRes.Filter.includes("FullyQualifiedName~ZdoUtilsTests"));

    const noTestRes = resolvePathTestFilter(
      path.join(repoRoot, "src", "ZdoWatcher", "ZdoWatcherPlugin.cs"),
      repoRoot,
      vvTestsDir,
    );
    assert.equal(noTestRes.MatchedTestFiles.length, 0);
    assert.equal(noTestRes.Filter, "");

    const testPathRes = resolvePathTestFilter(
      path.join(
        repoRoot,
        "tests",
        "ValheimVehicles.Tests",
        "ZdoWatcher",
        "ZdoUtilsTests.cs",
      ),
      repoRoot,
      vvTestsDir,
    );
    assert.equal(testPathRes.IsTestPath, true);
    assert.equal(testPathRes.Filter, "FullyQualifiedName~ZdoUtilsTests");
  });
});

describe("CLI argument parsing", () => {
  it("parses both kebab-case and PowerShell-style flags", () => {
    const opts = parseArgs([
      "--project",
      "ValheimVehicles.Tests",
      "-Configuration",
      "Release",
      "--coverage-details",
      "--min-coverage",
      "92",
    ]);
    assert.equal(opts.project, "ValheimVehicles.Tests");
    assert.equal(opts.configuration, "Release");
    assert.equal(opts.coverageDetails, true);
    assert.equal(opts.minCoverage, 92);
  });
});

describe("Path, glob, and formatting helpers", () => {
  it("resolves repo root from anchor directories", () => {
    assert.equal(getRepoRoot(__dirname), repoRoot);

    const tempDir = fs.mkdtempSync(path.join(os.tmpdir(), "valheim-root-"));
    try {
      const nested = path.join(tempDir, "a", "b");
      fs.mkdirSync(nested, { recursive: true });
      fs.writeFileSync(path.join(tempDir, "ValheimMods.sln"), "", "utf8");
      assert.equal(getRepoRoot(nested), tempDir);
    } finally {
      fs.rmSync(tempDir, { force: true, recursive: true });
    }
  });

  it("converts absolute, dot-relative, and leading-slash paths to repo-relative", () => {
    assert.equal(
      convertToRepoRelativePath("C:\\Repo\\src\\Foo.cs", "C:\\Repo\\"),
      "src/Foo.cs",
    );
    assert.equal(
      convertToRepoRelativePath("./src/Foo.cs", "C:\\Other"),
      "src/Foo.cs",
    );
    assert.equal(
      convertToRepoRelativePath("/src/Foo.cs", "C:\\Other"),
      "src/Foo.cs",
    );
  });

  it("converts globs with ?, *, **, and regex metacharacters", () => {
    const regex = new RegExp(convertGlobToRegex("src/Foo?.cs"), "i");
    assert.equal(regex.test("src/Foo1.cs"), true);
    assert.equal(regex.test("src/Foo12.cs"), false);

    assert.equal(testGlobMatch("src/a/b/c.cs", "src/**"), true);
    assert.equal(testPathMatchesCoveragePolicy("", ["**/*.cs"], []), false);
    assert.equal(testPathMatchesCoveragePolicy("src/a.cs", [""], [""]), false);
  });

  it("formats coverage bars, truncated ranges, and module group names", () => {
    assert.equal(formatCoverageBar(0), "[..........]");
    assert.equal(formatCoverageBar(50, 4), "[##..]");
    assert.equal(formatCoverageBar(150, 5), "[#####]");
    assert.equal(formatCoverageBar(-10, 5), "[.....]");

    assert.equal(formatTruncatedRanges(""), "");
    assert.equal(formatTruncatedRanges("1-2, 4, 6", 5), "1-2, 4, 6");
    assert.equal(formatTruncatedRanges("1-2, 4, 6", 0), "1-2, 4, 6");
    assert.equal(
      formatTruncatedRanges("1, 3, 5, 7", 2),
      "1, 3, ... (+2 more ranges)",
    );

    assert.equal(
      getModuleGroupName(
        "src/ValheimRAFT.Unity/Assets/ValheimVehicles/SharedScripts/Foo.cs",
      ),
      "ValheimVehicles.SharedScripts",
    );
    assert.equal(getModuleGroupName("src/Eldritch/Bar.cs"), "Eldritch");
    assert.equal(getModuleGroupName("tools/Baz.cs"), "Other");
  });
});

describe("Cobertura XML edge cases", () => {
  it("handles missing files, XML entities, relative source resolution, invalid lines, and empty classes", () => {
    const tempDir = fs.mkdtempSync(path.join(os.tmpdir(), "valheim-cov-edge-"));
    try {
      const srcDir = path.join(tempDir, "src", "Mod");
      fs.mkdirSync(srcDir, { recursive: true });
      const existingCs = path.join(srcDir, "Real.cs");
      fs.writeFileSync(existingCs, "public class Real {}", "utf8");

      const xmlPath = path.join(tempDir, "cov.xml");
      const absCs = path.join(tempDir, "src", "Mod", "Abs.cs");
      fs.writeFileSync(
        xmlPath,
        `<?xml version="1.0" encoding="utf-8"?>
<coverage>
  <sources>
    <source>${tempDir.replace(/&/g, "&amp;")}</source>
  </sources>
  <packages>
    <package name="P">
      <classes>
        <class name="NoFile" filename="">
          <lines><line number="1" hits="1" /></lines>
        </class>
        <class name="Real" filename='src/Mod/Real.cs'>
          <lines>
            <line number="bad" hits="1" />
            <line number="5" hits="bad" />
            <line number="6" hits="3" />
          </lines>
        </class>
        <class name="MissingOnDisk" filename="src/Mod/Missing.cs">
          <lines></lines>
        </class>
        <class name="Abs" filename="${absCs}">
          <lines>
            <line number="10" hits="0" />
          </lines>
        </class>
      </classes>
    </package>
  </packages>
</coverage>`,
        "utf8",
      );

      const parsed = parseCoberturaCoverage(
        [path.join(tempDir, "does-not-exist.xml"), xmlPath],
        tempDir,
      );
      assert.equal(parsed.TotalLines, 3);
      assert.equal(parsed.TotalCovered, 1);
      assert.equal(parsed.Files.get("src/mod/missing.cs").Percent, 100.0);
      assert.equal(parsed.Files.get("src/mod/real.cs").UncoveredRanges, "5");
      assert.equal(parsed.Files.get("src/mod/abs.cs").Percent, 0.0);

      const emptyParsed = parseCoberturaCoverage(
        [path.join(tempDir, "nope.xml")],
        tempDir,
      );
      assert.equal(emptyParsed.TotalLines, 0);
      assert.equal(emptyParsed.TotalPercent, 0.0);
    } finally {
      fs.rmSync(tempDir, { force: true, recursive: true });
    }
  });
});

describe("Git changed files & coverage gate Map input", () => {
  beforeEach(() => {
    spawnSyncMock.mockReset();
  });

  it("collects changed .cs files using baseRef with fallback when three-dot diff fails", () => {
    spawnSyncMock
      .mockReturnValueOnce({ status: 1, stdout: "" })
      .mockReturnValueOnce({
        status: 0,
        stdout: "src\\Mod\\A.cs\nREADME.md\nsrc/Mod/B.cs\n",
      });

    const files = getGitChangedCsFiles("C:/repo", "origin/main");
    assert.deepEqual(files, ["src/Mod/A.cs", "src/Mod/B.cs"]);
    assert.equal(spawnSyncMock.mock.calls.length, 2);
  });

  it("collects local git changes (unstaged, staged, untracked) without baseRef", () => {
    spawnSyncMock
      .mockReturnValueOnce({ status: 0, stdout: "src/Mod/Z.cs\n" })
      .mockReturnValueOnce({
        status: 0,
        stdout: "src/Mod/a.cs\nsrc/Mod/Z.cs\n",
      })
      .mockReturnValueOnce({
        status: 0,
        stdout: "src/Mod/New.cs\nnotes.txt\n",
      });

    const files = getGitChangedCsFiles("C:/repo");
    assert.deepEqual(files, ["src/Mod/a.cs", "src/Mod/New.cs", "src/Mod/Z.cs"]);
  });

  it("accepts a Map for coverageByFile and handles non-excluded files on disk", () => {
    const tempDir = fs.mkdtempSync(path.join(os.tmpdir(), "valheim-gate-map-"));
    try {
      const modDir = path.join(tempDir, "src", "Mod");
      fs.mkdirSync(modDir, { recursive: true });
      fs.writeFileSync(
        path.join(modDir, "Plain.cs"),
        "public class Plain {}",
        "utf8",
      );

      const covMap = new Map([
        [
          "src/Mod/Covered.cs",
          {
            CoveredLines: 10,
            File: "src/Mod/Covered.cs",
            Percent: 100,
            TotalLines: 10,
            UncoveredRanges: "",
          },
        ],
      ]);

      const res = evaluateChangedFileCoverageGate({
        changedFiles: ["src/Mod/Covered.cs", "src/Mod/Plain.cs", ""],
        coverageByFile: covMap,
        includePatterns: ["src/**/*.cs"],
        repoRoot: tempDir,
      });
      assert.equal(res.Passed, false);
      assert.equal(res.Failures, 1);
      assert.equal(res.EvaluatedFiles[0].Status, "PASS");
      assert.equal(res.EvaluatedFiles[1].Status, "FAIL_UNCOVERED");
    } finally {
      fs.rmSync(tempDir, { force: true, recursive: true });
    }
  });
});

describe("CLI argument parsing edge cases", () => {
  it("parses all supported flags and positional project argument", () => {
    const opts = parseArgs([
      "MyMod",
      "--filter",
      "Name~Foo",
      "-c",
      "Debug",
      "--changed-only",
      "--base-ref",
      "main",
      "--target-coverage",
      "96.5",
      "--enforce-global",
      "--include-zero",
      "--file-filter",
      "Helper",
      "--show-build-warnings",
      "--no-coverage",
      "--no-restore",
      "--config-path",
      "custom.json",
      "--results-dir",
      "out",
      "--managed-data-path",
      "libs",
    ]);
    assert.equal(opts.project, "MyMod");
    assert.equal(opts.filter, "Name~Foo");
    assert.equal(opts.changedOnly, true);
    assert.equal(opts.baseRef, "main");
    assert.equal(opts.targetCoverage, 96.5);
    assert.equal(opts.enforceGlobal, true);
    assert.equal(opts.includeZero, true);
    assert.equal(opts.fileFilter, "Helper");
    assert.equal(opts.showBuildWarnings, true);
    assert.equal(opts.noCoverage, true);
    assert.equal(opts.noRestore, true);
    assert.equal(opts.configPath, "custom.json");
    assert.equal(opts.resultsDir, "out");
    assert.equal(opts.managedDataPath, "libs");
  });

  it("throws on missing option value, unknown argument, and invalid configuration", () => {
    assert.throws(() => parseArgs(["--project"]), /Missing value/);
    assert.throws(() => parseArgs(["--unknown-flag"]), /Unknown argument/);
    assert.throws(() => parseArgs(["A", "B"]), /Unknown argument/);
    assert.throws(() => parseArgs(["-c", "Staging"]), /Invalid configuration/);
  });
});

describe("resolveDotnetExe", () => {
  beforeEach(() => {
    spawnSyncMock.mockReset();
  });

  it("returns 'dotnet' when probe succeeds", () => {
    spawnSyncMock.mockReturnValueOnce({ status: 0 });
    assert.equal(resolveDotnetExe(), "dotnet");
  });

  it("handles missing dotnet on PATH (Windows fallback or throws)", () => {
    spawnSyncMock.mockReturnValueOnce({ status: 1 });
    const existsSpy = vi.spyOn(fs, "existsSync").mockReturnValue(false);
    try {
      assert.throws(() => resolveDotnetExe(), /Could not find dotnet CLI/);
    } finally {
      existsSpy.mockRestore();
    }
  });
});

describe("main() end-to-end execution with mocked dotnet & git", () => {
  let stdoutSpy: ReturnType<typeof vi.spyOn>;
  let stderrSpy: ReturnType<typeof vi.spyOn>;
  let output = "";

  beforeEach(() => {
    spawnSyncMock.mockReset();
    output = [];
    stdoutSpy = vi
      .spyOn(process.stdout, "write")
      .mockImplementation((chunk) => {
        output.push(String(chunk));
        return true;
      });
    stderrSpy = vi
      .spyOn(process.stderr, "write")
      .mockImplementation(() => true);
  });

  afterEach(() => {
    stdoutSpy.mockRestore();
    stderrSpy.mockRestore();
  });

  function createFakeRepo() {
    const root = fs.mkdtempSync(path.join(os.tmpdir(), "valheim-main-test-"));
    fs.writeFileSync(path.join(root, "ValheimMods.sln"), "", "utf8");
    fs.mkdirSync(path.join(root, "libs"), { recursive: true });
    fs.mkdirSync(path.join(root, "src", "Alpha"), { recursive: true });
    fs.mkdirSync(path.join(root, "src", "Beta"), { recursive: true });
    fs.mkdirSync(path.join(root, "tests", "Alpha.Tests", "Alpha"), {
      recursive: true,
    });

    fs.writeFileSync(
      path.join(root, "src", "Alpha", "Alpha.csproj"),
      "<Project></Project>",
      "utf8",
    );
    fs.writeFileSync(
      path.join(root, "src", "Beta", "Beta.csproj"),
      "<Project></Project>",
      "utf8",
    );
    fs.writeFileSync(
      path.join(root, "src", "Alpha", "PassFile.cs"),
      "public class PassFile { public int A() => 1; }\n",
      "utf8",
    );
    fs.writeFileSync(
      path.join(root, "src", "Alpha", "WarnFile.cs"),
      "public class WarnFile { public int B() => 2; }\n",
      "utf8",
    );
    fs.writeFileSync(
      path.join(root, "src", "Alpha", "LowFile.cs"),
      "public class LowFile { public int C() => 3; }\n",
      "utf8",
    );
    fs.writeFileSync(
      path.join(root, "src", "Alpha", "ZeroFile.cs"),
      "using System;\npublic class ZeroFile {\n  public int D() => 4;\n}\n",
      "utf8",
    );
    fs.writeFileSync(
      path.join(root, "src", "Alpha", "ExcludedFile.cs"),
      'using System.Diagnostics.CodeAnalysis;\npublic class ExcludedFile {\n  [ExcludeFromCodeCoverage(Justification = "Framework glue.")]\n  public void Glue() {}\n}\n',
      "utf8",
    );
    fs.writeFileSync(
      path.join(root, "src", "Beta", "BetaHelper.cs"),
      "public struct BetaHelper {}\n",
      "utf8",
    );
    fs.writeFileSync(
      path.join(root, "tests", "Alpha.Tests", "Alpha.Tests.csproj"),
      `<Project>
  <ItemGroup>
    <ProjectReference Include="..\\..\\src\\Alpha\\Alpha.csproj" />
    <ProjectReference Include="..\\..\\src\\Beta\\Beta.csproj" />
  </ItemGroup>
</Project>`,
      "utf8",
    );
    fs.writeFileSync(
      path.join(root, "tests", "Alpha.Tests", "Alpha", "PassFileTests.cs"),
      "public class PassFileTests { PassFile f; }\n",
      "utf8",
    );
    fs.writeFileSync(
      path.join(root, "tests", "Alpha.Tests", "NoClassTest.cs"),
      "// no class declaration\n",
      "utf8",
    );
    fs.writeFileSync(
      path.join(root, "tests", "coverlet.runsettings"),
      "<RunSettings></RunSettings>",
      "utf8",
    );
    fs.writeFileSync(
      path.join(root, "tests", "test-coverage.json"),
      JSON.stringify({
        enforceChangedFilesMin: true,
        enforceGlobalMin: false,
        excludePatterns: ["**/obj/**"],
        includePatterns: ["src/**/*.cs"],
        minLineCoverage: 90,
        targetLineCoverage: 95,
      }),
      "utf8",
    );
    return root;
  }

  function makeCoberturaXml(root) {
    const r = root.replace(/\\/g, "/");
    return `<?xml version="1.0" encoding="utf-8"?>
<coverage>
  <sources><source>${r}/</source></sources>
  <packages>
    <package name="Alpha">
      <classes>
        <class name="PassFile" filename="src/Alpha/PassFile.cs">
          <lines>
            <line number="1" hits="1" />
            <line number="2" hits="1" />
          </lines>
        </class>
        <class name="WarnFile" filename="src/Alpha/WarnFile.cs">
          <lines>
            ${Array.from({ length: 18 }, (_, i) => `<line number="${i + 1}" hits="1" />`).join("\n")}
            <line number="19" hits="0" />
            <line number="20" hits="0" />
          </lines>
        </class>
        <class name="LowFile" filename="src/Alpha/LowFile.cs">
          <lines>
            <line number="1" hits="1" />
            <line number="2" hits="0" />
          </lines>
        </class>
        <class name="ZeroFile" filename="src/Alpha/ZeroFile.cs">
          <lines>
            <line number="1" hits="0" />
          </lines>
        </class>
        <class name="BetaHelper" filename="src/Beta/BetaHelper.cs">
          <lines>
            <line number="1" hits="1" />
            <line number="2" hits="0" />
            <line number="3" hits="0" />
          </lines>
        </class>
      </classes>
    </package>
  </packages>
</coverage>`;
  }

  it("runs full test + coverage summary + rollup + per-library + changed-file gate (pass & warn & excluded)", () => {
    const root = createFakeRepo();
    try {
      // Pre-create results dir to cover cleanup branch
      fs.mkdirSync(path.join(root, "tests", ".results"), { recursive: true });

      spawnSyncMock.mockImplementation((cmd, args) => {
        if (cmd === "dotnet" && args[0] === "--version") {
          return { status: 0 };
        }
        if (cmd === "dotnet" && args[0] === "test") {
          const resIdx = args.indexOf("--results-directory");
          if (resIdx >= 0) {
            const resDir = args[resIdx + 1];
            fs.writeFileSync(
              path.join(resDir, "coverage.cobertura.xml"),
              makeCoberturaXml(root),
              "utf8",
            );
          }
          return { status: 0 };
        }
        if (cmd === "git") {
          if (args.includes("HEAD")) {
            return {
              status: 0,
              stdout:
                "src/Alpha/PassFile.cs\nsrc/Alpha/WarnFile.cs\nsrc/Alpha/ExcludedFile.cs\n",
            };
          }
          return { status: 0, stdout: "" };
        }
        return { status: 0, stdout: "" };
      });

      main(
        ["--coverage-details", "--no-restore", "--show-build-warnings"],
        root,
      );

      const text = output.join("");
      assert.ok(text.includes("=== C# Line Coverage Summary ==="));
      assert.ok(text.includes("=== Untested Files Rollup (0.00%) ==="));
      assert.ok(text.includes("=== Per-Library Coverage Summary ==="));
      assert.ok(text.includes("Changed-file coverage gate passed."));
      assert.ok(text.includes("[PASS]"));
      assert.ok(text.includes("[WARN]"));
      assert.ok(text.includes("[SKIP]"));
    } finally {
      fs.rmSync(root, { force: true, recursive: true });
    }
  });

  it("supports --no-coverage early return", () => {
    const root = createFakeRepo();
    try {
      spawnSyncMock.mockReturnValue({ status: 0 });
      main(["--no-coverage", "--filter", "FullyQualifiedName~Pass"], root);
      assert.ok(output.join("").includes("coverage collection skipped"));
    } finally {
      fs.rmSync(root, { force: true, recursive: true });
    }
  });

  it("supports path-scoped src/ directory, transitive ProjectReference fallback, and SCOPE TOTAL", () => {
    const root = createFakeRepo();
    try {
      spawnSyncMock.mockImplementation((cmd, args) => {
        if (cmd === "dotnet" && args[0] === "--version") return { status: 0 };
        if (cmd === "dotnet" && args[0] === "test") {
          const resIdx = args.indexOf("--results-directory");
          if (resIdx >= 0) {
            const resDir = args[resIdx + 1];
            fs.writeFileSync(
              path.join(resDir, "coverage.cobertura.xml"),
              makeCoberturaXml(root),
              "utf8",
            );
          }
          return { status: 0 };
        }
        return { status: 0, stdout: "" };
      });

      // Scoped to src/Alpha (has matching tests)
      main(["--project", "src/Alpha"], root);
      assert.ok(output.join("").includes("SCOPE TOTAL:"));

      // Scoped to src/Beta (resolved via transitive ProjectReference, no matching tests -> 0 xmls handled)
      output.length = 0;
      main(["--project", "src/Beta"], root);
      assert.ok(output.join("").includes("no matching tests found"));
      assert.ok(output.join("").includes("SCOPE TOTAL:"));

      // Scoped to tests/Alpha.Tests/NoClassTest.cs (test path)
      output.length = 0;
      main(
        ["--project", "tests/Alpha.Tests/NoClassTest.cs", "--no-coverage"],
        root,
      );
      assert.ok(output.join("").includes("matched 1 test file(s)"));
    } finally {
      fs.rmSync(root, { force: true, recursive: true });
    }
  });

  it("supports --file-filter and --include-zero, and fails on changed-file gate / global threshold / dotnet failure / missing xml / missing project", () => {
    const root = createFakeRepo();
    try {
      // 1. No matching test project
      assert.throws(
        () => main(["--project", "NonExistentMod"], root),
        /No \*\.Tests\.csproj projects found/,
      );

      // 2. dotnet test fails
      spawnSyncMock.mockImplementation((cmd, args) => {
        if (cmd === "dotnet" && args[0] === "--version") return { status: 0 };
        if (cmd === "dotnet" && args[0] === "test") return { status: 2 };
        return { status: 0, stdout: "" };
      });
      assert.throws(() => main([], root), /failed with exit code 2/);

      // 3. No cobertura xml produced
      spawnSyncMock.mockImplementation((cmd, args) => {
        if (cmd === "dotnet" && args[0] === "--version") return { status: 0 };
        if (cmd === "dotnet" && args[0] === "test") return { status: 0 };
        return { status: 0, stdout: "" };
      });
      assert.throws(
        () => main([], root),
        /No coverage\.cobertura\.xml reports were produced/,
      );

      // 4. --enforce-global below min
      spawnSyncMock.mockImplementation((cmd, args) => {
        if (cmd === "dotnet" && args[0] === "--version") return { status: 0 };
        if (cmd === "dotnet" && args[0] === "test") {
          const resIdx = args.indexOf("--results-directory");
          fs.writeFileSync(
            path.join(args[resIdx + 1], "coverage.cobertura.xml"),
            makeCoberturaXml(root),
            "utf8",
          );
          return { status: 0 };
        }
        return { status: 0, stdout: "" };
      });
      assert.throws(
        () => main(["--enforce-global", "--min-coverage", "95"], root),
        /Global line coverage/,
      );

      // 5. Changed-file gate failure (FAIL_BELOW_MIN + FAIL_UNCOVERED) with --base-ref and --file-filter
      spawnSyncMock.mockImplementation((cmd, args) => {
        if (cmd === "dotnet" && args[0] === "--version") return { status: 0 };
        if (cmd === "dotnet" && args[0] === "test") {
          const resIdx = args.indexOf("--results-directory");
          fs.writeFileSync(
            path.join(args[resIdx + 1], "coverage.cobertura.xml"),
            makeCoberturaXml(root),
            "utf8",
          );
          return { status: 0 };
        }
        if (cmd === "git") {
          return {
            status: 0,
            stdout: "src/Alpha/LowFile.cs\nsrc/Alpha/UntestedNew.cs\n",
          };
        }
        return { status: 0, stdout: "" };
      });
      assert.throws(
        () =>
          main(
            [
              "--base-ref",
              "main",
              "--file-filter",
              "Alpha",
              "--include-zero",
              "--coverage-details",
            ],
            root,
          ),
        /Changed-file coverage gate failed/,
      );
      const text = output.join("");
      assert.ok(text.includes("diff vs main"));
      assert.ok(text.includes("below 90% minimum!"));
      assert.ok(text.includes("has NO tests!"));

      // 6. No changed .cs files matched coverage patterns
      output.length = 0;
      spawnSyncMock.mockImplementation((cmd, args) => {
        if (cmd === "dotnet" && args[0] === "--version") return { status: 0 };
        if (cmd === "dotnet" && args[0] === "test") {
          const resIdx = args.indexOf("--results-directory");
          fs.writeFileSync(
            path.join(args[resIdx + 1], "coverage.cobertura.xml"),
            makeCoberturaXml(root),
            "utf8",
          );
          return { status: 0 };
        }
        return { status: 0, stdout: "" };
      });
      main([], root);
      assert.ok(
        output
          .join("")
          .includes("No changed .cs files matched coverage patterns"),
      );
    } finally {
      fs.rmSync(root, { force: true, recursive: true });
    }
  });
});

describe("Concurrent build lock & orphaned run GC", () => {
  it("withBuildLock acquires, releases, and breaks stale dead-PID locks", () => {
    const tmp = fs.mkdtempSync(path.join(os.tmpdir(), "valheim-lock-test-"));
    const lockPath = path.join(tmp, ".build.lock");
    try {
      // Seed a stale lock owned by a non-existent PID
      fs.writeFileSync(
        lockPath,
        JSON.stringify({ pid: 99999999, createdAt: Date.now() }),
        "utf8",
      );

      let ran = false;
      withBuildLock(lockPath, () => {
        ran = true;
        assert.ok(fs.existsSync(lockPath));
      });
      assert.equal(ran, true);
      assert.equal(fs.existsSync(lockPath), false);
    } finally {
      fs.rmSync(tmp, { force: true, recursive: true });
    }
  });

  it("cleanupOrphanedRunDirs removes dead-PID run dirs and preserves live/custom dirs", () => {
    const tmp = fs.mkdtempSync(path.join(os.tmpdir(), "valheim-gc-test-"));
    try {
      const deadDir = path.join(tmp, "run-99999999-1700000000000");
      const liveDir = path.join(tmp, `run-${process.pid}-1700000000001`);
      const customDir = path.join(tmp, "custom-results");
      fs.mkdirSync(deadDir, { recursive: true });
      fs.mkdirSync(liveDir, { recursive: true });
      fs.mkdirSync(customDir, { recursive: true });

      const removed = cleanupOrphanedRunDirs(tmp, process.pid);
      assert.equal(removed, 1);
      assert.equal(fs.existsSync(deadDir), false);
      assert.equal(fs.existsSync(liveDir), true);
      assert.equal(fs.existsSync(customDir), true);
    } finally {
      fs.rmSync(tmp, { force: true, recursive: true });
    }
  });
});

describe("Multi-configuration & build-flag variants", () => {
  it("resolveConfigurations handles Debug, Release, All, Both, comma-separated, and rejects invalid values", () => {
    assert.deepEqual(resolveConfigurations("Debug"), ["Debug"]);
    assert.deepEqual(resolveConfigurations("release"), ["Release"]);
    assert.deepEqual(resolveConfigurations("All"), ["Debug", "Release"]);
    assert.deepEqual(resolveConfigurations("both"), ["Debug", "Release"]);
    assert.deepEqual(resolveConfigurations("Release,Debug,Release"), [
      "Release",
      "Debug",
    ]);
    assert.throws(
      () => resolveConfigurations("Staging"),
      /Invalid configuration 'Staging'/,
    );
  });

  it("normalizeDefineConstants splits, deduplicates, and validates preprocessor symbols", () => {
    assert.deepEqual(normalizeDefineConstants("BETA,CUSTOM_FLAG;BETA"), [
      "BETA",
      "CUSTOM_FLAG",
    ]);
    assert.deepEqual(normalizeDefineConstants(["BETA", "FOO BAR"]), [
      "BETA",
      "FOO",
      "BAR",
    ]);
    assert.throws(
      () => normalizeDefineConstants("123INVALID"),
      /Invalid preprocessor symbol '123INVALID'/,
    );
  });

  it("parseArgs supports --release, --all-configurations, -Configuration All, and --define-constants", () => {
    const rel = parseArgs(["--release"]);
    assert.equal(rel.configuration, "Release");
    assert.deepEqual(rel.configurations, ["Release"]);

    const all = parseArgs(["--all-configurations"]);
    assert.equal(all.configuration, "Debug,Release");
    assert.deepEqual(all.configurations, ["Debug", "Release"]);

    const cfgAll = parseArgs([
      "-Configuration",
      "All",
      "--define-constants",
      "BETA,EXTRA_FLAG",
    ]);
    assert.deepEqual(cfgAll.configurations, ["Debug", "Release"]);
    assert.deepEqual(cfgAll.defineConstants, ["BETA", "EXTRA_FLAG"]);
  });

  it("main() runs both Debug and Release with ExtraDefineConstants and merges coverage", () => {
    const root = fs.mkdtempSync(path.join(os.tmpdir(), "valheim-multi-cfg-"));
    const projDir = path.join(root, "tests", "Sample.Tests");
    const srcFile = path.join(root, "src", "Shared", "Flagged.cs");
    fs.mkdirSync(projDir, { recursive: true });
    fs.mkdirSync(path.dirname(srcFile), { recursive: true });
    fs.writeFileSync(
      path.join(projDir, "Sample.Tests.csproj"),
      "<Project />",
      "utf8",
    );
    fs.writeFileSync(srcFile, "class Flagged {}", "utf8");
    fs.writeFileSync(
      path.join(root, "tests", "test-coverage.json"),
      JSON.stringify({
        enforceChangedFilesMin: false,
        enforceGlobalMin: false,
        excludePatterns: [],
        includePatterns: ["src/Shared/**/*.cs"],
        minLineCoverage: 90,
        targetLineCoverage: 95,
      }),
      "utf8",
    );

    const buildCalls: string[][] = [];
    const testCalls: string[][] = [];
    const output: string[] = [];
    const stdoutSpy = vi
      .spyOn(process.stdout, "write")
      .mockImplementation((chunk) => {
        output.push(String(chunk));
        return true;
      });

    try {
      spawnSyncMock.mockImplementation((cmd, args) => {
        if (cmd === "dotnet" && args[0] === "--version") return { status: 0 };
        if (cmd === "dotnet" && args[0] === "build") {
          buildCalls.push([...args]);
          return { status: 0 };
        }
        if (cmd === "dotnet" && args[0] === "test") {
          testCalls.push([...args]);
          const cfgIdx = args.indexOf("-c");
          const cfg = args[cfgIdx + 1];
          const resIdx = args.indexOf("--results-directory");
          const resDir = args[resIdx + 1];
          // Debug hits line 10, Release hits line 20 -> merged coverage should be 2/2 (100%)
          const xml = `<coverage><sources><source>${root}</source></sources><packages><package><classes><class filename="src/Shared/Flagged.cs"><lines><line number="10" hits="${cfg === "Debug" ? 1 : 0}"/><line number="20" hits="${cfg === "Release" ? 1 : 0}"/></lines></class></classes></package></packages></coverage>`;
          fs.writeFileSync(
            path.join(resDir, "coverage.cobertura.xml"),
            xml,
            "utf8",
          );
          return { status: 0 };
        }
        return { status: 0, stdout: "" };
      });

      main(
        ["--configuration", "All", "--define-constants", "BETA"],
        root,
      );

      assert.equal(buildCalls.length, 2);
      assert.equal(testCalls.length, 2);
      assert.ok(buildCalls[0].includes("Debug"));
      assert.ok(buildCalls[1].includes("Release"));
      assert.ok(buildCalls[0].includes("-p:ExtraDefineConstants=BETA"));
      assert.ok(buildCalls[0].includes("--no-incremental"));
      assert.ok(buildCalls[1].includes("-p:ExtraDefineConstants=BETA"));
      const joined = output.join("");
      assert.ok(joined.includes("100.00%"));
      assert.ok(joined.includes("[defines: BETA]"));
    } finally {
      stdoutSpy.mockRestore();
      fs.rmSync(root, { force: true, recursive: true });
    }
  });
});

describe("CI parity: auto base-ref detection, working-tree union, --ci, and exclusion policy", () => {
  beforeEach(() => {
    spawnSyncMock.mockReset();
  });

  it("resolveDefaultBaseRef returns empty on main/master and resolves origin/main on feature branches", () => {
    spawnSyncMock.mockReturnValueOnce({ status: 0, stdout: "main\n" });
    assert.equal(resolveDefaultBaseRef("C:/repo"), "");

    spawnSyncMock.mockReturnValueOnce({ status: 0, stdout: "master\n" });
    assert.equal(resolveDefaultBaseRef("C:/repo"), "");

    spawnSyncMock
      .mockReturnValueOnce({ status: 0, stdout: "feat/my-branch\n" })
      .mockReturnValueOnce({
        status: 0,
        stdout: "0123456789abcdef0123456789abcdef01234567\n",
      });
    assert.equal(resolveDefaultBaseRef("C:/repo"), "origin/main");

    // Falls back to local main if origin/main does not exist
    spawnSyncMock
      .mockReturnValueOnce({ status: 0, stdout: "fix/something\n" })
      .mockReturnValueOnce({ status: 1, stdout: "" })
      .mockReturnValueOnce({
        status: 0,
        stdout: "abcdef1234567890abcdef1234567890abcdef12\n",
      });
    assert.equal(resolveDefaultBaseRef("C:/repo"), "main");
  });

  it("getGitChangedCsFiles unions baseRef...HEAD with local changes when includeLocalChanges is true", () => {
    spawnSyncMock
      .mockReturnValueOnce({ status: 0, stdout: "src/Mod/Committed.cs\n" })
      .mockReturnValueOnce({ status: 0, stdout: "src/Mod/Unstaged.cs\n" })
      .mockReturnValueOnce({ status: 0, stdout: "src/Mod/Committed.cs\nsrc/Mod/Staged.cs\n" })
      .mockReturnValueOnce({ status: 0, stdout: "src/Mod/Untracked.cs\nnotes.md\n" });

    const files = getGitChangedCsFiles("C:/repo", "origin/main", {
      includeLocalChanges: true,
    });
    assert.deepEqual(files, [
      "src/Mod/Committed.cs",
      "src/Mod/Staged.cs",
      "src/Mod/Unstaged.cs",
      "src/Mod/Untracked.cs",
    ]);
  });

  it("parseGitNameStatusCsFiles skips pure R100 renames and keeps destinations of modified renames/copies", () => {
    const parsed = parseGitNameStatusCsFiles([
      "R100\tsrc/Old/Moved.cs\tsrc/New/Moved.cs",
      "R099\tsrc/Old/Tweaked.cs\tsrc/New/Tweaked.cs",
      "C100\tsrc/Old/Orig.cs\tsrc/New/Copied.cs",
      "A\tsrc/New/Added.cs",
      "M\t\"src\\\\Mod\\\\Quoted.cs\"",
      "M\tREADME.md",
      "src/Plain/Path.cs",
      "",
    ]);
    assert.deepEqual(parsed, [
      "src/New/Tweaked.cs",
      "src/New/Copied.cs",
      "src/New/Added.cs",
      "src/Mod/Quoted.cs",
      "src/Plain/Path.cs",
    ]);
  });

  it("getGitChangedCsFiles skips R100 in baseRef...HEAD but still includes it if modified locally", () => {
    spawnSyncMock
      .mockReturnValueOnce({
        status: 0,
        stdout: [
          "R100\tsrc/Old/PureMove.cs\tsrc/New/PureMove.cs",
          "R100\tsrc/Old/MovedThenEdited.cs\tsrc/New/MovedThenEdited.cs",
          "R085\tsrc/Old/ModifiedMove.cs\tsrc/New/ModifiedMove.cs",
          "M\tsrc/Mod/Edited.cs",
        ].join("\n"),
      })
      .mockReturnValueOnce({
        status: 0,
        stdout: "M\tsrc/New/MovedThenEdited.cs\n",
      })
      .mockReturnValueOnce({ status: 0, stdout: "" })
      .mockReturnValueOnce({ status: 0, stdout: "" });

    const files = getGitChangedCsFiles("C:/repo", "origin/main", {
      includeLocalChanges: true,
    });
    assert.deepEqual(files, [
      "src/Mod/Edited.cs",
      "src/New/ModifiedMove.cs",
      "src/New/MovedThenEdited.cs",
    ]);
  });

  it("getGitChangedCsFiles remaps files modified in baseRef...HEAD and pure-renamed locally", () => {
    spawnSyncMock
      .mockReturnValueOnce({
        status: 0,
        stdout: "M\tsrc/Old/ModAndMoved.cs\n",
      })
      .mockReturnValueOnce({
        status: 0,
        stdout: "R100\tsrc/Old/ModAndMoved.cs\tsrc/New/ModAndMoved.cs\n",
      })
      .mockReturnValueOnce({ status: 0, stdout: "" })
      .mockReturnValueOnce({ status: 0, stdout: "" });

    const files = getGitChangedCsFiles("C:/repo", "origin/main", {
      includeLocalChanges: true,
    });
    assert.deepEqual(files, ["src/New/ModAndMoved.cs"]);
  });

  it("parseArgs supports --ci, -CI, --uncommitted-only, and respects explicit -c override", () => {
    const ci = parseArgs(["--ci"]);
    assert.equal(ci.ci, true);
    assert.equal(ci.coverageDetails, true);
    assert.equal(ci.changedOnly, true);
    assert.deepEqual(ci.configurations, ["Debug", "Release"]);

    const ciDebug = parseArgs(["-CI", "-c", "Debug"]);
    assert.deepEqual(ciDebug.configurations, ["Debug"]);

    const uncommitted = parseArgs(["--uncommitted-only"]);
    assert.equal(uncommitted.uncommittedOnly, true);
  });

  it("evaluateAbusiveCoverageExclusions flags missing Justification and class-level exclusions while ignoring tests/", () => {
    const tmp = fs.mkdtempSync(path.join(os.tmpdir(), "valheim-excl-policy-"));
    try {
      fs.mkdirSync(path.join(tmp, "src", "Mod"), { recursive: true });
      fs.mkdirSync(path.join(tmp, "tests", "Mod.Tests"), { recursive: true });

      fs.writeFileSync(
        path.join(tmp, "src", "Mod", "Good.cs"),
        'public class Good {\n  [ExcludeFromCodeCoverage(Justification = "Unity glue.")]\n  public void Glue() {}\n}\n',
        "utf8",
      );
      fs.writeFileSync(
        path.join(tmp, "src", "Mod", "BadNoJustification.cs"),
        "public class BadNoJustification {\n  [ExcludeFromCodeCoverage]\n  public void Glue() {}\n}\n",
        "utf8",
      );
      fs.writeFileSync(
        path.join(tmp, "src", "Mod", "BadClassLevel.cs"),
        '[ExcludeFromCodeCoverage(Justification = "Not allowed on types")]\npublic class BadClassLevel {}\n',
        "utf8",
      );
      fs.writeFileSync(
        path.join(tmp, "tests", "Mod.Tests", "Ignored.cs"),
        "[ExcludeFromCodeCoverage]\npublic class Ignored {}\n",
        "utf8",
      );

      const good = evaluateAbusiveCoverageExclusions(
        ["src/Mod/Good.cs", "tests/Mod.Tests/Ignored.cs"],
        tmp,
      );
      assert.equal(good.Passed, true);
      assert.equal(good.Violations.length, 0);

      const bad = evaluateAbusiveCoverageExclusions(
        ["src/Mod/BadNoJustification.cs", "src/Mod/BadClassLevel.cs"],
        tmp,
      );
      assert.equal(bad.Passed, false);
      assert.equal(bad.Violations.length, 2);
      assert.ok(bad.Violations.some((v) => v.includes("Justification")));
      assert.ok(bad.Violations.some((v) => v.includes("entire type")));
    } finally {
      fs.rmSync(tmp, { force: true, recursive: true });
    }
  });

  it("isNonExecutableCSharpFile treats empty Attribute marker classes as non-executable but rejects attributes with members", () => {
    const emptyAttr = `
using System;
namespace Zolantris.ModUtils
{
  [AttributeUsage(AttributeTargets.Field)]
  public sealed class SkipValidationAttribute : Attribute
  {
  }
}`;
    const attrWithCtor = `
using System;
public sealed class TagAttribute : Attribute
{
  public string Name { get; }
  public TagAttribute(string name) { Name = name; }
}`;
    const attrWithField = `
using System;
public sealed class FlagAttribute : Attribute
{
  public bool Enabled;
}`;
    const attrWithProperty = `
using System;
public sealed class PropAttribute : Attribute
{
  public int Value { get; set; }
}`;
    const regularEmptyClass = `
public sealed class RegularEmptyClass
{
}`;

    assert.equal(isNonExecutableCSharpFile(emptyAttr), true);
    assert.equal(isNonExecutableCSharpFile(attrWithCtor), false);
    assert.equal(isNonExecutableCSharpFile(attrWithField), false);
    assert.equal(isNonExecutableCSharpFile(attrWithProperty), false);
    assert.equal(isNonExecutableCSharpFile(regularEmptyClass), false);
  });

  it("isNonExecutableCSharpFile treats const-only static classes as non-executable but rejects static readonly fields and members", () => {
    const constOnly = `
namespace ValheimVehicles.Shared.Constants
{
  public static class FabricationZdoVars
  {
    public const string BuildZoneOffset = "ValheimVehicles_Fab_BuildZoneOffset";
    public const string Tricky = "a;b => c (d)";
  }
}`;
    const withStaticReadonly = `
public static class HashVars
{
  public const string Key = "foo";
  public static readonly int KeyHash = Key.GetStableHashCode();
}`;
    const withMethod = `
public static class HelperVars
{
  public const string Key = "foo";
  public static int Get() => 1;
}`;
    const withProperty = `
public static class PropVars
{
  public const string Key = "foo";
  public static string Value { get { return Key; } }
}`;
    assert.equal(isNonExecutableCSharpFile(constOnly), true);
    assert.equal(isNonExecutableCSharpFile(withStaticReadonly), false);
    assert.equal(isNonExecutableCSharpFile(withMethod), false);
    assert.equal(isNonExecutableCSharpFile(withProperty), false);
  });

  it("main() auto-detects origin/main on feature branches even when working tree is clean, and respects --uncommitted-only", () => {
    const root = fs.mkdtempSync(path.join(os.tmpdir(), "valheim-autobase-"));
    const projDir = path.join(root, "tests", "Sample.Tests");
    const srcFile = path.join(root, "src", "Shared", "BranchFile.cs");
    fs.mkdirSync(projDir, { recursive: true });
    fs.mkdirSync(path.dirname(srcFile), { recursive: true });
    fs.writeFileSync(path.join(projDir, "Sample.Tests.csproj"), "<Project />", "utf8");
    fs.writeFileSync(srcFile, "public class BranchFile { public int X() => 1; }\n", "utf8");
    fs.writeFileSync(
      path.join(root, "tests", "test-coverage.json"),
      JSON.stringify({
        enforceChangedFilesMin: true,
        enforceGlobalMin: false,
        excludePatterns: [],
        includePatterns: ["src/**/*.cs"],
        minLineCoverage: 90,
        targetLineCoverage: 95,
      }),
      "utf8",
    );

    const output: string[] = [];
    const stdoutSpy = vi
      .spyOn(process.stdout, "write")
      .mockImplementation((chunk) => {
        output.push(String(chunk));
        return true;
      });

    const mockGitAndDotnet = () => {
      spawnSyncMock.mockImplementation((cmd, args) => {
        if (cmd === "dotnet" && args[0] === "--version") return { status: 0 };
        if (cmd === "dotnet" && args[0] === "build") return { status: 0 };
        if (cmd === "dotnet" && args[0] === "test") {
          const resIdx = args.indexOf("--results-directory");
          const resDir = args[resIdx + 1];
          const xml = `<coverage><sources><source>${root}</source></sources><packages><package><classes><class filename="src/Shared/BranchFile.cs"><lines><line number="1" hits="1"/><line number="2" hits="0"/></lines></class></classes></package></packages></coverage>`;
          fs.writeFileSync(path.join(resDir, "coverage.cobertura.xml"), xml, "utf8");
          return { status: 0 };
        }
        if (cmd === "git") {
          if (args.includes("--abbrev-ref")) return { status: 0, stdout: "feat/branch\n" };
          if (args.includes("origin/main")) return { status: 0, stdout: "0123456789abcdef0123456789abcdef01234567\n" };
          if (args.includes("origin/main...HEAD")) return { status: 0, stdout: "src/Shared/BranchFile.cs\n" };
          return { status: 0, stdout: "" };
        }
        return { status: 0, stdout: "" };
      });
    };

    try {
      // 1. Default run on feature branch auto-detects origin/main and catches 50% committed file!
      mockGitAndDotnet();
      assert.throws(() => main([], root), /Changed-file coverage gate failed/);
      assert.ok(output.join("").includes("auto diff vs origin/main + local changes"));

      // 2. --uncommitted-only skips origin/main and passes when working tree is clean
      output.length = 0;
      mockGitAndDotnet();
      main(["--uncommitted-only"], root);
      assert.ok(output.join("").includes("Changed-File Coverage Gate (local git changes)"));
      assert.ok(output.join("").includes("Changed-file coverage gate passed."));
    } finally {
      stdoutSpy.mockRestore();
      fs.rmSync(root, { force: true, recursive: true });
    }
  });
});

describe("Unity C# 9.0 compatibility policy (src/ValheimRAFT.Unity/**)", () => {
  beforeEach(() => {
    spawnSyncMock.mockReset();
  });

  it("isUnityCSharpSourcePath targets Unity, ModUtils, and Eldritch.Core .cs files while excluding caches and non-Unity mods", () => {
    assert.equal(
      isUnityCSharpSourcePath(
        "src/ValheimRAFT.Unity/Assets/ValheimVehicles/SharedScripts/Foo.cs",
      ),
      true,
    );
    assert.equal(
      isUnityCSharpSourcePath(
        "src\\ValheimRAFT.Unity\\Assets\\Editor\\Tool.cs",
      ),
      true,
    );
    assert.equal(
      isUnityCSharpSourcePath("src/ModUtils/Zolantris.ModUtils/Helper.cs"),
      true,
    );
    assert.equal(
      isUnityCSharpSourcePath("src/Eldritch.Core/AI/Drone.cs"),
      true,
    );

    assert.equal(
      isUnityCSharpSourcePath("src/ValheimRAFT.Unity/Library/PackageCache/Foo.cs"),
      false,
    );
    assert.equal(
      isUnityCSharpSourcePath("src/ValheimRAFT.Unity/Temp/Generated.cs"),
      false,
    );
    assert.equal(
      isUnityCSharpSourcePath("src/ModUtils/obj/Debug/Auto.cs"),
      false,
    );
    assert.equal(
      isUnityCSharpSourcePath("src/Eldritch.Core/Generated/BuildInfo.g.cs"),
      false,
    );
    assert.equal(
      isUnityCSharpSourcePath("src/ValheimRAFT.Unity/Assets/Prefab.prefab"),
      false,
    );
    assert.equal(
      isUnityCSharpSourcePath("src/VehicleCore/VehicleCorePlugin.cs"),
      false,
    );
    assert.equal(
      isUnityCSharpSourcePath("tests/ValheimVehicles.Tests/FooTests.cs"),
      false,
    );
  });

  it("findUnityCSharp9Violations rejects file-scoped namespaces and C# 10+ syntax while allowing valid C# 9.0", () => {
    const validCs9 = `\uFEFFusing System;
// namespace Fake.InLineComment;
/* namespace Fake.InBlockComment;
   """not raw in comment""" */
namespace ValheimVehicles.SharedScripts.Demo
{
  public class ValidComponent
  {
    private const string CommentLike = "namespace Fake.InString;";
    private const string VerbatimLike = @"namespace Fake.InVerbatim; ""quoted""";
    private const string EscapedVerbatimQuote = @"""";
    private readonly int[] _items = Array.Empty<int>();
    public bool Check(bool required) => required && _items.Length == 0;
  }
}
`;
    assert.deepEqual(
      findUnityCSharp9Violations(
        validCs9,
        "src/ValheimRAFT.Unity/Assets/ValheimVehicles/SharedScripts/ValidComponent.cs",
      ),
      [],
    );

    const fileScopedCs10 = `\uFEFFusing UnityEngine;

namespace ValheimVehicles.SharedScripts.Bad;

public class BadComponent : MonoBehaviour
{
}
`;
    const nsViolations = findUnityCSharp9Violations(
      fileScopedCs10,
      "src/ValheimRAFT.Unity/Assets/ValheimVehicles/SharedScripts/BadComponent.cs",
    );
    assert.equal(nsViolations.length, 1);
    assert.ok(nsViolations[0].includes(":3 -> File-scoped namespace"));

    const modernFeatures = `global using System;
namespace Demo.Modern
{
  public readonly record struct Point(int X, int Y);
  file class Helper {}
  public class Holder
  {
    public required string Name { get; set; }
    public string Text => """raw text""";
    public int[] Empty() => [];
  }
}
`;
    const modernViolations = findUnityCSharp9Violations(
      modernFeatures,
      "src/ValheimRAFT.Unity/Assets/Modern.cs",
    );
    assert.ok(modernViolations.some((v) => v.includes("global using")));
    assert.ok(modernViolations.some((v) => v.includes("record struct")));
    assert.ok(modernViolations.some((v) => v.includes("'file'-scoped")));
    assert.ok(modernViolations.some((v) => v.includes("'required' member")));
    assert.ok(modernViolations.some((v) => v.includes("Raw string literal")));
    assert.ok(modernViolations.some((v) => v.includes("Collection expression")));
  });

  it("evaluateUnityCSharpCompatibility rejects bad changed Unity files and ignores non-Unity C# 12 files", () => {
    const tmp = fs.mkdtempSync(path.join(os.tmpdir(), "valheim-unity-cs9-"));
    try {
      fs.mkdirSync(
        path.join(tmp, "src", "ValheimRAFT.Unity", "Assets", "ValheimVehicles", "SharedScripts"),
        { recursive: true },
      );
      fs.mkdirSync(path.join(tmp, "src", "VehicleCore"), { recursive: true });

      fs.writeFileSync(
        path.join(
          tmp,
          "src",
          "ValheimRAFT.Unity",
          "Assets",
          "ValheimVehicles",
          "SharedScripts",
          "Good.cs",
        ),
        "namespace ValheimVehicles.SharedScripts\n{\n  public class Good {}\n}\n",
        "utf8",
      );
      fs.writeFileSync(
        path.join(
          tmp,
          "src",
          "ValheimRAFT.Unity",
          "Assets",
          "ValheimVehicles",
          "SharedScripts",
          "Bad.cs",
        ),
        "namespace ValheimVehicles.SharedScripts;\npublic class Bad {}\n",
        "utf8",
      );
      fs.writeFileSync(
        path.join(tmp, "src", "VehicleCore", "AllowedCs12.cs"),
        "namespace VehicleCore;\npublic class AllowedCs12 {}\n",
        "utf8",
      );

      const good = evaluateUnityCSharpCompatibility(
        [
          "src/ValheimRAFT.Unity/Assets/ValheimVehicles/SharedScripts/Good.cs",
          "src/VehicleCore/AllowedCs12.cs",
        ],
        tmp,
      );
      assert.equal(good.Passed, true);
      assert.equal(good.Violations.length, 0);

      const bad = evaluateUnityCSharpCompatibility(
        [
          "src/ValheimRAFT.Unity/Assets/ValheimVehicles/SharedScripts/Bad.cs",
          "src/VehicleCore/AllowedCs12.cs",
        ],
        tmp,
      );
      assert.equal(bad.Passed, false);
      assert.equal(bad.Violations.length, 1);
      assert.ok(bad.Violations[0].includes("Bad.cs:1"));
    } finally {
      fs.rmSync(tmp, { force: true, recursive: true });
    }
  });

  it("main() fails the changed-file gate when a changed Unity file uses a file-scoped namespace even at 100% coverage", () => {
    const root = fs.mkdtempSync(path.join(os.tmpdir(), "valheim-unity-gate-"));
    const projDir = path.join(root, "tests", "Sample.Tests");
    const unityFile = path.join(
      root,
      "src",
      "ValheimRAFT.Unity",
      "Assets",
      "ValheimVehicles",
      "SharedScripts",
      "BadNamespace.cs",
    );
    fs.mkdirSync(projDir, { recursive: true });
    fs.mkdirSync(path.dirname(unityFile), { recursive: true });
    fs.writeFileSync(path.join(projDir, "Sample.Tests.csproj"), "<Project />", "utf8");
    fs.writeFileSync(
      unityFile,
      "namespace ValheimVehicles.SharedScripts;\npublic class BadNamespace { public int X() => 1; }\n",
      "utf8",
    );
    fs.writeFileSync(
      path.join(root, "tests", "test-coverage.json"),
      JSON.stringify({
        enforceChangedFilesMin: true,
        enforceGlobalMin: false,
        excludePatterns: [],
        includePatterns: ["src/**/*.cs"],
        minLineCoverage: 90,
        targetLineCoverage: 95,
      }),
      "utf8",
    );

    const output: string[] = [];
    const stdoutSpy = vi
      .spyOn(process.stdout, "write")
      .mockImplementation((chunk) => {
        output.push(String(chunk));
        return true;
      });

    try {
      spawnSyncMock.mockImplementation((cmd, args) => {
        if (cmd === "dotnet" && args[0] === "--version") return { status: 0 };
        if (cmd === "dotnet" && args[0] === "build") return { status: 0 };
        if (cmd === "dotnet" && args[0] === "test") {
          const resIdx = args.indexOf("--results-directory");
          const resDir = args[resIdx + 1];
          const xml = `<coverage><sources><source>${root}</source></sources><packages><package><classes><class filename="src/ValheimRAFT.Unity/Assets/ValheimVehicles/SharedScripts/BadNamespace.cs"><lines><line number="2" hits="1"/></lines></class></classes></package></packages></coverage>`;
          fs.writeFileSync(
            path.join(resDir, "coverage.cobertura.xml"),
            xml,
            "utf8",
          );
          return { status: 0 };
        }
        if (cmd === "git") {
          if (args.includes("HEAD")) {
            return {
              status: 0,
              stdout:
                "src/ValheimRAFT.Unity/Assets/ValheimVehicles/SharedScripts/BadNamespace.cs\n",
            };
          }
          return { status: 0, stdout: "" };
        }
        return { status: 0, stdout: "" };
      });

      assert.throws(
        () => main(["--uncommitted-only"], root),
        /Unity C# 9\.0 compatibility policy failed/,
      );
      const text = output.join("");
      assert.ok(text.includes("[Unity C# 9.0 Policy Violation]"));
      assert.ok(text.includes("File-scoped namespace"));
    } finally {
      stdoutSpy.mockRestore();
      fs.rmSync(root, { force: true, recursive: true });
    }
  });

  it("all existing repo Unity C# files under src/ValheimRAFT.Unity/Assets, src/ModUtils, and src/Eldritch.Core pass C# 9.0 checks", () => {
    const roots = [
      path.join(repoRoot, "src", "ValheimRAFT.Unity", "Assets"),
      path.join(repoRoot, "src", "ModUtils"),
      path.join(repoRoot, "src", "Eldritch.Core"),
    ];
    const relFiles: string[] = [];
    const walk = (dir: string) => {
      if (!fs.existsSync(dir)) return;
      for (const entry of fs.readdirSync(dir, { withFileTypes: true })) {
        const full = path.join(dir, entry.name);
        if (entry.isDirectory()) {
          if (/^(obj|bin|Library|Temp|Logs|Generated)$/i.test(entry.name)) {
            continue;
          }
          walk(full);
        } else if (entry.isFile() && entry.name.toLowerCase().endsWith(".cs")) {
          relFiles.push(convertToRepoRelativePath(full, repoRoot));
        }
      }
    };
    for (const r of roots) walk(r);

    assert.ok(relFiles.length > 0, "Expected Unity C# files in repository.");
    const res = evaluateUnityCSharpCompatibility(relFiles, repoRoot);
    assert.deepEqual(res.Violations, []);
    assert.equal(res.Passed, true);
  });
});

describe("Test runner speed, caching, StubGen, and vstest helpers", () => {
  beforeEach(() => {
    spawnSyncMock.mockReset();
  });

  it("parses --no-cache and --force flags", () => {
    assert.equal(parseArgs([]).noCache, false);
    assert.equal(parseArgs(["--no-cache"]).noCache, true);
    assert.equal(parseArgs(["-NoCache"]).noCache, true);
    assert.equal(parseArgs(["--force"]).noCache, true);
    assert.equal(parseArgs(["-Force"]).noCache, true);
  });

  it("collectProjectStubbedUnityAssemblies extracts and sorts unique items", () => {
    const dir = fs.mkdtempSync(path.join(os.tmpdir(), "stub-items-"));
    try {
      const csproj = path.join(dir, "Sample.Tests.csproj");
      fs.writeFileSync(
        csproj,
        `<Project>
  <ItemGroup>
    <StubbedUnityAssembly Include="UnityEngine.PhysicsModule.dll" />
    <StubbedUnityAssembly Include="UnityEngine.CoreModule.dll" />
    <StubbedUnityAssembly Include="UnityEngine.CoreModule.dll" />
  </ItemGroup>
</Project>`,
        "utf8",
      );
      assert.deepEqual(collectProjectStubbedUnityAssemblies(csproj), [
        "UnityEngine.CoreModule.dll",
        "UnityEngine.PhysicsModule.dll",
      ]);
      assert.deepEqual(
        collectProjectStubbedUnityAssemblies(path.join(dir, "missing.csproj")),
        [],
      );
    } finally {
      fs.rmSync(dir, { force: true, recursive: true });
    }
  });

  it("canSkipRestore returns true only when project.assets.json is present and up to date across transitive references", () => {
    const dir = fs.mkdtempSync(path.join(os.tmpdir(), "skip-restore-"));
    try {
      const refDir = path.join(dir, "ref");
      const refCsproj = path.join(refDir, "Ref.csproj");
      const refObjDir = path.join(refDir, "obj");
      const refAssets = path.join(refObjDir, "project.assets.json");
      const csproj = path.join(dir, "A.csproj");
      const objDir = path.join(dir, "obj");
      const assets = path.join(objDir, "project.assets.json");

      fs.mkdirSync(refDir, { recursive: true });
      fs.writeFileSync(refCsproj, "<Project />", "utf8");
      fs.writeFileSync(
        csproj,
        '<Project><ItemGroup><ProjectReference Include="ref\\Ref.csproj" /></ItemGroup></Project>',
        "utf8",
      );
      assert.equal(canSkipRestore([]), false);
      assert.equal(canSkipRestore([csproj]), false);

      fs.mkdirSync(objDir, { recursive: true });
      fs.writeFileSync(assets, "{}", "utf8");
      const past = new Date(Date.now() - 10_000);
      const now = new Date();
      fs.utimesSync(csproj, past, past);
      fs.utimesSync(assets, now, now);
      // Missing transitive project.assets.json invalidates skip-restore
      assert.equal(canSkipRestore([csproj]), false);

      fs.mkdirSync(refObjDir, { recursive: true });
      fs.writeFileSync(refAssets, "{}", "utf8");
      fs.utimesSync(refCsproj, past, past);
      fs.utimesSync(refAssets, now, now);
      assert.equal(canSkipRestore([csproj]), true);

      // Stale transitive project.assets.json invalidates skip-restore
      fs.utimesSync(refAssets, past, past);
      fs.utimesSync(refCsproj, now, now);
      assert.equal(canSkipRestore([csproj]), false);

      // Restore transitive freshness, then verify newer root csproj invalidates skip-restore
      fs.utimesSync(refCsproj, past, past);
      fs.utimesSync(refAssets, now, now);
      fs.utimesSync(assets, past, past);
      fs.utimesSync(csproj, now, now);
      assert.equal(canSkipRestore([csproj]), false);
    } finally {
      fs.rmSync(dir, { force: true, recursive: true });
    }
  });

  it("computeShardCount avoids sharding tiny projects and scales on high-core machines", () => {
    assert.equal(computeShardCount({ cpuCount: 32, testClassCount: 1 }), 1);
    assert.equal(computeShardCount({ cpuCount: 32, testClassCount: 9 }), 1);
    assert.equal(computeShardCount({ cpuCount: 1, testClassCount: 40 }), 1);
    assert.equal(computeShardCount({ cpuCount: 32, testClassCount: 12 }), 4);
    assert.equal(computeShardCount({ cpuCount: 32, testClassCount: 60 }), 16);
    assert.equal(computeShardCount({ cpuCount: 8, testClassCount: 60 }), 8);
  });

  it("buildTestInvocationArgs uses dotnet vstest when shadow dll exists and falls back to dotnet test otherwise", () => {
    const dir = fs.mkdtempSync(path.join(os.tmpdir(), "vstest-args-"));
    try {
      const dllPath = path.join(dir, "MyMod.Tests.dll");
      const runsettings = path.join(dir, "coverlet.runsettings");
      fs.writeFileSync(runsettings, "<RunSettings />", "utf8");

      // Without built DLL -> falls back to dotnet test
      const fallback = buildTestInvocationArgs({
        config: "Debug",
        filter: "FullyQualifiedName~Foo",
        managedProp: "libs",
        projBase: "MyMod.Tests",
        projFull: path.join(dir, "MyMod.Tests.csproj"),
        resultsDir: path.join(dir, "res"),
        runsettings,
        shadowBinDir: dir,
        slnDirProp: `${dir}/`,
        useShadowBin: true,
      });
      assert.equal(fallback.mode, "test");
      assert.equal(fallback.args[0], "test");
      assert.ok(fallback.args.includes("--filter"));

      // With built DLL + --no-coverage -> uses dotnet vstest directly (no MSBuild evaluation)
      fs.writeFileSync(dllPath, "dll", "utf8");
      const vstest = buildTestInvocationArgs({
        config: "Debug",
        filter: "FullyQualifiedName~Foo",
        isCi: true,
        managedProp: "libs",
        noCoverage: true,
        projBase: "MyMod.Tests",
        projFull: path.join(dir, "MyMod.Tests.csproj"),
        resultsDir: path.join(dir, "res"),
        runsettings,
        shadowBinDir: dir,
        slnDirProp: `${dir}/`,
        useShadowBin: true,
      });
      assert.equal(vstest.mode, "vstest");
      assert.equal(vstest.args[0], "vstest");
      assert.equal(vstest.args[1], dllPath);
      assert.ok(vstest.args.includes(`--TestAdapterPath:${dir}`));
      assert.ok(vstest.args.includes("--TestCaseFilter:FullyQualifiedName~Foo"));
      assert.ok(vstest.args.includes("--logger:console;verbosity=normal"));
    } finally {
      fs.rmSync(dir, { force: true, recursive: true });
    }
  });

  it("buildProjectsInParallel restores via temp sln on cold checkout and builds via BuildInParallel traversal file", () => {
    const dir = fs.mkdtempSync(path.join(os.tmpdir(), "batch-build-"));
    try {
      const p1 = path.join(dir, "A.Tests.csproj");
      const p2 = path.join(dir, "B.Tests.csproj");
      fs.writeFileSync(p1, "<Project />", "utf8");
      fs.writeFileSync(p2, "<Project />", "utf8");

      let capturedSln = "";
      let capturedXml = "";
      spawnSyncMock.mockImplementation((_cmd, args) => {
        if (args[0] === "restore" && args[1].endsWith(".sln")) {
          capturedSln = fs.readFileSync(args[1], "utf8");
        }
        if (args[0] === "build" && args[1].endsWith(".proj")) {
          capturedXml = fs.readFileSync(args[1], "utf8");
        }
        return { status: 0 };
      });

      buildProjectsInParallel({
        config: "Debug",
        dotnetExe: "dotnet",
        managedProp: "libs",
        projPaths: [p1, p2],
        slnDirProp: `${dir}/`,
        stubbedUnityCacheDir: path.join(dir, "stub-cache"),
        traversalDir: dir,
      });

      assert.equal(spawnSyncMock.mock.calls.length, 2);
      const restoreArgs = spawnSyncMock.mock.calls[0][1];
      assert.equal(restoreArgs[0], "restore");
      assert.ok(restoreArgs[1].endsWith(".sln"));
      assert.ok(capturedSln.includes(path.resolve(p1)));
      assert.ok(capturedSln.includes(path.resolve(p2)));
      assert.equal(fs.existsSync(restoreArgs[1]), false);

      const buildArgs = spawnSyncMock.mock.calls[1][1];
      assert.equal(buildArgs[0], "build");
      assert.ok(buildArgs.includes("-m"));
      assert.ok(buildArgs.includes("--no-restore"));
      assert.ok(
        buildArgs.some((a: string) => a.startsWith("-p:StubbedUnityCacheDir=")),
      );
      assert.ok(capturedXml.includes('BuildInParallel="true"'));
      assert.ok(capturedXml.includes(p1));
      assert.ok(capturedXml.includes(p2));
      // Traversal file should be cleaned up
      assert.equal(fs.existsSync(buildArgs[1]), false);

      // Warm checkout (noRestore: true) skips dotnet restore and still passes --no-restore
      spawnSyncMock.mockReset();
      spawnSyncMock.mockReturnValue({ status: 0 });
      buildProjectsInParallel({
        config: "Debug",
        dotnetExe: "dotnet",
        managedProp: "libs",
        noRestore: true,
        projPaths: [p1, p2],
        slnDirProp: `${dir}/`,
        stubbedUnityCacheDir: path.join(dir, "stub-cache"),
        traversalDir: dir,
      });
      assert.equal(spawnSyncMock.mock.calls.length, 1);
      const warmArgs = spawnSyncMock.mock.calls[0][1];
      assert.equal(warmArgs[0], "build");
      assert.ok(warmArgs.includes("--no-restore"));
      assert.equal(fs.existsSync(warmArgs[1]), false);
    } finally {
      fs.rmSync(dir, { force: true, recursive: true });
    }
  });

  it("computeProjectCacheKey responds to dependency changes and ignores bin/obj", () => {
    const root = fs.mkdtempSync(path.join(os.tmpdir(), "cache-key-"));
    try {
      const libDir = path.join(root, "src", "MyLib");
      const testDir = path.join(root, "tests", "MyLib.Tests");
      const libsDir = path.join(root, "libs");
      fs.mkdirSync(libDir, { recursive: true });
      fs.mkdirSync(path.join(libDir, "obj"), { recursive: true });
      fs.mkdirSync(testDir, { recursive: true });
      fs.mkdirSync(libsDir, { recursive: true });

      const libCsproj = path.join(libDir, "MyLib.csproj");
      const libCs = path.join(libDir, "Foo.cs");
      const testCsproj = path.join(testDir, "MyLib.Tests.csproj");
      const testCs = path.join(testDir, "FooTests.cs");
      fs.writeFileSync(libCsproj, "<Project />", "utf8");
      fs.writeFileSync(libCs, "class Foo { int X = 1; }", "utf8");
      fs.writeFileSync(
        testCsproj,
        '<Project><ItemGroup><ProjectReference Include="..\\..\\src\\MyLib\\MyLib.csproj" /></ItemGroup></Project>',
        "utf8",
      );
      fs.writeFileSync(testCs, "class FooTests {}", "utf8");
      fs.writeFileSync(path.join(libsDir, "UnityEngine.CoreModule.dll"), "v1", "utf8");

      const baseKey = computeProjectCacheKey({
        config: "Debug",
        managedDataPath: libsDir,
        projFull: testCsproj,
        repoRoot: root,
      });

      // obj/ changes do NOT invalidate cache key
      fs.writeFileSync(path.join(libDir, "obj", "temp.cs"), "// noise", "utf8");
      const afterObjKey = computeProjectCacheKey({
        config: "Debug",
        managedDataPath: libsDir,
        projFull: testCsproj,
        repoRoot: root,
      });
      assert.equal(afterObjKey, baseKey);

      // Transitive dependency source change DOES invalidate cache key
      fs.writeFileSync(libCs, "class Foo { int X = 2; }", "utf8");
      const afterLibKey = computeProjectCacheKey({
        config: "Debug",
        managedDataPath: libsDir,
        projFull: testCsproj,
        repoRoot: root,
      });
      assert.notEqual(afterLibKey, baseKey);

      // Configuration change DOES invalidate cache key
      const releaseKey = computeProjectCacheKey({
        config: "Release",
        managedDataPath: libsDir,
        projFull: testCsproj,
        repoRoot: root,
      });
      assert.notEqual(releaseKey, afterLibKey);
    } finally {
      fs.rmSync(root, { force: true, recursive: true });
    }
  });

  it("readTestCacheEntry and writeTestCacheEntry round-trip coverage XML safely", () => {
    const dir = fs.mkdtempSync(path.join(os.tmpdir(), "test-cache-rw-"));
    try {
      const cacheDir = path.join(dir, "cache");
      const srcXml = path.join(dir, "coverage.cobertura.xml");
      fs.writeFileSync(srcXml, "<coverage />", "utf8");

      assert.equal(
        readTestCacheEntry(cacheDir, "Demo.Tests", "Debug", "abc").hit,
        false,
      );

      writeTestCacheEntry(cacheDir, "Demo.Tests", "Debug", "abc", {
        coverageXmlPaths: [srcXml],
      });

      const hit = readTestCacheEntry(cacheDir, "Demo.Tests", "Debug", "abc", {
        requireCoverage: true,
      });
      assert.equal(hit.hit, true);
      assert.equal(hit.coverageFiles.length, 1);
      assert.equal(fs.readFileSync(hit.coverageFiles[0], "utf8"), "<coverage />");

      assert.equal(
        readTestCacheEntry(cacheDir, "Demo.Tests", "Debug", "different").hit,
        false,
      );
    } finally {
      fs.rmSync(dir, { force: true, recursive: true });
    }
  });

  it("warmStubbedUnityCache reuses fresh cached DLLs without re-running StubGen", () => {
    const root = fs.mkdtempSync(path.join(os.tmpdir(), "stub-cache-"));
    try {
      const stubProjDir = path.join(root, "src", "NUnity.StubGen");
      const stubBinDir = path.join(stubProjDir, "bin", "Debug", "net8.0");
      const libsDir = path.join(root, "libs");
      const cacheDir = path.join(root, "tests", ".cache", "stubbed-unity", "Debug");
      fs.mkdirSync(stubBinDir, { recursive: true });
      fs.mkdirSync(libsDir, { recursive: true });
      fs.writeFileSync(path.join(stubProjDir, "NUnity.StubGen.csproj"), "<Project />", "utf8");
      fs.writeFileSync(path.join(stubBinDir, "NUnity.StubGen.dll"), "exe", "utf8");
      fs.writeFileSync(path.join(stubBinDir, "NUnity.dll"), "lib", "utf8");
      fs.writeFileSync(path.join(libsDir, "UnityEngine.CoreModule.dll"), "unity", "utf8");

      spawnSyncMock.mockImplementation((_cmd, args) => {
        const outPath = args[2];
        fs.writeFileSync(outPath, "stubbed-unity", "utf8");
        return { status: 0 };
      });

      const first = warmStubbedUnityCache({
        cacheDir,
        config: "Debug",
        dotnetExe: "dotnet",
        managedDataPath: libsDir,
        repoRoot: root,
        stubDllNames: ["UnityEngine.CoreModule.dll"],
      });
      assert.deepEqual(first, { built: 1, skipped: 0, usedCache: true });
      assert.equal(spawnSyncMock.mock.calls.length, 1);

      const second = warmStubbedUnityCache({
        cacheDir,
        config: "Debug",
        dotnetExe: "dotnet",
        managedDataPath: libsDir,
        repoRoot: root,
        stubDllNames: ["UnityEngine.CoreModule.dll"],
      });
      assert.deepEqual(second, { built: 0, skipped: 1, usedCache: true });
      assert.equal(spawnSyncMock.mock.calls.length, 1);
    } finally {
      fs.rmSync(root, { force: true, recursive: true });
    }
  });
});

describe("Failure summary & report file helpers", () => {
  it("stripAnsi removes ANSI color codes", () => {
    assert.equal(stripAnsi("\x1b[31mFailed!\x1b[0m text"), "Failed! text");
    assert.equal(stripAnsi(""), "");
  });

  it("extractFailureOutput extracts multiple dotnet test failure blocks without passing noise", () => {
    const stdout = [
      "Test run for ValheimVehicles.Tests.dll (.NETCoreApp,Version=v8.0)",
      "Starting test execution, please wait...",
      "  \x1b[31mFailed\x1b[0m MyTests.AlphaTest [12 ms]",
      "  Error Message:",
      "   Expected: 1",
      "   But was:  2",
      "  Stack Trace:",
      "     at MyTests.AlphaTest() in Alpha.cs:line 10",
      "  Failed MyTests.BetaTest [4 ms]",
      "  Error Message:",
      "   NullReferenceException",
      "Failed!  - Failed:     2, Passed:   100, Skipped:     0, Total:   102, Duration: 1 s",
      "Results File: some.trx",
    ].join("\r\n");

    const extracted = extractFailureOutput(stdout, "");
    assert.ok(extracted.includes("Failed MyTests.AlphaTest [12 ms]"));
    assert.ok(extracted.includes("Expected: 1"));
    assert.ok(extracted.includes("Failed MyTests.BetaTest [4 ms]"));
    assert.ok(extracted.includes("NullReferenceException"));
    assert.ok(!extracted.includes("Starting test execution"));
    assert.ok(!extracted.includes("Results File:"));
    assert.ok(!extracted.includes("\x1b["));
  });

  it("extractFailureOutput falls back to stderr and stdout tail when no Failed blocks exist", () => {
    const extracted = extractFailureOutput(
      "line 1\nFatal crash in testhost",
      "Unhandled exception",
    );
    assert.ok(extracted.includes("Stderr:\nUnhandled exception"));
    assert.ok(extracted.includes("Fatal crash in testhost"));
  });

  it("extractFailureOutput returns placeholder when both streams are empty", () => {
    assert.equal(extractFailureOutput("", ""), "(No failure output captured)");
  });

  it("formatFailureReport formats all failed shards cleanly", () => {
    const report = formatFailureReport([
      {
        projBase: "ValheimVehicles.Tests [shard 5/16]",
        config: "Debug",
        code: 1,
        stdout: "  Failed FooTests.Bar [3 ms]\n  Error Message:\n   boom\nFailed! - Failed: 1",
        stderr: "",
      },
      {
        projBase: "VehicleTools.Tests",
        config: "Debug",
        code: 2,
        stdout: "",
        stderr: "Process exited unexpectedly",
      },
    ]);
    assert.ok(
      report.includes("=== Test Failures Summary (2 shard(s)/project(s)) ==="),
    );
    assert.ok(
      report.includes("--- ValheimVehicles.Tests [shard 5/16] (Debug, exit code 1) ---"),
    );
    assert.ok(report.includes("Failed FooTests.Bar [3 ms]"));
    assert.ok(report.includes("--- VehicleTools.Tests (Debug, exit code 2) ---"));
    assert.ok(report.includes("Process exited unexpectedly"));
    assert.equal(formatFailureReport([]), "");
  });

  it("writeFailuresReport creates parent dirs and clearFailuresReport removes stale file", () => {
    const tmp = fs.mkdtempSync(path.join(os.tmpdir(), "vv-failures-"));
    try {
      const reportPath = path.join(tmp, ".results", "last-failures.txt");
      writeFailuresReport(reportPath, "=== Test Failures Summary (1 shard(s)/project(s)) ===\n");
      assert.equal(fs.existsSync(reportPath), true);
      assert.ok(
        fs.readFileSync(reportPath, "utf8").includes("Test Failures Summary"),
      );
      clearFailuresReport(reportPath);
      assert.equal(fs.existsSync(reportPath), false);
      // Idempotent when already deleted
      clearFailuresReport(reportPath);
    } finally {
      fs.rmSync(tmp, { force: true, recursive: true });
    }
  });

  it("main keeps .NET Tier-0 QuickJIT enabled, disables PGO and promotion, and isolates TEMP/TMP/TMPDIR for single and sharded test tasks", () => {
    const root = fs.mkdtempSync(path.join(os.tmpdir(), "vv-env-isolate-"));
    try {
      const projDir = path.join(root, "tests", "Sample.Tests");
      fs.mkdirSync(projDir, { recursive: true });
      fs.writeFileSync(path.join(projDir, "Sample.Tests.csproj"), "<Project />", "utf8");
      fs.writeFileSync(
        path.join(root, "tests", "test-coverage.json"),
        JSON.stringify({
          enforceChangedFilesMin: false,
          enforceGlobalMin: false,
          excludePatterns: [],
          includePatterns: ["src/**/*.cs"],
          minLineCoverage: 90,
          targetLineCoverage: 95,
        }),
        "utf8",
      );

      let buildEnv: Record<string, string | undefined> | undefined;
      let singleEnv: Record<string, string | undefined> | undefined;
      let singleTempExistedDuringRun = false;
      spawnSyncMock.mockImplementation((cmd, args, options) => {
        if (cmd === "dotnet" && args[0] === "--version") return { status: 0 };
        if (cmd === "dotnet" && args[0] === "build") {
          buildEnv = options?.env;
          return { status: 0 };
        }
        if (cmd === "dotnet" && args[0] === "test") {
          singleEnv = options?.env;
          singleTempExistedDuringRun = Boolean(singleEnv?.TEMP && fs.existsSync(singleEnv.TEMP));
          return { status: 0 };
        }
        return { status: 0, stdout: "" };
      });

      main(["--no-coverage", "--no-cache"], root);
      assert.ok(buildEnv, "Expected dotnet build invocation env to be captured");
      assert.equal(buildEnv!.DOTNET_TieredCompilation, process.env.DOTNET_TieredCompilation);
      assert.equal(buildEnv!.DOTNET_TieredPGO, process.env.DOTNET_TieredPGO);
      assert.ok(singleEnv, "Expected dotnet test invocation env to be captured");
      assert.equal(singleEnv!.DOTNET_TieredCompilation, "1");
      assert.equal(singleEnv!.DOTNET_TC_QuickJit, "1");
      assert.equal(singleEnv!.DOTNET_TC_QuickJitForLoops, "1");
      assert.equal(singleEnv!.DOTNET_TC_CallCountThreshold, "2147483647");
      assert.equal(singleEnv!.DOTNET_TieredPGO, "0");
      assert.notEqual(singleEnv!.COMPlus_TieredCompilation, "0");
      assert.ok(singleEnv!.TEMP && singleEnv!.TEMP.endsWith(path.join("Sample.Tests", "tmp")));
      assert.equal(singleEnv!.TMP, singleEnv!.TEMP);
      assert.equal(singleEnv!.TMPDIR, singleEnv!.TEMP);
      assert.equal(singleTempExistedDuringRun, true);

      // Add enough test classes to trigger sharding (>= 10 classes => >= 2 shards)
      for (let i = 0; i < 12; i++) {
        fs.writeFileSync(
          path.join(projDir, `Shard${i}Tests.cs`),
          `[TestFixture] public class Shard${i}Tests { [Test] public void T() {} }`,
          "utf8",
        );
      }

      spawnSyncMock.mockReset();
      let parallelEnv: Record<string, string | undefined> | undefined;
      let runnerScriptSource = "";
      let shardTempDirsExistedDuringRun: boolean[] = [];
      spawnSyncMock.mockImplementation((cmd, args, options) => {
        if (cmd === "dotnet" && args[0] === "--version") return { status: 0 };
        if (cmd === "dotnet" && args[0] === "build") return { status: 0 };
        if (cmd === process.execPath && args[0] === "-e") {
          runnerScriptSource = String(args[1] ?? "");
          parallelEnv = options?.env;
          const parsedTasks = JSON.parse(String(parallelEnv?.VV_TEST_TASKS || "[]"));
          shardTempDirsExistedDuringRun = parsedTasks.map((t: { tempDir?: string }) =>
            Boolean(t.tempDir && fs.existsSync(t.tempDir)),
          );
          return { status: 0 };
        }
        return { status: 0, stdout: "" };
      });

      main(["--no-coverage", "--no-cache"], root);
      assert.ok(parallelEnv, "Expected parallel runner invocation env to be captured");
      assert.equal(parallelEnv!.DOTNET_TieredCompilation, "1");
      assert.equal(parallelEnv!.DOTNET_TC_QuickJit, "1");
      assert.equal(parallelEnv!.DOTNET_TC_QuickJitForLoops, "1");
      assert.equal(parallelEnv!.DOTNET_TC_CallCountThreshold, "2147483647");
      assert.equal(parallelEnv!.DOTNET_TieredPGO, "0");
      assert.notEqual(parallelEnv!.COMPlus_TieredCompilation, "0");
      assert.ok(runnerScriptSource.includes("task.tempDir"));
      assert.ok(runnerScriptSource.includes("TMPDIR: task.tempDir"));

      const tasks = JSON.parse(String(parallelEnv!.VV_TEST_TASKS || "[]"));
      assert.ok(tasks.length >= 2, `Expected >= 2 shards, got ${tasks.length}`);
      const tempDirs = tasks.map((t: { tempDir?: string }) => t.tempDir);
      assert.equal(new Set(tempDirs).size, tasks.length, "Each shard must get a distinct tempDir");
      assert.ok(
        shardTempDirsExistedDuringRun.every(Boolean),
        "Every shard tempDir must exist when spawned",
      );
    } finally {
      fs.rmSync(root, { force: true, recursive: true });
    }
  });
});
