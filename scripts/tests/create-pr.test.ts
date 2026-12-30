import assert from "node:assert/strict";
import fs from "node:fs";
import os from "node:os";
import path from "node:path";
import { afterEach, beforeEach, describe, it, vi } from "vitest";

const {
  analyzeCrossFileConnectionsMock,
  execFileSyncMock,
  getSummaryIgnorePathspecsMock,
  invokeBatchedDiffSummaryMock,
  invokePerFileDiffSummaryMock,
  invokeTieredChatMock,
  runPrResearchAgentMock,
  sortDiffByPriorityMock,
} = vi.hoisted(() => ({
  analyzeCrossFileConnectionsMock: vi.fn(async () => ({
    Connections: [],
    Error: "",
    FormattedContext: "",
    Model: "",
    Success: true,
    SystemImplications: [],
    Target: "",
    Tier: "",
  })),
  execFileSyncMock: vi.fn(),
  getSummaryIgnorePathspecsMock: vi.fn(() => [":!*.lock"]),
  invokeBatchedDiffSummaryMock: vi.fn(),
  invokePerFileDiffSummaryMock: vi.fn(),
  invokeTieredChatMock: vi.fn(),
  runPrResearchAgentMock: vi.fn(async () => ({
    findings: "Agent findings summary",
    stepsUsed: 2,
    toolCalls: ["list_map_modules"],
  })),
  sortDiffByPriorityMock: vi.fn((diff: string) => diff),
}));

vi.mock("node:child_process", () => ({
  execFileSync: execFileSyncMock,
}));

vi.mock("../pr-agent.ts", () => ({
  formatFileSummaryCacheAsMap: vi.fn(() => ""),
  runPrResearchAgent: runPrResearchAgentMock,
}));

vi.mock("../ai-ollama-tier.ts", () => ({
  analyzeCrossFileConnections: analyzeCrossFileConnectionsMock,
  getSummaryIgnorePathspecs: getSummaryIgnorePathspecsMock,
  invokeBatchedDiffSummary: invokeBatchedDiffSummaryMock,
  invokePerFileDiffSummary: invokePerFileDiffSummaryMock,
  invokeTieredChat: invokeTieredChatMock,
  sortDiffByPriority: sortDiffByPriorityMock,
}));

import {
  buildCherryPickBranchName,
  buildPrRunArtifactPaths,
  buildSquashBackupBranchName,
  detectUnreleasedMajorVersion,
  filterSpeculativeRisks,
  formatBulletLines,
  formatPrDescriptionMarkdown,
  formatRiskLevelBadge,
  formatRisksMarkdown,
  formatSquashCommitMessage,
  getDefaultPrTitle,
  isDirtySquashAllowed,
  loadPrRuntimeConfig,
  main,
  parsePrCliArgs,
  parseSavedPrSummaryMarkdown,
  replaceMarkerOrHeadingSection,
  resolveCommitSpecs,
  resolvePrRuntimeConfigPath,
  resolvePrTitle,
  sanitizePrRunSlug,
  showUsage,
  updatePrBodySections,
} from "../create-pr.ts";

