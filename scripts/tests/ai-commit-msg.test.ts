import fs from "node:fs";
import os from "node:os";
import path from "node:path";
import { afterEach, beforeEach, describe, expect, it, vi } from "vitest";

const {
  analyzeCrossFileConnectionsMock,
  execFileSyncMock,
  invokeBatchedDiffSummaryMock,
  invokeTieredChatMock,
  invokePerFileDiffSummaryMock,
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
  invokeBatchedDiffSummaryMock: vi.fn(),
  invokePerFileDiffSummaryMock: vi.fn(),
  invokeTieredChatMock: vi.fn(),
}));

vi.mock("node:child_process", () => ({
  execFileSync: execFileSyncMock,
}));

vi.mock("../ai-ollama-tier.ts", async () => {
  const actual = await vi.importActual<typeof import("../ai-ollama-tier.ts")>(
    "../ai-ollama-tier.ts",
  );
  return {
    ...actual,
    analyzeCrossFileConnections: analyzeCrossFileConnectionsMock,
    invokeBatchedDiffSummary: invokeBatchedDiffSummaryMock,
    invokePerFileDiffSummary: invokePerFileDiffSummaryMock,
    invokeTieredChat: invokeTieredChatMock,
  };
});

import { main, parseArgs, runGit } from "../ai-commit-msg.ts";

class ExitError extends Error {
  code: number;
  constructor(code: number) {
    super(`process.exit(${code})`);
    this.code = code;
  }
}

