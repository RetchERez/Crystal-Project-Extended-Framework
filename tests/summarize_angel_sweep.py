"""Summarize a paired angel sweep and verify complete roster and policy coverage."""
import argparse
import csv
from collections import Counter, defaultdict
from itertools import combinations, islice
import json
from pathlib import Path

POLICIES = ("StayInClass", "DamageSlotEmpty", "DamageInherited", "RecoverySlotEmpty", "RecoveryInherited")
IDENTITY = ("Route", "Seed", "AngelClass", "Companion1", "Companion2", "Companion3", "SameClass")
COMPANIONS = set(combinations(range(24), 3))


def quakesand_pairs(records):
    """Select the same deterministic damage-policy cohort across builds."""
    controls = {}
    for row in records:
        if row["Donor"] != "11" or row["Ability"] != "132":
            continue
        identity = tuple(row[field] for field in IDENTITY)
        turns = int(row["EnemyTurns"])
        if row["Policy"] == "DamageSlotEmpty":
            controls[identity] = turns
        elif row["Policy"] == "DamageInherited":
            yield identity, controls.pop(identity), turns, int(row["InheritedCasts"]), int(row["InheritedDamage"])
    assert not controls


def report(sweep, native_log, roster, destination, baseline=None):
    classes = {row["job_id"]: row["job"] for row in json.loads(roster.read_text(encoding="utf-8"))}
    coverage = defaultdict(set)
    cases = Counter()
    clears = Counter()
    same_class_clears = Counter()
    wipes = Counter()
    casts = Counter()
    caster_classes = defaultdict(set)
    usage = defaultdict(Counter)
    comparisons = defaultdict(Counter)
    optional_totals = Counter()
    optional_by_route = defaultdict(set)
    quakesand = {}

    with sweep.open(encoding="utf-8", newline="") as handle:
        records = csv.DictReader(handle)
        while batch := list(islice(records, len(POLICIES))):
            assert tuple(row["Policy"] for row in batch) == POLICIES
            identity = {tuple(row[field] for field in IDENTITY) for row in batch}
            assert len(identity) == 1
            route, seed, angel, one, two, three, duplicate = identity.pop()
            angel_class = int(angel)
            trio = tuple(map(int, (one, two, three)))
            assert int(duplicate) == (angel_class in trio)
            cohort = coverage[route, seed, angel_class]
            assert trio not in cohort
            cohort.add(trio)

            for index, row in enumerate(batch):
                policy = row["Policy"]
                cases[policy] += 1
                clears[policy] += int(row["Completed"])
                same_class_clears[policy] += int(row["Completed"]) * int(duplicate)
                wipes[policy] += int(row["Wipes"])
                if baseline is not None:
                    optional_wins = int(row["OptionalWins"])
                    optional_by_route[route].add(optional_wins)
                    optional_totals["wins"] += optional_wins
                    optional_totals["wipes"] += int(row["OptionalWipes"])
                    optional_totals["casts"] += int(row["OptionalInheritedCasts"])
                count = int(row["InheritedCasts"])
                casts[policy] += count
                if count:
                    caster_classes[policy].add(angel_class)
                if index not in (2, 4):
                    continue
                control = batch[index - 1]
                assert all(row[field] == control[field] for field in ("Donor", "Ability", "RequiredJP", "DonorJP", "LearnedAfterFight"))
                delta = int(row["EnemyTurns"]) - int(control["EnemyTurns"])
                if baseline is not None and row["Donor"] == "11" and row["Ability"] == "132":
                    quakesand[tuple(row[key] for key in IDENTITY)] = (
                        int(control["EnemyTurns"]), int(row["EnemyTurns"]), count, int(row["InheritedDamage"]))
                stats = comparisons[policy]
                stats["with_turns"] += int(row["EnemyTurns"])
                stats["without_turns"] += int(control["EnemyTurns"])
                stats["turns_delta"] += delta
                stats["faster"] += delta < 0
                stats["slower"] += delta > 0
                stats["cast_routes"] += count > 0
                skill = usage[int(row["Donor"]), int(row["Ability"])]
                skill["casts"] += count
                skill["effect_damage"] += int(row["InheritedDamage"])
                skill["effect_healing"] += int(row["InheritedHealing"])
                skill["control_turns"] += int(control["EnemyTurns"])
                skill["turns_delta"] += delta

    assert len(coverage) == 3 * 24
    assert set(classes) == set(range(24))
    assert all(trio == COMPANIONS for trio in coverage.values())
    assert all(cases[policy] == 145728 for policy in POLICIES)
    assert all(same_class_clears[policy] <= 18216 for policy in POLICIES)

    engine = list(csv.reader(native_log.read_text(encoding="utf-8-sig").splitlines()))
    route_rows = [row for row in engine if row and row[0] == "ANGEL_ROUTE"]
    encounters = [row for row in engine if row and row[0] == "ANGEL_ENCOUNTER"]
    skills = [row for row in engine if row and row[0] == "ANGEL_SKILL"]
    assert len(route_rows) == 15
    assert len(skills) == len(usage)
    for _, donor, ability, name, need, attempts, learned, cast_routes, count, damage, healing in skills:
        metric = usage[int(donor), int(ability)]
        assert (metric["casts"], metric["effect_damage"], metric["effect_healing"]) == tuple(map(int, (count, damage, healing)))
    assert all(caster_classes[policy] == set(classes) for policy in ("DamageInherited", "RecoveryInherited"))
    first = sorted({(int(row[7]), int(row[8])) for row in route_rows})
    late = sorted({int(row[9]) for row in route_rows})
    keeper = [row for row in encounters if row[3] == "Rootworn Keeper"]
    assert len(keeper) == len(route_rows)
    finale = sorted({int(row[12]) for row in route_rows})

    text = [
        f"THE HOLLOW STAR {'RC12' if baseline else 'RC11'} | NORMAL ANGEL BALANCE", "By RetchERezzed", "",
        f"{sum(clears.values()):,}/{sum(cases.values()):,} campaign routes cleared with {sum(wipes.values()):,} party wipes.",
        "48,576 distinct lineups cover each of the 24 angel classes with every trio of named companions.",
        "6,072 lineups pair the angel with the companion who shares their starting class.",
        f"{sum(same_class_clears.values()):,}/91,080 same-class runs cleared across all policies and route seeds.",
        "",
        "Policy                               Clears     Wipes    Skill uses",
    ]
    labels = {
        "StayInClass": "Stay in starting class",
        "DamageSlotEmpty": "Damage training, slot empty",
        "DamageInherited": "Damage training, inherited skill",
        "RecoverySlotEmpty": "Recovery training, slot empty",
        "RecoveryInherited": "Recovery training, inherited skill",
    }
    for policy in POLICIES:
        text.append(f"{labels[policy]:<34}{clears[policy]:>9,}{wipes[policy]:>10,}{casts[policy]:>14,}")
    text.extend((
        "", f"{sum(casts.values()):,} inherited casts used {sum(1 for row in skills if int(row[8]) > 0)} moves.",
        "Native fixtures verified selection and equip for each recipient class. Higher-rank moves sometimes exceeded",
        "the one-pass JP budget or had no suitable use. Both inherited policies used moves in every angel class.",
    ))
    for policy in ("DamageInherited", "RecoveryInherited"):
        stat = comparisons[policy]
        change = 100 * stat["turns_delta"] / stat["without_turns"]
        if abs(change) < 0.01:
            text.append(f"{labels[policy]} changed total enemy turns by less than 0.01% against its matched empty-slot routes.")
        else:
            text.append(f"{labels[policy]} changed total enemy turns {change:+.2f}% against its matched empty-slot routes.")
    fastest = min(skills, key=lambda row: (
        usage[int(row[1]), int(row[2])]["turns_delta"] /
        usage[int(row[1]), int(row[2])]["control_turns"]
    ))
    fastest_metric = usage[int(fastest[1]), int(fastest[2])]
    fastest_gain = 100 * -fastest_metric["turns_delta"] / fastest_metric["control_turns"]
    text.extend((
        f"The strongest inherited move in this policy was {fastest[3]}. It cut enemy turns {fastest_gain:.2f}% "
        f"in its {int(fastest[5]):,} matched routes.",
        "", "Pacing",
        f"Opening guardian median/p95 enemy turns {', '.join(f'{low}/{high}' for low, high in first)}. "
        f"Opening guardians beaten before acting {sum(int(row[13]) for row in route_rows):,}.",
        f"Late outer guardian medians {', '.join(map(str, late))}. Final boss medians {', '.join(map(str, finale))}.",
        f"Rootworn Keeper median/p95 {', '.join(f'{lo}/{hi}' for lo, hi in sorted({(int(row[6]), int(row[7])) for row in keeper}))}. "
        f"Keeper victories before its first turn {sum(int(row[8]) for row in keeper):,} of {sum(int(row[4]) for row in keeper):,}.",
    ))
    if baseline is not None:
        optional_rows = [row for row in engine if row and row[0] == "ANGEL_OPTIONAL"]
        expected_ids = {*range(2120, 2138), 1992, 1993, *(1900 + realm * 10 + mode for realm in range(8) for mode in range(2))}
        assert {int(row[3]) for row in optional_rows} == expected_ids
        assert {int(row[3]) for row in optional_rows if int(row[5]) == 2} == set(range(1901, 1972, 10))
        assert sum(int(row[6]) for row in optional_rows) == optional_totals["wins"]
        assert sum(int(row[7]) for row in optional_rows) == optional_totals["wipes"] == 0
        assert all(int(row[8]) == 0 for row in optional_rows)
        assert all(int(row[3]) == int(row[4]) == 48576 and int(row[5]) == 0 for row in route_rows)
        assert {name: len(rows) for name, rows in optional_by_route.items()} == {
            "OuterFirst": 1, "MixedAfterSix": 1, "MixedAfterFour": 1}
        assert {next(iter(rows)) for rows in optional_by_route.values()} == {13, 18, 27}
        with baseline.open(encoding="utf-8", newline="") as handle:
            previous = dict((identity, (control, turns, casts, damage))
                            for identity, control, turns, casts, damage in quakesand_pairs(csv.DictReader(handle)))
        assert previous.keys() == quakesand.keys() and len(quakesand) > 0
        assert all(quakesand[key][0] == previous[key][0] for key in quakesand)
        controls = sum(row[0] for row in quakesand.values())
        gains = [100 * (1 - sum(row[1] for row in group.values()) / controls) for group in (previous, quakesand)]
        damage_per_cast = [sum(row[3] for row in group.values()) / sum(row[2] for row in group.values())
                           for group in (previous, quakesand)]
        assert 0 < gains[1] < gains[0] and damage_per_cast[1] < damage_per_cast[0]
        initiative_losses = sum(int(row[11]) for row in optional_rows)
        text.extend((
            "", "Optional campaign encounters",
            f"{optional_totals['wins']:,} wins across all {len(expected_ids)} distinct pre-finale formations",
            f"in trials with 13, 18, or 27 optional fights. {optional_totals['casts']:,} inherited casts in those fights.",
            "Coverage includes all regional land and sea variants, outer sentry/roadside templates, eight",
            "two-enemy inner patrols, and both optional castle fights. Rootworn Keeper remains mandatory.",
            f"{initiative_losses / optional_totals['wins']:.1%} of optional battles ended before an enemy took a turn.",
            "", "Inherited Quakesand",
            "Inherited base/scaling power 250/180 to 205/148. Native Dervish keeps 250/180.",
            "Both versions use 10 MP and 30 CT. RC11 and RC12 used identical routes, seeds and empty-slot controls.",
            f"Across {len(quakesand):,} matched Quakesand cases, enemy turns fell {gains[0]:.2f}% in RC11 and {gains[1]:.2f}% in RC12",
            "relative to the same empty-slot control, including mandatory and optional battles.",
            f"Mean damage dealt per cast, capped at remaining enemy HP, fell from {damage_per_cast[0]:.1f} to {damage_per_cast[1]:.1f} across that cohort.",
        ))
    text.extend((
        "", "Method and limits",
        "Each route starts with four active characters and the authored starting shop budget. The angel's slot",
        "is tracked separately, even when a companion shares a class. Unites still require the named companions.",
        "Training policies fight the first guardian in the starting class, then change to a donor job at a safe",
        "stop. Victories earn native JP. The angel returns to the starting class at the first safe stop after",
        "automatic learning. Paired empty-slot controls use the same seed, donor and gear rules.",
        "The combat model uses the native damage formula with representative jobs, effects and AI.",
    ))
    if baseline is not None:
        text.extend((
            "Paired campaign routes include finite encounter samples, with HP/MP carried through each travel or",
            "dungeon leg into its guardian. The party can refill at an inn between legs, and keeps its item",
            "consumption and earnings. No repeated farming, resale credit or training gear transfer is assumed.",
            "The 235 post-finale Battle Archive formations were verified for native data, unlocks and no-loot",
            "flags. Their combat scripts remain outside the balance model. Live controls, exact AI and encounter",
            "transitions require a manual playtest.",
        ))
    else:
        text.extend((
            "This sweep covers required bosses with fully rested parties between encounters.",
            "Optional encounters, precise multi-target behavior and live controls are outside this sweep.",
        ))
    destination.write_text("\n".join(text) + "\n", encoding="utf-8")


if __name__ == "__main__":
    cli = argparse.ArgumentParser(description=__doc__)
    cli.add_argument("sweep", type=Path)
    cli.add_argument("native_log", type=Path)
    cli.add_argument("roster", type=Path)
    cli.add_argument("destination", type=Path)
    cli.add_argument("--baseline", type=Path, help="RC11 results using the identical optional routes")
    args = cli.parse_args()
    report(args.sweep, args.native_log, args.roster, args.destination, args.baseline)
