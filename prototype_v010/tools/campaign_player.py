"""Lantern Court's named protagonist and the Concord's regional recruits."""

from campaign_data import QUEST
from entity_authoring import action, ask, branch, cond_flag, cond_number, entity, flag, global_number, say
from world_preview import FLOOR, HEADQUARTERS, STARTING_TOWN_BIOME, coord


PLAYER_NAMED = "HS_PlayerNamed"
REQUEST_NAME = "HS_PlayerRequestName"
PLAYER_GENDER = "HS_PlayerGender"
PLAYER_COMMITTED = "HS_OriginCommitted"
GUIDE_POINT = (15, 15)
RECOMMENDED = (
    ("Warrior", "Armor and steady attacks"),
    ("Cleric", "Healing and recovery"),
    ("Wizard", "Elemental spells"),
    ("Fencer", "Quick single-target attacks"),
)
CLASS_GROUPS = (
    ("Arms and armor", ("Warrior", "Fencer", "Monk", "Hunter", "Aegis", "Valkyrie", "Samurai", "Reaper")),
    ("Spells and healing", ("Wizard", "Cleric", "Shaman", "Warlock", "Scholar", "Weaver", "Summoner", "Dervish")),
    ("Scouting and support", ("Rogue", "Beatsmith", "Nomad", "Chemist", "Ninja", "Assassin", "Mimic", "Beastmaster")),
)


def choice_menu(prompt, answer, options, back="Leave"):
    """Emit mutually exclusive native choice branches using an NPC-local answer."""
    numbered = [(label, number) for number, (label, _) in enumerate(options, 1)]
    return [
        ask(prompt, [*numbered, (back, 0)], answer),
        *[branch(cond_number(answer, number), steps) for number, (_, steps) in enumerate(options, 1)],
    ]


def class_menu(jobs, prompt):
    ids = {job["Name"]: job["ID"] for job in jobs.values()}
    members = [name for _, courses in CLASS_GROUPS for name in courses]
    if sorted(members) != sorted(ids):
        raise ValueError("The Lantern Court class groups need each of the 24 native jobs exactly once")

    def select_class(name):
        return [flag(f"HS_PlayerClass_{ids[name]:02d}")]

    groups = [
        (label, choice_menu(label, "HS_PlayerCourse", [(name, select_class(name)) for name in courses], "Back"))
        for label, courses in CLASS_GROUPS
    ]
    full_list = choice_menu("Which kind of class would you like?", "HS_PlayerClassGroup", groups, "Back")
    recommended = [(f"{name} | {role}", select_class(name)) for name, role in RECOMMENDED]
    return choice_menu(prompt, "HS_PlayerClassChoice", [*recommended, ("All 24 classes", full_list)], "Leave")


def training_menu(jobs):
    help_steps = [
        say("Each active traveler earns job points for their current class in battle."),
        say("As the class ranks up, eligible abilities and passives unlock automatically."),
        say("Your rank stays with each class when you switch. Your companions keep their own classes."),
        say("Only you can carry one inherited battle ability. Open Learn in the field Party menu and choose another class."),
        say("Select a learned ability that works with your equipment. Select it again to put it away."),
        say("Your inherited ability appears with your current class's abilities in battle."),
    ]
    return choice_menu("How can I help with classes?", "HS_PlayerTraining", [
        ("Change my class", class_menu(jobs, "Choose your class")),
        ("Class and ability help", help_steps),
    ])


def origin_guide(jobs, court_chart):
    welcome = [
        say("Easy. You're in Lantern Court. You fell from Heaven and came down in our square."),
        say("I saw your wings through the light. You were still wearing your armor when we carried you in."),
        say("The Concord has room for one more traveler. What name shall I put in the ledger?"),
        say("After you enter your name, speak to me again and we'll choose a class."),
        *choice_menu("Choose your appearance and enter your name", "HS_PlayerNameChoice", [
            ("Hero", [global_number(PLAYER_GENDER, 0), flag(REQUEST_NAME)]),
            ("Heroine", [global_number(PLAYER_GENDER, 1), flag(REQUEST_NAME)]),
        ]),
    ]
    choose_starter = [
        say("We have teachers for all kinds of fighting. Choose a class for the roads ahead."),
        say("Win battles to earn job points and learn eligible abilities as your class ranks up."),
        say("When companions join, open Party to decide who travels with you."),
        say("The south gate leads to the world map. Find Nan in the great tree at Gaia's Spear."),
        say("Accept her charge before asking anyone to join the Concord."),
        *class_menu(jobs, "Choose a starting class"),
    ]
    arrival = [
        flag("HS_TitleArrival", False),
        say("Easy. You're in Lantern Court. You fell from Heaven and came down in our square."),
        say("Your wings shone right through the mist. We brought you here while you were still wearing your armor."),
        say("When you're ready, take the south gate to the world map. Find Nan at the great tree in Gaia's Spear."),
        say("Accept the Concord's charge from Nan before asking anyone to join you."),
    ]
    returning = [
        branch(cond_flag("HS_TitleArrival"), arrival, [
            say("Welcome back. You can change your own class here. The companions you meet keep theirs."),
            *training_menu(jobs),
        ]),
    ]
    return entity(99033, tuple(coord(GUIDE_POINT).values()), "HS_Ledger", "Origin Guide", [
        action(0), court_chart,
        branch(cond_flag(PLAYER_COMMITTED), returning,
               [branch(cond_flag(PLAYER_NAMED), choose_starter, welcome)]),
        action(2),
    ], "Actor/Npc_OldManA", STARTING_TOWN_BIOME)


