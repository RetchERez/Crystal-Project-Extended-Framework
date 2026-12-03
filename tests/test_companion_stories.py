"""State/placement proofs for24 finite optional personal stories. By RetchERezzed."""
import copy,json,re,sys,unittest
from collections import deque
from pathlib import Path
from types import SimpleNamespace
sys.path.insert(0,str(Path(__file__).resolve().parents[1]/'prototype_v010/tools'))
from entity_authoring import entity,action,say,flag,cond_flag
from campaign_data import CANON,seal_flag,lore
ROSTER=json.loads((CANON/'HERO_ROSTER_CANONICAL.json').read_text())

def walk(value):
    if isinstance(value,dict):
        yield value
        for child in value.values():yield from walk(child)
    elif isinstance(value,list):
        for child in value:yield from walk(child)

class Events:
    """Authored action interpreter, not native/controller proof."""
    def __init__(self,mod,level=1):
        self.mod=mod;self.level=level;self.flags={};self.vars={};self.gold=0;self.loot={};self.text=[];self.battles=[];self.win=True
    def talk(self,key,*answers):
        row=next(r for r in self.mod['Entities'] if (r.get('NpcData')or{}).get('Key')==key)
        self.run(row['NpcData']['Pages'][0]['Actions'],deque(answers))
    def cond(self,c):
        k,d=c['ConditionType'],c['Data'];v=True
        if k==3:v=self.flags.get(d['VariableKey'],False)
        elif k==4:v=self.vars.get(d['VariableKey'],0)==d['Number']
        elif k==12:v=self.level>=d['Count']
        elif k==22:v=self.win
        elif k!=0:raise AssertionError(k)
        return v!=c['IsNegation']
    def run(self,rows,answers):
        for a in rows:
            k,d=a['ActionType'],a['Data']
            if k==3:self.run(d['ConditionActionsTrue' if self.cond(d['Condition']) else 'ConditionActionsFalse'],answers)
            elif k==1:self.text.append(d['Message'])
            elif k==6:self.flags[d['VariableKey']]=d['Flag']
            elif k==14:
                answer=answers.popleft();assert answer in [x['AnswerVariableValue'] for x in d['Choices'] if self.cond(x['Condition'])]
                self.vars[d['AnswerVariableKey']]=answer
            elif k==27:self.battles.append(d['TroopID'])
            elif k==8:
                if d['LootType']==3:self.gold+=d['LootValue']*d['Count']
                else:
                    pair=d['LootType'],d['LootValue'];self.loot[pair]=self.loot.get(pair,0)+d['Count']
            elif k not in(0,2):raise AssertionError(k)

