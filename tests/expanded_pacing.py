"""Headless path/contact and native-reward pacing model for the connected world.

Paths use authored walking geometry, directional treads and closed story gates.
Contact sampling is an uncertainty model, not a substitute for native AI play.
"""
from collections import Counter
import heapq
import json
import math
from pathlib import Path
from random import Random
import sys

ROOT = Path(__file__).resolve().parents[1]
sys.path.insert(0, str(ROOT / 'prototype_v010/tools'))
from campaign_data import FINALE_OPEN, FINALE_WON, lore, outer_flag, seal_flag, read_database
from campaign_player import PLAYER_COMMITTED, PLAYER_NAMED
from campaign_region_quests import REPLAY as ACTIVITIES, required_activity
from seamless_sidequests import REPLAY as SIDEQUESTS
from seamless_world import SeamlessWorld, CENTERS, GAIA, FLOOR, TOWN_BIOMES
from seamless_campaign import walk_records
from simulate_rc5_playthrough import Replay, coords


class WalkingGraph:
    def __init__(self, world, entities):
        self.world = world
        self.nodes = world.walk_positions()
        self.gates = {coords(e['Coord']): e['DoorData']['RequiredGlobalFlag']
                      for e in entities if e.get('DoorData') and e['DoorData']['RequiredGlobalFlag']}
        self.cache = {}

    def neighbors(self, p, blocked):
        x, y, z = p
        for dx, dz in ((1, 0), (0, 1), (-1, 0), (0, -1)):
            for dy in (0, -1, 1):
                q = x + dx, y + dy, z + dz
                if q not in self.nodes or q in blocked:
                    continue
                if dy:
                    low = q if dy < 0 else p
                    if low not in self.world.ramps:
                        continue
                    facing = (self.world.voxel(*low) >> 12) & 3
                    if ((0, -1), (1, 0), (0, 1), (-1, 0))[facing] != ((-dx, -dz) if dy < 0 else (dx, dz)):
                        continue
                yield q

    def path(self, start, end, flags, near=True):
        blocked = frozenset(p for p, flag in self.gates.items() if not flags.get(flag))
        key = start, end, blocked, near
        if key in self.cache:
            return self.cache[key]
        goals = ({end} if not near else
                 {(end[0] + dx, end[1] + dy, end[2] + dz)
                  for dx, dz in ((1, 0), (-1, 0), (0, 1), (0, -1)) for dy in (0, -1, 1)}) & self.nodes - blocked
        if not goals:
            raise ValueError(('No clear destination', end))
        def h(p):
            return max(0, abs(p[0] - end[0]) + abs(p[2] - end[2]) - (1 if near else 0))
        queue = [(h(start), 0, start)]
        costs = {start: 0}; previous = {}
        while queue:
            _, cost, p = heapq.heappop(queue)
            if costs[p] != cost:
                continue
            if p in goals:
                route = [p]
                while p in previous:
                    p = previous[p]; route.append(p)
                result = tuple(reversed(route))
                self.cache[key] = result
                return result
            for q in self.neighbors(p, blocked):
                # Prefer marked roads without forbidding sensible shortcuts.
                step = 10 if (q[0], q[2]) in self.world.routes else 12
                new = cost + step
                if new < costs.get(q, float('inf')):
                    costs[q] = new; previous[q] = p
                    heapq.heappush(queue, (new + 10 * h(q), new, q))
        raise ValueError(('Unreachable walking destination', start, end))