def headquarters_trainer(jobs, world):
    point = (HEADQUARTERS[0] + 4, HEADQUARTERS[1] + 3)
    if not world.safe_settlement(point) or point in world.props:
        raise ValueError("Gaia's Spear class trainer needs a clear seat inside the sanctuary")
    return entity(99408, tuple(coord(point).values()), "HS_ClassTrainer", "Trainer Bess", [
        action(0),
        branch(cond_flag(PLAYER_COMMITTED), [
            say("Take your time and try a different class. Your companions will be ready when you are."),
            *training_menu(jobs),
        ], [say("Speak with the Origin Guide at Lantern Court to name your traveler and choose a first class.")]),
        action(2),
    ], "Actor/Npc_MerchantArtisan", world.biome_at(*point))


def headquarters_appearance(world, existing):
    point = (HEADQUARTERS[0] - 4, HEADQUARTERS[1] + 3)
    occupied = {(row["Coord"]["X"], row["Coord"]["Z"]) for row in existing
                if row["Coord"]["Y"] == FLOOR + 1}
    if (not world.safe_settlement(point) or point in world.props or point in world.routes
            or point in occupied or world.surface[point][0] != FLOOR):
        raise ValueError("Gaia's Spear appearance keeper needs a clear, level place")
    return entity(99409, tuple(coord(point).values()), "HS_AppearanceKeeper", "Stylist Elin", [
        action(0),
        branch(cond_flag(PLAYER_COMMITTED), [
            say("Welcome. You can change your appearance here whenever you like. There's no charge."),
            *choice_menu("Choose your appearance. Both have the same stats.", "HS_AppearanceChoice", [
                ("Hero", [flag("HS_Appearance_0")]),
                ("Heroine", [flag("HS_Appearance_1")]),
            ]),
        ], [say("Visit the Origin Guide at Lantern Court to finish creating your traveler.")]),
        action(2),
    ], "Actor/Npc_MerchantArtisan", world.biome_at(*point))


def home_companions(heroes, jobs, story, world):
    homes = {site["job_id"]: site for site in world.sites if site["kind"] == "Origin"}
    records = []
    for index, hero in enumerate(heroes):
        job_id = hero["id"]
        name = hero["name"]
        site = homes[job_id]
        if site["name"] != name or site["realm"] != hero["realm"]:
            raise ValueError(f"Home site changed identity for {name}")
        point = site["point"]
        joined = f"HS_Recruited_{job_id:02d}"
        key = f"HS_Hero_{job_id:02d}"
        refresh = action(48, {"NpcKey": key, "RefreshCurrentOutfit": True})
        make_offer = [
            say(story["hero_intros"][name]["selection"]),
            *choice_menu(f"Ask {name} to join the Concord?", "HS_CompanionRecruit",
                         [("Recruit", [flag(joined), say(f"{name} joined the Concord and will be at Gaia's Spear.")])],
                         "Not yet"),
        ]
        acts = [
            action(0),
            branch(cond_flag(PLAYER_COMMITTED), [
                branch(cond_flag(QUEST), [branch(cond_flag(joined, False), make_offer)],
                       [say("Speak to Nan at Gaia's Spear and accept the Concord's charge. Then we can talk about traveling together.")]),
            ], [say("Meet the Origin Guide at Lantern Court before you head out with the Concord.")]),
            action(2),
            branch(cond_flag(joined), [refresh]),
        ]
        actor_key = "ActorTexturePathF" if hero["gender_id"] == 1 else "ActorTexturePathM"
        record = entity(99000 + index, tuple(coord(point).values()), key,
                        f"{name} ({hero['job']})", acts, jobs[job_id][actor_key], world.biome_at(*point))
        record["NpcData"]["Outfits"][0]["Condition"] = cond_flag(joined, False)
        record["Comments"] = f"{name} waits at {site['site']} in {site['realm']}."
        records.append(record)
    return records


