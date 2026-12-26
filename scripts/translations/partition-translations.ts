#!/usr/bin/env node
/**
 * Deterministic multi-language translation partitioner for the modular ValheimVehicles suite
 * (Section 0.10 of modular-lib-migration).
 *
 * - Ensures every localization key referenced by VehicleCore (excluding ModTranslations.Integration.cs)
 *   is owned by `src/VehicleCore/Assets/Translations/English/vehiclecore.json`.
 * - Keeps standalone `PowerSystem` complete with its own copy of any `PowerLocalization` keys.
 * - Eliminates cross-mod overlap among the 8 VehicleCore-family English JSONs (pruning
 *   `src/ValheimRAFT/Assets/Translations/English/valheimraft.json` down to raft-only keys).
 * - Partitions all 6 non-English languages from `src/ValheimRAFT/Assets/Translations/<Lang>/valheimraft.json`
 *   into every mod's `src/<Mod>/Assets/Translations/<Lang>/<mod>.json`, preserving exact translations
 *   and English key ordering.
 */

import fs from "node:fs";
import path from "node:path";
import { fileURLToPath } from "node:url";
import { loadJsonDict, saveJsonDict, type TranslationDict } from "./audit.ts";

export interface ModTranslationSpec {
  readonly id: string;
  readonly dir: string;
  readonly fileName: string;
}

export const MOD_TRANSLATION_SPECS: readonly ModTranslationSpec[] = [
  { id: "VehicleCore", dir: "src/VehicleCore/Assets/Translations", fileName: "vehiclecore.json" },
  { id: "PowerSystem", dir: "src/PowerSystem/Assets/Translations", fileName: "powersystem.json" },
  { id: "ValheimRAFT", dir: "src/ValheimRAFT/Assets/Translations", fileName: "valheimraft.json" },
  { id: "Cannons", dir: "src/Cannons/Assets/Translations", fileName: "cannons.json" },
  { id: "VehicleLand", dir: "src/VehicleLand/Assets/Translations", fileName: "vehicleland.json" },
  { id: "VehicleLogistics", dir: "src/VehicleLogistics/Assets/Translations", fileName: "vehiclelogistics.json" },
  { id: "VehicleRails", dir: "src/VehicleRails/Assets/Translations", fileName: "vehiclerails.json" },
  { id: "VehicleTools", dir: "src/VehicleTools/Assets/Translations", fileName: "vehicletools.json" },
  { id: "VehicleUnderwater", dir: "src/VehicleUnderwater/Assets/Translations", fileName: "vehicleunderwater.json" },
];

export const TARGET_LANGUAGES: readonly string[] = [
  "Chinese",
  "French",
  "German",
  "Russian",
  "Spanish",
  "Ukrainian",
];

const KEY_LITERAL_RE = /\$(valheim_vehicles_[a-z0-9_]+|mb_[a-z0-9_]+)/gi;
const MOD_TRANSLATIONS_PROP_RE = /\bModTranslations\.([A-Za-z0-9_]+)\b/g;
const INTEGRATION_ASSIGN_RE =
  /^\s*([A-Za-z0-9_]+)\s*=\s*SafeLocalize\([^)]*?\$(valheim_vehicles_[a-z0-9_]+|mb_[a-z0-9_]+)/gm;

function walkCsFiles(dir: string, out: string[] = []): string[] {
  if (!fs.existsSync(dir)) return out;
  for (const entry of fs.readdirSync(dir, { withFileTypes: true })) {
    const full = path.join(dir, entry.name);
    if (entry.isDirectory()) {
      if (entry.name === "bin" || entry.name === "obj") continue;
      walkCsFiles(full, out);
    } else if (entry.isFile() && entry.name.endsWith(".cs")) {
      out.push(full);
    }
  }
  return out;
}

/**
 * Extracts all localization keys directly referenced by VehicleCore C# code
 * (including SharedScripts/Core), resolving `ModTranslations.<Prop>` via `ModTranslations.Integration.cs`.
 */
export function collectCoreReferencedKeys(repoRoot: string): Set<string> {
  const integrationPath = path.join(
    repoRoot,
    "src/VehicleCore/ValheimVehicles.Integrations/ModTranslations.Integration.cs",
  );
  const propToKey = new Map<string, string>();
  if (fs.existsSync(integrationPath)) {
    const src = fs.readFileSync(integrationPath, "utf8");
    INTEGRATION_ASSIGN_RE.lastIndex = 0;
    let match: RegExpExecArray | null;
    while ((match = INTEGRATION_ASSIGN_RE.exec(src)) !== null) {
      propToKey.set(match[1], match[2]);
    }
  }

  const csFiles = [
    ...walkCsFiles(path.join(repoRoot, "src/VehicleCore")),
    ...walkCsFiles(
      path.join(repoRoot, "src/ValheimRAFT.Unity/Assets/ValheimVehicles/SharedScripts/Core"),
    ),
  ];

  const keys = new Set<string>();
  for (const file of csFiles) {
    const base = path.basename(file);
    if (base === "ModTranslations.Integration.cs" || base === "ModTranslations.Shared.cs") {
      continue;
    }
    const content = fs.readFileSync(file, "utf8");

    KEY_LITERAL_RE.lastIndex = 0;
    let m: RegExpExecArray | null;
    while ((m = KEY_LITERAL_RE.exec(content)) !== null) {
      keys.add(m[1]);
    }

    MOD_TRANSLATIONS_PROP_RE.lastIndex = 0;
    while ((m = MOD_TRANSLATIONS_PROP_RE.exec(content)) !== null) {
      const mapped = propToKey.get(m[1]);
      if (mapped) {
        keys.add(mapped);
      }
    }
  }

  return keys;
}