describe("create-pr.ts CLI and formatting helpers", () => {
  const originalEnvModel = process.env.PR_AI_MODEL;

  afterEach(() => {
    if (originalEnvModel === undefined) {
      delete process.env.PR_AI_MODEL;
    } else {
      process.env.PR_AI_MODEL = originalEnvModel;
    }
    vi.restoreAllMocks();
  });

  it("prints usage text via showUsage()", () => {
    const stdoutSpy = vi
      .spyOn(process.stdout, "write")
      .mockImplementation(() => true);
    showUsage();
    assert.equal(stdoutSpy.mock.calls.length, 1);
    assert.match(String(stdoutSpy.mock.calls[0][0]), /Usage:/);
    assert.match(String(stdoutSpy.mock.calls[0][0]), /--commits-from/);
  });

  it("parses all CLI flags and PowerShell aliases", () => {
    process.env.PR_AI_MODEL = "env-model";
    const opts = parsePrCliArgs([
      "",
      "   ",
      "--base",
      "develop",
      "-Target",
      "feat/my-branch",
      "-u",
      "--model",
      "qwen2.5",
      "--title",
      "Custom PR Title",
      "--draft",
      "--auto-merge",
      "--squash",
      "--skip-summary",
      "--dry-run",
      "-v",
      "--use-map",
      "--save-map",
      "out/map.txt",
      "--map-file",
      "in/map.txt",
      "--commits-only",
      "--commits-from",
      "backup/pre-squash",
      "-h",
    ]);
    assert.equal(opts.base, "develop");
    assert.equal(opts.target, "feat/my-branch");
    assert.equal(opts.update, true);
    assert.equal(opts.model, "qwen2.5");
    assert.equal(opts.title, "Custom PR Title");
    assert.equal(opts.draft, true);
    assert.equal(opts.autoMerge, true);
    assert.equal(opts.squash, true);
    assert.equal(opts.skipSummary, true);
    assert.equal(opts.dryRun, true);
    assert.equal(opts.verbose, true);
    assert.equal(opts.saveMap, "out/map.txt");
    assert.equal(opts.mapFile, "in/map.txt");
    assert.equal(opts.commitsOnly, true);
    assert.equal(opts.commitsFrom, "backup/pre-squash");
    assert.equal(opts.help, true);
  });

  it("throws on missing flag values and unknown arguments", () => {
    const valueFlags = [
      "--save-map",
      "--map-file",
      "--commits-from",
      "--base",
      "--target",
      "--model",
      "--title",
    ];
    for (const flag of valueFlags) {
      assert.throws(() => parsePrCliArgs([flag]), /Missing value for/);
    }
    assert.throws(() => parsePrCliArgs(["--unknown-flag"]), /Unknown argument/);
  });

  it("formats risk level badges and risks markdown table", () => {
    assert.equal(formatRiskLevelBadge("HIGH"), "🔴 High");
    assert.equal(formatRiskLevelBadge("Medium"), "🟡 Medium");
    assert.equal(formatRiskLevelBadge("low"), "🟢 Low");
    assert.equal(formatRiskLevelBadge(undefined), "🟢 Low");

    assert.equal(formatRisksMarkdown(undefined), "No risks identified.");
    assert.equal(formatRisksMarkdown([]), "No risks identified.");
    assert.equal(
      formatRisksMarkdown([{ description: "   ", level: "High" }]),
      "No risks identified.",
    );

    const table = formatRisksMarkdown([
      {
        description: "Pipe | and\nnewline",
        level: "High",
        type: "",
      },
      {
        description: "Minor perf impact",
        level: "Low",
        type: "Performance",
      },
    ]);
    assert.match(table, /\| Pipe \\\| and newline \| General \| 🔴 High \|/);
    assert.match(table, /\| Minor perf impact \| Performance \| 🟢 Low \|/);
  });

  it("filters speculative hypothetical risks while preserving concrete risks", () => {
    const filtered = filterSpeculativeRisks([
      {
        description:
          "Player_Patch now calls VehicleDockClampComponent.TryRedirectActiveHaulHover; a missing or renamed method throws MissingMethodException through Harmony and can break all player interaction.",
        level: "Medium",
        type: "runtime",
      },
      {
        description:
          "Client-side ValidateStationDockLocally/ValidateVehicleTetherLocally duplicate controller validation; divergence causes false rejections or RPCs silently dropped by the server.",
        level: "Medium",
        type: "networking",
      },
      {
        description:
          "Edge-climb surface snapping, step-up probes and anti-stuck escape alter physics resolution; mismatched thresholds between sampler, component and patches can trap or clip vehicles.",
        level: "Medium",
        type: "physics",
      },
      {
        description:
          "MaxDockDistanceMeters relies on a new ZDO key; a key/field mismatch silently resets per-station dock limits to default on every world load.",
        level: "Medium",
        type: "persistence",
      },
      {
        description:
          "If they fall out of sync, rope visuals break unexpectedly.",
        level: "Low",
        type: "visual",
      },
      {
        description: "May cause issues if not thoroughly tested.",
        level: "Low",
        type: "general",
      },
      {
        description:
          "Legacy 'VehicleHaulHandle' prefabs and components are deleted; external mods referencing them directly will fail to resolve.",
        level: "Low",
        type: "compatibility",
      },
      {
        description:
          "ZDO key ValheimVehicles_Foo was renamed to ValheimVehicles_Bar without adding a LegacyZdoKeyMapper entry, resetting existing saves.",
        level: "High",
        type: "persistence",
      },
      {
        description:
          "Unbounded Physics.OverlapSphere allocation inside FixedUpdate causes GC stutter on large ships.",
        level: "Medium",
        type: "performance",
      },
      {
        description:
          "Missing null check on m_nview.GetZDO() crashes dedicated servers during zone load.",
        level: "High",
        type: "runtime",
      },
      { description: "   ", level: "High", type: "empty" },
    ]);

    assert.deepEqual(
      filtered.map((r) => r.type),
      ["compatibility", "persistence", "performance", "runtime"],
    );
    assert.deepEqual(filterSpeculativeRisks(undefined), []);
    assert.deepEqual(filterSpeculativeRisks([]), []);
  });

  it("formats bullet lines with deduplication and prefix cleanup", () => {
    assert.deepEqual(formatBulletLines(undefined), []);
    assert.deepEqual(formatBulletLines([]), []);
    const bullets = formatBulletLines([
      "- First item",
      "* first item",
      "• Second\nline item",
      "   ",
      123 as unknown as string,
    ]);
    assert.deepEqual(bullets, ["- First item", "- Second line item"]);
  });

  it("merges duplicate feature_groups areas case-insensitively and deduplicates bullets", () => {
    const md = formatPrDescriptionMarkdown({
      featureGroups: [
        null as unknown as { area?: string; changes?: string[] },
        { area: "", changes: ["Ignored"] },
        { area: "EmptyChanges", changes: [] },
        {
          area: "Rail Network System:",
          changes: ["- Add auto-routing", "Add RailUIPanel"],
        },
        {
          area: "rail network system",
          changes: ["Add auto-routing", "Add pylon mount math"],
        },
        { area: "Power System", changes: ["Add power demand history"] },
      ],
      technicalChanges: ["Add offline NUnit tests", "Add offline NUnit tests"],
    });
    assert.match(md, /### ✨ User-Facing Changes/);
    assert.equal((md.match(/\*\*Rail Network System:\*\*/g) || []).length, 1);
    assert.match(
      md,
      / {2}- Add auto-routing\n {2}- Add RailUIPanel\n {2}- Add pylon mount math/,
    );
    assert.match(md, /- \*\*Power System:\*\*\n {2}- Add power demand history/);
    assert.equal((md.match(/- Add offline NUnit tests/g) || []).length, 1);
  });

  it("renders flat userFacingChanges and internal-only fallback in PR description", () => {
    const flat = formatPrDescriptionMarkdown({
      userFacingChanges: ["Add flat bullet"],
    });
    assert.match(flat, /### ✨ User-Facing Changes\n- Add flat bullet/);

    const internalOnly = formatPrDescriptionMarkdown({
      technicalChanges: ["Refactor helper"],
    });
    assert.match(
      internalOnly,
      /_No user-facing changes \(internal\/maintenance only\)\._/,
    );
    assert.match(internalOnly, /### 🛠️ Technical Changes\n- Refactor helper/);
  });

  it("formats squash commit messages across all edge cases", () => {
    const msg = formatSquashCommitMessage({
      breaking: false,
      feature_groups: [
        {
          area: "Rail Network System",
          changes: ["Add spline evaluator and auto-routing"],
        },
      ],
      scope: "valheimvehicles",
      subject:
        "feat(valheimvehicles): add rail network, logistics, and underwater rendering.",
      technical_changes: ["Add offline NUnit test suites"],
      type: "feat",
    });
    assert.match(
      msg,
      /^feat\(valheimvehicles\): add rail network, logistics, and underwater rendering/,
    );
    assert.match(
      msg,
      /Major Features:\n- Rail Network System:\n {2}- Add spline evaluator and auto-routing/,
    );
    assert.match(msg, /Technical Changes:\n- Add offline NUnit test suites/);

    // Invalid type / subject
    assert.throws(
      () => formatSquashCommitMessage({ subject: "ok", type: "invalid" }),
      /Invalid squash commit type/,
    );
    assert.throws(
      () => formatSquashCommitMessage({ subject: "", type: "fix" }),
      /failed validation/,
    );
    assert.throws(
      () => formatSquashCommitMessage({ subject: "line1\nline2", type: "fix" }),
      /failed validation/,
    );

    // Long subject truncation with spaces, invalid scope cleared, user_facing_changes fallback
    const longMsg = formatSquashCommitMessage({
      breaking: true,
      scope: "invalid scope with spaces!",
      subject:
        "this is a very long commit subject that definitely exceeds seventy two characters in total length",
      type: "refactor",
      user_facing_changes: ["Improved UX"],
    });
    assert.match(longMsg, /^refactor!: /);
    assert.ok(longMsg.split("\n")[0].length <= 85);
    assert.match(longMsg, /User-Facing Changes:\n- Improved UX/);

    // Long subject without spaces > 20, plain body fallback, and header-only fallback
    const noSpaceLong = formatSquashCommitMessage({
      body: "Plain body text\r\nsecond line",
      subject: "a".repeat(80),
      type: "chore",
    });
    assert.equal(
      noSpaceLong,
      `chore: ${"a".repeat(72)}\n\nPlain body text\nsecond line`,
    );

    const headerOnly = formatSquashCommitMessage({
      subject: "simple tweak",
      type: "docs",
    });
    assert.equal(headerOnly, "docs: simple tweak");
  });

  it("updates empty, heading-based, appended, and marker-based PR bodies cleanly", () => {
    const fromEmpty = updatePrBodySections(
      "",
      "### ✨ User-Facing Changes\n- New feature",
      "No risks identified.",
    );
    assert.match(fromEmpty, /## Description\n<!-- AI:DESCRIPTION:START -->/);
    assert.match(
      fromEmpty,
      /## Risks\n<!-- AI:RISKS:START -->\nNo risks identified\.\n<!-- AI:RISKS:END -->/,
    );

    const updated = updatePrBodySections(
      fromEmpty,
      "### ✨ User-Facing Changes\n- Updated feature",
      formatRisksMarkdown([
        {
          description: "ZDO key migration on legacy saves",
          level: "Medium",
          type: "Data/Config",
        },
      ]),
    );
    assert.match(updated, /- Updated feature/);
    assert.doesNotMatch(updated, /- New feature/);
    assert.match(
      updated,
      /\| ZDO key migration on legacy saves \| Data\/Config \| 🟡 Medium \|/,
    );

    // Heading replacement without markers
    const headingReplaced = replaceMarkerOrHeadingSection(
      "## Description\nOld manual text\n\n## Checklist\n- [x] Done\n",
      "DESCRIPTION",
      "Description",
      "New AI text",
    );
    assert.match(
      headingReplaced,
      /## Description\n<!-- AI:DESCRIPTION:START -->\nNew AI text\n<!-- AI:DESCRIPTION:END -->\n+## Checklist/,
    );

    // Append to non-empty body without heading or markers
    const appended = replaceMarkerOrHeadingSection(
      "Some intro text",
      "RISKS",
      "Risks",
      "No risks.",
    );
    assert.match(
      appended,
      /Some intro text\n\n## Risks\n<!-- AI:RISKS:START -->\nNo risks\.\n<!-- AI:RISKS:END -->/,
    );
  });

  it("renders optional New Prefabs and Breaking Changes sections when present", () => {
    const md = formatPrDescriptionMarkdown({
      breakingChanges: ["Renamed `Harness` prefab to `HarnessMechanism`"],
      featureGroups: [
        {
          area: "Vehicle Harness",
          changes: ["Add safety harness and configurator UI"],
        },
      ],
      newPrefabs: [
        "`HarnessMechanism` — vehicle safety harness",
        "`VehicleStation` — docking station",
      ],
      technicalChanges: ["Add HarnessCore unit tests"],
    });
    assert.match(md, /### 🧱 New Prefabs\n- `HarnessMechanism`/);
    assert.match(
      md,
      /### ⚠️ Breaking Changes\n- Renamed `Harness` prefab to `HarnessMechanism`/,
    );

    const squash = formatSquashCommitMessage({
      breaking: true,
      breaking_changes: ["Renamed `Harness` prefab to `HarnessMechanism`"],
      feature_groups: [
        { area: "Vehicle Harness", changes: ["Add safety harness"] },
      ],
      new_prefabs: ["`HarnessMechanism` — vehicle safety harness"],
      scope: "valheimvehicles",
      subject: "add vehicle harness and rail network (v6.0.0)",
      technical_changes: ["Add HarnessCore unit tests"],
      type: "feat",
    });
    assert.match(squash, /^feat\(valheimvehicles\)!:/);
    assert.match(squash, /New Prefabs:\n- `HarnessMechanism`/);
    assert.match(
      squash,
      /BREAKING CHANGE:\n- Renamed `Harness` prefab to `HarnessMechanism`/,
    );

    const suppressed = formatSquashCommitMessage(
      {
        breaking: true,
        breaking_changes: ["Deleted unreleased VehicleHaulHandle"],
        feature_groups: [{ area: "Docking", changes: ["Unify tie-off cleat"] }],
        scope: "docking",
        subject: "consolidate haul handle into dock tie-off cleat",
        type: "feat",
      },
      { suppressBreaking: true },
    );
    assert.match(
      suppressed,
      /^feat\(docking\): consolidate haul handle into dock tie-off cleat/,
    );
    assert.doesNotMatch(suppressed, /BREAKING CHANGE:/);
  });

  it("detects unreleased major versions from version props and git tags", () => {
    const tmpRoot = fs.mkdtempSync(path.join(os.tmpdir(), "pr-version-test-"));
    try {
      const writeVersion = (dir: string, version: string) => {
        const buildDir = path.join(dir, "build");
        fs.mkdirSync(buildDir, { recursive: true });
        fs.writeFileSync(
          path.join(buildDir, "valheimraft_version.props"),
          `<Project><PropertyGroup><Version>${version}</Version></PropertyGroup></Project>`,
          "utf8",
        );
      };

      // 1. Missing version props -> false
      assert.equal(
        detectUnreleasedMajorVersion(tmpRoot).isUnreleasedMajor,
        false,
      );

      // 2. 7.0.0 with ValheimRAFT-v6.0.4 loose tag -> unreleased major true
      writeVersion(tmpRoot, "7.0.0");
      const looseTagsDir = path.join(tmpRoot, ".git", "refs", "tags");
      fs.mkdirSync(looseTagsDir, { recursive: true });
      fs.writeFileSync(path.join(looseTagsDir, "ValheimRAFT-v6.0.4"), "abc\n");
      const looseRes = detectUnreleasedMajorVersion(tmpRoot);
      assert.equal(looseRes.isUnreleasedMajor, true);
      assert.equal(looseRes.currentMajor, 7);
      assert.equal(looseRes.currentVersion, "7.0.0");
      assert.equal(looseRes.latestReleasedMajor, 6);
      assert.equal(looseRes.latestReleasedTag, "ValheimRAFT-v6.0.4");

      // 3. 7.0.0 with packed-refs 6.0.4 + pre-release 7.0.0-beta -> still true
      const packedRoot = path.join(tmpRoot, "packed-repo");
      writeVersion(packedRoot, "7.0.0");
      const packedGit = path.join(packedRoot, ".git");
      fs.mkdirSync(packedGit, { recursive: true });
      fs.writeFileSync(
        path.join(packedGit, "packed-refs"),
        [
          "# pack-refs with: peeled fully-peeled sorted",
          "0123456789abcdef0123456789abcdef01234567 refs/tags/ValheimRAFT-v6.0.4",
          "0123456789abcdef0123456789abcdef01234567 refs/tags/ValheimRAFT-v7.0.0-beta",
          "0123456789abcdef0123456789abcdef01234567 refs/tags/NUnity-v9.0.0",
        ].join("\n"),
        "utf8",
      );
      const packedRes = detectUnreleasedMajorVersion(packedRoot);
      assert.equal(packedRes.isUnreleasedMajor, true);
      assert.equal(packedRes.latestReleasedMajor, 6);
      assert.equal(packedRes.latestReleasedTag, "ValheimRAFT-v6.0.4");

      // 4. 7.0.1 with stable ValheimRAFT-v7.0.0 -> false
      const releasedRoot = path.join(tmpRoot, "released-repo");
      writeVersion(releasedRoot, "7.0.1");
      const releasedTagsDir = path.join(releasedRoot, ".git", "refs", "tags");
      fs.mkdirSync(releasedTagsDir, { recursive: true });
      fs.writeFileSync(
        path.join(releasedTagsDir, "ValheimRAFT-v7.0.0"),
        "def\n",
      );
      const releasedRes = detectUnreleasedMajorVersion(releasedRoot);
      assert.equal(releasedRes.isUnreleasedMajor, false);
      assert.equal(releasedRes.latestReleasedMajor, 7);

      // 5. Worktree .git file pointing to external git dir
      const wtRoot = path.join(tmpRoot, "worktree-repo");
      const extGitDir = path.join(tmpRoot, "external-git");
      const extCommonDir = path.join(tmpRoot, "external-common-git");
      writeVersion(wtRoot, "7.0.0");
      fs.mkdirSync(extGitDir, { recursive: true });
      fs.mkdirSync(path.join(extCommonDir, "refs", "tags"), {
        recursive: true,
      });
      fs.writeFileSync(
        path.join(extGitDir, "commondir"),
        "../external-common-git\n",
      );
      fs.writeFileSync(
        path.join(extCommonDir, "refs", "tags", "VehicleCore-v6.2.0"),
        "ghi\n",
      );
      fs.writeFileSync(
        path.join(wtRoot, ".git"),
        `gitdir: ${extGitDir}\n`,
        "utf8",
      );
      const wtRes = detectUnreleasedMajorVersion(wtRoot);
      assert.equal(wtRes.isUnreleasedMajor, true);
      assert.equal(wtRes.latestReleasedTag, "VehicleCore-v6.2.0");
      assert.equal(wtRes.latestReleasedVersion, "6.2.0");
    } finally {
      fs.rmSync(tmpRoot, { force: true, recursive: true });
    }
  });

  it("derives readable default PR titles", () => {
    assert.equal(
      getDefaultPrTitle("feat/rail-network-system-v2", ["a", "b"]),
      "Rail Network System V2",
    );
    assert.equal(
      getDefaultPrTitle("feat/rail-network-system-v2", ["Single commit title"]),
      "Single commit title",
    );
    assert.equal(getDefaultPrTitle("feat/", ["a", "b"]), "feat/");
  });
});

describe("create-pr.ts main() workflow", () => {
  const originalArgv = process.argv;
  let tempDir: string;
  let stdoutChunks: string[];
  let stderrChunks: string[];

  beforeEach(() => {
    tempDir = fs.mkdtempSync(path.join(os.tmpdir(), "create-pr-test-"));
    stdoutChunks = [];
    stderrChunks = [];
    execFileSyncMock.mockReset();
    getSummaryIgnorePathspecsMock.mockReturnValue([":!*.lock"]);
    invokePerFileDiffSummaryMock.mockReset();
    invokeTieredChatMock.mockReset();
    sortDiffByPriorityMock.mockImplementation((diff: string) => diff);

    vi.spyOn(process.stdout, "write").mockImplementation((chunk: unknown) => {
      stdoutChunks.push(String(chunk));
      return true;
    });
    vi.spyOn(process.stderr, "write").mockImplementation((chunk: unknown) => {
      stderrChunks.push(String(chunk));
      return true;
    });
  });

  afterEach(() => {
    process.argv = originalArgv;
    vi.restoreAllMocks();
    fs.rmSync(tempDir, { force: true, recursive: true });
  });

  function setArgs(args: string[]): void {
    process.argv = ["node", "scripts/create-pr.ts", ...args];
  }

  it("prints help and exits early with --help", async () => {
    setArgs(["--help"]);
    await main();
    assert.match(stdoutChunks.join(""), /Usage:/);
    assert.equal(execFileSyncMock.mock.calls.length, 0);
  });

  it("rejects --skip-summary combined with --squash", async () => {
    setArgs(["--skip-summary", "--squash"]);
    await assert.rejects(
      () => main(),
      /cannot be combined with --skip-summary/,
    );
  });

  it("rejects --squash on a non-current branch", async () => {
    setArgs(["--squash", "--target", "other-branch"]);
    execFileSyncMock.mockReturnValueOnce("feat/current\n");
    await assert.rejects(
      () => main(),
      /only operates on the currently checked-out branch/,
    );
  });

  it("rejects --squash when working tree is dirty and not dry-run", async () => {
    setArgs(["--squash"]);
    execFileSyncMock
      .mockReturnValueOnce("feat/current\n")
      .mockReturnValueOnce(" M src/file.cs\n");
    await assert.rejects(() => main(), /uncommitted local changes/);
  });

  it("throws when a required git command fails", async () => {
    setArgs(["--dry-run"]);
    const err = Object.assign(new Error("git failed"), {
      status: 128,
      stderr: "fatal: not a git repository",
    });
    execFileSyncMock.mockImplementationOnce(() => {
      throw err;
    });
    await assert.rejects(
      () => main(),
      /git rev-parse --abbrev-ref HEAD failed \(exit 128\): fatal: not a git repository/,
    );
  });

  it("throws when no commits exist between base and target", async () => {
    setArgs(["--dry-run"]);
    execFileSyncMock
      .mockReturnValueOnce("feat/empty\n") // rev-parse
      .mockReturnValueOnce("") // fetch
      .mockReturnValueOnce(""); // git log --pretty=format:%s
    await assert.rejects(() => main(), /No commits found between/);
  });

  it("runs --dry-run with --squash and --commits-only (including truncation)", async () => {
    setArgs(["--dry-run", "--squash", "--commits-only"]);
    const longCommitLog = "x".repeat(25000);
    execFileSyncMock
      .mockReturnValueOnce("feat/big\n") // rev-parse
      .mockReturnValueOnce("") // git status --porcelain
      .mockReturnValueOnce("") // fetch
      .mockReturnValueOnce("feat: one\nfix: two\n") // git log subjects
      .mockReturnValueOnce(" 2 files changed, 10 insertions(+)\n") // diff --stat
      .mockReturnValueOnce(longCommitLog); // git log full

    invokeTieredChatMock
      .mockResolvedValueOnce({
        Content: JSON.stringify({
          breaking: false,
          breaking_changes: [],
          feature_groups: [{ area: "Core", changes: ["Add feature"] }],
          new_prefabs: [],
          scope: "core",
          subject: "add feature",
          technical_changes: ["Add tests"],
          type: "feat",
        }),
        Success: true,
      })
      .mockResolvedValueOnce({
        Content: JSON.stringify({
          breaking_changes: [],
          feature_groups: [{ area: "Core", changes: ["Add feature"] }],
          new_prefabs: [],
          risks: [
            { description: "Low risk", level: "Low", type: "Reliability" },
          ],
          technical_changes: ["Add tests"],
        }),
        Success: true,
      });

    await main();
    const out = stdoutChunks.join("");
    assert.match(out, /--- DRY RUN OUTPUT ---/);
    assert.match(out, /## Squash Commit Message \(2 commit\(s\) -> 1\)/);
    assert.match(out, /feat\(core\): add feature/);
    assert.match(out, /\| Low risk \| Reliability \| 🟢 Low \|/);
  });

  it("throws when Ollama fails for squash commit or PR summary", async () => {
    setArgs(["--dry-run", "--squash", "--commits-only"]);
    execFileSyncMock
      .mockReturnValueOnce("feat/err\n")
      .mockReturnValueOnce("")
      .mockReturnValueOnce("")
      .mockReturnValueOnce("feat: one\n")
      .mockReturnValueOnce("1 file changed\n")
      .mockReturnValueOnce("- feat: one\n");

    invokeTieredChatMock.mockResolvedValueOnce({
      Error: "timeout",
      Success: false,
    });
    await assert.rejects(
      () => main(),
      /Ollama squash commit summary failed: timeout/,
    );

    // Now fail PR summary
    setArgs(["--dry-run", "--commits-only"]);
    execFileSyncMock
      .mockReturnValueOnce("feat/err\n")
      .mockReturnValueOnce("")
      .mockReturnValueOnce("feat: one\n")
      .mockReturnValueOnce("1 file changed\n")
      .mockReturnValueOnce("- feat: one\n");

    invokeTieredChatMock.mockResolvedValueOnce({
      Content: "",
      Success: true,
    });
    await assert.rejects(
      () => main(),
      /Ollama PR summary failed: Empty response/,
    );
  });

  it("loads pre-computed map summaries when --map-file exists", async () => {
    const mapPath = path.join(tempDir, "cached-map.txt");
    fs.writeFileSync(mapPath, "Pre-computed file summary", "utf8");

    setArgs(["--dry-run", "--map-file", mapPath]);
    execFileSyncMock
      .mockReturnValueOnce("feat/map\n")
      .mockReturnValueOnce("")
      .mockReturnValueOnce("feat: use map\n")
      .mockReturnValueOnce("1 file changed\n");

    invokeTieredChatMock.mockResolvedValueOnce({
      Content: JSON.stringify({
        breaking_changes: [],
        feature_groups: [],
        new_prefabs: [],
        risks: [],
        technical_changes: ["Cached map used"],
      }),
      Success: true,
    });

    await main();
    assert.match(stderrChunks.join(""), /Loading pre-computed map summaries/);
    assert.match(stdoutChunks.join(""), /Cached map used/);
  });

  it("runs per-file map-reduce and saves map when diff exceeds MAX_DIFF_CHARS", async () => {
    const saveMapPath = path.join(tempDir, "nested", "saved-map.txt");
    setArgs(["--dry-run", "--save-map", saveMapPath]);

    const hugeDiff = "d".repeat(25000);
    execFileSyncMock
      .mockReturnValueOnce("feat/huge\n")
      .mockReturnValueOnce("")
      .mockReturnValueOnce("feat: huge\n")
      .mockReturnValueOnce("50 files changed\n")
      .mockReturnValueOnce(hugeDiff); // git diff

    invokeBatchedDiffSummaryMock.mockResolvedValueOnce({
      ActionableRisks: [],
      BatchCount: 1,
      FileEntries: [],
      FormattedSummaries: "Mapped per-file summary",
      IntraConnections: [],
    });
    invokeTieredChatMock.mockResolvedValueOnce({
      Content: JSON.stringify({
        breaking_changes: [],
        feature_groups: [{ area: "Map", changes: ["Mapped change"] }],
        new_prefabs: [],
        risks: [],
        technical_changes: [],
      }),
      Success: true,
    });

    await main();
    assert.equal(
      fs.readFileSync(saveMapPath, "utf8"),
      "Mapped per-file summary",
    );
    assert.match(stdoutChunks.join(""), /Mapped change/);
  });

  it("squashes, force-pushes, updates existing OPEN PR, and enables auto-merge", async () => {
    setArgs(["--squash", "--auto-merge"]);
    execFileSyncMock
      .mockReturnValueOnce("feat/squash-me\n") // rev-parse
      .mockReturnValueOnce("") // status --porcelain
      .mockReturnValueOnce("") // fetch
      .mockReturnValueOnce("feat: a\nfeat: b\n") // log subjects
      .mockReturnValueOnce("2 files changed\n") // diff --stat
      .mockReturnValueOnce("small diff\n") // git diff (small)
      .mockReturnValueOnce("") // in-flight status --porcelain
      .mockReturnValueOnce("abc1234\n") // merge-base
      .mockReturnValueOnce("") // git branch backup/pre-squash-... HEAD
      .mockReturnValueOnce("") // reset --soft
      .mockReturnValueOnce("") // commit --no-verify -F
      .mockReturnValueOnce("") // push --force-with-lease
      .mockReturnValueOnce(
        JSON.stringify({
          body: "## Description\nOld\n\n## Risks\nOld",
          number: 42,
          state: "OPEN",
          url: "https://github.com/org/repo/pull/42",
        }),
      ) // gh pr view
      .mockReturnValueOnce("") // gh pr edit
      .mockReturnValueOnce("") // gh pr merge --auto --rebase
      .mockReturnValueOnce(""); // git branch -D backup/pre-squash-...

    invokeTieredChatMock
      .mockResolvedValueOnce({
        Content: JSON.stringify({
          breaking: false,
          breaking_changes: [],
          feature_groups: [{ area: "Vehicles", changes: ["Add propulsion"] }],
          new_prefabs: [],
          scope: "valheimvehicles",
          subject: "add propulsion",
          technical_changes: [],
          type: "feat",
        }),
        Success: true,
      })
      .mockResolvedValueOnce({
        Content: JSON.stringify({
          breaking_changes: [],
          feature_groups: [{ area: "Vehicles", changes: ["Add propulsion"] }],
          new_prefabs: [],
          risks: [],
          technical_changes: [],
        }),
        Success: true,
      });

    await main();
    const out = stdoutChunks.join("");
    assert.match(
      out,
      /Updated PR #42: https:\/\/github\.com\/org\/repo\/pull\/42/,
    );
    const mergeCall = execFileSyncMock.mock.calls.find(
      (c) => c[0] === "gh" && Array.isArray(c[1]) && c[1][1] === "merge",
    );
    assert.ok(mergeCall, "expected gh pr merge --auto --rebase to be called");

    const commitCall = execFileSyncMock.mock.calls.find(
      (c) => c[0] === "git" && Array.isArray(c[1]) && c[1][0] === "commit",
    );
    assert.ok(commitCall, "expected git commit to be called");
    assert.ok(commitCall[1].includes("--no-verify"));
    assert.equal(commitCall[2]?.env?.AI_COMMIT_SKIP, "1");

    const createBackupCall = execFileSyncMock.mock.calls.find(
      (c) =>
        c[0] === "git" &&
        Array.isArray(c[1]) &&
        c[1][0] === "branch" &&
        String(c[1][1]).startsWith("backup/pre-squash-feat-squash-me-") &&
        c[1][2] === "HEAD",
    );
    assert.ok(createBackupCall, "expected backup branch creation before reset");

    const deleteBackupCall = execFileSyncMock.mock.calls.find(
      (c) =>
        c[0] === "git" &&
        Array.isArray(c[1]) &&
        c[1][0] === "branch" &&
        c[1][1] === "-D" &&
        c[1][2] === createBackupCall[1][1],
    );
    assert.ok(
      deleteBackupCall,
      "expected backup branch cleanup after PR update",
    );
  });

  it("formats sanitized backup branch names and preserves backup on failure", async () => {
    const fixedDate = new Date(2026, 11, 20, 2, 15, 30);
    assert.equal(
      buildSquashBackupBranchName("feat/v6/my branch!", fixedDate),
      "backup/pre-squash-feat-v6-my-branch-20261220-021530",
    );

    const parsed = parsePrCliArgs(["--squash", "--keep-backup"]);
    assert.equal(parsed.keepBackup, true);

    setArgs(["--squash"]);
    execFileSyncMock
      .mockReturnValueOnce("feat/fail-push\n") // rev-parse
      .mockReturnValueOnce("") // status --porcelain
      .mockReturnValueOnce("") // fetch
      .mockReturnValueOnce("feat: a\n") // log subjects
      .mockReturnValueOnce("1 file changed\n") // diff --stat
      .mockReturnValueOnce("small diff\n") // git diff
      .mockReturnValueOnce("") // in-flight status --porcelain
      .mockReturnValueOnce("abc1234\n") // merge-base
      .mockReturnValueOnce("") // git branch backup/... HEAD
      .mockReturnValueOnce("") // reset --soft
      .mockReturnValueOnce("") // commit --no-verify -F
      .mockImplementationOnce(() => {
        throw Object.assign(new Error("push rejected"), {
          status: 1,
          stderr: "stale info",
        });
      });

    invokeTieredChatMock
      .mockResolvedValueOnce({
        Content: JSON.stringify({
          breaking: false,
          breaking_changes: [],
          feature_groups: [{ area: "Core", changes: ["Fix thing"] }],
          new_prefabs: [],
          scope: "core",
          subject: "fix thing",
          technical_changes: [],
          type: "fix",
        }),
        Success: true,
      })
      .mockResolvedValueOnce({
        Content: JSON.stringify({
          breaking_changes: [],
          feature_groups: [{ area: "Core", changes: ["Fix thing"] }],
          new_prefabs: [],
          risks: [],
          technical_changes: [],
        }),
        Success: true,
      });

    await assert.rejects(() => main(), /push --force-with-lease/);
    const deleteBackupCall = execFileSyncMock.mock.calls.find(
      (c) =>
        c[0] === "git" &&
        Array.isArray(c[1]) &&
        c[1][0] === "branch" &&
        c[1][1] === "-D",
    );
    assert.equal(deleteBackupCall, undefined);
    assert.match(
      stderrChunks.join(""),
      /Restore safely with: git reset --soft backup\/pre-squash-feat-fail-push-/,
    );
  });

  it("pushes and creates a new draft PR with --skip-summary and explicit --title", async () => {
    setArgs([
      "--skip-summary",
      "--draft",
      "--title",
      "My Draft PR",
      "--auto-merge",
    ]);
    execFileSyncMock
      .mockReturnValueOnce("feat/new-pr\n") // rev-parse
      .mockReturnValueOnce("") // fetch
      .mockReturnValueOnce("") // push -u origin feat/new-pr
      .mockReturnValueOnce("feat: init\n") // log subjects
      .mockReturnValueOnce("1 file changed\n") // diff --stat
      .mockReturnValueOnce("small diff\n") // git diff
      .mockImplementationOnce(() => {
        // gh pr view fails (no existing PR)
        throw Object.assign(new Error("no PR"), {
          status: 1,
          stderr: "no pull requests found",
        });
      })
      .mockReturnValueOnce("https://github.com/org/repo/pull/99\n") // gh pr create
      .mockReturnValueOnce(""); // gh pr merge

    await main();
    const out = stdoutChunks.join("");
    assert.match(out, /Created PR: https:\/\/github\.com\/org\/repo\/pull\/99/);
    const createCall = execFileSyncMock.mock.calls.find(
      (c) => c[0] === "gh" && Array.isArray(c[1]) && c[1][1] === "create",
    );
    assert.ok(createCall);
    assert.ok((createCall[1] as string[]).includes("--draft"));
    assert.ok((createCall[1] as string[]).includes("My Draft PR"));
  });

  it("creates a new PR with AI summary when existing PR is CLOSED and falls back on empty map output", async () => {
    const saveMapPath = path.join(tempDir, "fallback-map.txt");
    setArgs(["--save-map", saveMapPath]);

    const hugeDiff = "z".repeat(25000);
    execFileSyncMock
      .mockReturnValueOnce("feat/closed-pr-branch\n") // rev-parse
      .mockReturnValueOnce("") // fetch
      .mockReturnValueOnce("") // push
      .mockReturnValueOnce("feat: first\nfeat: second\n") // log subjects
      .mockReturnValueOnce("3 files changed\n") // diff --stat
      .mockReturnValueOnce(hugeDiff) // git diff
      .mockReturnValueOnce(
        JSON.stringify({
          body: "old",
          number: 7,
          state: "CLOSED",
          url: "https://github.com/org/repo/pull/7",
        }),
      ) // gh pr view (CLOSED -> treated as no open PR)
      .mockReturnValueOnce("https://github.com/org/repo/pull/100\n"); // gh pr create

    invokeBatchedDiffSummaryMock.mockResolvedValueOnce(null);
    invokeTieredChatMock.mockResolvedValueOnce({
      Content: JSON.stringify({
        breaking_changes: [],
        feature_groups: [{ area: "UI", changes: ["Improve layout"] }],
        new_prefabs: [],
        technical_changes: [],
      }),
      Success: true,
    });

    await main();
    assert.match(
      stdoutChunks.join(""),
      /Created PR: https:\/\/github\.com\/org\/repo\/pull\/100/,
    );
  });

  it("supports --connections-only and passes cross-file connections into PR and squash prompts", async () => {
    setArgs(["--connections-only"]);
    execFileSyncMock
      .mockReturnValueOnce("feat/conn\n") // rev-parse
      .mockReturnValueOnce("") // fetch
      .mockReturnValueOnce("") // push
      .mockReturnValueOnce("feat: wire connections\n") // log subjects
      .mockReturnValueOnce(" src/A.cs | 5 +\n src/B.cs | 3 +\n") // diff --stat
      .mockReturnValueOnce("diff --git a/src/A.cs b/src/A.cs\n+x\n"); // git diff

    analyzeCrossFileConnectionsMock.mockResolvedValueOnce({
      Connections: [
        {
          ConnectionType: "api_contract",
          Files: ["src/A.cs", "src/B.cs"],
          Implication: "Shared interface changed",
          RiskLevel: "Medium",
          Summary: "A calls B",
        },
      ],
      Error: "",
      FormattedContext:
        "Cross-file connections & implications:\n- [api_contract | Medium] `src/A.cs` <-> `src/B.cs`: A calls B",
      Model: "qwen2.5-coder:14b",
      Success: true,
      SystemImplications: [],
      Target: "gpu",
      Tier: "High",
    });

    await main();
    const outJson = JSON.parse(stdoutChunks.join(""));
    assert.equal(outJson.Success, true);
    assert.equal(outJson.Connections.length, 1);

    // Now test --dry-run --squash passes connections context to both prompts
    stdoutChunks.length = 0;
    setArgs(["--dry-run", "--squash"]);
    execFileSyncMock
      .mockReturnValueOnce("feat/conn\n") // rev-parse
      .mockReturnValueOnce("") // status --porcelain
      .mockReturnValueOnce("") // fetch
      .mockReturnValueOnce("feat: wire connections\n") // log subjects
      .mockReturnValueOnce(" src/A.cs | 5 +\n src/B.cs | 3 +\n") // diff --stat
      .mockReturnValueOnce("diff --git a/src/A.cs b/src/A.cs\n+x\n"); // git diff

    analyzeCrossFileConnectionsMock.mockResolvedValueOnce({
      Connections: [],
      Error: "",
      FormattedContext:
        "Cross-file connections & implications:\n- [data_zdo | High] `src/A.cs` <-> `src/B.cs`",
      Model: "qwen2.5-coder:14b",
      Success: true,
      SystemImplications: [],
      Target: "gpu",
      Tier: "High",
    });
    invokeTieredChatMock
      .mockResolvedValueOnce({
        Content: JSON.stringify({
          breaking: false,
          breaking_changes: [],
          feature_groups: [],
          new_prefabs: [],
          scope: "valheimvehicles",
          subject: "wire cross-file connections",
          technical_changes: ["Add cross-file analysis"],
          type: "feat",
        }),
        Success: true,
      })
      .mockResolvedValueOnce({
        Content: JSON.stringify({
          breaking_changes: [],
          feature_groups: [],
          new_prefabs: [],
          risks: [
            {
              description:
                "Foo now calls Bar.Baz; a missing or renamed method throws MissingMethodException.",
              level: "Medium",
              type: "runtime",
            },
            {
              description:
                "Removed public prefab Foo without a legacy alias breaks existing saves.",
              level: "High",
              type: "compatibility",
            },
          ],
          technical_changes: ["Add cross-file analysis"],
        }),
        Success: true,
      });

    await main();
    const squashCall = invokeTieredChatMock.mock.calls[0]?.[0] as {
      userPrompt: string;
    };
    const prCall = invokeTieredChatMock.mock.calls[1]?.[0] as {
      systemPrompt: string;
      userPrompt: string;
    };
    assert.match(
      squashCall.userPrompt,
      /Cross-file connections & implications:/,
    );
    assert.match(prCall.userPrompt, /Cross-file connections & implications:/);
    assert.match(
      prCall.systemPrompt,
      /do NOT copy hypothetical connection warnings into risks/i,
    );
    assert.match(prCall.systemPrompt, /risks: \[\]/);
    const prOutput = stdoutChunks.join("");
    assert.doesNotMatch(prOutput, /MissingMethodException/);
    assert.match(
      prOutput,
      /Removed public prefab Foo without a legacy alias breaks existing saves\./,
    );
  });

  it("suppresses breaking bang and breaking change sections on unreleased major version", async () => {
    setArgs(["--dry-run", "--squash"]);
    execFileSyncMock
      .mockReturnValueOnce("feat/docking\n") // rev-parse
      .mockReturnValueOnce("") // status --porcelain
      .mockReturnValueOnce("") // fetch
      .mockReturnValueOnce("feat(docking): unify cleat\n") // log subjects
      .mockReturnValueOnce(" src/A.cs | 5 +\n") // diff --stat
      .mockReturnValueOnce("diff --git a/src/A.cs b/src/A.cs\n+x\n"); // git diff

    invokeTieredChatMock
      .mockResolvedValueOnce({
        Content: JSON.stringify({
          breaking: true,
          breaking_changes: ["Deleted unreleased VehicleHaulHandle"],
          feature_groups: [
            { area: "Docking", changes: ["Consolidate haul handle"] },
          ],
          new_prefabs: [],
          scope: "docking",
          subject: "consolidate haul handle into dock tie-off cleat",
          technical_changes: ["Migrate tests"],
          type: "feat",
        }),
        Success: true,
      })
      .mockResolvedValueOnce({
        Content: JSON.stringify({
          breaking_changes: ["Deleted unreleased VehicleHaulHandle"],
          feature_groups: [
            { area: "Docking", changes: ["Consolidate haul handle"] },
          ],
          new_prefabs: [],
          risks: [],
          technical_changes: ["Migrate tests"],
          title: "feat(docking): consolidate haul handle",
        }),
        Success: true,
      });

    await main();
    const squashCall = invokeTieredChatMock.mock.calls[0]?.[0] as {
      userPrompt: string;
    };
    const prCall = invokeTieredChatMock.mock.calls[1]?.[0] as {
      userPrompt: string;
    };
    assert.match(squashCall.userPrompt, /Release status: current version 7\./);
    assert.match(prCall.userPrompt, /Release status: current version 7\./);

    const out = stdoutChunks.join("");
    assert.match(
      out,
      /feat\(docking\): consolidate haul handle into dock tie-off cleat/,
    );
    assert.doesNotMatch(out, /feat\(docking\)!:/);
    assert.doesNotMatch(out, /BREAKING CHANGE:/);
    assert.doesNotMatch(out, /Breaking Changes/);
  });

  it("parses --commits / --commit / --branch flags and rejects missing commit values", () => {
    const opts = parsePrCliArgs([
      "--base",
      "main",
      "--branch",
      "feat/cherry-picked",
      "--commits",
      "abc1234",
      "def5678,ghi9012",
      "--commit",
      "jkl3456..mno7890",
      "--squash",
    ]);
    assert.equal(opts.base, "main");
    assert.equal(opts.target, "feat/cherry-picked");
    assert.deepEqual(opts.commits, [
      "abc1234",
      "def5678",
      "ghi9012",
      "jkl3456..mno7890",
    ]);
    assert.equal(opts.squash, true);

    assert.throws(() => parsePrCliArgs(["--commits"]), /Missing value for/);
    assert.throws(
      () => parsePrCliArgs(["--commits", "--squash"]),
      /Missing value for/,
    );
    assert.throws(() => parsePrCliArgs(["--branch"]), /Missing value for/);
  });

  it("builds deterministic <feat|fix|chore|epic>/<slug> branch names for cherry-pick PRs", () => {
    assert.equal(
      buildCherryPickBranchName(null, [
        "fix(storage): prevent duplicate item sync!",
      ]),
      "fix/prevent-duplicate-item-sync",
    );
    assert.equal(
      buildCherryPickBranchName(null, [
        "feat(nunity): add nunity release automation and enhancements",
      ]),
      "feat/add-nunity-release-automation-and-enhancements",
    );
    assert.equal(
      buildCherryPickBranchName(null, [
        "feat: add super long branch name that exceeds forty eight characters cleanly",
      ]),
      "feat/add-super-long-branch-name-that-exceeds-forty",
    );
    assert.equal(
      buildCherryPickBranchName(null, ["ci: update workflow cache"]),
      "chore/update-workflow-cache",
    );
    assert.equal(
      buildCherryPickBranchName("My Custom PR Title", ["feat: something"]),
      "feat/my-custom-pr-title",
    );
    assert.equal(
      buildCherryPickBranchName("epic: massive v6 overhaul", ["feat: a"]),
      "epic/massive-v6-overhaul",
    );
    const massiveCommits = [
      ...Array.from({ length: 5 }, (_, i) => `feat: feature ${i + 1}`),
      ...Array.from({ length: 15 }, (_, i) => `chore: task ${i + 1}`),
    ];
    assert.equal(
      buildCherryPickBranchName(null, massiveCommits),
      "epic/feature-1",
    );
    assert.equal(
      buildCherryPickBranchName(null, ["WIP untyped commit"], {
        featureGroupCount: 6,
      }),
      "epic/wip-untyped-commit",
    );
    assert.equal(
      buildCherryPickBranchName("fix(storage): prevent duplicate sync", [
        "WIP untyped commit",
      ]),
      "fix/prevent-duplicate-sync",
    );
    assert.equal(buildCherryPickBranchName(null, ["!!!"]), "chore/changes");
  });

  it("resolves PR title from explicit --title, squash commit header, AI title, then fallback", () => {
    assert.equal(
      resolvePrTitle({
        aiTitle: "feat(ai): ai title",
        commitLines: ["wip 1", "wip 2"],
        explicitTitle: "Explicit Title",
        squashCommitMessage: "feat(squash): squash header\n\nBody",
        targetBranch: "feat/some-branch",
      }),
      "Explicit Title",
    );
    assert.equal(
      resolvePrTitle({
        aiTitle: "feat(ai): ai title",
        commitLines: ["wip 1", "wip 2"],
        squashCommitMessage: "feat(squash): squash header\n\nBody",
        targetBranch: "feat/some-branch",
      }),
      "feat(squash): squash header",
    );
    assert.equal(
      resolvePrTitle({
        aiTitle: "fix(ui): align labels.",
        commitLines: ["wip 1", "wip 2"],
        targetBranch: "feat/some-branch",
      }),
      "fix(ui): align labels",
    );
    assert.equal(
      resolvePrTitle({
        commitLines: ["wip 1", "wip 2"],
        targetBranch: "epic/v6-overhaul",
      }),
      "V6 Overhaul",
    );
  });

  it("resolves individual commit SHAs and commit ranges with deduplication", () => {
    execFileSyncMock
      .mockReturnValueOnce("1111111111111111111111111111111111111111\n") // rev-parse abc
      .mockReturnValueOnce(
        "1111111111111111111111111111111111111111\n2222222222222222222222222222222222222222\n",
      ); // rev-list a..b

    const shas = resolveCommitSpecs(["abc", "a..b"]);
    assert.deepEqual(shas, [
      "1111111111111111111111111111111111111111",
      "2222222222222222222222222222222222222222",
    ]);

    execFileSyncMock.mockReturnValueOnce(""); // empty range
    assert.throws(
      () => resolveCommitSpecs(["main..main"]),
      /matched no commits/,
    );
  });

  it("rejects --commits when --target matches base or currently checked-out branch", async () => {
    setArgs(["--commits", "abc123", "--base", "main", "--target", "main"]);
    execFileSyncMock.mockReturnValueOnce("feat/wip\n");
    await assert.rejects(() => main(), /equal to base branch/);

    setArgs(["--commits", "abc123", "--target", "feat/wip"]);
    execFileSyncMock.mockReturnValueOnce("feat/wip\n");
    await assert.rejects(
      () => main(),
      /Cannot use currently checked-out branch/,
    );
  });

  it("creates a squashed PR from specific commits in an isolated worktree without touching main tree", async () => {
    setArgs([
      "--base",
      "main",
      "--target",
      "feat/isolated-pr",
      "--commits",
      "aaa1111",
      "bbb2222",
      "--squash",
    ]);
    execFileSyncMock
      .mockReturnValueOnce("feat/agent-mid-flight\n") // rev-parse HEAD
      .mockReturnValueOnce("") // git fetch origin main
      .mockReturnValueOnce("aaa1111111111111111111111111111111111111\n") // rev-parse aaa1111
      .mockReturnValueOnce("bbb2222222222222222222222222222222222222\n") // rev-parse bbb2222
      .mockReturnValueOnce("") // git worktree add --detach <dir> origin/main
      .mockReturnValueOnce("") // git cherry-pick aaa1111...
      .mockReturnValueOnce("") // git cherry-pick bbb2222...
      .mockReturnValueOnce("feat: part 1\nfix: part 2\n") // git log subjects
      .mockReturnValueOnce(" src/A.cs | 10 +\n") // git diff --stat
      .mockReturnValueOnce("small diff\n") // git diff
      .mockReturnValueOnce("0000000000000000000000000000000000000000\n") // rev-parse origin/main (in worktree)
      .mockReturnValueOnce("") // git reset --soft <baseCommit>
      .mockReturnValueOnce("") // git commit --no-verify -F
      .mockImplementationOnce(() => {
        // git fetch origin feat/isolated-pr (remote branch does not exist yet)
        throw Object.assign(new Error("no remote ref"), {
          status: 128,
          stderr: "couldn't find remote ref",
        });
      })
      .mockReturnValueOnce("") // git push origin HEAD:refs/heads/feat/isolated-pr
      .mockImplementationOnce(() => {
        // gh pr view (no existing PR)
        throw Object.assign(new Error("no PR"), {
          status: 1,
          stderr: "no pull requests found",
        });
      })
      .mockReturnValueOnce("https://github.com/org/repo/pull/201\n") // gh pr create
      .mockReturnValueOnce("") // git worktree remove --force
      .mockReturnValueOnce(""); // git worktree prune

    invokeTieredChatMock
      .mockResolvedValueOnce({
        Content: JSON.stringify({
          breaking: false,
          breaking_changes: [],
          feature_groups: [{ area: "Storage", changes: ["Sync chest slots"] }],
          new_prefabs: [],
          scope: "valheimvehicles",
          subject: "sync chest slots",
          technical_changes: [],
          type: "feat",
        }),
        Success: true,
      })
      .mockResolvedValueOnce({
        Content: JSON.stringify({
          breaking_changes: [],
          feature_groups: [{ area: "Storage", changes: ["Sync chest slots"] }],
          new_prefabs: [],
          risks: [],
          technical_changes: [],
        }),
        Success: true,
      });

    await main();

    // Must NOT check git status --porcelain on main working tree
    const statusCall = execFileSyncMock.mock.calls.find(
      (c) => c[0] === "git" && Array.isArray(c[1]) && c[1][0] === "status",
    );
    assert.equal(statusCall, undefined);

    // Must create and clean up isolated worktree
    const worktreeAdd = execFileSyncMock.mock.calls.find(
      (c) =>
        c[0] === "git" &&
        Array.isArray(c[1]) &&
        c[1][0] === "worktree" &&
        c[1][1] === "add",
    );
    assert.ok(worktreeAdd, "expected git worktree add --detach");
    const worktreeDir = String(worktreeAdd[1][3]);

    const worktreeRemove = execFileSyncMock.mock.calls.find(
      (c) =>
        c[0] === "git" &&
        Array.isArray(c[1]) &&
        c[1][0] === "worktree" &&
        c[1][1] === "remove" &&
        c[1][3] === worktreeDir,
    );
    assert.ok(worktreeRemove, "expected git worktree remove --force cleanup");

    // Reset and commit must run inside the isolated worktree cwd
    const resetCall = execFileSyncMock.mock.calls.find(
      (c) => c[0] === "git" && Array.isArray(c[1]) && c[1][0] === "reset",
    );
    assert.equal(resetCall?.[2]?.cwd, worktreeDir);

    const pushCall = execFileSyncMock.mock.calls.find(
      (c) => c[0] === "git" && Array.isArray(c[1]) && c[1][0] === "push",
    );
    assert.deepEqual(pushCall?.[1], [
      "push",
      "origin",
      "HEAD:refs/heads/feat/isolated-pr",
    ]);
    assert.equal(pushCall?.[2]?.cwd, worktreeDir);

    assert.match(
      stdoutChunks.join(""),
      /Created PR: https:\/\/github\.com\/org\/repo\/pull\/201/,
    );
    const createCall = execFileSyncMock.mock.calls.find(
      (c) => c[0] === "gh" && Array.isArray(c[1]) && c[1][1] === "create",
    );
    assert.ok(createCall, "expected gh pr create");
    assert.ok(
      (createCall[1] as string[]).includes(
        "feat(valheimvehicles): sync chest slots",
      ),
      "expected PR title to use squash commit header instead of branch name",
    );
  });

  it("auto-generates branch name and cleans up worktree on --commits --dry-run", async () => {
    setArgs(["--commits", "aaa1111", "--dry-run", "--commits-only"]);
    execFileSyncMock
      .mockReturnValueOnce("feat/agent-mid-flight\n") // rev-parse HEAD
      .mockReturnValueOnce("") // git fetch origin main
      .mockReturnValueOnce("aaa1111111111111111111111111111111111111\n") // rev-parse
      .mockReturnValueOnce("") // worktree add
      .mockReturnValueOnce("") // cherry-pick
      .mockReturnValueOnce("fix(ui): align button label\n") // log subjects
      .mockReturnValueOnce(" 1 file changed\n") // diff --stat
      .mockReturnValueOnce("- fix(ui): align button label\n") // log full
      .mockReturnValueOnce("") // worktree remove
      .mockReturnValueOnce(""); // worktree prune

    invokeTieredChatMock.mockResolvedValueOnce({
      Content: JSON.stringify({
        breaking_changes: [],
        feature_groups: [{ area: "UI", changes: ["Align button label"] }],
        new_prefabs: [],
        risks: [],
        technical_changes: [],
      }),
      Success: true,
    });

    await main();
    const out = stdoutChunks.join("");
    assert.match(out, /Branch: fix\/align-button-label/);
    assert.match(out, /Commits: aaa111111111/);
    const pushCall = execFileSyncMock.mock.calls.find(
      (c) => c[0] === "git" && Array.isArray(c[1]) && c[1][0] === "push",
    );
    assert.equal(pushCall, undefined);
  });

  it("aborts cherry-pick and cleans up isolated worktree when a commit conflicts", async () => {
    setArgs(["--commits", "bad1234", "--skip-summary"]);
    execFileSyncMock
      .mockReturnValueOnce("feat/agent-mid-flight\n") // rev-parse HEAD
      .mockReturnValueOnce("") // fetch
      .mockReturnValueOnce("bad1234567890abcdef1234567890abcdef12345\n") // rev-parse
      .mockReturnValueOnce("") // worktree add
      .mockImplementationOnce(() => {
        throw Object.assign(new Error("conflict"), {
          status: 1,
          stderr: "CONFLICT (content): Merge conflict in src/Foo.cs",
        });
      }) // cherry-pick fails
      .mockReturnValueOnce("") // cherry-pick --abort
      .mockReturnValueOnce("") // worktree remove --force
      .mockReturnValueOnce(""); // worktree prune

    await assert.rejects(
      () => main(),
      /Failed to cherry-pick commit bad123456789 onto origin\/main.*main working tree was NOT modified/s,
    );

    const abortCall = execFileSyncMock.mock.calls.find(
      (c) =>
        c[0] === "git" &&
        Array.isArray(c[1]) &&
        c[1][0] === "cherry-pick" &&
        c[1][1] === "--abort",
    );
    assert.ok(abortCall, "expected git cherry-pick --abort");

    const removeCall = execFileSyncMock.mock.calls.find(
      (c) =>
        c[0] === "git" &&
        Array.isArray(c[1]) &&
        c[1][0] === "worktree" &&
        c[1][1] === "remove",
    );
    assert.ok(removeCall, "expected worktree cleanup on cherry-pick conflict");
  });

  it("parses --full-diff and --no-cache flags and forwards ReducedSummaries and flags", async () => {
    const parsed = parsePrCliArgs(["--full-diff", "--no-cache"]);
    assert.equal(parsed.fullDiff, true);
    assert.equal(parsed.noCache, true);

    setArgs(["--dry-run", "--full-diff", "--no-cache"]);
    const hugeDiff = `diff --git a/src/A.cs b/src/A.cs\n${"+line\n".repeat(5000)}`;
    const commits = Array.from({ length: 12 }, (_, i) => `feat: commit ${i}`);
    execFileSyncMock
      .mockReturnValueOnce("feat/mega\n") // rev-parse HEAD
      .mockReturnValueOnce("") // git fetch origin main
      .mockReturnValueOnce(`${commits.join("\n")}\n`) // git log subjects
      .mockReturnValueOnce(
        [
          ...Array.from(
            { length: 80 },
            (_, i) => ` src/Mod/F${i}.cs | 20 ++--`,
          ),
          " 80 files changed, 800 insertions(+)",
        ].join("\n"),
      ) // git diff --stat
      .mockReturnValueOnce(hugeDiff); // git diff

    invokeBatchedDiffSummaryMock.mockResolvedValueOnce({
      ActionableRisks: [],
      BatchCount: 4,
      FileEntries: [
        {
          ChangeType: "feat",
          Line: "- `src/A.cs` [feat]: full line",
          Path: "src/A.cs",
          RiskArea: "",
          RiskLevel: "None",
          RiskText: "",
          Summary: "full line",
          UserImpact: "",
        },
        {
          ChangeType: "feat",
          Line: "- `src/B.cs` [feat]: full line b",
          Path: "src/B.cs",
          RiskArea: "",
          RiskLevel: "None",
          RiskText: "",
          Summary: "full line b",
          UserImpact: "",
        },
      ],
      FormattedSummaries: "- FULL UNREDUCED MAP SUMMARY",
      IntraConnections: [],
      ReducedSummaries: "- COMPACT REDUCED SUMMARY",
    });

    invokeTieredChatMock.mockResolvedValueOnce({
      Content: JSON.stringify({
        breaking_changes: [],
        feature_groups: [{ area: "Core", changes: ["Ship mega update"] }],
        new_prefabs: [],
        risks: [],
        technical_changes: [],
        title: "feat(core): ship mega update",
      }),
      Success: true,
    });

    await main();

    const mapCallArgs = invokeBatchedDiffSummaryMock.mock.calls.at(-1)?.[0] as
      | { enableFastPath?: boolean; useFileCache?: boolean }
      | undefined;
    assert.equal(mapCallArgs?.enableFastPath, false);
    assert.equal(mapCallArgs?.useFileCache, false);

    const connCallArgs = analyzeCrossFileConnectionsMock.mock.calls.at(
      -1,
    )?.[0] as { changesContext?: string; diffStat?: string } | undefined;
    assert.match(connCallArgs?.changesContext || "", /COMPACT REDUCED SUMMARY/);
    assert.match(connCallArgs?.changesContext || "", /Commit history overview/);
    assert.match(connCallArgs?.diffStat || "", /By module\/directory/);
  });

  it("parses --agent and --max-steps flags and runs agentic research without batched map-reduce", async () => {
    const parsed = parsePrCliArgs(["--agent", "--max-steps", "12"]);
    assert.equal(parsed.agent, true);
    assert.equal(parsed.maxSteps, 12);
    assert.throws(() => parsePrCliArgs(["--max-steps"]), /Missing value for/);

    invokeBatchedDiffSummaryMock.mockClear();
    runPrResearchAgentMock.mockClear();
    runPrResearchAgentMock.mockResolvedValueOnce({
      findings: "Verified Ship.cs buoyancy fix via agent.",
      stepsUsed: 3,
      toolCalls: ["list_map_modules", "read_map_module"],
    });

    setArgs(["--agent", "--max-steps", "6", "--dry-run", "--no-cache"]);
    execFileSyncMock
      .mockReturnValueOnce("feat/agent-pr\n")
      .mockReturnValueOnce("")
      .mockReturnValueOnce("fix: buoyancy\n")
      .mockReturnValueOnce(" src/Ship.cs | 10 ++--\n 1 file changed\n");
    invokeTieredChatMock.mockResolvedValueOnce({
      Content: JSON.stringify({
        breaking_changes: [],
        feature_groups: [{ area: "Ships", changes: ["Fix buoyancy"] }],
        new_prefabs: [],
        risks: [],
        technical_changes: [],
        title: "fix(ships): fix buoyancy",
      }),
      Success: true,
    });

    await main();

    assert.equal(invokeBatchedDiffSummaryMock.mock.calls.length, 0);
    assert.equal(runPrResearchAgentMock.mock.calls.length, 1);
    const agentCall = runPrResearchAgentMock.mock.calls[0]?.[0] as
      | { maxSteps?: number }
      | undefined;
    assert.equal(agentCall?.maxSteps, 6);
    const summaryPrompt = (
      invokeTieredChatMock.mock.calls.at(-1)?.[0] as
        | { userPrompt?: string }
        | undefined
    )?.userPrompt;
    assert.match(
      summaryPrompt || "",
      /Verified Ship\.cs buoyancy fix via agent/,
    );
  });

  it("parses dirty-squash flags and reads runtime config and env overrides", () => {
    const parsed = parsePrCliArgs([
      "--allow-dirty",
      "--use-squash-msg",
      "--squash-msg-file",
      "custom/msg.txt",
    ]);
    assert.equal(parsed.allowDirty, true);
    assert.equal(parsed.squashMsgFile, "custom/msg.txt");
    assert.throws(
      () => parsePrCliArgs(["--squash-msg-file"]),
      /Missing value for/,
    );
    assert.equal(parsePrCliArgs(["--ignore-dirty"]).allowDirty, true);

    assert.equal(resolvePrRuntimeConfigPath({ VITEST: "true" }), "");
    assert.ok(
      resolvePrRuntimeConfigPath({
        PR_CONFIG_PATH: "./my-pr-config.json",
      }).endsWith("my-pr-config.json"),
    );

    const tmpDir = fs.mkdtempSync(path.join(os.tmpdir(), "pr-cfg-test-"));
    try {
      const cfgPath = path.join(tmpDir, "pr-config.json");
      assert.deepEqual(loadPrRuntimeConfig(cfgPath), {});
      assert.equal(
        isDirtySquashAllowed({ allowDirty: true }, {}, cfgPath),
        true,
      );
      assert.equal(
        isDirtySquashAllowed(
          { allowDirty: false },
          { PR_ALLOW_DIRTY_SQUASH: "1" },
          cfgPath,
        ),
        true,
      );
      assert.equal(
        isDirtySquashAllowed({ allowDirty: false }, {}, cfgPath),
        false,
      );

      fs.writeFileSync(cfgPath, '{"allowDirtySquash": true}', "utf8");
      assert.equal(
        isDirtySquashAllowed({ allowDirty: false }, {}, cfgPath),
        true,
      );

      fs.writeFileSync(cfgPath, "{bad json", "utf8");
      assert.deepEqual(loadPrRuntimeConfig(cfgPath), {});
    } finally {
      fs.rmSync(tmpDir, { force: true, recursive: true });
    }
  });

  it("uses git commit-tree for dirty --squash --allow-dirty and supports live mid-run config", async () => {
    const tmpDir = fs.mkdtempSync(path.join(os.tmpdir(), "pr-dirty-squash-"));
    const prevCfg = process.env.PR_CONFIG_PATH;
    try {
      const cfgPath = path.join(tmpDir, "pr-config.json");
      const savedMsgPath = path.join(tmpDir, "saved-squash.txt");
      fs.writeFileSync(
        savedMsgPath,
        "fix(core): reused squash message\n\nTechnical Changes:\n- Kept working tree intact\n",
        "utf8",
      );
      fs.writeFileSync(cfgPath, '{"allowDirtySquash": true}', "utf8");
      process.env.PR_CONFIG_PATH = cfgPath;

      // Case 1: Dirty at startup + allowed via live config + reused saved squash message
      setArgs(["--squash", "--squash-msg-file", savedMsgPath]);
      execFileSyncMock
        .mockReturnValueOnce("feat/dirty-ok\n") // rev-parse HEAD
        .mockReturnValueOnce(" M tests/InFlightTests.cs\n") // startup status --porcelain
        .mockReturnValueOnce("") // fetch
        .mockReturnValueOnce("fix: part 1\nfix: part 2\n") // log subjects
        .mockReturnValueOnce("1 file changed\n") // diff --stat
        .mockReturnValueOnce("small diff\n") // git diff
        .mockReturnValueOnce(" M tests/InFlightTests.cs\n") // in-flight status --porcelain
        .mockReturnValueOnce("base1234\n") // merge-base
        .mockReturnValueOnce("") // git branch backup/... HEAD
        .mockReturnValueOnce("squashed5678\n") // git commit-tree HEAD^{tree}
        .mockReturnValueOnce("") // git reset --soft squashed5678
        .mockReturnValueOnce("") // git push --force-with-lease
        .mockReturnValueOnce(
          JSON.stringify({
            body: "## Description\nOld\n\n## Risks\nOld",
            number: 99,
            state: "OPEN",
            url: "https://github.com/org/repo/pull/99",
          }),
        ) // gh pr view
        .mockReturnValueOnce("") // gh pr edit
        .mockReturnValueOnce(""); // git branch -D backup/...

      invokeTieredChatMock.mockClear();
      invokeTieredChatMock.mockResolvedValueOnce({
        Content: JSON.stringify({
          breaking_changes: [],
          feature_groups: [{ area: "Core", changes: ["Fix thing"] }],
          new_prefabs: [],
          risks: [],
          technical_changes: [],
        }),
        Success: true,
      });

      await main();

      // Reused saved message -> only 1 chat call (generatePrSummary), NOT generateSquashCommitMessage
      assert.equal(invokeTieredChatMock.mock.calls.length, 1);

      const commitTreeCall = execFileSyncMock.mock.calls.find(
        (c) =>
          c[0] === "git" && Array.isArray(c[1]) && c[1][0] === "commit-tree",
      );
      assert.ok(commitTreeCall, "expected git commit-tree");
      assert.equal(commitTreeCall[1][1], "HEAD^{tree}");
      assert.equal(commitTreeCall[1][2], "-p");
      assert.equal(commitTreeCall[1][3], "base1234");

      const regularCommitCall = execFileSyncMock.mock.calls.find(
        (c) => c[0] === "git" && Array.isArray(c[1]) && c[1][0] === "commit",
      );
      assert.equal(regularCommitCall, undefined);

      const softResetCall = execFileSyncMock.mock.calls.find(
        (c) =>
          c[0] === "git" &&
          Array.isArray(c[1]) &&
          c[1][0] === "reset" &&
          c[1][1] === "--soft" &&
          c[1][2] === "squashed5678",
      );
      assert.ok(softResetCall, "expected git reset --soft squashed5678");

      // Case 2: Clean at startup, dirtied mid-run, config disallows in non-TTY -> aborts safely
      fs.writeFileSync(cfgPath, '{"allowDirtySquash": false}', "utf8");
      setArgs(["--squash", "--squash-msg-file", savedMsgPath]);
      execFileSyncMock
        .mockReturnValueOnce("feat/dirty-midrun\n") // rev-parse HEAD
        .mockReturnValueOnce("") // startup status (clean)
        .mockReturnValueOnce("") // fetch
        .mockReturnValueOnce("fix: part 1\n") // log subjects
        .mockReturnValueOnce("1 file changed\n") // diff --stat
        .mockReturnValueOnce("small diff\n") // git diff
        .mockReturnValueOnce(" M src/ModifiedMidRun.cs\n"); // in-flight status (now dirty!)
      invokeTieredChatMock.mockResolvedValueOnce({
        Content: JSON.stringify({
          breaking_changes: [],
          feature_groups: [{ area: "Core", changes: ["Fix"] }],
          new_prefabs: [],
          risks: [],
          technical_changes: [],
        }),
        Success: true,
      });

      await assert.rejects(
        () => main(),
        /became dirty with uncommitted local changes during run.*--allow-dirty --use-squash-msg/s,
      );
    } finally {
      if (prevCfg === undefined) delete process.env.PR_CONFIG_PATH;
      else process.env.PR_CONFIG_PATH = prevCfg;
      fs.rmSync(tmpDir, { force: true, recursive: true });
    }
  });

  it("builds branch-scoped aliased .pr-risks run paths so previous runs are preserved", () => {
    assert.equal(
      sanitizePrRunSlug("epic/modular lib/migration!"),
      "epic-modular-lib-migration",
    );
    assert.equal(sanitizePrRunSlug("///"), "head");

    const fixed = new Date(2026, 11, 26, 8, 35, 12);
    const paths = buildPrRunArtifactPaths("epic/modular-lib-migration", {
      now: fixed,
      repoRoot: "/repo",
    });
    assert.equal(paths.runId, "20261226-083512");
    assert.equal(paths.globalLatestDir, path.join("/repo", ".pr-risks"));
    assert.equal(
      paths.branchLatestDir,
      path.join("/repo", ".pr-risks", "runs", "epic-modular-lib-migration"),
    );
    assert.equal(
      paths.runDir,
      path.join(
        "/repo",
        ".pr-risks",
        "runs",
        "epic-modular-lib-migration",
        "20261226-083512",
      ),
    );
  });

  it("parses --use-pr-summary, --pr-summary-file, and --use-last-run combo flags", () => {
    const useSummary = parsePrCliArgs(["--use-pr-summary"]);
    assert.ok(useSummary.prSummaryFile?.endsWith("latest-pr-summary.md"));
    assert.equal(useSummary.useLastRun, false);

    const customSummary = parsePrCliArgs([
      "--pr-summary-file",
      "custom/summary.md",
    ]);
    assert.equal(customSummary.prSummaryFile, "custom/summary.md");
    assert.throws(
      () => parsePrCliArgs(["--pr-summary-file"]),
      /Missing value for/,
    );

    const lastRun = parsePrCliArgs(["--use-last-run"]);
    assert.equal(lastRun.useLastRun, true);
    assert.ok(lastRun.prSummaryFile?.endsWith("latest-pr-summary.md"));
    assert.ok(lastRun.squashMsgFile?.endsWith("latest-squash-msg.txt"));
    assert.ok(lastRun.mapFile?.endsWith("latest-map.txt"));
    assert.equal(lastRun.skipConnections, true);

    const explicitBefore = parsePrCliArgs([
      "--pr-summary-file",
      "a/pr.md",
      "--squash-msg-file",
      "a/squash.txt",
      "--map-file",
      "a/map.txt",
      "--use-last-run",
    ]);
    assert.equal(explicitBefore.prSummaryFile, "a/pr.md");
    assert.equal(explicitBefore.squashMsgFile, "a/squash.txt");
    assert.equal(explicitBefore.mapFile, "a/map.txt");

    const explicitAfter = parsePrCliArgs([
      "--use-last-run",
      "--pr-summary-file",
      "b/pr.md",
      "--squash-msg-file",
      "b/squash.txt",
      "--map-file",
      "b/map.txt",
    ]);
    assert.equal(explicitAfter.prSummaryFile, "b/pr.md");
    assert.equal(explicitAfter.squashMsgFile, "b/squash.txt");
    assert.equal(explicitAfter.mapFile, "b/map.txt");
  });

  it("parses saved PR summary markdown with title, description, and risks", () => {
    const full = parseSavedPrSummaryMarkdown(
      [
        "# refactor!: split monolith into modules",
        "",
        "## Description",
        "### ✨ User-Facing Changes",
        "- Added VehicleStation UI",
        "",
        "## Risks",
        "| Risk Description | Risk Type | Risk Level |",
        "| --- | --- | --- |",
        "| Duplicate contracts | data_corruption | 🔴 High |",
        "",
      ].join("\n"),
    );
    assert.equal(full.title, "refactor!: split monolith into modules");
    assert.equal(
      full.description,
      "### ✨ User-Facing Changes\n- Added VehicleStation UI",
    );
    assert.match(full.risksMarkdown, /Duplicate contracts/);

    const noRisks = parseSavedPrSummaryMarkdown(
      "# feat: add docking\r\n\r\n## Description\r\n- Docking UI\r\n",
    );
    assert.equal(noRisks.title, "feat: add docking");
    assert.equal(noRisks.description, "- Docking UI");
    assert.equal(noRisks.risksMarkdown, "No risks identified.");

    const plain = parseSavedPrSummaryMarkdown(
      "# chore: cleanup\n\nRemoved unused helpers.",
    );
    assert.equal(plain.title, "chore: cleanup");
    assert.equal(plain.description, "Removed unused helpers.");
    assert.equal(plain.risksMarkdown, "No risks identified.");

    const empty = parseSavedPrSummaryMarkdown("   ");
    assert.deepEqual(empty, {
      description: "",
      risksMarkdown: "No risks identified.",
      title: "",
    });
  });

  it("replays saved dry-run artifacts with zero LLM calls via --use-last-run --squash --allow-dirty", async () => {
    const tmpDir = fs.mkdtempSync(path.join(os.tmpdir(), "pr-last-run-"));
    try {
      const savedSummaryPath = path.join(tmpDir, "pr-summary.md");
      const savedSquashPath = path.join(tmpDir, "squash-msg.txt");
      fs.writeFileSync(
        savedSummaryPath,
        [
          "# refactor!: exact saved title",
          "",
          "## Description",
          "### ✨ User-Facing Changes",
          "- Exact saved description bullet",
          "",
          "## Risks",
          "| Risk Description | Risk Type | Risk Level |",
          "| --- | --- | --- |",
          "| Exact saved risk | build | 🔴 High |",
          "",
        ].join("\n"),
        "utf8",
      );
      fs.writeFileSync(
        savedSquashPath,
        "refactor!: exact saved title\n\nTechnical Changes:\n- Saved squash body\n",
        "utf8",
      );

      let capturedBody = "";
      setArgs([
        "--use-last-run",
        "--squash",
        "--allow-dirty",
        "--pr-summary-file",
        savedSummaryPath,
        "--squash-msg-file",
        savedSquashPath,
      ]);
      execFileSyncMock.mockImplementation((cmd: string, args: string[]) => {
        if (cmd === "git") {
          if (args[0] === "rev-parse" && args[1] === "--abbrev-ref") {
            return "feat/replay-last-run\n";
          }
          if (args[0] === "status") return " M tests/Wip.cs\n";
          if (args[0] === "fetch") return "";
          if (args[0] === "log") return "feat: 1\nfeat: 2\n";
          if (args[0] === "merge-base") return "base9999\n";
          if (args[0] === "branch") return "";
          if (args[0] === "commit-tree") return "squashed8888\n";
          if (args[0] === "reset") return "";
          if (args[0] === "push") return "";
        }
        if (cmd === "gh") {
          if (args[0] === "pr" && args[1] === "view") {
            throw Object.assign(new Error("no PR"), {
              status: 1,
              stderr: "no pull requests found",
            });
          }
          if (args[0] === "pr" && args[1] === "create") {
            const bodyIdx = args.indexOf("--body-file");
            if (bodyIdx >= 0 && args[bodyIdx + 1]) {
              capturedBody = fs.readFileSync(args[bodyIdx + 1], "utf8");
            }
            return "https://github.com/org/repo/pull/123\n";
          }
        }
        return "";
      });

      invokeTieredChatMock.mockClear();
      invokeBatchedDiffSummaryMock.mockClear();
      analyzeCrossFileConnectionsMock.mockClear();
      runPrResearchAgentMock.mockClear();

      await main();

      assert.equal(invokeTieredChatMock.mock.calls.length, 0);
      assert.equal(invokeBatchedDiffSummaryMock.mock.calls.length, 0);
      assert.equal(analyzeCrossFileConnectionsMock.mock.calls.length, 0);
      assert.equal(runPrResearchAgentMock.mock.calls.length, 0);

      const createCall = execFileSyncMock.mock.calls.find(
        (c) =>
          c[0] === "gh" &&
          Array.isArray(c[1]) &&
          c[1][0] === "pr" &&
          c[1][1] === "create",
      );
      assert.ok(createCall, "expected gh pr create");
      const titleIdx = createCall[1].indexOf("--title");
      assert.equal(createCall[1][titleIdx + 1], "refactor!: exact saved title");
      assert.match(capturedBody, /Exact saved description bullet/);
      assert.match(capturedBody, /Exact saved risk/);

      const commitTreeCall = execFileSyncMock.mock.calls.find(
        (c) =>
          c[0] === "git" && Array.isArray(c[1]) && c[1][0] === "commit-tree",
      );
      assert.ok(commitTreeCall, "expected git commit-tree");
      assert.equal(commitTreeCall[1][1], "HEAD^{tree}");
      assert.equal(commitTreeCall[1][3], "base9999");

      const diffCall = execFileSyncMock.mock.calls.find(
        (c) => c[0] === "git" && Array.isArray(c[1]) && c[1][0] === "diff",
      );
      assert.equal(diffCall, undefined);
    } finally {
      fs.rmSync(tmpDir, { force: true, recursive: true });
    }
  });

  it("fails fast when saved PR summary or squash message is missing for --use-pr-summary / --use-last-run", async () => {
    const tmpDir = fs.mkdtempSync(path.join(os.tmpdir(), "pr-last-run-miss-"));
    try {
      const missingSummary = path.join(tmpDir, "missing-summary.md");
      const existingSummary = path.join(tmpDir, "summary.md");
      const missingSquash = path.join(tmpDir, "missing-squash.txt");
      fs.writeFileSync(
        existingSummary,
        "# feat: saved\n\n## Description\n- Ok\n",
        "utf8",
      );

      setArgs(["--pr-summary-file", missingSummary]);
      execFileSyncMock
        .mockReturnValueOnce("feat/missing\n") // rev-parse HEAD
        .mockReturnValueOnce("") // fetch
        .mockReturnValueOnce("") // push -u origin feat/missing
        .mockReturnValueOnce("feat: 1\n"); // log subjects
      await assert.rejects(
        () => main(),
        /Saved PR summary not found.*--use-pr-summary \/ --use-last-run/,
      );

      setArgs([
        "--use-last-run",
        "--squash",
        "--allow-dirty",
        "--pr-summary-file",
        existingSummary,
        "--squash-msg-file",
        missingSquash,
      ]);
      execFileSyncMock
        .mockReturnValueOnce("feat/missing-squash\n")
        .mockReturnValueOnce(" M wip.cs\n")
        .mockReturnValueOnce("")
        .mockReturnValueOnce("feat: 1\n");
      await assert.rejects(
        () => main(),
        /Saved squash commit message not found.*--squash --dry-run/,
      );
    } finally {
      fs.rmSync(tmpDir, { force: true, recursive: true });
    }
  });
});
