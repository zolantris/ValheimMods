import { describe, it } from 'node:test';
import assert from 'node:assert/strict';
import fs from 'node:fs';
import os from 'node:os';
import path from 'node:path';
import {
  computeVramSafeConcurrency,
  estimateKvCachePerSlotGb,
  estimateModelVramGb,
  formatChangeScopeSummary,
  getChangedFileBreakdown,
  getFileCategory,
  getSummaryIgnorePathspecs,
  invokePerFileDiffSummary,
  isSimpleFileForSecondary,
  loadSummaryIgnorePatterns,
  parseSummaryIgnoreContent,
  sortDiffByPriority,
  toGitExcludePathspecs,
} from '../ai-ollama-tier.ts';

describe('VRAM-aware concurrency calculation', () => {
  it('caps 14B FP16 KV cache on 16GB card (14.5GB free) to 2 parallel slots instead of 4', () => {
    const result = computeVramSafeConcurrency({
      freeVramGb: 14.5,
      modelName: 'qwen2.5-coder:14b',
      modelSizeBytes: Math.round(9.0 * 1024 ** 3),
      numCtx: 8192,
      kvCacheType: 'f16',
    });
    assert.equal(result.concurrency, 2);
  });

  it('allows 4 parallel slots for 14B on 16GB card when q8_0 KV cache is enabled', () => {
    const result = computeVramSafeConcurrency({
      freeVramGb: 14.5,
      modelName: 'qwen2.5-coder:14b',
      modelSizeBytes: Math.round(9.0 * 1024 ** 3),
      numCtx: 8192,
      kvCacheType: 'q8_0',
    });
    assert.equal(result.concurrency, 4);
  });

  it('allows 4 parallel slots for 7B on 16GB card', () => {
    const result = computeVramSafeConcurrency({
      freeVramGb: 14.0,
      modelName: 'qwen2.5-coder:7b',
      modelSizeBytes: Math.round(4.7 * 1024 ** 3),
      numCtx: 8192,
      kvCacheType: 'f16',
    });
    assert.equal(result.concurrency, 4);
  });

  it('clamps to 1 slot when VRAM is tight or CPU offload is active', () => {
    const tight = computeVramSafeConcurrency({
      freeVramGb: 10.2,
      modelName: 'qwen2.5-coder:14b',
      modelSizeBytes: Math.round(9.0 * 1024 ** 3),
      numCtx: 8192,
    });
    assert.equal(tight.concurrency, 1);

    const cpu = computeVramSafeConcurrency({
      freeVramGb: 16.0,
      modelName: 'qwen2.5-coder:7b',
      useCpuOffload: true,
    });
    assert.equal(cpu.concurrency, 1);
  });

  it('respects OLLAMA_NUM_PARALLEL cap and explicit overrides', () => {
    const capped = computeVramSafeConcurrency({
      freeVramGb: 14.0,
      modelName: 'qwen2.5-coder:7b',
      ollamaNumParallel: '2',
    });
    assert.equal(capped.concurrency, 2);

    const explicit = computeVramSafeConcurrency({
      freeVramGb: 8.0,
      modelName: 'qwen2.5-coder:14b',
      envConcurrency: '3',
    });
    assert.equal(explicit.concurrency, 3);
  });

  it('estimates model weights and KV cache cleanly', () => {
    assert.ok(estimateModelVramGb('qwen2.5-coder:14b') >= 8.5);
    assert.ok(estimateKvCachePerSlotGb('qwen2.5-coder:14b', 8192, 'q8_0') < estimateKvCachePerSlotGb('qwen2.5-coder:14b', 8192, 'f16'));
  });
});

