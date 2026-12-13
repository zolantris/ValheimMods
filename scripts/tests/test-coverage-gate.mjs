import { describe, it } from 'node:test';
import assert from 'node:assert/strict';
import fs from 'node:fs';
import os from 'node:os';
import path from 'node:path';
import { fileURLToPath } from 'node:url';
import {
  evaluateChangedFileCoverageGate,
  formatLineRanges,
  parseArgs,
  parseCoberturaCoverage,
  resolvePathTestFilter,
  testGlobMatch,
  testPathMatchesCoveragePolicy,
} from '../test-mods.mjs';

const __filename = fileURLToPath(import.meta.url);
const __dirname = path.dirname(__filename);
const repoRoot = path.resolve(__dirname, '..', '..');

describe('Glob matching', () => {
  it('matches ** directly inside directory and nested paths', () => {
    assert.equal(
      testGlobMatch(
        'src/ValheimRAFT.Unity/Assets/ValheimVehicles/SharedScripts/ConvexHullCalculator.cs',
        'src/ValheimRAFT.Unity/Assets/ValheimVehicles/SharedScripts/**/*.cs',
      ),
      true,
    );
    assert.equal(
      testGlobMatch(
        'src/ValheimRAFT.Unity/Assets/ValheimVehicles/SharedScripts/PowerSystem/Foo.cs',
        'src/ValheimRAFT.Unity/Assets/ValheimVehicles/SharedScripts/**/*.cs',
      ),
      true,
    );
  });

  it('matches nested helpers and excludes non-matching paths', () => {
    assert.equal(testGlobMatch('src/ValheimVehicles/Helpers/MathHelper.cs', 'src/**/Helpers/**/*.cs'), true);
    assert.equal(testGlobMatch('src/ValheimVehicles/Controllers/VehicleMovementController.cs', 'src/**/Helpers/**/*.cs'), false);
    assert.equal(testGlobMatch('src/Shared/Generated/Version.cs', '**/Generated/**'), true);
  });
});

describe('Policy matching', () => {
  const includes = ['src/Shared/**/*.cs', 'src/**/Helpers/**/*.cs'];
  const excludes = ['**/Generated/**', '**/*Stub*.cs'];

  it('enforces include, exclude, and .cs extension checks', () => {
    assert.equal(testPathMatchesCoveragePolicy('src/Shared/MathHelper.cs', includes, excludes), true);
    assert.equal(testPathMatchesCoveragePolicy('src/Shared/Generated/Auto.cs', includes, excludes), false);
    assert.equal(testPathMatchesCoveragePolicy('src/Shared/LoggerStub.cs', includes, excludes), false);
    assert.equal(testPathMatchesCoveragePolicy('src/Shared/README.md', includes, excludes), false);
    assert.equal(testPathMatchesCoveragePolicy('src/ValheimRAFT/Patch.cs', includes, excludes), false);
  });

  it('repo tests/test-coverage.json enforces all src/**/*.cs files', () => {
    const repoPolicy = JSON.parse(fs.readFileSync(path.join(repoRoot, 'tests', 'test-coverage.json'), 'utf8'));
    assert.equal(
      testPathMatchesCoveragePolicy('src/ValheimVehicles/ValheimVehicles.UI/RailUIPanel.cs', repoPolicy.includePatterns, repoPolicy.excludePatterns),
      true,
    );
    assert.equal(
      testPathMatchesCoveragePolicy('src/ValheimVehicles/ValheimVehicles.Controllers/VehiclePiecesController.cs', repoPolicy.includePatterns, repoPolicy.excludePatterns),
      true,
    );
    assert.equal(
      testPathMatchesCoveragePolicy('src/ValheimVehicles/obj/Debug/Auto.cs', repoPolicy.includePatterns, repoPolicy.excludePatterns),
      false,
    );
    assert.equal(
      testPathMatchesCoveragePolicy('tests/ValheimVehicles.Tests/FooTests.cs', repoPolicy.includePatterns, repoPolicy.excludePatterns),
      false,
    );
  });
});

describe('Line range formatting', () => {
  it('formats contiguous and single line numbers', () => {
    assert.equal(formatLineRanges([10, 11, 12, 15, 20, 21]), '10-12, 15, 20-21');
    assert.equal(formatLineRanges([]), '');
  });
});

describe('Cobertura XML parsing & multi-report merging', () => {
  it('merges max hits across multiple Cobertura reports', () => {
    const tempDir = fs.mkdtempSync(path.join(os.tmpdir(), 'valheim-cov-test-'));
    try {
      const xml1 = path.join(tempDir, 'cov1.xml');
      const xml2 = path.join(tempDir, 'cov2.xml');
      const fakeRoot = repoRoot.replace(/\\/g, '/');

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
        'utf8',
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
        'utf8',
      );

      const parsed = parseCoberturaCoverage([xml1, xml2], repoRoot);
      assert.equal(parsed.TotalLines, 4);
      assert.equal(parsed.TotalCovered, 4);
      assert.equal(parsed.TotalPercent, 100.0);
    } finally {
      fs.rmSync(tempDir, { recursive: true, force: true });
    }
  });
});