def contact_candidates(path, sparks, spark_types, world):
    """Closest visible approach per spark, retaining actual 3D floor separation."""
    result = []
    for spark in sparks:
        p = coords(spark['Coord']); spec = spark_types[spark['SparkData']['SparkID']]
        radius = spec['AggroDist'] + spec['WanderRadius'] + .375
        candidates = sorted((sum((a-b)**2 for a, b in zip(q, p)), i, q) for i, q in enumerate(path)
                            if abs(q[0]-p[0]) <= radius and abs(q[2]-p[2]) <= radius)
        for d2, index, q in candidates:
            if d2>radius**2: break
            # Test visibility before selecting the closest valid approach.
            samples = max(1, math.ceil(math.sqrt(d2) * 2))
            los = all((world.voxel(round(p[0]+(q[0]-p[0])*t/samples),
                               round(p[1]+(q[1]-p[1])*t/samples)+1,
                               round(p[2]+(q[2]-p[2])*t/samples)) & 255) == 0
                  for t in range(1, samples))
            if los:
                result.append((index, spark, math.sqrt(d2), spec));break
    return sorted(result, key=lambda row: (row[0], row[1]['ID']))


def native_level(experience, fixtures):
    return max(int(k) for k, row in fixtures['xp_thresholds'].items() if row['cumulative'] <= experience)


def aggro_distance(spec, max_monster_level, party_level, unique=False):
    difference = max_monster_level - party_level
    if not unique and not spec['RunsAway'] and difference <= -10:
        return 0
    return spec['AggroDist'] * (.75 if -10 < difference <= -5 else 1)


