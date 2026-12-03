#!/usr/bin/env python3
"""The Hollow Star v0.10: tested, engine-independent 24-hero roster model.

This is a reference implementation, NOT an injected Crystal Project game mod.
It preserves independent hero identity/job/equipment/skill/experience across
unlimited reserve-to-active swaps. Game hooks and UI still must be developed.
"""
from __future__ import annotations
import copy,hashlib,json,os,pathlib,tempfile,random

class RosterError(ValueError):pass

class HeroRoster:
 def __init__(self,heroes,origin_hero_id):
  assert len(heroes)==24 and len({h['id'] for h in heroes})==24
  self.heroes={int(h['id']):{'id':int(h['id']),'name':h['name'],'job':h['job'],
     'realm':h['realm'],'recruited':False,'level':1,'exp':0,'jp':0,
     'equipment':{'hand_right':None,'hand_left':None,'head':None,'body':None,'accessory_a':None,'accessory_b':None},
     'learned_abilities':[],'learned_passives':[],'quest_flags':{},'skill_progress':{},'personal_history':[]}
     for h in heroes}
  if origin_hero_id not in self.heroes:raise RosterError('Hero ID not found')
  self.origin_hero_id=int(origin_hero_id)
  self.heroes[origin_hero_id]['recruited']=True
  self.active=[int(origin_hero_id)]
  self.leader=int(origin_hero_id)
  self.revision=1
  self._validate()
 def _validate(self):
  if len(self.heroes)!=24 or len({h['job'] for h in self.heroes.values()})!=24:raise RosterError('Missing or duplicate job/hero')
  if not (1<=len(self.active)<=4) or len(set(self.active))!=len(self.active):raise RosterError('Invalid active party')
  if self.leader not in self.active:raise RosterError('Leader must be active')
  if self.origin_hero_id not in self.heroes:raise RosterError('Missing origin')
  if not all(i in self.heroes and self.heroes[i]['recruited'] for i in self.active):raise RosterError('Unrecruited or unknown active hero')
  if any(i!=h['id'] for i,h in self.heroes.items()):raise RosterError('ID mismatch')
 def recruit(self,hero_id):
  if hero_id not in self.heroes:raise RosterError('Unknown hero')
  self.heroes[hero_id]['recruited']=True;self._validate()
 def swap(self,hero_id,slot=None):
  if hero_id not in self.heroes or not self.heroes[hero_id]['recruited']:raise RosterError('Hero not yet recruited')
  if slot is None:slot=len(self.active)
  if not (0<=slot<=len(self.active)):raise RosterError('Invalid slot')
  if hero_id in self.active:
   # Moving existing hero between slots does not discard other hero records.
   prev=self.active.index(hero_id)
   if prev!=slot:
    if slot==len(self.active):slot=len(self.active)-1
    self.active[prev],self.active[slot]=self.active[slot],self.active[prev]
  elif slot==len(self.active):
   if len(self.active)>=4:raise RosterError('Four slots already occupied; choose one to replace')
   self.active.append(hero_id)
  else:
   replaced=self.active[slot];self.active[slot]=hero_id
   if self.leader==replaced:self.leader=hero_id
  self._validate()
 def set_leader(self,hero_id):
  if hero_id not in self.active:raise RosterError('Leader must be in active party')
  self.leader=hero_id;self._validate()
 def record_progress(self,hero_id,exp=0,jp=0,equipment=None,ability=None,passive=None):
  if hero_id not in self.heroes:raise RosterError('Unknown hero')
  if exp<0 or jp<0:raise RosterError('Negative rewards unsupported')
  h=self.heroes[hero_id]
  h['exp']+=exp;h['jp']+=jp
  if equipment:
   slot,item=equipment
   if slot not in h['equipment']:raise RosterError('Invalid equipment slot')
   h['equipment'][slot]=item
  if ability is not None and ability not in h['learned_abilities']:h['learned_abilities'].append(ability)
  if passive is not None and passive not in h['learned_passives']:h['learned_passives'].append(passive)
  self._validate()
 def export(self):
  self._validate()
  return {'format':'HollowStarRosterTest1','origin_hero_id':self.origin_hero_id,
    'leader':self.leader,'active':self.active.copy(),
    'heroes':[copy.deepcopy(self.heroes[i]) for i in sorted(self.heroes)]}
 @classmethod
 def load(cls,data,canonical_heroes):
  if data.get('format')!='HollowStarRosterTest1':raise RosterError('Unsupported roster file format')
  o=cls(canonical_heroes,data['origin_hero_id'])
  rec={int(h['id']):h for h in data['heroes']}
  if set(rec)!=set(o.heroes):raise RosterError('Roster identity set mismatch')
  for id,h in rec.items():
   expected=o.heroes[id]
   if (id,h.get('name'),h.get('job'),h.get('realm'))!=(id,expected['name'],expected['job'],expected['realm']):
    raise RosterError(f'Immutable hero identity/job changed: {id}')
  o.heroes=copy.deepcopy(rec);o.active=list(data['active']);o.leader=int(data['leader']);o._validate();return o
 def save(self,file):
  file=pathlib.Path(file);file.parent.mkdir(parents=True,exist_ok=True)
  encoded=(json.dumps(self.export(),sort_keys=True,separators=(',',':'),ensure_ascii=False)+'\n').encode()
  checksum=hashlib.sha256(encoded).hexdigest()
  if file.exists():
   backup=file.with_suffix(file.suffix+'.backup')
   backup.write_bytes(file.read_bytes())
  fd,path=tempfile.mkstemp(prefix='hs_roster_',suffix='.tmp',dir=file.parent)
  try:
   with os.fdopen(fd,'wb') as h:
    h.write(encoded);h.flush();os.fsync(h.fileno())
   os.replace(path,file)
  finally:
   if os.path.exists(path):os.unlink(path)
  return checksum

def selftest(roster_path=None):
 import json,pathlib
 path=pathlib.Path(roster_path or pathlib.Path(__file__).resolve().parents[1]/'HERO_ROSTER.json')
 heroes=json.loads(path.read_text())
 assert len(heroes)==24
 R=HeroRoster(heroes,0)
 for hero in heroes:R.recruit(hero['id'])
 for i in [1,2,3]:R.swap(i)
 R.set_leader(2)
 R.record_progress(2,exp=300,jp=43,ability=72,passive=9,equipment=('hand_right','unique_test_sword'))
 before=copy.deepcopy(R.heroes[2])
 for new in range(4,24):
  R.swap(new,1);R.set_leader(new)
  R.swap(2,1)
  assert R.heroes[2]==before
  R.set_leader(0)
 # Remove original protagonist from active party, keep active leader and identity
 R.swap(23,0);assert 0 not in R.active;R.set_leader(23)
 assert R.origin_hero_id==0
 with tempfile.TemporaryDirectory() as d:
  filename=pathlib.Path(d)/'save.json';checksum=R.save(filename)
  verify=HeroRoster.load(json.loads(filename.read_text()),heroes)
  assert verify.export()==R.export()
  assert hashlib.sha256(filename.read_bytes()).hexdigest()==checksum
  try:
   verify.heroes[0]['job']='Wizard';HeroRoster.load(verify.export(),heroes)
   raise AssertionError('Immutable job corruption was accepted')
  except RosterError:pass
 print('PASS: 24 unique fixed-job heroes, unrestricted recruit/swap/leader logic, independent EXP/equipment/skills, save/reload, immutable job validation')

if __name__=='__main__':selftest()
