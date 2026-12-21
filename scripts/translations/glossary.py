"""Domain glossary injected into translate/verify prompts so small local models stay consistent."""

from __future__ import annotations

from typing import Dict

TERM_NOTES: Dict[str, str] = {
    "Vehicle": "any player-built boat, raft or land vehicle; always translate it, never leave it in English",
    "Wheel": "the ship's steering wheel / helm (NOT a rudder and NOT a road wheel)",
    "Rudder": "the ship's rudder, a separate part from the helm wheel (never translate as 'wheel')",
    "Ram": "a ship's battering ram (e.g. Ram Stake, Ram Blade); not 'push' or 'drill'",
    "Rib": "a structural hull rib / frame piece",
    "Prow": "the front (bow) of a ship",
    "Aft": "the rear (stern) of a ship; always translate it",
    "Seal": "close/waterproof a hull gap (NOT a lock or key)",
    "Steer": "take the helm and steer the vehicle",
    "Keel": "the structural beam along the bottom of a ship hull (NOT a wedge, caulking, rudder or wing)",
    "Rail": "rail track / railway network used by Eitr-powered rail cars",
    "Eitr": "Valheim resource name; keep untranslated",
}

PREFERRED_TERMS: Dict[str, Dict[str, str]] = {
    "chinese": {"Vehicle": "载具", "Keel": "龙骨", "Wheel": "舵轮", "Steer": "掌舵", "Mast": "桅杆", "Sail": "帆", "Rail": "铁路"},
    "french": {"Vehicle": "véhicule", "Keel": "quille", "Wheel": "barre à roue", "Rudder": "gouvernail", "Ram": "bélier", "Rib": "membrure", "Prow": "proue", "Aft": "poupe", "Seal": "joint", "Steer": "diriger", "Mast": "mât", "Sail": "voile", "Rail": "ferroviaire"},
    "german": {"Vehicle": "Fahrzeug", "Keel": "Kiel", "Wheel": "Steuerrad", "Steer": "Lenken", "Mast": "Mast", "Sail": "Segel", "Rail": "Schiene"},
    "russian": {"Vehicle": "транспорт", "Keel": "киль", "Wheel": "штурвал", "Steer": "рулить", "Mast": "мачта", "Sail": "парус", "Rail": "железная дорога"},
    "spanish": {"Vehicle": "vehículo", "Keel": "quilla", "Wheel": "timón", "Steer": "dirigir", "Mast": "mástil", "Sail": "vela", "Rail": "ferroviario"},
    "ukrainian": {"Vehicle": "транспорт", "Keel": "кіль", "Wheel": "штурвал", "Steer": "керувати", "Mast": "щогла", "Sail": "вітрило", "Rail": "залізниця"},
}


def format_glossary(target_lang: str) -> str:
    """Return a prompt section describing term meanings and preferred target-language terms."""
    lines = ["Glossary (mandatory term meanings):"]
    for term, note in TERM_NOTES.items():
        lines.append(f"- {term}: {note}")

    preferred = PREFERRED_TERMS.get(target_lang.strip().lower())
    if preferred:
        pairs = ", ".join(f"{en} = {tr}" for en, tr in preferred.items())
        lines.append(f"Preferred {target_lang} terms: {pairs}.")
    return "\n".join(lines)
