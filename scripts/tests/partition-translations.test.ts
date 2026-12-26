import fs from "node:fs";
import os from "node:os";
import path from "node:path";
import { describe, expect, it } from "vitest";
import {
  applyPartitionPlan,
  computePartitionPlan,
  type ModTranslationSpec,
} from "../translations/partition-translations.ts";

function writeJson(filePath: string, data: Record<string, string>) {
  fs.mkdirSync(path.dirname(filePath), { recursive: true });
  fs.writeFileSync(filePath, `${JSON.stringify(data, null, 2)}\n`, "utf8");
}

function readJson(filePath: string): Record<string, string> {
  return JSON.parse(fs.readFileSync(filePath, "utf8"));
}

describe("partition-translations", () => {
  it("promotes core-used keys, keeps standalone PowerSystem copy, eliminates raft/family overlap, and partitions languages", () => {
    const tmp = fs.mkdtempSync(path.join(os.tmpdir(), "vv-i18n-part-"));
    try {
      const specs: ModTranslationSpec[] = [
        { id: "VehicleCore", dir: "src/VehicleCore/Assets/Translations", fileName: "vehiclecore.json" },
        { id: "PowerSystem", dir: "src/PowerSystem/Assets/Translations", fileName: "powersystem.json" },
        { id: "ValheimRAFT", dir: "src/ValheimRAFT/Assets/Translations", fileName: "valheimraft.json" },
        { id: "VehicleRails", dir: "src/VehicleRails/Assets/Translations", fileName: "vehiclerails.json" },
      ];

      writeJson(path.join(tmp, "src/VehicleCore/Assets/Translations/English/vehiclecore.json"), {
        valheim_vehicles_core_only: "Core",
        valheim_vehicles_station_ui_new: "New Station Key",
      });
      writeJson(path.join(tmp, "src/PowerSystem/Assets/Translations/English/powersystem.json"), {
        valheim_vehicles_mechanism_network_low_power: "Low Power",
      });
      writeJson(path.join(tmp, "src/VehicleRails/Assets/Translations/English/vehiclerails.json"), {
        valheim_vehicles_rail_shared_with_core: "Station",
        valheim_vehicles_rail_only: "Rail Only",
      });
      writeJson(path.join(tmp, "src/ValheimRAFT/Assets/Translations/English/valheimraft.json"), {
        valheim_vehicles_core_only: "Core",
        valheim_vehicles_mechanism_network_low_power: "Low Power",
        valheim_vehicles_rail_shared_with_core: "Station",
        valheim_vehicles_rail_only: "Rail Only",
        valheim_vehicles_raft_only: "Sail",
      });
      writeJson(path.join(tmp, "src/ValheimRAFT/Assets/Translations/French/valheimraft.json"), {
        valheim_vehicles_core_only: "Noyau",
        valheim_vehicles_mechanism_network_low_power: "Faible puissance",
        valheim_vehicles_rail_shared_with_core: "Gare",
        valheim_vehicles_rail_only: "Rail uniquement",
        valheim_vehicles_raft_only: "Voile",
      });

      const plan = computePartitionPlan(tmp, specs, ["French"], {
        coreReferencedKeys: new Set([
          "valheim_vehicles_rail_shared_with_core",
          "valheim_vehicles_mechanism_network_low_power",
        ]),
        powerLocalizationKeys: new Set(["valheim_vehicles_mechanism_network_low_power"]),
      });

      expect(plan.movedToCore).toEqual([
        "valheim_vehicles_mechanism_network_low_power",
        "valheim_vehicles_rail_shared_with_core",
      ]);
      expect(plan.englishByMod.VehicleCore).toEqual({
        valheim_vehicles_core_only: "Core",
        valheim_vehicles_station_ui_new: "New Station Key",
        valheim_vehicles_rail_shared_with_core: "Station",
        valheim_vehicles_mechanism_network_low_power: "Low Power",
      });
      // PowerSystem keeps standalone copy of its PowerLocalization key.
      expect(plan.englishByMod.PowerSystem).toEqual({
        valheim_vehicles_mechanism_network_low_power: "Low Power",
      });
      // Promoted key removed from VehicleRails.
      expect(plan.englishByMod.VehicleRails).toEqual({
        valheim_vehicles_rail_only: "Rail Only",
      });
      // ValheimRAFT pruned to raft-only key.
      expect(plan.englishByMod.ValheimRAFT).toEqual({
        valheim_vehicles_raft_only: "Sail",
      });
      expect(plan.prunedFromRaftCount).toBe(4);

      const written = applyPartitionPlan(tmp, plan, specs);
      expect(written).toHaveLength(8);

      expect(readJson(path.join(tmp, "src/VehicleCore/Assets/Translations/French/vehiclecore.json"))).toEqual({
        valheim_vehicles_core_only: "Noyau",
        valheim_vehicles_rail_shared_with_core: "Gare",
        valheim_vehicles_mechanism_network_low_power: "Faible puissance",
      });
      expect(readJson(path.join(tmp, "src/PowerSystem/Assets/Translations/French/powersystem.json"))).toEqual({
        valheim_vehicles_mechanism_network_low_power: "Faible puissance",
      });
      expect(readJson(path.join(tmp, "src/VehicleRails/Assets/Translations/French/vehiclerails.json"))).toEqual({
        valheim_vehicles_rail_only: "Rail uniquement",
      });
      expect(readJson(path.join(tmp, "src/ValheimRAFT/Assets/Translations/French/valheimraft.json"))).toEqual({
        valheim_vehicles_raft_only: "Voile",
      });
    } finally {
      fs.rmSync(tmp, { recursive: true, force: true });
    }
  });
});
