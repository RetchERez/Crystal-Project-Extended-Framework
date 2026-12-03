"""Evaluate the authored access conditions for gear and the castle throne."""
import sys
import unittest
from pathlib import Path

sys.path.insert(0, str(Path(__file__).resolve().parents[1] / "prototype_v010/tools"))

from campaign_data import FINALE_OPEN, FINALE_WON, QUEST, gear_id, lore, outer_flag
from campaign_events import court_outfitter_steps, dungeon_events, finale_events, steward_steps
from world_preview import HEADQUARTERS, Overworld


class Actions:
    def __init__(self, *flags):
        self.flags = set(flags)
        self.battles = []
        self.stock = set()
        self.numbers = {}
        self.messages = []
        self.gold = 0
        self.inns = 0
        self.rates = {}
        self.level = 1

    def condition(self, rule):
        tag, data = rule["ConditionType"], rule["Data"]
        if tag == 0:
            return True
        if tag == 3:
            return ((data["VariableKey"] in self.flags) == data["Flag"]) != rule["IsNegation"]
        if tag == 4:
            return (self.numbers.get(data["VariableKey"], 0) == data["Number"]) != rule["IsNegation"]
        if tag == 22:
            return False
        if tag == 12:
            return (self.level >= data['Count']) != rule['IsNegation']
        raise AssertionError(f"Unhandled condition {tag}")

    def interact(self, steps, *answers):
        choices = iter(answers)
        self.numbers.clear()
        self.messages.clear()

        def run(actions):
            for action in actions:
                tag, data = action["ActionType"], action["Data"]
                if tag == 1:
                    self.messages.append(data["Message"])
                elif tag == 3:
                    branch = "True" if self.condition(data["Condition"]) else "False"
                    run(data[f"ConditionActions{branch}"])
                elif tag == 5:
                    self.rates = {(item["LootType"], item["LootValue"]): item["CostRate"] for item in data["Stock"]
                                  if self.condition(item["Condition"])}
                    self.stock = set(self.rates)
                elif tag == 6:
                    (self.flags.add if data["Flag"] else self.flags.discard)(data["VariableKey"])
                elif tag == 7:
                    self.numbers[data["VariableKey"]] = 1 if data["VariableType"] == 3 else data["Number"]
                elif tag == 16:
                    self.numbers[data["VariableKey"]] += data["Number"]
                elif tag == 14:
                    answer = next(choices, 0)
                    choice = next(item for item in data["Choices"] if item["AnswerVariableValue"] == answer)
                    if choice["Cost"] > self.gold:
                        answer = 0
                    else:
                        self.gold -= choice["Cost"]
                    self.numbers[data["AnswerVariableKey"]] = answer
                elif tag == 15:
                    self.inns += 1
                elif tag == 27:
                    self.battles.append(data["TroopID"])

        run(steps)


