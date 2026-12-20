import fs from "node:fs";
import os from "node:os";
import path from "node:path";
import { afterEach, beforeEach, describe, expect, it, vi } from "vitest";

const { execFileSyncMock, invokeTieredChatMock, executeResearchToolMock } =
  vi.hoisted(() => ({
    execFileSyncMock: vi.fn(),
    executeResearchToolMock: vi.fn(),
    invokeTieredChatMock: vi.fn(),
  }));

vi.mock("node:child_process", () => ({
  execFileSync: execFileSyncMock,
}));

vi.mock("../ai-ollama-tier.ts", () => ({
  invokeTieredChat: invokeTieredChatMock,
}));

vi.mock("../mcp/repo-research-tools.ts", () => ({
  executeResearchTool: executeResearchToolMock,
  RESEARCH_TOOL_DEFINITIONS: [
    {
      description: "Read a file snippet",
      inputSchema: { properties: { path: { type: "string" } } },
      name: "read_file",
    },
  ],
}));

import {
  main,
  parseArgs,
  printHelp,
  runGit,
  runResearchLoop,
  tryExtractJsonObject,
} from "../ai-changelog.ts";

class ExitError extends Error {
  code: number;
  constructor(code: number) {
    super(`process.exit(${code})`);
    this.code = code;
  }
}

