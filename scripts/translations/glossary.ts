/**
 * Domain glossary injected into translate/verify prompts so small local models stay consistent.
 */

export const TERM_NOTES: Readonly<Record<string, string>> = {
  Aft: "the rear (stern) of a ship; always translate it",
  Eitr: "Valheim resource name; keep untranslated",
  Keel: "the structural beam along the bottom of a ship hull (NOT a wedge, caulking, rudder or wing)",
  Prow: "the front (bow) of a ship",
  Rail: "rail track / railway network used by Eitr-powered rail cars",
  Ram: "a ship's battering ram (e.g. Ram Stake, Ram Blade); not 'push' or 'drill'",
  Rib: "a structural hull rib / frame piece",
  Rudder:
    "the ship's rudder, a separate part from the helm wheel (never translate as 'wheel')",
  Seal: "close/waterproof a hull gap (NOT a lock or key)",
  Steer: "take the helm and steer the vehicle",
  Vehicle:
    "any player-built boat, raft or land vehicle; always translate it, never leave it in English",
  Wheel: "the ship's steering wheel / helm (NOT a rudder and NOT a road wheel)",
};

export const PREFERRED_TERMS: Readonly<
  Record<string, Readonly<Record<string, string>>>
> = {
  chinese: {
    Keel: "龙骨",
    Mast: "桅杆",
    Rail: "铁路",
    Sail: "帆",
    Steer: "掌舵",
    Vehicle: "载具",
    Wheel: "舵轮",
  },
  french: {
    Aft: "poupe",
    Keel: "quille",
    Mast: "mât",
    Prow: "proue",
    Rail: "ferroviaire",
    Ram: "bélier",
    Rib: "membrure",
    Rudder: "gouvernail",
    Sail: "voile",
    Seal: "joint",
    Steer: "diriger",
    Vehicle: "véhicule",
    Wheel: "barre à roue",
  },
  german: {
    Keel: "Kiel",
    Mast: "Mast",
    Rail: "Schiene",
    Sail: "Segel",
    Steer: "Lenken",
    Vehicle: "Fahrzeug",
    Wheel: "Steuerrad",
  },
  russian: {
    Keel: "киль",
    Mast: "мачта",
    Rail: "железная дорога",
    Sail: "парус",
    Steer: "рулить",
    Vehicle: "транспорт",
    Wheel: "штурвал",
  },
  spanish: {
    Keel: "quilla",
    Mast: "mástil",
    Rail: "ferroviario",
    Sail: "vela",
    Steer: "dirigir",
    Vehicle: "vehículo",
    Wheel: "timón",
  },
  ukrainian: {
    Keel: "кіль",
    Mast: "щогла",
    Rail: "залізниця",
    Sail: "вітрило",
    Steer: "керувати",
    Vehicle: "транспорт",
    Wheel: "штурвал",
  },
};

/**
 * Return a prompt section describing term meanings and preferred target-language terms.
 */
export function formatGlossary(targetLang: string): string {
  const lines: string[] = ["Glossary (mandatory term meanings):"];
  for (const [term, note] of Object.entries(TERM_NOTES)) {
    lines.push(`- ${term}: ${note}`);
  }

  const preferred = PREFERRED_TERMS[targetLang.trim().toLowerCase()];
  if (preferred) {
    const pairs = Object.entries(preferred)
      .map(([en, tr]) => `${en} = ${tr}`)
      .join(", ");
    lines.push(`Preferred ${targetLang} terms: ${pairs}.`);
  }
  return lines.join("\n");
}