GAIA_DIALOGUE = {
    "Kael": "Ilyra wants a written report on the north trail. Three deer, one limping, no prophecy. I drew the hoofprints so she can't complain about my spelling.",
    "Mira": "The little moths won't drink while you're looking. Set the dish down and turn your back. Yes, that includes you.",
    "Orren": "I asked Lysandra to listen at the well. She brought three measuring rods. I was relieved; I didn't want to go down there alone.",
    "Seren": "Would you care for a practice bout? Privately, if you please. Tovan applauded my footwork yesterday and I forgot which foot came next.",
    "Tovan": "Nan says carrying water builds patience. I carried both buckets at once. I think I've missed her point.",
    "Elowen": "Seren says I can stop calling it an inspection and admit I'm helping with the handrails. Fine. She can hold the nails.",
    "Finn": "I told Nan the spare blankets fell off a wagon. She thanked me and asked whose wagon.",
    "Saela": "I meant to stay one night. Now I know which stair creaks and how everyone takes their tea. Don't tell Zahra; she'll start calling this home.",
    "Vesper": "Auri asked whether I've ever invited the sea spirit to tea. I said I'd prefer a creditor who wipes its feet. She saved it a cup anyway.",
    "Brann": "I've set the watch in pairs. Nobody takes the last shift alone. That includes you, if you were about to volunteer.",
    "Ren": "I asked Nan where she learned to make that stew. She asked about my family. We were meant to be discussing carrots; we talked until the pot was empty.",
    "Dara": "Ren polished the shields. I put handles on the storage rack. Now they're beautiful and we can actually reach them. A fine partnership.",
    "Lysandra": "The eastern star moved. My notes were under my supper plate, so the proof has a gravy stain. Ilyra is being very patient about it. Very loudly.",
    "Auri": "My friend likes the chair by the door. Vesper brought her a cushion without asking whether spirits need cushions. I thought that was kind.",
    "Ilyra": "I've left two columns in the ledger. One for what you saw, one for what you think it means. Don't make me guess which is which.",
    "Selene": "Mira apologized for laughing in the memorial garden. I told her about the woman buried there. She would have asked what the joke was.",
    "Kerris": "The south path has a blind corner. I've checked it. The children use it for hide-and-seek. I take the long way round now.",
    "Eira": "I could mend that sleeve three different ways. Rill says I should ask which one you want. Annoying when he's right. Do you like blue?",
    "Zahra": "Saela claims she's leaving tomorrow. Her boots are under the same bench as mine. I'll pack us lunch either way.",
    "Petra": "Finn offered to test a remedy so I could save the ingredients. That's not how testing works. I gave him lunch instead; at least that's safe to swallow.",
    "Rill": "I borrowed Brann's voice for the watch. Dara caught me before I spoke. Apparently, Brann never skips.",
    "Cato": "Tovan tapped a rhythm on his bowl and I wrote an entire march. Then Nan asked us to finish washing up. The encore was less well received.",
    "Maris": "Finn says he doesn't deserve another chance. I told him the bread won't knead itself. He can argue with me while his hands are useful.",
    "Nyx": "Kerris left me a note. Four words. I wrote back with three. We're having quite a conversation.",
}


def headquarters_companions(heroes, jobs, world, other_entities):
    """Seat the recruited companions in four clear pockets beside the main courtyard."""
    origin_x, origin_z = HEADQUARTERS
    seats = [(origin_x + side * x, origin_z + end * z)
             for side, end in ((-1, -1), (1, -1), (1, 1), (-1, 1))
             for z in (5, 7) for x in (9, 11, 13)]
    occupied = {(row["Coord"]["X"], row["Coord"]["Z"])
                for row in other_entities if row["Coord"]["Y"] == FLOOR + 1}
    biome = world.local_map_ids["headquarters"]
    records = []
    for hero, (x, z) in zip(heroes, seats, strict=True):
        if ((x, z) in occupied or (x, z) in world.props or world.biome_at(x, z) != biome
                or world.surface[(x, z)][0] != FLOOR or (x, z) in world.routes
                or any(world.voxel(x, y, z) & 255 for y in range(FLOOR + 1, FLOOR + 4))):
            raise ValueError(f"Gaia's Spear companion needs a clear seat at {(x, z)}")
        job_id, name = hero["id"], hero["name"]
        actor_key = "ActorTexturePathF" if hero["gender_id"] == 1 else "ActorTexturePathM"
        record = entity(101800 + job_id, tuple(coord((x, z)).values()), f"HS_GaiaCompanion_{job_id:02d}",
                        f"{name} ({hero['job']})", [action(0), say(GAIA_DIALOGUE[name]), action(2)],
                        jobs[job_id][actor_key], biome)
        record["NpcData"]["Outfits"][0]["Condition"] = cond_flag(f"HS_Recruited_{job_id:02d}")
        record["Comments"] = f"{name} lives at Gaia's Spear after recruitment."
        records.append(record)
    return records


def companion_leads(world, realm):
    return [
        branch(cond_flag(f"HS_Recruited_{site['job_id']:02d}"),
               [say(f"{site['name']} is with the Concord.")],
               [say(f"Look for {site['name']} at {site['site']}.")])
        for site in world.sites if site["kind"] == "Origin" and site["realm"] == realm
    ]