describe("ai-changelog.ts", () => {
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

  it("parses CLI flags including PowerShell aliases and clamps max-steps", () => {
    const opts = parseArgs([
      "--from",
      "v5.0.0",
      "--to",
      "v6.0.0",
      "--version",
      "v6.0.0",
      "--notes",
      "Big release",
      "--notes-file",
      "notes.md",
      "--out",
      "out.md",
      "--no-research",
      "--max-steps",
      "99",
      "--verbose",
      "-h",
    ]);
    expect(opts).toEqual({
      fromRef: "v5.0.0",
      help: true,
      maxSteps: 15,
      notes: "Big release",
      notesFile: "notes.md",
      outFile: "out.md",
      research: false,
      toRef: "v6.0.0",
      verbose: true,
      version: "v6.0.0",
    });

    const psOpts = parseArgs([
      "-From",
      "a",
      "-To",
      "b",
      "-Version",
      "v1",
      "-Notes",
      "n",
      "-NotesFile",
      "f",
      "-Out",
      "o",
      "-NoResearch",
      "-MaxSteps",
      "0",
      "-Verbose",
      "-Help",
    ]);
    expect(psOpts.maxSteps).toBe(6);
    expect(psOpts.help).toBe(true);
    expect(psOpts.research).toBe(false);

    // Trailing flags without values fall back to defaults
    expect(parseArgs(["--from"]).fromRef).toBe("");
    expect(parseArgs(["--to"]).toRef).toBe("HEAD");
    expect(parseArgs(["--version"]).version).toBe("v6.x.x");
    expect(parseArgs(["--notes"]).notes).toBe("");
    expect(parseArgs(["--notes-file"]).notesFile).toBe("");
    expect(parseArgs(["--out"]).outFile).toBe("");
    expect(parseArgs(["--max-steps"]).maxSteps).toBe(6);
  });

  it("prints help text to stdout", () => {
    printHelp();
    expect(stdoutSpy).toHaveBeenCalledWith(
      expect.stringContaining("node scripts/ai-changelog.ts"),
    );
  });

  it("extracts JSON objects from raw or fenced text and returns null on invalid input", () => {
    expect(tryExtractJsonObject('{"done": true, "findings": "ok"}')).toEqual({
      done: true,
      findings: "ok",
    });
    expect(
      tryExtractJsonObject('Here:\n```json\n{"tool": "read_file"}\n```'),
    ).toEqual({ tool: "read_file" });
    expect(tryExtractJsonObject("no braces here")).toBeNull();
    expect(tryExtractJsonObject("{invalid json}")).toBeNull();
  });

  it("runGit returns trimmed stdout or empty string on error", () => {
    execFileSyncMock.mockReturnValueOnce("  abc123  \n");
    expect(runGit(["rev-parse", "HEAD"])).toBe("abc123");

    execFileSyncMock.mockImplementationOnce(() => {
      throw new Error("git failed");
    });
    expect(runGit(["rev-parse", "HEAD"])).toBe("");
  });

  it("runResearchLoop executes tools and returns findings when done", async () => {
    invokeTieredChatMock
      .mockResolvedValueOnce({
        Content: '{"tool": "read_file", "args": {"path": "src/A.cs"}}',
      })
      .mockResolvedValueOnce({
        Content: '{"done": true, "findings": "- Added rail network"}',
      });
    executeResearchToolMock.mockReturnValueOnce("file contents");

    const findings = await runResearchLoop({
      architectNotes: "Rails are cool",
      commitLog: "- 2026-01-01 | abc | feat: rails",
      maxSteps: 3,
      modelOverride: "",
      range: "v1..HEAD",
      tiersFile: "",
      timeoutSec: 60,
      verbose: true,
      version: "v2.0.0",
    });

    expect(executeResearchToolMock).toHaveBeenCalledWith("read_file", {
      path: "src/A.cs",
    });
    expect(findings).toBe("- Added rail network");
  });

  it("runResearchLoop breaks on non-JSON or missing tool name and falls back to scratchpad", async () => {
    invokeTieredChatMock
      .mockResolvedValueOnce({
        Content: '{"tool": "read_file", "args": {}}',
      })
      .mockResolvedValueOnce({
        Content: "not json at all",
      });
    executeResearchToolMock.mockReturnValueOnce("tool output");

    const res1 = await runResearchLoop({
      architectNotes: "",
      commitLog: "- commit",
      maxSteps: 2,
      modelOverride: "",
      range: "HEAD",
      tiersFile: "",
      timeoutSec: 30,
      verbose: true,
      version: "v1",
    });
    expect(res1).toContain("### Step 1: read_file({})");

    invokeTieredChatMock.mockResolvedValueOnce({
      Content: '{"done": false}',
    });
    const res2 = await runResearchLoop({
      architectNotes: "",
      commitLog: "- commit",
      maxSteps: 1,
      modelOverride: "",
      range: "HEAD",
      tiersFile: "",
      timeoutSec: 30,
      verbose: false,
      version: "v1",
    });
    expect(res2).toBe("");
  });

  it("main exits 0 on --help", async () => {
    await expect(main(["--help"])).rejects.toMatchObject({ code: 0 });
    expect(stdoutSpy).toHaveBeenCalled();
  });

  it("main exits 1 when no commits found", async () => {
    execFileSyncMock.mockReturnValueOnce("");
    await expect(main(["--from", "v1"])).rejects.toMatchObject({ code: 1 });
    expect(stderrSpy).toHaveBeenCalledWith(
      expect.stringContaining("No commits found"),
    );
  });

  it("main exits 1 when notes-file does not exist", async () => {
    execFileSyncMock.mockReturnValueOnce("- 2026-01-01 | abc | feat: test");
    await expect(
      main(["--notes-file", "nonexistent-notes-file-xyz.md"]),
    ).rejects.toMatchObject({ code: 1 });
    expect(stderrSpy).toHaveBeenCalledWith(
      expect.stringContaining("Notes file not found"),
    );
  });

  it("main exits 1 when Ollama returns empty response", async () => {
    execFileSyncMock.mockReturnValueOnce("- 2026-01-01 | abc | feat: test");
    invokeTieredChatMock.mockResolvedValueOnce({ Content: "   " });

    await expect(main(["--no-research"])).rejects.toMatchObject({ code: 1 });
    expect(stderrSpy).toHaveBeenCalledWith(
      expect.stringContaining("empty response"),
    );
  });

  it("main writes changelog to stdout and supports notes-file + out file + research", async () => {
    const tmpDir = fs.mkdtempSync(path.join(os.tmpdir(), "ai-changelog-test-"));
    try {
      const notesPath = path.join(tmpDir, "notes.md");
      const outPath = path.join(tmpDir, "sub", "CHANGELOG.md");
      fs.writeFileSync(notesPath, "Architect file notes", "utf8");

      execFileSyncMock.mockReturnValueOnce("- 2026-01-01 | abc | feat: rails");
      invokeTieredChatMock
        .mockResolvedValueOnce({
          Content: '{"done": true, "findings": "- Verified rails"}',
        })
        .mockResolvedValueOnce({
          Content: "# Release v6.0.0\n\nAwesome features!",
        });

      await main([
        "--from",
        "v5.0.0",
        "--version",
        "v6.0.0",
        "--notes",
        "Inline notes",
        "--notes-file",
        notesPath,
        "--out",
        outPath,
      ]);

      expect(fs.readFileSync(outPath, "utf8")).toBe(
        "# Release v6.0.0\n\nAwesome features!\n",
      );

      // Stdout mode without --out
      execFileSyncMock.mockReturnValueOnce("- 2026-01-01 | abc | fix: bug");
      invokeTieredChatMock.mockResolvedValueOnce({
        Content: "# Release v6.0.1",
      });
      await main(["--no-research"]);
      expect(stdoutSpy).toHaveBeenCalledWith("# Release v6.0.1\n");

      // Notes-file only (no inline --notes) + done with empty findings
      execFileSyncMock.mockReturnValueOnce("- 2026-01-01 | abc | feat: x");
      invokeTieredChatMock
        .mockResolvedValueOnce({
          Content: '{"done": true, "findings": ""}',
        })
        .mockResolvedValueOnce({
          Content: "# Release v6.0.2",
        });
      await main(["--notes-file", notesPath]);
      expect(stdoutSpy).toHaveBeenCalledWith("# Release v6.0.2\n");
    } finally {
      fs.rmSync(tmpDir, { force: true, recursive: true });
    }
  });
});