/**
 * Extracts all localization keys referenced by standalone `PowerLocalization.cs`.
 */
export function collectPowerLocalizationKeys(repoRoot: string): Set<string> {
  const powerLocPath = path.join(
    repoRoot,
    "src/ModUtils/Zolantris.ModUtils.Power/PowerLocalization.cs",
  );
  const keys = new Set<string>();
  if (!fs.existsSync(powerLocPath)) return keys;
  const content = fs.readFileSync(powerLocPath, "utf8");
  KEY_LITERAL_RE.lastIndex = 0;
  let m: RegExpExecArray | null;
  while ((m = KEY_LITERAL_RE.exec(content)) !== null) {
    keys.add(m[1]);
  }
  return keys;
}

export interface PartitionPlan {
  englishByMod: Record<string, TranslationDict>;
  movedToCore: string[];
  prunedFromRaftCount: number;
  nonEnglishByModAndLang: Record<string, Record<string, TranslationDict>>;
  stats: {
    coreOwnedCount: number;
    raftOwnedCount: number;
    totalUniqueEnglishKeys: number;
    filesToWrite: number;
  };
}

/**
 * Computes the complete deterministic partition across all 9 mods and all target languages.
 */
export function computePartitionPlan(
  repoRoot: string,
  specs: readonly ModTranslationSpec[] = MOD_TRANSLATION_SPECS,
  languages: readonly string[] = TARGET_LANGUAGES,
  options: {
    coreReferencedKeys?: Set<string>;
    powerLocalizationKeys?: Set<string>;
  } = {},
): PartitionPlan {
  const coreKeys = options.coreReferencedKeys ?? collectCoreReferencedKeys(repoRoot);
  const powerKeys = options.powerLocalizationKeys ?? collectPowerLocalizationKeys(repoRoot);

  // Load current English dicts.
  const englishInput: Record<string, TranslationDict> = {};
  for (const spec of specs) {
    const enPath = path.join(repoRoot, spec.dir, "English", spec.fileName);
    englishInput[spec.id] = fs.existsSync(enPath) ? loadJsonDict(enPath) : {};
  }

  // Build master English value lookup (ValheimRAFT legacy monolith + any new keys in other mods).
  const masterEnglish: TranslationDict = {};
  const raftEn = englishInput.ValheimRAFT ?? {};
  for (const [k, v] of Object.entries(raftEn)) {
    masterEnglish[k] = v;
  }
  for (const spec of specs) {
    if (spec.id === "ValheimRAFT") continue;
    for (const [k, v] of Object.entries(englishInput[spec.id] ?? {})) {
      if (!Object.hasOwn(masterEnglish, k)) {
        masterEnglish[k] = v;
      }
    }
  }

  const englishByMod: Record<string, TranslationDict> = {};
  for (const spec of specs) {
    englishByMod[spec.id] = {};
  }

  // Determine keys moved into VehicleCore from other VehicleCore-family mods (or legacy raft).
  const movedToCoreSet = new Set<string>();
  const coreDict = englishByMod.VehicleCore;

  // Preserve existing VehicleCore keys first.
  for (const [k, v] of Object.entries(englishInput.VehicleCore ?? {})) {
    coreDict[k] = v;
  }

  // Ensure every key directly referenced by VehicleCore C# exists in VehicleCore.
  for (const k of coreKeys) {
    if (!Object.hasOwn(masterEnglish, k)) continue;
    if (!Object.hasOwn(coreDict, k)) {
      coreDict[k] = masterEnglish[k];
      movedToCoreSet.add(k);
    }
  }

  // Keep PowerSystem standalone-complete (does not share runtime with VehicleCore).
  const powerDict = englishByMod.PowerSystem;
  for (const [k, v] of Object.entries(englishInput.PowerSystem ?? {})) {
    powerDict[k] = v;
  }
  for (const k of powerKeys) {
    if (Object.hasOwn(masterEnglish, k) && !Object.hasOwn(powerDict, k)) {
      powerDict[k] = masterEnglish[k];
    }
  }

  // Populate non-core, non-power, non-raft satellite mods, excluding keys promoted to VehicleCore.
  const nonRaftAssigned = new Set<string>(Object.keys(coreDict));
  for (const k of Object.keys(powerDict)) {
    nonRaftAssigned.add(k);
  }

  for (const spec of specs) {
    if (spec.id === "VehicleCore" || spec.id === "PowerSystem" || spec.id === "ValheimRAFT") {
      continue;
    }
    const dst = englishByMod[spec.id];
    for (const [k, v] of Object.entries(englishInput[spec.id] ?? {})) {
      if (Object.hasOwn(coreDict, k)) {
        continue;
      }
      dst[k] = v;
      nonRaftAssigned.add(k);
    }
  }

  // Populate ValheimRAFT ONLY with keys not owned by any other mod.
  const raftDst = englishByMod.ValheimRAFT;
  let prunedFromRaftCount = 0;
  for (const [k, v] of Object.entries(raftEn)) {
    if (nonRaftAssigned.has(k)) {
      prunedFromRaftCount++;
      continue;
    }
    raftDst[k] = v;
  }

  // Partition all non-English languages from ValheimRAFT's monolithic translation files.
  const nonEnglishByModAndLang: Record<string, Record<string, TranslationDict>> = {};
  for (const spec of specs) {
    nonEnglishByModAndLang[spec.id] = {};
  }

  let filesToWrite = specs.length; // English files
  for (const lang of languages) {
    const raftLangPath = path.join(repoRoot, "src/ValheimRAFT/Assets/Translations", lang, "valheimraft.json");
    const masterLang: TranslationDict = fs.existsSync(raftLangPath)
      ? loadJsonDict(raftLangPath)
      : {};

    // Also harvest any existing non-English translations already present in satellite mods.
    for (const spec of specs) {
      if (spec.id === "ValheimRAFT") continue;
      const existingPath = path.join(repoRoot, spec.dir, lang, spec.fileName);
      if (fs.existsSync(existingPath)) {
        const existingDict = loadJsonDict(existingPath);
        for (const [k, v] of Object.entries(existingDict)) {
          if (v.trim().length > 0 && !Object.hasOwn(masterLang, k)) {
            masterLang[k] = v;
          }
        }
      }
    }

    for (const spec of specs) {
      const modEn = englishByMod[spec.id];
      const existingPath = path.join(repoRoot, spec.dir, lang, spec.fileName);
      const existingDict: TranslationDict =
        spec.id !== "ValheimRAFT" && fs.existsSync(existingPath)
          ? loadJsonDict(existingPath)
          : {};

      const outDict: TranslationDict = {};
      for (const k of Object.keys(modEn)) {
        if (Object.hasOwn(existingDict, k) && existingDict[k].trim().length > 0) {
          outDict[k] = existingDict[k];
        } else if (Object.hasOwn(masterLang, k)) {
          outDict[k] = masterLang[k];
        }
      }

      nonEnglishByModAndLang[spec.id][lang] = outDict;
      filesToWrite++;
    }
  }

  const allUnique = new Set<string>();
  for (const dict of Object.values(englishByMod)) {
    for (const k of Object.keys(dict)) {
      allUnique.add(k);
    }
  }

  return {
    englishByMod,
    movedToCore: [...movedToCoreSet].sort(),
    prunedFromRaftCount,
    nonEnglishByModAndLang,
    stats: {
      coreOwnedCount: Object.keys(coreDict).length,
      raftOwnedCount: Object.keys(raftDst).length,
      totalUniqueEnglishKeys: allUnique.size,
      filesToWrite,
    },
  };
}

