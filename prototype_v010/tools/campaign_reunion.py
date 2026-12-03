"""Generate the optional castle evidence and postgame Hall reunion."""
import json

from campaign_data import CANON, FINALE_OPEN, FINALE_WON
from entity_authoring import action, ask, branch, cond_flag, cond_number, entity, flag, number, say
from world_preview import FINALE_BIOME, STARTING_TOWN_BIOME, coord


STORY = json.loads((CANON / "CAMPAIGN_REUNION_RC6.json").read_text(encoding="utf-8"))
HERO_IDS = {
    hero["name"]: hero["job_id"]
    for hero in json.loads((CANON / "HERO_ROSTER_CANONICAL.json").read_text(encoding="utf-8"))
}
RECRUIT_COUNT = "THS_ReunionRecruitCount"
REUNION_ANSWER = "THS_ReunionAnswer"
REUNION_SEEN = "THS_REUNION_SEEN"
LEDGER_READ = "THS_KEEPERS_LEDGER_READ"


def narration(text):
    step = say(text)
    step["ActionType"] = 61
    return step


def recruit_flag(job_id):
    return f"HS_Recruited_{job_id:02d}"


def castle_evidence_entity():
    """The East Archive is on the castle floor and stays readable after victory."""
    texture = "Actor/Npc_OldWomanA"
    witnesses = [
        branch(cond_flag(recruit_flag(HERO_IDS[name])), [
            narration(f"{name}: {text}")
        ])
        for name, text in STORY["ledger_witnesses"].items()
    ]
    pages = [
        branch(cond_flag(FINALE_WON),
               [say("We kept the ledger open. People can come and read what their families left here.")],
               [say("Before you go to the throne, see what we asked the Keeper to carry.")]),
        *[narration(text) for text in STORY["ledger"]],
        *witnesses,
        branch(cond_flag(LEDGER_READ, False), [flag(LEDGER_READ)]),
    ]
    steps = [action(0), branch(cond_flag(FINALE_OPEN), pages, [say("The archive is still sealed.")]), action(2)]
    record = entity(100315, tuple(coord((139, 96)).values()), "THS_KeepersLedger",
                    "East Archive Keeper", steps, texture, FINALE_BIOME)
    record["Comments"] = "Optional evidence, East Archive of Hollow Crown Castle."
    return record


def finale_witness_steps():
    """One optional exchange before the boss for players who read the ledger."""
    scene, response = STORY["confrontation"]
    return [branch(cond_flag(FINALE_WON, False), [
        branch(cond_flag(LEDGER_READ), [narration(scene), say(response)]),
    ])]


def reunion_entity():
    """Invite a completed campaign's permanently recruited cast back to the Hall."""
    exchange_names = [name for name, _ in STORY["reunion_exchanges"]]
    if len(exchange_names) != 24 or set(exchange_names) != HERO_IDS.keys():
        raise ValueError("The reunion needs one speech from each of the 24 canonical heroes")

    increment = number(RECRUIT_COUNT, 1)
    increment["ActionType"] = 16
    count = [
        number(RECRUIT_COUNT, 0),
        *[branch(cond_flag(recruit_flag(job_id)), [increment]) for job_id in sorted(HERO_IDS.values())],
    ]
    reunion = [
        *[narration(text) for text in STORY["reunion_opening"]],
        *[narration(f"{name}: {text}") for name, text in STORY["reunion_exchanges"]],
        *[branch(cond_flag(ending), [narration(text)]) for ending, text in STORY["reunion_endings"].items()],
        narration(STORY["reunion_closing"]),
        flag(REUNION_SEEN),
    ]
    invitation = [
        ask("Shall we call everyone to the table?", [("Gather the Concord", 1), ("Later", 0)], REUNION_ANSWER),
        branch(cond_number(REUNION_ANSWER, 1), reunion),
    ]
    ready = [
        *count,
        branch(cond_number(RECRUIT_COUNT, 24), invitation,
               [say("There's a chair for every companion. Once all twenty-four join your fellowship, we'll set the table.")]),
    ]
    steps = [
        action(0),
        branch(cond_flag(REUNION_SEEN), [say("There's still tea for anyone who comes back through the door.")], [
            branch(cond_flag(FINALE_WON), ready, [
                say("This table will be waiting when the roads are safe again."),
            ]),
        ]),
        action(2),
    ]
    record = entity(99410, tuple(coord((13, 18)).values()), "THS_ConcordReunion",
                    "Concord Host", steps, "Actor/Npc_MerchantArtisan", STARTING_TOWN_BIOME)
    record["Comments"] = "Optional postgame reunion, Hall of Companions."
    return record
