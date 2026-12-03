"""Nan's optional, repeatable local errands, using persistent native variables.

By RetchERezzed. The caller owns Nan's main conversation and target NPCs.
Only one request can be active. Nothing here changes companions, combat,
campaign gates, XP, inventory consumption or Nan's existing sayings.
"""
from __future__ import annotations

from entity_authoring import (
    ask, branch, cond_flag, cond_global_number, cond_number,
    flag, global_number, say,
)
from quest_rewards import reward_steps

JOB = "THS_Radiant_Job"
ACTIVE = "THS_Radiant_Active"
DONE = "THS_Radiant_Done"
MAIN = "THS_Radiant_Menu"
ACCEPT = "THS_Radiant_Accept"
CURRENT = "THS_Radiant_Current"
ABANDON = "THS_Radiant_Abandon"
GOLD = 25
FIELD_TONIC = 1800
REQUEST_COUNT = 24

PURPOSES = (
    "Deliver Nan's sealed medical pack",
    "Read and check the route plate",
    "Collect the latest field log",
)
OBJECTIVE_REPLIES = (
    "Nan's medical pack arrived sealed and dry. I'll put it with our supplies. Please tell her it reached us.",
    "Let's check the route plate together. The marked bearings are still readable. Tell Nan the route notes are sound.",
    "Here is the field log Nan asked for. These are observations from the site, all in order. Take the notes back to her.",
)


def _clear():
    return [flag(ACTIVE, False), flag(DONE, False), global_number(JOB, 0)]


def _payout():
    # Clear persistent eligibility before granting either reward.
    return [*_clear(), say("That is one less thing for the neighbors to worry about. The reward keeps pace with your company. Here is your gold and one tonic. Thank you."),
            *reward_steps(base_gold=GOLD, supply=FIELD_TONIC, count=1)]


def _job_cases(steps):
    """Keep job IDs native Scope 2 numbers, independent of local menu answers."""
    return [branch(cond_global_number(JOB, job), steps(job)) for job in range(1, REQUEST_COUNT + 1)]


def _description(destinations, job, completed=False):
    destination = destinations[(job - 1) // 3]
    purpose = PURPOSES[(job - 1) % 3]
    place = f"{destination['name']} at {destination['site']} in {destination['region']}"
    task = purpose[:1].lower() + purpose[1:] + f" {('to', 'with', 'from')[(job - 1) % 3]} {place}"
    if completed:
        return f"Finished: {task}. Report to Nan through Current Request. Your gold and one-tonic reward scales with your company's current level."
    return f"Still to do: {task}. Speak to them there, then return to Nan. Your gold and one-tonic reward scales with your company's current level."


def _reminder(destinations):
    return _job_cases(lambda job: [branch(cond_flag(DONE),
                                        [say(_description(destinations, job, True))],
                                        [say(_description(destinations, job))])])


def _abandon():
    return [ask("Abandon this request? There is no reward for an unfinished or abandoned errand.",
                [("Abandon request", 1), ("Keep request", 0)], ABANDON),
            branch(cond_number(ABANDON, 1), [*_clear(), say("All right. I will leave that request for someone else. Ask me again when you have room for another.")])]


def journal_steps(destinations):
    """Return Nan's three-choice request submenu for eight named target NPCs.

    destinations has exactly eight dictionaries containing nonempty string
    name (NPC), site (actual location), and region. Index i owns job IDs
    i*3+1 through i*3+3. Main answers are Ask=1, Current=2, Leave=0.
    """
    if len(destinations) != 8 or any(not isinstance(row, dict) or
                                    any(not isinstance(row.get(key), str) or not row[key].strip()
                                        for key in ("name", "site", "region")) for row in destinations):
        raise ValueError("Radiant requests require eight named NPC/site/region destinations")
    roll = global_number(JOB, REQUEST_COUNT)
    roll["Data"]["VariableType"] = 3  # Native Random.Next(Number) + 1, once after acceptance.
    offer = [ask("I have a few small errands: a medical pack to deliver, a route plate to read, or a field log to collect. One request at a time. Rewards start at 25 gold and one Field Tonic, and scale with your company's current level. Will you take one?",
                 [("Accept a request", 1), ("Leave", 0)], ACCEPT),
             branch(cond_number(ACCEPT, 1), [roll, flag(DONE, False), flag(ACTIVE),
                                            *_job_cases(lambda job: [say(_description(destinations, job))])])]
    report = [*_reminder(destinations),
              ask("The errand is complete. What would you like to do?",
                  [("Report completed request", 1), ("Abandon request", 2), ("Leave", 0)], CURRENT),
              branch(cond_number(CURRENT, 1), _job_cases(lambda _: _payout())),
              branch(cond_number(CURRENT, 2), _abandon())]
    unfinished = [*_reminder(destinations),
                  ask("Keep this request, or let it go?", [("Abandon request", 2), ("Leave", 0)], CURRENT),
                  branch(cond_number(CURRENT, 2), _abandon())]
    return [ask("Local requests. I will only put one in your hands at a time.",
                [("Ask for a request", 1), ("Current request", 2), ("Leave", 0)], MAIN),
            branch(cond_number(MAIN, 1), [branch(cond_flag(ACTIVE), _reminder(destinations), offer)]),
            branch(cond_number(MAIN, 2), [branch(cond_flag(ACTIVE),
                                               [branch(cond_flag(DONE), report, unfinished)],
                                               [say("You have no local request in progress. Ask for one whenever you are ready.")])])]


def objective_steps(index):
    """Append to the matching target NPC; silently ignore other request sites."""
    if type(index) is not int or not 0 <= index < 8:
        raise ValueError("Radiant objective index must be an integer from zero through seven")
    matching = [branch(cond_global_number(JOB, index * 3 + purpose + 1),
                       [flag(DONE), say(OBJECTIVE_REPLIES[purpose])]) for purpose in range(3)]
    return [branch(cond_flag(ACTIVE), [branch(cond_flag(DONE, False), matching)])]