class CompanionStories(unittest.TestCase):
    def world(self):
        discoveries=[];expeditions=[]
        for i,region in enumerate(lore()['realms']):
            discoveries.extend(dict(region=region,name=region+' landmark'+str(j),point=(80+i*100,133,80+j*60),reward_point=(78+i*100,133,82+j*60))for j in range(3))
            expeditions.append(dict(region=region,rooms=[dict(id=j,center=(80+i*100,105,80+j*50))for j in range(12)],paths={},encounters=[],cache_targets=[]))
        w=SimpleNamespace(outdoor_exploration={'discoveries':discoveries,'regions':{}},dungeon_expeditions={'expeditions':expeditions},ramps=set(),routes=set(),props=set())
        w.is_walkable=lambda p:p[1]in(105,133)
        w.voxel=lambda x,y,z:17 if y in(104,132)else 0
        w.biome_at=lambda *p:157 if len(p)==3 and p[1]==105 else 175
        return w
    def mod(self):
        rows=[entity(101800+h['job_id'],(400+h['job_id'],133,500),'HS_GaiaCompanion_'+str(h['job_id']).zfill(2),h['name'],[action(0),say('Original '+h['name']),flag('Original_'+h['name']),action(2)])for h in ROSTER]
        for row,h in zip(rows,ROSTER):row['NpcData']['Outfits'][0]['Condition']=cond_flag('HS_Recruited_'+str(h['job_id']).zfill(2))
        rows.append(entity(99000,(1,133,1),'HS_Hero_07','Recruit Kael',[say('Unchanged recruitment')]))
        return dict(Entities=rows,Troops=[{'ID':1900+10*i+n}for i in range(8)for n in(0,1)],Monsters=[{'ID':1,'Exp':9}],Items=[],Equipment=[])
    def built(self):
        from campaign_companion_stories import add_companion_stories
        m,w=self.mod(),self.world();report=add_companion_stories(m,w);return m,w,report
    def test_canonical_identity_voice_length_and_unique_local_keys(self):
        from campaign_companion_stories import STORIES
        self.assertEqual(len(STORIES),24)
        by_name={h['name']:h for h in ROSTER};seen=set()
        for s in STORIES:
            h=by_name[s['hero']]
            self.assertEqual((s['realm'],s['job_id']),(h['realm'],h['job_id']))
            self.assertIn(s['partner'],by_name);self.assertNotEqual(s['partner'],s['hero'])
            texts=[s[k]for k in('opening','field_record','echo_record','resolution','revisit')]+s['pre_memory']+s['post_memory']
            words=len(re.findall(r"\b[\w']+\b",' '.join(texts)))
            self.assertGreaterEqual(words,350,(s['hero'],words));self.assertLessEqual(words,600,(s['hero'],words))
            self.assertEqual(len(s['pre_memory']),2);self.assertEqual(len(s['post_memory']),2)
            self.assertTrue(25<=s['base_gold']<=65);self.assertEqual(s['echo_room_index'],(3,7,9)[h['cast_index']%3-1])
            for text in texts:
                self.assertNotIn(text,seen,s['hero']);seen.add(text)
        m,w,report=self.built();keys=[n['Data']['AnswerVariableKey']for n in walk(m['Entities'])if n.get('ActionType')==14]
        self.assertEqual(len(keys),len(set(keys)))
    def test_runtime_recruit_gate_original_talk_and_recruitment_preserved(self):
        m,w,report=self.built();original=self.mod()
        self.assertEqual(m['Entities'][24],original['Entities'][24])
        for h in ROSTER:
            j=h['job_id'];key=f'HS_GaiaCompanion_{j:02d}';e=Events(m)
            e.talk(key);self.assertEqual(e.text,['Original '+h['name']]);self.assertFalse(e.gold)
            e.flags[f'HS_Recruited_{j:02d}']=True;e.text=[];e.talk(key,1)
            self.assertEqual(e.text,['Original '+h['name']]);self.assertTrue(e.flags['Original_'+h['name']])
            old=next(r for r in original['Entities']if(r.get('NpcData')or{}).get('Key')==key)
            now=next(r for r in m['Entities']if(r.get('NpcData')or{}).get('Key')==key)
            self.assertEqual(now['NpcData']['Outfits'],old['NpcData']['Outfits'])
            self.assertEqual(now['NpcData']['Pages'][0]['Condition'],old['NpcData']['Pages'][0]['Condition'])
    def test_all24_evidence_both_orders_loss_and_batch_before_recruit(self):
        from campaign_companion_stories import state
        m,w,report=self.built()
        for h in ROSTER:
            for reverse in(False,True):
                j=h['job_id'];e=Events(m);field=f'THS_Personal_{j:02d}_Field';echo=f'THS_Personal_{j:02d}_Echo'
                e.win=False;e.talk(echo,1);self.assertFalse(e.flags.get(state(j,'Echo')))
                e.win=True
                if reverse:e.talk(echo,1);e.talk(field)
                else:e.talk(field);e.talk(echo,1)
                self.assertTrue(e.flags[state(j,'Field')]);self.assertTrue(e.flags[state(j,'Echo')]);self.assertFalse(e.gold)
                before=len(e.battles);e.talk(echo);self.assertEqual(len(e.battles),before)
                e.flags[seal_flag(h['realm'])]=True;e.talk(f'HS_GaiaCompanion_{j:02d}');self.assertFalse(e.flags.get(state(j,'Done')))
                e.flags[f'HS_Recruited_{j:02d}']=True;e.talk(f'HS_GaiaCompanion_{j:02d}',2)
                self.assertTrue(e.flags[state(j,'Done')]);self.assertGreater(e.gold,0)
    def test_no_or_wrong_seal_either_missing_record_and_once_after_reentry(self):
        from campaign_companion_stories import state,STORIES
        m,w,report=self.built()
        for s in STORIES:
            j=s['job_id'];key=f'HS_GaiaCompanion_{j:02d}';e=Events(m);e.flags[f'HS_Recruited_{j:02d}']=True
            e.talk(key,2);self.assertTrue(e.flags[state(j,'Started')]);self.assertFalse(e.gold)
            e.flags[state(j,'Field')]=True;e.flags[seal_flag(s['realm'])]=True;e.talk(key,2);self.assertFalse(e.gold)
            e.flags[state(j,'Field')]=False;e.flags[state(j,'Echo')]=True;e.talk(key,2);self.assertFalse(e.gold)
            e.flags[state(j,'Field')]=True;e.flags[seal_flag(s['realm'])]=False
            wrong=next(r for r in lore()['realms']if r!=s['realm']);e.flags[seal_flag(wrong)]=True;e.talk(key,2);self.assertFalse(e.gold)
            e.flags[seal_flag(s['realm'])]=True;e.talk(key,2);before=e.gold,e.loot.copy()
            self.assertTrue(e.flags[state(j,'Done')]);e=copy.deepcopy(e);e.talk(key,2);e.talk(key,1)
            self.assertEqual((e.gold,e.loot),before)
    def test_scaled_reward_once_has_no_stat_gear_or_xp_actions(self):
        from campaign_companion_stories import STORIES,state
        m,w,report=self.built()
        for s in STORIES:
            for level,mult,item in((1,1,1800),(5,1.4,1803),(11,2,1803),(15,2.6,1803)):
                j=s['job_id'];e=Events(m,level)
                for key in(f'HS_Recruited_{j:02d}',state(j,'Field'),state(j,'Echo'),seal_flag(s['realm'])):e.flags[key]=True
                e.talk(f'HS_GaiaCompanion_{j:02d}',2)
                self.assertEqual(e.gold,max(5,round(s['base_gold']*mult/5)*5));self.assertEqual(e.loot,{(1,item):1})
        new=m['Entities'][25:];self.assertEqual(len(new),48)
        battles=[n for n in walk(new)if n.get('ActionType')==27];self.assertEqual(len(battles),24)
        self.assertTrue(all(n['Data']['TroopID']%10 in(0,1)for n in battles))
        self.assertTrue(all(n.get('ActionType')in(None,0,1,2,3,6,8,14,27)for n in walk(new)))
    def test_nonblocking_readable_unique_placements_metadata_and_idempotence(self):
        from campaign_companion_stories import add_companion_stories
        m,w,report=self.built();self.assertEqual(len(report),24)
        points=set()
        for r in report:
            for key in('field_point','echo_point'):
                p=tuple(r[key]);self.assertNotIn(p,points);points.add(p);self.assertTrue(w.is_walkable(p))
        for r in m['Entities'][25:]:
            self.assertIn(r['ID'],{121000+h['job_id']*10+n for h in ROSTER for n in(0,1)})
            o=r['NpcData']['Outfits'][0];self.assertEqual((o['VoxelID'],o['PlayerCollision'],o['NpcCollision']),(156,0,0))
            self.assertEqual(len(r['NpcData']['Pages']),1);self.assertEqual(r['NpcData']['Pages'][0]['Condition']['ConditionType'],0)
        before=copy.deepcopy(m);self.assertEqual(add_companion_stories(m,w),[]);self.assertEqual(m,before)
    def test_short_native_pages_preserve_every_authored_word_and_optional_props(self):
        from campaign_companion_stories import messages,STORIES,add_companion_stories
        for s in STORIES:
            for key in('opening','field_record','echo_record','resolution'):
                pages=messages(s[key]);self.assertEqual(' '.join(p['Data']['Message']for p in pages),' '.join(s[key].split()))
                self.assertTrue(all(len(p['Data']['Message'])<=290 for p in pages))
        m,w=self.mod(),self.world();del w.props
        self.assertEqual(len(add_companion_stories(m,w)),24)
    def test_partial_artifact_ids_rejected_without_wrapping_any_companion(self):
        from campaign_companion_stories import add_companion_stories
        m,w=self.mod(),self.world();m['Entities'].append(entity(121070,(1,133,5),'Other','Other',[say('Keep')]))
        before=copy.deepcopy(m)
        with self.assertRaises(ValueError):add_companion_stories(m,w)
        self.assertEqual(m,before)
    def test_missing_metadata_noop_and_faults_atomic(self):
        from campaign_companion_stories import add_companion_stories
        m=self.mod();before=copy.deepcopy(m);self.assertEqual(add_companion_stories(m,SimpleNamespace()),[]);self.assertEqual(m,before)
        for fault in('floor','troop','npc','visibility','ramps'):
            m,w=self.mod(),self.world()
            if fault=='floor':w.is_walkable=lambda p:False
            elif fault=='troop':m['Troops']=[]
            elif fault=='npc':m['Entities'].pop(0)
            elif fault=='visibility':w.voxel=lambda x,y,z:17
            else:w.ramps={(x,y,z)for x in range(60,105)for y in(105,133)for z in range(60,105)};w.is_walkable=lambda p:p in w.ramps
            before=copy.deepcopy(m)
            with self.assertRaises(ValueError):add_companion_stories(m,w)
            self.assertEqual(m,before)

if __name__=='__main__':unittest.main()
