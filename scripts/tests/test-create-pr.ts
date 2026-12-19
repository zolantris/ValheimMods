import assert from 'node:assert/strict';
import { describe, it } from 'node:test';
import {
  formatPrDescriptionMarkdown,
  formatRisksMarkdown,
  formatSquashCommitMessage,
  getDefaultPrTitle,
  parsePrCliArgs,
  updatePrBodySections,
} from '../create-pr.ts';

describe('create-pr.ts CLI and formatting helpers', () => {
  it('parses CLI flags including --commits-from and --squash', () => {
    const opts = parsePrCliArgs(['--base', 'develop', '-u', '--squash', '--commits-from', 'backup/pre-squash', '--dry-run']);
    assert.equal(opts.base, 'develop');
    assert.equal(opts.update, true);
    assert.equal(opts.squash, true);
    assert.equal(opts.commitsOnly, true);
    assert.equal(opts.commitsFrom, 'backup/pre-squash');
    assert.equal(opts.dryRun, true);
  });

  it('merges duplicate feature_groups areas case-insensitively and deduplicates bullets', () => {
    const md = formatPrDescriptionMarkdown({
      featureGroups: [
        { area: 'Rail Network System:', changes: ['- Add auto-routing', 'Add RailUIPanel'] },
        { area: 'rail network system', changes: ['Add auto-routing', 'Add pylon mount math'] },
        { area: 'Power System', changes: ['Add power demand history'] },
      ],
      technicalChanges: ['Add offline NUnit tests', 'Add offline NUnit tests'],
    });
    assert.match(md, /### ✨ User-Facing Changes/);
    assert.equal((md.match(/\*\*Rail Network System:\*\*/g) || []).length, 1);
    assert.match(md, /  - Add auto-routing\n  - Add RailUIPanel\n  - Add pylon mount math/);
    assert.match(md, /- \*\*Power System:\*\*\n  - Add power demand history/);
    assert.equal((md.match(/- Add offline NUnit tests/g) || []).length, 1);
  });

  it('formats squash commit message with grouped Major Features and Technical Changes', () => {
    const msg = formatSquashCommitMessage({
      type: 'feat',
      scope: 'valheimvehicles',
      breaking: false,
      subject: 'add rail network, logistics, and underwater rendering',
      feature_groups: [
        { area: 'Rail Network System', changes: ['Add spline evaluator and auto-routing'] },
      ],
      technical_changes: ['Add offline NUnit test suites'],
    });
    assert.match(msg, /^feat\(valheimvehicles\): add rail network, logistics, and underwater rendering/);
    assert.match(msg, /Major Features:\n- Rail Network System:\n  - Add spline evaluator and auto-routing/);
    assert.match(msg, /Technical Changes:\n- Add offline NUnit test suites/);
  });

  it('updates empty and marker-based PR bodies cleanly', () => {
    const fromEmpty = updatePrBodySections('', '### ✨ User-Facing Changes\n- New feature', 'No risks identified.');
    assert.match(fromEmpty, /## Description\n<!-- AI:DESCRIPTION:START -->/);
    assert.match(fromEmpty, /## Risks\n<!-- AI:RISKS:START -->\nNo risks identified\.\n<!-- AI:RISKS:END -->/);

    const updated = updatePrBodySections(fromEmpty, '### ✨ User-Facing Changes\n- Updated feature', formatRisksMarkdown([
      { description: 'ZDO key migration on legacy saves', type: 'Data/Config', level: 'Medium' },
    ]));
    assert.match(updated, /- Updated feature/);
    assert.doesNotMatch(updated, /- New feature/);
    assert.match(updated, /\| ZDO key migration on legacy saves \| Data\/Config \| 🟡 Medium \|/);
  });

  it('renders optional New Prefabs and Breaking Changes sections when present', () => {
    const md = formatPrDescriptionMarkdown({
      featureGroups: [{ area: 'Vehicle Harness', changes: ['Add safety harness and configurator UI'] }],
      newPrefabs: ['`HarnessMechanism` — vehicle safety harness', '`VehicleStation` — docking station'],
      breakingChanges: ['Renamed `Harness` prefab to `HarnessMechanism`'],
      technicalChanges: ['Add HarnessCore unit tests'],
    });
    assert.match(md, /### 🧱 New Prefabs\n- `HarnessMechanism`/);
    assert.match(md, /### ⚠️ Breaking Changes\n- Renamed `Harness` prefab to `HarnessMechanism`/);

    const squash = formatSquashCommitMessage({
      type: 'feat',
      scope: 'valheimvehicles',
      breaking: true,
      subject: 'add vehicle harness and rail network (v6.0.0)',
      feature_groups: [{ area: 'Vehicle Harness', changes: ['Add safety harness'] }],
      new_prefabs: ['`HarnessMechanism` — vehicle safety harness'],
      breaking_changes: ['Renamed `Harness` prefab to `HarnessMechanism`'],
      technical_changes: ['Add HarnessCore unit tests'],
    });
    assert.match(squash, /^feat\(valheimvehicles\)!:/);
    assert.match(squash, /New Prefabs:\n- `HarnessMechanism`/);
    assert.match(squash, /BREAKING CHANGE:\n- Renamed `Harness` prefab to `HarnessMechanism`/);
  });

  it('derives readable default PR titles', () => {
    assert.equal(getDefaultPrTitle('feat/rail-network-system-v2', ['a', 'b']), 'Rail Network System V2');
    assert.equal(getDefaultPrTitle('feat/rail-network-system-v2', ['Single commit title']), 'Single commit title');
  });
});