describe("ai-commit-msg.ts", () => {
  let stdoutSpy: ReturnType<typeof vi.spyOn>;
  let stderrSpy: ReturnType<typeof vi.spyOn>;
  let exitSpy: ReturnType<typeof vi.spyOn>;

  beforeEach(() => {
    vi.clearAllMocks();
    stdoutSpy = vi
      .spyOn(process.stdout, "write")
      .mockImplementation(() => true);
    stderrSpy = vi
      .spyOn(process.stderr, "write")
      .mockImplementation(() => true);
    exitSpy = vi.spyOn(process, "exit").mockImplementation(((
      code?: number | string | null,
    ) => {
      throw new ExitError(Number(code ?? 0));
    }) as never);
  });

  afterEach(() => {
    stdoutSpy.mockRestore();
    stderrSpy.mockRestore();
    exitSpy.mockRestore();
  });

  it("parses CLI flags including PowerShell aliases", () => {
    expect(
      parseArgs([
        "--commit-msg-file",
        ".git/COMMIT_EDITMSG",
        "--commit-source",
        "message",
        "--commit",
        "--verbose",
      ]),
    ).toEqual({
      allGpu: false,
      commit: true,
      commitMsgFile: ".git/COMMIT_EDITMSG",
      commitSource: "message",
      verbose: true,
    });

    expect(
      parseArgs([
        "-CommitMsgFile",
        "msg.txt",
        "-CommitSource",
        "template",
        "-Commit",
        "-Verbose",
        "-AllGPU",
      ]),
    ).toEqual({
      allGpu: true,
      commit: true,
      commitMsgFile: "msg.txt",
      commitSource: "template",
      verbose: true,
    });

    // Trailing flags without values fall back to empty strings
    expect(parseArgs(["--commit-msg-file"]).commitMsgFile).toBe("");
    expect(parseArgs(["--commit-source"]).commitSource).toBe("");
  });

  it("runGit returns output or empty string on error", () => {
    execFileSyncMock.mockReturnValueOnce("file.ts\n");
    expect(runGit(["status"])).toBe("file.ts\n");

    execFileSyncMock.mockImplementationOnce(() => {
      throw new Error("boom");
    });
    expect(runGit(["status"])).toBe("");
  });

  it("exits 0 when hook mode file does not exist or no staged changes exist", async () => {
    await expect(
      main(["--commit-msg-file", "does-not-exist-xyz"]),
    ).rejects.toMatchObject({ code: 0 });

    execFileSyncMock.mockReturnValueOnce("   ");
    await expect(main([])).rejects.toMatchObject({ code: 0 });
    expect(stderrSpy).toHaveBeenCalledWith(
      expect.stringContaining("No staged changes"),
    );
  });

  it("handles AI failure, invalid JSON, invalid type, bad subject, and refusal", async () => {
    const setupStaged = () => {
      execFileSyncMock
        .mockReturnValueOnce(" src/a.ts | 2 +-\n")
        .mockReturnValueOnce("src/a.ts\n")
        .mockReturnValueOnce("diff --git a/src/a.ts b/src/a.ts\n+hello\n");
      invokeBatchedDiffSummaryMock.mockResolvedValueOnce(null);
    };

    // AI failure
    setupStaged();
    invokeTieredChatMock.mockResolvedValueOnce({
      Content: "",
      Error: "timeout",
      Model: "qwen",
      Success: false,
    });
    await expect(main([])).rejects.toMatchObject({ code: 0 });
    expect(stderrSpy).toHaveBeenCalledWith(expect.stringContaining("timeout"));

    // Invalid JSON
    setupStaged();
    invokeTieredChatMock.mockResolvedValueOnce({
      Content: "{bad",
      Error: "",
      Model: "qwen",
      Success: true,
    });
    await expect(main([])).rejects.toMatchObject({ code: 0 });
    expect(stderrSpy).toHaveBeenCalledWith(
      expect.stringContaining("Could not parse JSON"),
    );

    // Empty object (missing type/scope/subject/body)
    setupStaged();
    invokeTieredChatMock.mockResolvedValueOnce({
      Content: JSON.stringify({}),
      Error: "",
      Model: "qwen",
      Success: true,
    });
    await expect(main([])).rejects.toMatchObject({ code: 0 });

    // Invalid type
    setupStaged();
    invokeTieredChatMock.mockResolvedValueOnce({
      Content: JSON.stringify({
        body: "",
        breaking: false,
        scope: "cli",
        subject: "do thing",
        type: "invalid",
      }),
      Error: "",
      Model: "qwen",
      Success: true,
    });
    await expect(main([])).rejects.toMatchObject({ code: 0 });
    expect(stderrSpy).toHaveBeenCalledWith(
      expect.stringContaining("Invalid commit type"),
    );

    // Empty subject
    setupStaged();
    invokeTieredChatMock.mockResolvedValueOnce({
      Content: JSON.stringify({
        body: "",
        breaking: false,
        scope: "cli",
        subject: "",
        type: "fix",
      }),
      Error: "",
      Model: "qwen",
      Success: true,
    });
    await expect(main([])).rejects.toMatchObject({ code: 0 });
    expect(stderrSpy).toHaveBeenCalledWith(
      expect.stringContaining("Subject failed sanity check"),
    );

    // Refusal
    setupStaged();
    invokeTieredChatMock.mockResolvedValueOnce({
      Content: JSON.stringify({
        body: "",
        breaking: false,
        scope: "cli",
        subject: "I cannot generate a commit message",
        type: "fix",
      }),
      Error: "",
      Model: "qwen",
      Success: true,
    });
    await expect(main([])).rejects.toMatchObject({ code: 0 });
    expect(stderrSpy).toHaveBeenCalledWith(
      expect.stringContaining("Refusal/chatter detected"),
    );
  });

  it("writes formatted commit message to stdout, supports --commit, and strips invalid scopes", async () => {
    execFileSyncMock
      .mockReturnValueOnce(" src/a.ts | 2 +-\n")
      .mockReturnValueOnce("src/a.ts\n")
      .mockReturnValueOnce("diff --git a/src/a.ts b/src/a.ts\n+hello\n");
    invokeBatchedDiffSummaryMock.mockResolvedValueOnce({
      ActionableRisks: [],
      BatchCount: 1,
      FileEntries: [],
      FormattedSummaries: "src/a.ts: added hello",
      IntraConnections: [],
    });
    invokeTieredChatMock.mockResolvedValueOnce({
      Content: JSON.stringify({
        body: "- add hello\n- add tests",
        breaking: true,
        scope: "invalid scope with spaces!",
        subject: "feat(cli): add hello world.",
        type: "feat",
      }),
      Error: "",
      Model: "qwen",
      Success: true,
    });

    await main([]);
    expect(stdoutSpy).toHaveBeenCalledWith(
      "feat!: add hello world\n\n- add hello\n- add tests\n",
    );

    // With --commit
    execFileSyncMock
      .mockReturnValueOnce(" src/a.ts | 2 +-\n")
      .mockReturnValueOnce("src/a.ts\n")
      .mockReturnValueOnce("diff --git a/src/a.ts b/src/a.ts\n+hello\n")
      .mockReturnValueOnce("");
    invokePerFileDiffSummaryMock.mockResolvedValueOnce("");
    invokeTieredChatMock.mockResolvedValueOnce({
      Content: JSON.stringify({
        body: "",
        breaking: false,
        scope: "cli",
        subject: "fix bug",
        type: "fix",
      }),
      Error: "",
      Model: "qwen",
      Success: true,
    });

    await main(["--commit"]);
    expect(execFileSyncMock).toHaveBeenCalledWith(
      "git",
      ["commit", "--no-verify", "-m", "fix(cli): fix bug"],
      { stdio: "inherit" },
    );
  });

  it("updates COMMIT_EDITMSG in hook mode and preserves comments + writes marker", async () => {
    const tmpDir = fs.mkdtempSync(path.join(os.tmpdir(), "ai-commit-test-"));
    try {
      const msgFile = path.join(tmpDir, "COMMIT_EDITMSG");
      fs.writeFileSync(
        msgFile,
        "draft message\n# Please enter the commit message\n# Changes to be committed:\n",
        "utf8",
      );

      execFileSyncMock
        .mockReturnValueOnce(" src/a.ts | 2 +-\n")
        .mockReturnValueOnce("src/a.ts\n")
        .mockReturnValueOnce("diff --git a/src/a.ts b/src/a.ts\n+hello\n")
        .mockReturnValueOnce(`${tmpDir}\n`);
      invokeBatchedDiffSummaryMock.mockResolvedValueOnce(null);
      invokeTieredChatMock.mockResolvedValueOnce({
        Content: JSON.stringify({
          body: "",
          breaking: false,
          scope: "cli",
          subject: "refine commit hook",
          type: "fix",
        }),
        Error: "",
        Model: "qwen",
        Success: true,
      });

      await main(["--commit-msg-file", msgFile]);

      const written = fs.readFileSync(msgFile, "utf8");
      expect(written).toContain("fix(cli): refine commit hook");
      expect(written).toContain("# Please enter the commit message");
      expect(
        fs.readFileSync(path.join(tmpDir, ".ai-commit-modified"), "utf8"),
      ).toBe("draft message");
    } finally {
      fs.rmSync(tmpDir, { force: true, recursive: true });
    }
  });

  it("truncates oversized diffs and handles hook mode with no staged changes", async () => {
    const tmpDir = fs.mkdtempSync(path.join(os.tmpdir(), "ai-commit-trunc-"));
    const prevMax = process.env.AI_COMMIT_MAX_DIFF_CHARS;
    try {
      const msgFile = path.join(tmpDir, "COMMIT_EDITMSG");
      fs.writeFileSync(msgFile, "# comment only\n", "utf8");

      // Hook mode with no staged changes exits silently
      execFileSyncMock.mockReturnValueOnce("");
      await expect(main(["--commit-msg-file", msgFile])).rejects.toMatchObject({
        code: 0,
      });

      // Oversized diff truncation branch
      process.env.AI_COMMIT_MAX_DIFF_CHARS = "10";
      execFileSyncMock
        .mockReturnValueOnce(" src/a.ts | 100 ++\n")
        .mockReturnValueOnce("src/a.ts\n")
        .mockReturnValueOnce(
          "diff --git a/src/a.ts b/src/a.ts\n+0123456789abcdef\n",
        );
      invokeBatchedDiffSummaryMock.mockResolvedValueOnce(null);
      invokeTieredChatMock.mockResolvedValueOnce({
        Content: JSON.stringify({
          body: "",
          breaking: false,
          scope: "",
          subject: "handle large diff",
          type: "chore",
        }),
        Success: true,
      });
      await main([]);
      const userPrompt = (
        invokeTieredChatMock.mock.calls[0]?.[0] as { userPrompt: string }
      ).userPrompt;
      expect(userPrompt).toContain("[diff truncated at 10 chars]");
    } finally {
      if (prevMax === undefined) delete process.env.AI_COMMIT_MAX_DIFF_CHARS;
      else process.env.AI_COMMIT_MAX_DIFF_CHARS = prevMax;
      fs.rmSync(tmpDir, { force: true, recursive: true });
    }
  });

  it("includes cross-file connections in commit prompt for multi-file batched diffs", async () => {
    execFileSyncMock
      .mockReturnValueOnce(" src/A.ts | 10 +\n src/B.ts | 5 +\n")
      .mockReturnValueOnce("src/A.ts\nsrc/B.ts\n")
      .mockReturnValueOnce("diff --git a/src/A.ts b/src/A.ts\n+a\ndiff --git a/src/B.ts b/src/B.ts\n+b\n");

    invokeBatchedDiffSummaryMock.mockResolvedValueOnce({
      ActionableRisks: [],
      BatchCount: 1,
      FileEntries: [
        {
          ChangeType: "fix",
          Line: "- `src/A.ts` [fix]: fixed bug",
          Path: "src/A.ts",
          RiskArea: "",
          RiskLevel: "None",
          RiskText: "",
          Summary: "fixed bug",
          UserImpact: "",
        },
        {
          ChangeType: "test",
          Line: "- `src/B.ts` [test]: added test",
          Path: "src/B.ts",
          RiskArea: "",
          RiskLevel: "None",
          RiskText: "",
          Summary: "added test",
          UserImpact: "",
        },
      ],
      FormattedSummaries: "- `src/A.ts` [fix]: fixed bug\n- `src/B.ts` [test]: added test",
      IntraConnections: [],
    });
    analyzeCrossFileConnectionsMock.mockResolvedValueOnce({
      Connections: [
        {
          ConnectionType: "test_coverage",
          Files: ["src/A.ts", "src/B.ts"],
          Implication: "B verifies A fix",
          RiskLevel: "None",
          Summary: "Test pair",
        },
      ],
      Error: "",
      FormattedContext: "Cross-file connections & implications:\n- [test_coverage] `src/A.ts` <-> `src/B.ts`: Test pair | Implication: B verifies A fix",
      Model: "intra-batch",
      Success: true,
      SystemImplications: [],
      Target: "local",
      Tier: "Batch",
    });
    invokeTieredChatMock.mockResolvedValueOnce({
      Content: JSON.stringify({
        body: "",
        breaking: false,
        scope: "scripts",
        subject: "fix bug in A with regression test",
        type: "fix",
      }),
      Success: true,
    });

    await main([]);
    const userPrompt = (
      invokeTieredChatMock.mock.calls[0]?.[0] as { userPrompt: string }
    ).userPrompt;
    expect(userPrompt).toContain("Cross-file connections & implications:");
    expect(userPrompt).toContain("B verifies A fix");
  });
});
