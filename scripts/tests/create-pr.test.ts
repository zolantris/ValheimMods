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
  sortDiffByPriorityMock: vi.fn((diff: string) => diff),
}));

vi.mock("node:child_process", () => ({
  execFileSync: execFileSyncMock,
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
  buildSquashBackupBranchName,
  formatBulletLines,
  formatPrDescriptionMarkdown,
  formatRiskLevelBadge,
  formatRisksMarkdown,
  formatSquashCommitMessage,
  getDefaultPrTitle,
  main,
  parsePrCliArgs,
  replaceMarkerOrHeadingSection,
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
    assert.ok(deleteBackupCall, "expected backup branch cleanup after PR update");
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
      /Restore with: git reset --hard backup\/pre-squash-feat-fail-push-/,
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
    assert.match(stdoutChunks.join(""), /Created PR: https:\/\/github\.com\/org\/repo\/pull\/100/);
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
      FormattedContext: "Cross-file connections & implications:\n- [api_contract | Medium] `src/A.cs` <-> `src/B.cs`: A calls B",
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
      FormattedContext: "Cross-file connections & implications:\n- [data_zdo | High] `src/A.cs` <-> `src/B.cs`",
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
          risks: [],
          technical_changes: ["Add cross-file analysis"],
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
    assert.match(squashCall.userPrompt, /Cross-file connections & implications:/);
    assert.match(prCall.userPrompt, /Cross-file connections & implications:/);
  });
});
