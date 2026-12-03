"""Create the native action resolved when a Hollow Star Unite is committed."""
from campaign_data import variant


def status(status_id, turns):
    return {"StatusID": status_id, "Chance": 100, "Count": turns}


PROFILES = {
    "team_heal_cleanse": (56, {
        "BasePower": -50, "ScalingPower": -130,
        "AbilityMods": [{"Tag": 75, "Value1": 2, "Value2": 0}],
    }),
    "physical_single": (24, {
        "Scope": 0, "BasePAtkRate": 165, "ScalingPAtkRate": 95,
        "BasePower": 25, "ScalingPower": 90,
        "EnabledWeaponTypes": list(range(11)), "EnabledUnarmed": True,
    }),
    "physical_all": (24, {
        "Scope": 1, "BasePAtkRate": 125, "ScalingPAtkRate": 65,
        "BasePower": 15, "ScalingPower": 65,
        "EnabledWeaponTypes": list(range(11)), "EnabledUnarmed": True,
    }),
    "magic_single": (6, {"BasePower": 76, "ScalingPower": 255, "MndRate": 70, "DexRate": 30}),
    "magic_all": (46, {"BasePower": 52, "ScalingPower": 235}),
    "party_guard": (56, {
        "BasePower": 0, "ScalingPower": 0, "IsMAbil": False,
        "TargetStatuses": [status(32, 2), status(33, 2)],
    }),
    "party_power": (56, {
        "BasePower": 0, "ScalingPower": 0, "IsMAbil": False,
        "TargetStatuses": [status(12, 3), status(14, 3)],
    }),
}
TRIO_POWER = {
    "team_heal_cleanse": {"BasePower": -64, "ScalingPower": -155},
    "physical_single": {"BasePAtkRate": 195, "ScalingPAtkRate": 110, "BasePower": 45},
    "physical_all": {"BasePAtkRate": 145, "ScalingPAtkRate": 80, "BasePower": 25},
}


def unite_ability_records(database, unites):
    records = []
    for unite in unites:
        template, overrides = PROFILES[unite["profile"]]
        participants = ", ".join(unite["heroes"])
        cost = unite["participant_mp"]
        settings = dict(
            Comments=unite["comments"], JP=0, HPCost=0, MPCost=cost, APCost=0, CTCost=0, CDCost=0,
            FieldEnabled=False, ScopeLocked=True, IsSightLearned=False,
            IsDefaultLocked=False, HideIfUnusable=False, TargetStatuses=[], UserStatuses=[], AbilityMods=[],
            Description=f"{unite['effect']} {participants} each spend a turn and {cost} MP.",
        )
        settings.update(overrides)
        if len(unite["heroes"]) == 3:
            settings.update(TRIO_POWER.get(unite["profile"], {}))
        records.append(variant(database[template], unite["ability_id"], f"Unite - {unite['name']}", **settings))
    return records