class PacingReplay(Replay):
    def __init__(self, mod, graph, fixtures, economy, seed, style, reload_policy='biome'):
        # Replay only needs world.index during initialization; no binary fixture
        # is substituted for the actual navigation geometry used below.
        class Bounds:
            index = {(63, 63): None}
        self.graph = graph; self.fixtures = fixtures; self.style = style
        self.rng = Random(seed); self.experience = 0; self.walked = 0
        self.defeated = set(); self.contacts = 0; self.optional_fights = 0
        self.boss_milestones = []; self.battle_counts = Counter(); self.receipts = Counter()
        self.spent = Counter(); self.lowest_gold = 100000; self.skipped_purchase = 0
        self.next_free_rest = True; self.pressure = 0; self.unrested_fights = 0
        self.party = (seed % 24, 11, 17, 19)
        self.profiles = {str(row['id']): row for row in economy['job_equipment_profiles']}
        self.contacts_cache = graph.__dict__.setdefault('contacts_cache', {})
        self.boundary_cache = graph.__dict__.setdefault('boundary_cache', {})
        self.spark_specs = {s['ID']: s for s in mod['Sparks']}
        self.entities = mod['Entities']; self.funded=set(); self.no_rest_stops=0
        self.reload_policy=reload_policy;self.supply_shortfalls=0;self.supply_used=Counter()
        self.stress=1+(seed//24)%2
        self.base_ids={r['ID']:(r['BaseID'] or r['ID']) for r in mod['Biomes']}
        self.last_base=None
        super().__init__(mod, Bounds(), (), active_jobs=self.party[1:])
        self.flags.update({PLAYER_COMMITTED: True, PLAYER_NAMED: True, 'HS_TitleArrival': True})
        inn_row=next(r for r in self.entities if (r.get('NpcData') or {}).get('Key')=='THS_GaiaUpgrade_Inn')
        if not any(a.get('Text')=='Build the Inn' for a in walk_records(inn_row)):self.funded.add('Inn')
        self.record = lambda *a, **k: None

    def reward(self, kind, identifier, count):
        if kind == 3:
            self.receipts['quest_or_start'] += count
        super().reward(kind, identifier, count)

    def walk(self, destination, near=False):
        path = self.graph.path(self.pos, tuple(destination), self.flags, near)
        self.walked += len(path) - 1
        key = self.pos, tuple(destination), near, tuple(sorted(k for k, v in self.flags.items() if v and k in self.graph.gates.values()))
        if key not in self.contacts_cache:
            self.contacts_cache[key] = contact_candidates(path, self.sparks, self.spark_specs, self.graph.world)
        if key not in self.boundary_cache:
            transitions=[];previous=None
            for i,p in enumerate(path):
                biome=self.graph.world.biome_at(*p);base=self.base_ids.get(biome,biome)
                if base!=previous:transitions.append((i,base))
                previous=base
            self.boundary_cache[key]=transitions
        boundaries=[]
        for i,base in self.boundary_cache[key]:
            if self.last_base is not None and base!=self.last_base:boundaries.append(i)
            self.last_base=base
        boundary=iter(boundaries);next_boundary=next(boundary,None)
        for index, spark, distance, spec in self.contacts_cache[key]:
            while next_boundary is not None and next_boundary<=index:
                if self.reload_policy=='biome':self.defeated.clear()
                next_boundary=next(boundary,None)
            if spark['ID'] in self.defeated:
                continue
            # Sample patrol wander projected toward the player. Three pressure
            # policies cover careful movement, ordinary play and little evasion.
            wander = self.rng.uniform(-spec['WanderRadius'], spec['WanderRadius'])
            data = spark['SparkData']
            highest = max(max(self.fixtures['troops'][str(p['TroopID'])]['monster_levels']) for p in data['TroopPages'])
            aggro = aggro_distance(spec, highest, self.shop_level, data['IsUnique'])
            if aggro == 0 or distance > aggro + .375 + wander:
                continue
            self.contacts += 1
            avoidance = {'direct': .65, 'explorer': .25, 'completionist': .05, 'backtracking': .25}[self.style]
            if self.rng.random() < avoidance:
                continue
            pages = [p for p in data['TroopPages'] if self.condition(p['Condition']) != p.get('IsNegation', False)]
            if not pages:
                continue
            self.fight(pages[0]['TroopID'], roaming=True)
            self.defeated.add(spark['ID'])
        if next_boundary is not None and self.reload_policy=='biome':self.defeated.clear()
        self.pos = path[-1]

    def fight(self, troop, roaming=False):
        row = self.fixtures['troops'][str(troop)]
        before = self.shop_level
        xp = row['xp_by_party_level'][str(min(25, before))]
        self.experience += xp; self.shop_level = native_level(self.experience, self.fixtures)
        self.gold += row['gold']; self.receipts['combat'] += row['gold']
        self.last_battle = True; self.battle_counts[troop] += 1
        self.optional_fights += int(roaming); self.unrested_fights += 1
        self.pressure = max(self.pressure, self.unrested_fights)
        if not roaming:
            self.boss_milestones.append({'troop': troop, 'level': before, 'gold': self.gold,
                                         'xp': self.experience, 'walked': self.walked})
        # Consume actual carried supplies for a declared recovery stress budget.
        # No remote purchases and no claim of a complete HP/MP battle simulation.
        if max(row['monster_levels']) >= before - 2:
            boss=any(row['monster_is_boss'])
            self.consume_recovery((125 if boss and before>=5 else 50)*self.stress,
                                  (10*self.stress) if boss else 0)
        self.lowest_gold = min(self.lowest_gold, self.gold)

    def consume_recovery(self,hp,mp):
        hp_offers=((1800,50),(18,50),(1803,250)) if hp<=100 else ((1803,250),(1800,50),(18,50))
        for amount,offers in ((hp,hp_offers),
                              (mp,((1801,20),(1804,60)))):
            left=amount
            for identifier,power in offers:
                while left>0 and self.loot[1,identifier]>0:
                    self.loot[1,identifier]-=1;self.supply_used[identifier]+=1;left-=power
            self.supply_shortfalls+=int(left>0)

    def market(self):
        biome=self.graph.world.biome_at(*self.pos)
        region=next((name for name, identifier in TOWN_BIOMES.items() if identifier==biome),None)
        hosts=[r for r in self.entities if r.get('NpcData') and region and
               (r['NpcData']['Key'].startswith('THS_Resident_'+region+'_') or
                'Pacing: paid inn' in r.get('Comments','') and r['BiomeID']==biome) and
               any(a.get('ActionType')==15 for a in walk_records(r))]
        if self.unrested_fights:
            if hosts:
                before=self.gold
                self.talk(hosts[0]['NpcData']['Key'],1)
                self.spent['inns'] += before-self.gold
                self.unrested_fights=0
            elif biome==158 and 'Inn' in self.funded or biome==183:
                self.unrested_fights=0
            else:
                self.no_rest_stops+=1
        tier = sum(self.shop_level >= n for n in (5, 11, 15))
        reserve = 21 if self.shop_level < 5 else 106
        needed = Counter()
        for job in self.party:
            profile = self.profiles[str(job)]
            for slot, kind in profile['desired'].items():
                if kind is not None:
                    best = next((k for k in range(3, -1, -1) if self.loot[2, 1820+20*k+kind] > needed[1820+20*k+kind]), None)
                    if best is not None and best >= tier:
                        needed[1820+20*best+kind] += 1
                        continue
                    candidate = 1820+20*tier+kind
                    # Upgrade weapon/body first. Peripheral replacements may
                    # wait, as in the existing native campaign policies.
                    available=bool(region or biome==183 or biome==158 and
                                   ('Weapons' if slot=='weapon' else 'Armor') in self.funded)
                    if available and slot in ('weapon', 'body') and self.gold - self.equipment[candidate]['Cost'] >= reserve:
                        self.gold -= self.equipment[candidate]['Cost']; self.spent['equipment'] += self.equipment[candidate]['Cost']
                        self.loot[2, candidate] += 1; needed[candidate] += 1
                    elif best is not None:
                        needed[1820+20*best+kind] += 1
                    else:
                        self.skipped_purchase += 1
        # Sell only surplus to this fixed active four, never assume caches are cash.
        for (kind, identifier), count in list(self.loot.items()):
            if kind == 2 and 1820 <= identifier < 1900:
                surplus = max(0, count-needed[identifier])
                if surplus and (region or biome==183 or biome==158 and self.funded-{'Inn'}):
                    cash = surplus * (self.equipment[identifier]['Cost']//2)
                    self.gold += cash; self.receipts['surplus_sales'] += cash
                    self.loot[kind, identifier] -= surplus
        self.lowest_gold=min(self.lowest_gold,self.gold)
        # Purchases occur only at a real common town shop or the funded hub.
        if region or biome==183 or biome==158 and 'Items' in self.funded:
            targets={1800:10,1801:3,1802:2}
            if self.shop_level>=5:targets[1803]=5
            if self.shop_level>=8:targets[1804]=2
            for identifier,target in targets.items():
                target=min(target,self.items[identifier]['MaxCapacity'])
                price=self.items[identifier]['Cost']
                while self.loot[1,identifier]<target and self.gold-price>=14:
                    self.gold-=price;self.loot[1,identifier]+=1;self.spent['supplies']+=price
        self.lowest_gold=min(self.lowest_gold,self.gold)

    def headquarters(self, late=False):
        if self.style=='direct': return
        self.walk(tuple(self.graph.world.anchors["Gaia's Spear"]['town']))
        for key in ('Inn','Weapons','Armor','Items'):
            row=next(r for r in self.entities if (r.get('NpcData') or {}).get('Key')=='THS_GaiaUpgrade_'+key)
            cost=next((a['Cost'] for a in walk_records(row) if a.get('Text','').startswith('Build the ')),0)
            if key in self.funded or self.gold<cost+150: continue
            if self.style=='explorer' and self.funded-{'Inn'}: break
            before=self.gold;self.talk('THS_GaiaUpgrade_'+key,1)
            self.spent['headquarters']+=before-self.gold;self.funded.add(key)
        self.market()
        from campaign_mounts import OFFERS,owned
        offer=5 if late and self.style in ('completionist','backtracking') else 0
        kind,_,cost,_,_=OFFERS[offer]
        if not self.flags.get(owned(kind)) and self.gold>=cost+150:
            before=self.gold;self.talk('THS_QuintarStable_0',2,10+offer,1)
            self.spent['mounts']+=before-self.gold


def play(run, order, inner_after):
    world = run.graph.world
    run.talk('HS_Ledger'); run.talk('HS_HeadquartersSteward', 1)
    # All chosen party members are recruited at reachable authored field sites.
    for job in run.party[1:]: run.talk(f'HS_Hero_{job:02d}', 1)
    run.walk(world.start)
    run.market()
    realms = list(lore()['realms'])
    by_region = {r: [] for r in realms}
    for row in run.caches:
        p = coords(row['Coord'])
        realm = min(CENTERS, key=lambda r: (p[0]-CENTERS[r][0])**2+(p[2]-CENTERS[r][1])**2)
        by_region[realm].append(row)
    def visit(index, inner):
        region = realms[index]; poi = world.poi[region]
        run.walk(poi['town']); run.market()
        if not inner and (run.style != 'direct' or required_activity(region)):
            for key, answers in ACTIVITIES[region]: run.talk(key, *answers)
        if not inner and run.style in ('completionist', 'backtracking'):
            for key, answers in SIDEQUESTS[region]: run.talk(key, *answers)
        if not inner and run.style != 'direct':
            run.walk(poi['field1'])
            if run.style in ('completionist', 'backtracking'):
                run.walk(world.quest_points[region]['site'])
                extra = next(s for s in world.extra_sites if s['region'] == region)
                run.talk('THS_ExtraSite_'+region)
            else:
                run.walk(poi['field2'])
        run.talk(f'THS_Threshold_{index}') if inner else None
        run.talk(f'THS_Inner_{index}' if inner else f'THS_First_{index}', 1)
        if run.style != 'direct':
            for cache in by_region[region]:
                p = coords(cache['Coord'])
                if cache['ID'] in run.caches_opened or p[1] < FLOOR-8 and not inner:
                    continue
                if cache['ID'] in (100330, 100331, 100332): continue
                # Ordinary explorers see half the optional supply caches.
                if run.style == 'explorer' and cache['ID'] % 2: continue
                try: run.graph.path(run.pos,p,run.flags,True)
                except ValueError: continue
                run.collect(cache)
        run.walk(poi['town']); run.market()
        if run.style == 'backtracking':
            # Home-warp/reload resets defeated regular sparks in native setup;
            # walking alone or using a free inn does not reset the same base biome.
            run.walk(tuple(world.anchors["Gaia's Spear"]['town'])); run.market()
            run.defeated.clear(); run.walk(poi['town']); run.market()
    completed_outer=completed_inner=0
    for index in order[:inner_after]:
        visit(index,False);completed_outer+=1
        if completed_outer==4: run.headquarters()
    for n, index in enumerate(order):
        if n >= inner_after:
            visit(index,False);completed_outer+=1
            if completed_outer==4:run.headquarters()
        visit(index,True);completed_inner+=1
        if completed_inner==4:run.headquarters(late=True)
    run.talk('HS_HeadquartersSteward', 1, 1)
    assert run.flags.get(FINALE_OPEN)
    run.talk('THS_HeartDoor')
    for troop in (1991, 1992, 1993):
        row = next(e for e in run.sparks if e['SparkData']['TroopPages'][0]['TroopID'] == troop)
        run.walk(coords(row['Coord']))
        if row['ID'] not in run.defeated:
            run.fight(troop, roaming=True); run.defeated.add(row['ID'])
        if troop == 1991: run.flags['THS_CROWN_PASSAGE_CLEARED'] = True
    for cache in run.caches:
        if cache['ID'] in (100330, 100331, 100332): run.collect(cache)
    run.talk('THS_HeartBelow', 1, 1)
    assert run.flags.get(FINALE_WON)
    run.walk(tuple(world.anchors["Gaia's Spear"]['town']))
    run.market()
    return {'style':run.style,'hero_job':run.party[0],'level':run.shop_level,
            'reload_policy':run.reload_policy,'recovery_stress':run.stress,
            'supply_shortfalls':run.supply_shortfalls,'supplies_used':dict(run.supply_used),
            'skipped_purchase':run.skipped_purchase,
            'final_entry_level':run.boss_milestones[-1]['level'],'xp':run.experience,'gold':run.gold,
            'min_gold':run.lowest_gold,'tiles':run.walked,'contacts':run.contacts,
            'roaming_fights':run.optional_fights,'bosses':run.boss_milestones,
            'caches':len(run.caches_opened),'income':dict(run.receipts),'spent':dict(run.spent),
            'max_fights_between_rests':run.pressure,'no_rest_stops':run.no_rest_stops,
            'funded_services':sorted(run.funded),'battle_counts':dict(run.battle_counts)}


def main():
    import argparse
    p=argparse.ArgumentParser();p.add_argument('mod',type=Path);p.add_argument('out',type=Path)
    p.add_argument('--seeds',type=int,default=8);p.add_argument('--repetitions',type=int,default=16)
    p.add_argument('--baseline-world',action='store_true')
    args=p.parse_args();mod=json.loads(args.mod.read_text(encoding='utf-8'))
    fixtures=json.loads((ROOT/'work/pacing_20261118/native-fixtures.json').read_text(encoding='utf-8'))
    economy=json.loads((ROOT/'work/pacing_20261118/economy_audit.json').read_text(encoding='utf-8'))
    import hashlib,types,zipfile
    geometry_source=(ROOT/'prototype_v010/tools/seamless_world.py').read_bytes()
    world_class=SeamlessWorld
    if args.baseline_world:
        with zipfile.ZipFile(ROOT/'work/pacing_20261118/source-before.zip') as z:
            geometry_source=z.read('prototype_v010/tools/seamless_world.py')
        original=types.ModuleType('pacing_original_geometry');original.__file__=str(ROOT/'prototype_v010/tools/seamless_world.py')
        exec(compile(geometry_source,original.__file__,'exec'),original.__dict__);world_class=original.SeamlessWorld
    graph=WalkingGraph(world_class(),mod['Entities']);rows=[]
    import pickle, atexit
    fingerprint=hashlib.sha256(geometry_source+repr(sorted(graph.gates.items())).encode()).hexdigest()
    path_cache=ROOT/f'work/pacing_20261118/walking-paths-{fingerprint[:16]}.pickle'
    legacy=ROOT/'work/pacing_20261118/walking-paths-v1.pickle'
    if args.baseline_world and not path_cache.exists() and legacy.exists():path_cache.write_bytes(legacy.read_bytes())
    if path_cache.exists(): graph.cache=pickle.loads(path_cache.read_bytes())
    atexit.register(lambda: path_cache.write_bytes(pickle.dumps(graph.cache)))
    for seed in range(args.seeds):
        order=list(range(8));Random(71000+seed).shuffle(order)
        for style in ('direct','explorer','completionist','backtracking'):
            for rep in range(args.repetitions):
                run=PacingReplay(mod,graph,fixtures,economy,seed*1000+rep,style,'biome' if rep%2 else 'persistent')
                row=play(run,order,(8,6,4)[seed%3]);row.update(seed=seed,rep=rep);rows.append(row)
            print(seed,style,'paths',len(graph.cache),'last',row['level'],row['gold'],row['roaming_fights'],flush=True)
    report={'runs':len(rows),'mod_sha256':hashlib.sha256(args.mod.read_bytes()).hexdigest(),
            'geometry_source_sha256':hashlib.sha256(geometry_source).hexdigest(),
            'navigation_fingerprint':fingerprint,'assumptions':[
        'Actual directed terrain paths and physical gates; road cost10, offroad12.',
        'Native reward fixtures, fresh four-character shared-level party, no JP/XP invented for quests.',
        'Patrol contacts sample wander and evasion, use 3Ddistance and voxel LOS; not live AI timing.',
        'Respawn bounds: persistent objects vs immediate recreation after native base-biome transition; backtracking additionally reloads at hub.',
        'Four-party deficit-based weapon/body upgrades, surplus sales, actual stocked consumable HP/MP recovery budgets and paid town rest.',
        'Combat victories conditional on prior native lineup coverage; this model measures pacing/economy, not new native combat wins.'
    ],'results':rows}
    args.out.write_text(json.dumps(report,indent=2),encoding='utf-8')


if __name__=='__main__':main()
