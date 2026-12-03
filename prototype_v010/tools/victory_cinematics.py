"""Eight win-only, save-compatible native victory cinematics."""
import copy,textwrap
from campaign_data import lore,outer_flag
from entity_authoring import action,branch,cond_flag,flag,say,global_number

COLORS={'Thornwake':[128,183,110],'Glasswind':[154,206,235],'Duskwater':[98,181,196],'Emberfall':[224,150,100],'Astravale':[178,165,231],'Gloamfen':[143,180,159],'Sunchasm':[227,195,125],'Bellsunder':[198,184,223]}
def walk(v):
 if isinstance(v,dict):
  yield v
  for x in v.values():yield from walk(x)
 elif isinstance(v,list):
  for x in v:yield from walk(x)

def add_victory_cinematics(mod,music_cue):
 narrations=mod['System']['NarrationItems']
 if any(300<=x['ID']<308 for x in narrations):raise ValueError('Victory cinematic narration IDs already occupied')
 scenes=[];monsters={x['ID']:x for x in mod['Monsters']};troops={x['ID']:x for x in mod['Troops']}
 for i,(region,realm)in enumerate(lore()['realms'].items()):
  row=next(e for e in mod['Entities']if(e.get('NpcData')or{}).get('Key')=='THS_First_'+str(i));npc=row['NpcData'];victory=outer_flag(realm)
  candidates=[a for a in walk(npc['Pages'])if a.get('ActionType')==3 and any(x.get('ActionType')==6 and x['Data']['VariableKey']==victory and x['Data']['Flag']for x in a['Data']['ConditionActionsTrue'])]
  if len(candidates)!=1:raise ValueError('Expected one won-battle continuation: '+region)
  steps=candidates[0]['Data']['ConditionActionsTrue'];memory=realm['seal_memory'];summary=region+"'s memories return. Its Star-Seal rests in your hand."
  if sum(a['ActionType']==1 and a['Data']['Message']in(memory,summary)for a in steps)!=2:raise ValueError('Unexpected boss memory script: '+region)
  # Native victory/loot/counters/mount unlocks all execute before the optional movie.
  steps[:]=[a for a in steps if not(a['ActionType']==1 and a['Data']['Message']in(memory,summary))]
  steps.extend([global_number('HS_VictoryCinematicRegion',i),flag('HS_VictoryCinematicPlaying'),flag('HS_CutscenePlaying'),action(23,{'NarrationID':0}),flag('HS_CutscenePlaying',False),flag('HS_VictoryCinematicPlaying',False),action(48,{'NpcKey':npc['Key'],'RefreshCurrentOutfit':True,'RefreshCurrentPage':False})])
  cleared=npc['Pages'][0]['Actions'][1]['Data'];assert cleared['Condition']['Data']['VariableKey']==victory
  cleared['ConditionActionsTrue'].append(say(memory))
  alive=npc['Outfits'][0];alive.update(Condition=cond_flag(victory,False),KeepSpawned=False)
  restored=copy.deepcopy(alive);restored.update(Condition=cond_flag(victory),TextureKey=None,Name=region+' Restored Star-Seal',VoxelID=6,PlayerCollision=0,ShadowType=0)
  npc['Outfits']=[alive,restored]
  boss=monsters[troops[1902+i*10]['Members'][0]['MonsterID']]
  scene=dict(id=300+i,region=region,boss=realm['boss'],title=realm['title'],memory=memory,boss_texture=boss['TexturePath'],color=COLORS[region],frames=720,entity_id=row['ID'],victory_flag=victory,music_cue=music_cue)
  scenes.append(scene);narrations.append(dict(ID=300+i,Contents=textwrap.fill(memory,66),MusicCue=music_cue))
 return dict(scenes=scenes,music_cue=music_cue,duration_seconds=12,once_only_existing_boss_flag=True,rewards_before_cinematic=True,old_cleared_saves_replay=False,new_bosses=0)