describe('Secondary queue (AMD iGPU) simple-file routing', () => {
  it('routes tests, docs/config, and small production diffs to secondary queue', () => {
    assert.equal(isSimpleFileForSecondary({ Path: 'README.md', Diff: 'x'.repeat(2000) }), true);
    assert.equal(isSimpleFileForSecondary({ Path: 'tests/FooTests.cs', Diff: 'x'.repeat(3000) }), true);
    assert.equal(isSimpleFileForSecondary({ Path: 'src/Small.cs', Diff: 'x'.repeat(800) }), true);
    assert.equal(isSimpleFileForSecondary({ Path: 'src/LargeComplex.cs', Diff: 'x'.repeat(6000) }), false);
  });

  it('runs primary and secondary queues in parallel and preserves deterministic output order', async () => {
    const diff = [
      `diff --git a/src/BigProd.cs b/src/BigProd.cs\n+${'a'.repeat(4000)}`,
      `diff --git a/tests/SmallTest.cs b/tests/SmallTest.cs\n+${'b'.repeat(200)}`,
      `diff --git a/docs/Notes.md b/docs/Notes.md\n+${'c'.repeat(200)}`,
    ].join('\n');

    const routedHosts: Record<string, string> = {};
    const mockFetch: typeof fetch = async (input, init) => {
      const url = String(input);
      if (url.endsWith('/api/ps')) {
        return new Response(JSON.stringify({ models: [] }), { status: 200 });
      }
      if (url.endsWith('/api/tags')) {
        const models = url.includes('11435')
          ? [{ name: 'qwen2.5-coder:3b', size: 2 * 1024 ** 3 }]
          : [{ name: 'qwen2.5-coder:14b', size: 9 * 1024 ** 3 }];
        return new Response(JSON.stringify({ models }), { status: 200 });
      }
      if (url.endsWith('/api/chat')) {
        const body = JSON.parse(String(init?.body || '{}')) as { messages: Array<{ content: string }> };
        const userMsg = body.messages[1]?.content || '';
        const fileMatch = userMsg.match(/^File: (.+)/);
        const filePath = fileMatch ? fileMatch[1] : 'unknown';
        routedHosts[filePath] = url.includes('11435') ? 'secondary' : 'primary';

        // Make primary slower than secondary so completion is out-of-order
        const delayMs = url.includes('11435') ? 5 : 40;
        await new Promise((r) => setTimeout(r, delayMs));

        const content = JSON.stringify({
          analysis: 'ok',
          change_type: 'chore',
          user_impact: '',
          summary: `Summarized ${filePath}`,
          risk_level: 'None',
          risk_area: '',
          risk: '',
        });
        return new Response(JSON.stringify({ message: { content } }), { status: 200 });
      }
      return new Response('not found', { status: 404 });
    };

    const result = await invokePerFileDiffSummary({
      diffText: diff,
      maxSinglePassChars: 100,
      primaryGpuOverride: { Index: 0, Name: 'Mock 16GB GPU', Vendor: 'NVIDIA', FreeGb: 14.5, TotalGb: 16.0 },
      env: {
        OLLAMA_HOST: 'http://127.0.0.1:11434',
        AI_SECONDARY_OLLAMA_HOST: 'http://127.0.0.1:11435',
        AI_SECONDARY_MODEL: 'qwen2.5-coder:3b',
        AI_SECONDARY_CONCURRENCY: '1',
      },
      fetchImpl: mockFetch,
    });

    assert.ok(result);
    const lines = result.split('\n');
    assert.equal(lines.length, 3);
    // Deterministic order preserved despite secondary finishing faster
    assert.match(lines[0], /src\/BigProd\.cs/);
    assert.match(lines[1], /tests\/SmallTest\.cs/);
    assert.match(lines[2], /docs\/Notes\.md/);
    // Primary handled the large production file; secondary handled at least one simple file
    assert.equal(routedHosts['src/BigProd.cs'], 'primary');
    const secondaryCount = Object.values(routedHosts).filter((h) => h === 'secondary').length;
    assert.ok(secondaryCount >= 1, 'Expected secondary queue to process at least one simple file');
  });
});

describe('Diff priority & scope summary helpers', () => {
  it('categorizes files and prioritizes Production before Other and Tests', () => {
    assert.equal(getFileCategory('src/ValheimVehicles/Foo.cs'), 'Production');
    assert.equal(getFileCategory('tests/ValheimVehicles.Tests/FooTests.cs'), 'Tests');
    assert.equal(getFileCategory('scripts/ai-commit-msg.ts'), 'Other');

    const breakdown = getChangedFileBreakdown(['src/Foo.cs', 'tests/FooTests.cs', 'scripts/bar.ts']);
    assert.equal(breakdown.HasMixedProdAndTests, true);
    assert.match(formatChangeScopeSummary(['src/Foo.cs', 'tests/FooTests.cs']), /IMPORTANT:/);

    const sampleDiff = [
      'diff --git a/scripts/a.ts b/scripts/a.ts\n+1',
      'diff --git a/tests/b.cs b/tests/b.cs\n+2',
      'diff --git a/src/c.cs b/src/c.cs\n+3',
    ].join('\n');
    const sorted = sortDiffByPriority(sampleDiff);
    assert.ok(sorted.indexOf('src/c.cs') < sorted.indexOf('scripts/a.ts'));
    assert.ok(sorted.indexOf('scripts/a.ts') < sorted.indexOf('tests/b.cs'));
  });
});

describe('Summary ignore file (.aisummaryignore) support', () => {
  it('parses ignore file content skipping comments and blank lines', () => {
    const content = [
      '# Unity files',
      '*.meta',
      '',
      '  *.png  ',
      '.\\assets\\*.bundle',
      'AssetBundles/',
    ].join('\n');

    assert.deepEqual(parseSummaryIgnoreContent(content), [
      '*.meta',
      '*.png',
      'assets/*.bundle',
      'AssetBundles/',
    ]);
  });

  it('converts ignore patterns to git exclude pathspecs', () => {
    const specs = toGitExcludePathspecs([
      '*.meta',
      '*.png',
      '**/AssetBundles/**',
      'dist/',
      '/libs/*.dll',
      ':(exclude)*.custom',
    ]);

    assert.deepEqual(specs, [
      ':(exclude)*.meta',
      ':(exclude)*.png',
      ':(exclude,glob)**/AssetBundles/**',
      ':(exclude,glob)**/dist/**',
      ':(exclude,glob)libs/*.dll',
      ':(exclude)*.custom',
    ]);
  });

  it('loads repo .aisummaryignore by default and supports custom ignore files', () => {
    const defaultSpecs = getSummaryIgnorePathspecs();
    assert.ok(defaultSpecs.includes(':(exclude)*.meta'));
    assert.ok(defaultSpecs.includes(':(exclude)*.png'));
    assert.ok(defaultSpecs.includes(':(exclude)*.assetbundle'));

    const tmpDir = fs.mkdtempSync(path.join(os.tmpdir(), 'aisummaryignore-'));
    try {
      const customFile = path.join(tmpDir, '.aisummaryignore');
      fs.writeFileSync(customFile, '# custom\n*.foo\n*.bar\n', 'utf8');
      assert.deepEqual(loadSummaryIgnorePatterns(customFile), ['*.foo', '*.bar']);
      assert.deepEqual(getSummaryIgnorePathspecs(customFile), [':(exclude)*.foo', ':(exclude)*.bar']);
    } finally {
      fs.rmSync(tmpDir, { recursive: true, force: true });
    }
  });
});
