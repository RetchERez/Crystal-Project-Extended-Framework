"""Compare required and optional Normal castle pacing against RC12."""
import argparse
import csv
from pathlib import Path


def read_report(path):
    rows = {}
    with path.open(encoding="utf-8-sig", newline="") as stream:
        for row in csv.reader(stream):
            if row and row[0].startswith("ANGEL_"):
                rows.setdefault(row[0], []).append(row)
    return rows


def summed(rows, index):
    return sum(int(row[index]) for row in rows)


def spread(rows, index):
    values = sorted({int(row[index]) for row in rows})
    return str(values[0]) if len(values) == 1 else f"{values[0]}-{values[-1]}"


def campaign_coverage(rows):
    routes = rows["ANGEL_ROUTE"]
    assert len(routes) == 15 and all(row[3:6] == ["48576", "48576", "0"] for row in routes)
    classes = rows["ANGEL_CLASS"]
    assert len(classes) == 5 * 24 * 2
    assert len({tuple(row[1:4]) for row in classes}) == len(classes)
    assert {int(row[2]) for row in classes} == set(range(24))
    assert all(int(row[4]) == int(row[5]) == (759 if row[3] == "1" else 5313) and row[6] == "0"
               for row in classes)
    return summed(routes, 4)


def report(old, new, required, destination, adverse=None, version="RC13"):
    before, after, boss_only = map(read_report, (old, new, required))
    cases = campaign_coverage(after)
    assert campaign_coverage(before) == campaign_coverage(boss_only) == cases
    assert set(row[3] for row in after["ANGEL_OPTIONAL"]) == set(row[3] for row in before["ANGEL_OPTIONAL"])
    assert summed(after["ANGEL_OPTIONAL"], 6) == 14_087_040
    assert summed(after["ANGEL_OPTIONAL"], 7) == summed(after["ANGEL_OPTIONAL"], 8) == 0
    def unchanged(category, castle_keys):
        return [row for row in before[category] if row[3] not in castle_keys] == [
            row for row in after[category] if row[3] not in castle_keys
        ]

    assert unchanged("ANGEL_ENCOUNTER", {"The Unremembered", "Rootworn Keeper"})
    assert unchanged("ANGEL_OPTIONAL", {"1992", "1993"})

    def encounter(data, name):
        return [r for r in data["ANGEL_ENCOUNTER"] if r[3] == name]

    def side_patrol(data):
        return [r for r in data["ANGEL_OPTIONAL"] if r[3] in ("1992", "1993")]

    before_patrols = side_patrol(before)
    after_patrols = side_patrol(after)
    patrol_wins = summed(after_patrols, 6)
    assert len(before_patrols) == len(after_patrols) == 20 and summed(before_patrols, 6) == patrol_wins
    old_inactive = summed(before_patrols, 11) / patrol_wins
    new_inactive = summed(after_patrols, 11) / patrol_wins
    assert new_inactive < 0.10 < old_inactive
    old_finale, new_finale = (encounter(data, "The Unremembered") for data in (before, after))
    old_keeper, new_keeper = (encounter(data, "Rootworn Keeper") for data in (before, after))
    phases = after["ANGEL_FINALE"]
    assert len(phases) == len(boss_only["ANGEL_FINALE"]) == 15
    assert summed(phases, 3) == cases and summed(phases, 4) == cases
    both = summed(phases, 6)
    assert 0.99 < both / cases <= 1

    lines = [
        f"THE HOLLOW STAR {version} | NORMAL ENDGAME BALANCE",
        "By RetchERezzed",
        "",
        f"{cases:,}/{cases:,} Normal routes cleared with zero party wipes when optional battles were included.",
        f"The required-only sweep also cleared {cases:,}/{cases:,} routes with zero party wipes.",
        "Each sweep covers 48,576 angel and companion lineups, including 6,072 same-class lineups.",
        "The three route orders and five policies include staying in class and paired inherited/empty-slot setups.",
        "",
        "Hollow Crown Castle",
        f"Rootworn Keeper median enemy turns {spread(old_keeper, 6)} to {spread(new_keeper, 6)} across route policies.",
        f"Name-Eater and Hollow Memory acted in {1 - old_inactive:.1%} of RC12 fights and {1 - new_inactive:.1%} of {version} fights "
        f"across {patrol_wins:,} cases.",
        "The Keeper uses Iron Roots. Name-Eater favors focused magic, and Hollow Memory can Slow a target.",
        "",
        "The Unremembered",
        "3,420 HP, up from 2,670. Its standard physical attack was reduced from 95 to 91.",
        "At 67% HP it readies The Buried Names, a party-wide attack with a chance to Silence.",
        "At 32% HP, after using the first signature, it readies The Last Silence, with a chance to Slow.",
        f"Median enemy turns {spread(old_finale, 6)} to {spread(new_finale, 6)}. The 95th percentile moved from "
        f"{spread(old_finale, 7)} to {spread(new_finale, 7)}.",
        f"Both signatures were used in {both:,}/{cases:,} optional-route final fights ({both / cases:.3%}).",
        f"Required-only median/p95 enemy turns {spread(boss_only['ANGEL_FINALE'], 7)}/{spread(boss_only['ANGEL_FINALE'], 8)}.",
        "",
        "Scope",
        "The paired optional routes contain 13, 18 or 27 optional encounters and all 36 pre-finale formations.",
        "HP and MP carry through the castle gauntlet in those routes. The model uses native Normal stats and damage",
        "with representative party actions and simplified AI/timing. The engine's actual condition evaluator was",
        "exercised headlessly for the final boss. The displayed cast cues, live controls and encounter transitions",
        "await manual verification. The 235 post-finale Archive trials passed native data checks.",
    ]
    if adverse is not None:
        stressed = read_report(adverse)["ANGEL_ROUTE"]
        assert len(stressed) == 15 and summed(stressed, 3) == cases
        lines.extend((
            "",
            "Separate damage sensitivity check",
            "Enemy damage +20%, party damage -15%. This is a modeling stress test.",
            f"{summed(stressed, 4):,}/{cases:,} routes completed with {summed(stressed, 5):,} retryable party wipes.",
            "Opening guardian 95th percentile reached eight enemy turns, exceeding the Normal pacing target of seven.",
        ))
    destination.write_text("\n".join(lines) + "\n", encoding="utf-8")


if __name__ == "__main__":
    parser = argparse.ArgumentParser(description=__doc__)
    for argument in ("rc12_optional", "rc13_optional", "rc13_required", "destination"):
        parser.add_argument(argument, type=Path)
    parser.add_argument("--adverse", type=Path)
    parser.add_argument("--version", default="RC13")
    args = parser.parse_args()
    report(args.rc12_optional, args.rc13_optional, args.rc13_required, args.destination, args.adverse, args.version)