export function applyPartitionPlan(
  repoRoot: string,
  plan: PartitionPlan,
  specs: readonly ModTranslationSpec[] = MOD_TRANSLATION_SPECS,
): string[] {
  const written: string[] = [];
  for (const spec of specs) {
    const enPath = path.join(repoRoot, spec.dir, "English", spec.fileName);
    saveJsonDict(enPath, plan.englishByMod[spec.id]);
    written.push(enPath);

    const langMap = plan.nonEnglishByModAndLang[spec.id] ?? {};
    for (const [lang, dict] of Object.entries(langMap)) {
      const langPath = path.join(repoRoot, spec.dir, lang, spec.fileName);
      saveJsonDict(langPath, dict);
      written.push(langPath);
    }
  }
  return written;
}

const isMainModule =
  process.argv[1] &&
  path.resolve(process.argv[1]) === path.resolve(fileURLToPath(import.meta.url));

if (isMainModule) {
  const apply = process.argv.includes("--apply");
  const repoRoot = path.resolve(path.dirname(fileURLToPath(import.meta.url)), "../..");
  const plan = computePartitionPlan(repoRoot);

  console.log(`Translation partition plan (${apply ? "APPLY" : "DRY-RUN"})`);
  console.log(`  Total unique English keys: ${plan.stats.totalUniqueEnglishKeys}`);
  console.log(`  Moved into VehicleCore: ${plan.movedToCore.length}`);
  for (const k of plan.movedToCore) {
    console.log(`    + ${k}`);
  }
  console.log(`  Pruned from ValheimRAFT: ${plan.prunedFromRaftCount} (remaining raft-only: ${plan.stats.raftOwnedCount})`);
  console.log("  Per-mod English key counts:");
  for (const spec of MOD_TRANSLATION_SPECS) {
    console.log(`    - ${spec.id.padEnd(18)} ${Object.keys(plan.englishByMod[spec.id]).length}`);
  }

  if (apply) {
    const written = applyPartitionPlan(repoRoot, plan);
    console.log(`Wrote ${written.length} translation file(s).`);
  }
}