describe('Changed-file coverage gate', () => {
  const includes = ['src/Shared/**/*.cs', 'src/**/Helpers/**/*.cs'];
  const excludes = ['**/Generated/**', '**/*Stub*.cs'];
  const covMap = {
    'src/Shared/High.cs': { File: 'src/Shared/High.cs', CoveredLines: 96, TotalLines: 100, Percent: 96.0, UncoveredRanges: '10-13' },
    'src/Shared/Mid.cs': { File: 'src/Shared/Mid.cs', CoveredLines: 92, TotalLines: 100, Percent: 92.0, UncoveredRanges: '1-8' },
    'src/Shared/Low.cs': { File: 'src/Shared/Low.cs', CoveredLines: 80, TotalLines: 100, Percent: 80.0, UncoveredRanges: '1-20' },
  };

  it('passes when all matched changed files >= 90% and warns below 95%', () => {
    const res = evaluateChangedFileCoverageGate({
      changedFiles: ['src/Shared/High.cs', 'src/Shared/Mid.cs', 'src/ValheimRAFT/Ignored.cs'],
      coverageByFile: covMap,
      includePatterns: includes,
      excludePatterns: excludes,
      minCoverage: 90,
      targetCoverage: 95,
    });
    assert.equal(res.Passed, true);
    assert.equal(res.EvaluatedFiles.length, 2);
    assert.equal(res.Warnings, 1);
  });

  it('fails when matched changed file is below minimum', () => {
    const res = evaluateChangedFileCoverageGate({
      changedFiles: ['src/Shared/Low.cs'],
      coverageByFile: covMap,
      includePatterns: includes,
      excludePatterns: excludes,
      minCoverage: 90,
      targetCoverage: 95,
    });
    assert.equal(res.Passed, false);
    assert.equal(res.EvaluatedFiles[0].Status, 'FAIL_BELOW_MIN');
  });

  it('fails when matched changed file has no coverage entry', () => {
    const res = evaluateChangedFileCoverageGate({
      changedFiles: ['src/Shared/BrandNewUntested.cs'],
      coverageByFile: covMap,
      includePatterns: includes,
      excludePatterns: excludes,
      minCoverage: 90,
      targetCoverage: 95,
    });
    assert.equal(res.Passed, false);
    assert.equal(res.EvaluatedFiles[0].Status, 'FAIL_UNCOVERED');
  });

  it('skips files marked with [ExcludeFromCodeCoverage] when uninstrumented', () => {
    const tempDir = fs.mkdtempSync(path.join(os.tmpdir(), 'valheim-excl-test-'));
    try {
      const uiDir = path.join(tempDir, 'src', 'Shared');
      fs.mkdirSync(uiDir, { recursive: true });
      fs.writeFileSync(
        path.join(uiDir, 'UnityAdapter.cs'),
        'using System.Diagnostics.CodeAnalysis;\n[ExcludeFromCodeCoverage]\npublic class UnityAdapter {}\n',
        'utf8',
      );
      const res = evaluateChangedFileCoverageGate({
        changedFiles: ['src/Shared/UnityAdapter.cs'],
        coverageByFile: covMap,
        includePatterns: includes,
        excludePatterns: excludes,
        minCoverage: 90,
        targetCoverage: 95,
        repoRoot: tempDir,
      });
      assert.equal(res.Passed, true);
      assert.equal(res.EvaluatedFiles[0].Status, 'EXCLUDED');
    } finally {
      fs.rmSync(tempDir, { recursive: true, force: true });
    }
  });
});

describe('Path-scoped test filter resolution', () => {
  const vvTestsDir = path.join(repoRoot, 'tests', 'ValheimVehicles.Tests');

  it('resolves directory, source file, untested file, and test file scopes', () => {
    const zdoDirRes = resolvePathTestFilter(path.join(repoRoot, 'src', 'ZdoWatcher'), repoRoot, vvTestsDir);
    assert.equal(zdoDirRes.IsTestPath, false);
    assert.ok(zdoDirRes.MatchedTestFiles.length >= 6);
    assert.ok(zdoDirRes.Filter.includes('ZdoUtilsTests'));

    const zdoFileRes = resolvePathTestFilter(path.join(repoRoot, 'src', 'ZdoWatcher', 'ZdoWatcher.Utils', 'ZdoUtils.cs'), repoRoot, vvTestsDir);
    assert.ok(zdoFileRes.MatchedTestFiles.length >= 1);
    assert.ok(zdoFileRes.Filter.includes('FullyQualifiedName~ZdoUtilsTests'));

    const noTestRes = resolvePathTestFilter(path.join(repoRoot, 'src', 'ZdoWatcher', 'ZdoWatcherPlugin.cs'), repoRoot, vvTestsDir);
    assert.equal(noTestRes.MatchedTestFiles.length, 0);
    assert.equal(noTestRes.Filter, '');

    const testPathRes = resolvePathTestFilter(path.join(repoRoot, 'tests', 'ValheimVehicles.Tests', 'ZdoWatcher', 'ZdoUtilsTests.cs'), repoRoot, vvTestsDir);
    assert.equal(testPathRes.IsTestPath, true);
    assert.equal(testPathRes.Filter, 'FullyQualifiedName~ZdoUtilsTests');
  });
});

describe('CLI argument parsing', () => {
  it('parses both kebab-case and PowerShell-style flags', () => {
    const opts = parseArgs(['--project', 'ValheimVehicles.Tests', '-Configuration', 'Release', '--coverage-details', '--min-coverage', '92']);
    assert.equal(opts.project, 'ValheimVehicles.Tests');
    assert.equal(opts.configuration, 'Release');
    assert.equal(opts.coverageDetails, true);
    assert.equal(opts.minCoverage, 92);
  });
});
