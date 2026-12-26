import fs from "node:fs";
import os from "node:os";
import path from "node:path";
import { describe, expect, it } from "vitest";
import {
  compareSnapshotDirectories,
  diffPublicApiSnapshots,
  parseArgs,
  parseSnapshotText,
} from "../check-public-api.mjs";

describe("check-public-api", () => {
  it("parses snapshot text ignoring comments and blank lines", () => {
    const parsed = parseSnapshotText("# header\n\nT|Foo|class\n  M|Foo.Bar()->System.Void  \n");
    expect([...parsed]).toEqual(["T|Foo|class", "M|Foo.Bar()->System.Void"]);
  });

  it("allows purely additive changes and flags removals or signature changes", () => {
    const baseline = [
      "T|Zolantris.ModUtils.Api|class",
      "F|Zolantris.ModUtils.Api.Speed|System.Single|inst",
      "M|Zolantris.ModUtils.Api.Run(System.Int32)->System.Void",
    ].join("\n");

    const additive = [
      baseline,
      "M|Zolantris.ModUtils.Api.Run(System.Int32,System.Boolean)->System.Void",
    ].join("\n");

    const okDiff = diffPublicApiSnapshots(baseline, additive);
    expect(okDiff.ok).toBe(true);
    expect(okDiff.breaking).toEqual([]);
    expect(okDiff.added).toEqual([
      "M|Zolantris.ModUtils.Api.Run(System.Int32,System.Boolean)->System.Void",
    ]);

    const breaking = [
      "T|Zolantris.ModUtils.Api|class",
      "P|Zolantris.ModUtils.Api.Speed|System.Single|get=True|set=True",
      "M|Zolantris.ModUtils.Api.Run(System.Int32,System.Boolean[opt])->System.Void",
    ].join("\n");

    const failDiff = diffPublicApiSnapshots(baseline, breaking);
    expect(failDiff.ok).toBe(false);
    expect(failDiff.breaking).toEqual([
      "F|Zolantris.ModUtils.Api.Speed|System.Single|inst",
      "M|Zolantris.ModUtils.Api.Run(System.Int32)->System.Void",
    ]);
  });

  it("compares multi-assembly snapshot directories and parses CLI flags", () => {
    const tmpRoot = fs.mkdtempSync(path.join(os.tmpdir(), "vv-api-cmp-"));
    try {
      const baseDir = path.join(tmpRoot, "base");
      const currDir = path.join(tmpRoot, "curr");
      fs.mkdirSync(baseDir, { recursive: true });
      fs.mkdirSync(currDir, { recursive: true });

      fs.writeFileSync(path.join(baseDir, "ConvexHullLib.api.txt"), "T|Hull|class\n");
      fs.writeFileSync(path.join(currDir, "ConvexHullLib.api.txt"), "T|Hull|class\nM|Hull.New()->System.Void\n");

      const pass = compareSnapshotDirectories(baseDir, currDir, ["ConvexHullLib", "Zolantris.ModUtils"]);
      expect(pass.ok).toBe(true);
      expect(pass.results[0].added).toHaveLength(1);
      expect(pass.results[1].skipped).toBe(true);

      fs.writeFileSync(path.join(baseDir, "Zolantris.ModUtils.api.txt"), "T|Util|class\n");
      const failMissing = compareSnapshotDirectories(baseDir, currDir, ["ConvexHullLib", "Zolantris.ModUtils"]);
      expect(failMissing.ok).toBe(false);
      expect(failMissing.results[1].ok).toBe(false);

      expect(
        parseArgs([
          "--baseline-dir",
          "prev",
          "--current-dir",
          "next",
          "--export-dir",
          "out",
          "--from-github-release",
          "ValheimVehicles-Suite-v7.0.0",
          "--no-build",
          "--allow-breaking",
        ]),
      ).toMatchObject({
        baselineDir: "prev",
        currentDir: "next",
        exportDir: "out",
        fromGithubRelease: "ValheimVehicles-Suite-v7.0.0",
        noBuild: true,
        allowBreaking: true,
      });
    } finally {
      fs.rmSync(tmpRoot, { recursive: true, force: true });
    }
  });
});