class CampaignAccessTest(unittest.TestCase):
    @classmethod
    def setUpClass(cls):
        cls.story = lore()
        cls.world = Overworld()

    def test_lantern_court_sells_all_jobs_gear_and_gaia_requires_its_shops(self):
        x, z = HEADQUARTERS
        nan = steward_steps(self.story, (x, z + 3), self.world)
        outfitter = court_outfitter_steps(self.story)
        ordinary = {(2, gear_id(kind, tier=0)) for kind in range(19)}
        advanced = {(2, gear_id(kind, tier=2)) for kind in range(19)}
        player = Actions(QUEST)
        player.interact(nan, 2)
        self.assertFalse(player.stock)
        self.assertTrue(any("Olin" in line for line in player.messages))
        player.interact(outfitter, 1)
        self.assertTrue(ordinary <= player.stock)
        self.assertFalse(advanced & player.stock)
        self.assertNotIn((1, 1803), player.stock)
        for region in self.story["realms"].values():
            player = Actions(QUEST, outer_flag(region))
            player.interact(outfitter, 1)
            self.assertFalse(advanced & player.stock)
            player.level = 11
            player.interact(outfitter, 1)
            self.assertTrue(advanced <= player.stock)
            self.assertTrue({(1, 1803), (1, 1804)} <= player.stock)

    def test_each_gaia_upgrade_can_be_first_and_never_charges_twice(self):
        from campaign_headquarters import UPGRADES, headquarters_upgrades

        entities = list(headquarters_upgrades(self.story, self.world, ()))
        first_guardian = outer_flag(self.story["realms"]["Thornwake"])
        for (key, _, cost, *_), entity in zip(UPGRADES, entities, strict=True):
            with self.subTest(service=key):
                steps = entity["NpcData"]["Pages"][0]["Actions"]
                upgrade = "THS_GAIA_" + key.upper()
                if key == 'Inn':
                    # The sanctuary inn is prebuilt, including before Nan's
                    # charge. Only the three shops are paid construction.
                    self.assertEqual(cost,0)
                    guest=Actions();guest.gold=0
                    guest.interact(steps,2);guest.interact(steps,2)
                    self.assertEqual(guest.gold,0)
                    self.assertEqual(guest.inns,2)
                    self.assertIn(upgrade,guest.flags)
                    continue
                too_early = Actions(QUEST)
                too_early.gold = cost
                too_early.interact(steps, 1)
                self.assertEqual(too_early.gold, cost)
                self.assertNotIn(upgrade, too_early.flags)

                player = Actions(QUEST, first_guardian)
                player.gold = cost - 1
                player.interact(steps, 1)
                self.assertNotIn(upgrade, player.flags)
                self.assertEqual(player.gold, cost - 1)
                self.assertFalse(player.stock)
                self.assertEqual(player.inns, 0)

                player.gold = cost + 7
                player.interact(steps, 0)
                self.assertNotIn(upgrade, player.flags)
                self.assertEqual(player.gold, cost + 7)
                player.interact(steps, 1)
                self.assertEqual(player.gold, 7)
                self.assertIn(upgrade, player.flags)
                player.level = 15
                player.interact(steps, 2)
                player.interact(steps, 2)
                self.assertEqual(player.gold, 7)
                if key == "Inn":
                    self.assertEqual(player.inns, 2)
                else:
                    kinds = {"Weapons": range(11), "Armor": range(11, 19)}
                    if key == "Items":
                        self.assertEqual(player.stock, {(1, id) for id in (1800, 1801, 1802, 1803, 1804, 1810)})
                    else:
                        self.assertEqual(player.stock, {(2, gear_id(kind, tier))
                                                         for kind in kinds[key] for tier in range(4)})
                    self.assertEqual(set(player.rates.values()), {100})

    def test_nan_keeps_start_short_and_unites_in_a_direct_menu_entry(self):
        x, z = HEADQUARTERS
        guide = steward_steps(self.story, (x, z + 3), self.world)
        player = Actions()
        player.interact(guide, 1)
        self.assertEqual(len(player.messages),2)
        self.assertLessEqual(sum(len(line.split()) for line in player.messages),40)
        self.assertTrue(any("three companions" in line for line in player.messages))
        region = list(self.story["realms"]).index("Bellsunder") + 1
        player.interact(guide, 6, region)
        self.assertTrue(any("Common Bell" in line for line in player.messages))
        self.assertTrue(any("Della" in line for line in player.messages))

    def test_keep_uses_noncombat_keeper_and_accepts_already_finished_campaign(self):
        entities = finale_events(self.story, self.world)
        boss = next(row for row in entities if row["ID"] == 100300)
        guard = next(row for row in entities if row["ID"] == 100303)
        key = "THS_CROWN_PASSAGE_CLEARED"
        self.assertIsNone(guard['SparkData'])
        self.assertEqual(guard['NpcData']['Key'],'THS_CrownPassageKeeper')
        keeper_actions = guard['NpcData']['Pages'][0]['Actions']
        actions = boss["NpcData"]["Pages"][0]["Actions"]
        blocked = Actions()
        blocked.interact(keeper_actions)
        blocked.interact(actions,1)
        self.assertNotIn(key,blocked.flags)
        self.assertEqual([],blocked.battles)
        player = Actions(FINALE_OPEN)
        # The final confrontation needs the eight-seal gate, never a ninth
        # regional/keeper fight. Visiting the keeper is a normal conversation.
        player.interact(actions, 1)
        self.assertEqual([1990], player.battles)
        player.interact(keeper_actions)
        self.assertIn(key,player.flags)
        self.assertEqual([1990],player.battles)
        player.interact(keeper_actions)
        self.assertEqual([1990],player.battles)
        player = Actions(FINALE_OPEN, FINALE_WON)
        player.interact(actions, 1)
        self.assertEqual([], player.battles)

    def test_main_archdemon_fight_is_independent_of_existing_wins(self):
        entries = dungeon_events(self.story, self.world)
        actions = next(row for row in entries if row["ID"] == 100100)["NpcData"]["Pages"][0]["Actions"]
        other_victories = [outer_flag(region) for name, region in self.story["realms"].items() if name != "Thornwake"]
        for count in range(8):
            player = Actions(QUEST, *other_victories[:count])
            player.interact(actions, 1)
            self.assertEqual([1902], player.battles)


if __name__ == "__main__":
    unittest.main()
