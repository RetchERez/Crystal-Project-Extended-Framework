"""Native NPC, dialogue and field-action records used by the mod builder."""

def cond_default():return {'ConditionType':0,'Data':None,'IsNegation':False}
def cond_number(key,num):return {'ConditionType':4,'Data':{'Scope':0,'EntityKey':None,'VariableKey':key,'Eval':2,'VariableType':0,'Flag':False,'Number':num,'SourceVariableScope':0,'SourceVariableKey':None,'LootType':0,'LootValue':0},'IsNegation':False}
def cond_global_number(key,num,negate=False):
 c=cond_number(key,num);c['Data']['Scope']=2;c['IsNegation']=negate;return c
def cond_flag(key, val=True):
    # The native evaluator reads the flag by key and applies IsNegation.
    return {"ConditionType": 3, "Data": {"Scope": 2, "EntityKey": None, "VariableKey": key, "Eval": 2,
            "VariableType": 0, "Flag": True, "Number": 0, "SourceVariableScope": 0,
            "SourceVariableKey": None, "LootType": 0, "LootValue": 0}, "IsNegation": not val}
def action(t,data=None):return {'ActionType':t,'Data':data}
def say(msg):return action(1,{'Message':msg,'NpcKey':None,'Choices':[],'AnswerVariableKey':None,'ShowPartyStatus':False})
def flag(key,value=True):return action(6,{'Scope':2,'EntityKey':None,'VariableKey':key,'VariableType':0,'Flag':value,'Number':0,'SourceVariableScope':0,'SourceVariableKey':None,'LootType':0,'LootValue':0})
def number(key,val):return action(7,{'Scope':0,'EntityKey':None,'VariableKey':key,'VariableType':0,'Flag':False,'Number':int(val),'SourceVariableScope':0,'SourceVariableKey':None,'LootType':0,'LootValue':0})
def global_number(key,val):
 a=number(key,val);a['Data']['Scope']=2;return a
def branch(c,yes,no=None):return action(3,{'Condition':c,'ConditionActionsTrue':yes,'ConditionActionsFalse':no or []})
_TITLE_CONNECTORS = frozenset(("a", "an", "and", "as", "at", "but", "for", "from", "in", "of", "on",
                               "or", "past", "the", "through", "to", "with"))


def choice_title(label):
    """Title-case authored menu choices while preserving native Archive names."""
    if label.startswith("Lv "):
        return label
    words = label.split(" ")
    for index, word in enumerate(words):
        if word in _TITLE_CONNECTORS and 0 < index < len(words) - 1:
            continue
        words[index] = "-".join(part[:1].upper() + part[1:] for part in word.split("-"))
    return " ".join(words)


def ask(msg, choices, key):
    entries = [{"Text": choice_title(text), "AnswerVariableValue": value, "Cost": 0, "IsCostOfItem": False,
                "IsDefaultSelected": index == 0, "IsDefaultBack": value == 0, "Condition": cond_default()}
               for index, (text, value) in enumerate(choices)]
    return action(14, {"Message": msg, "NpcKey": None, "Choices": entries,
                       "AnswerVariableKey": key, "ShowPartyStatus": False})


def teleport_from(npc_coord,target_coord):
 # Native action 51 adds Offset to the speaking NPC's SpawnPoint.
 offset={axis:target_coord[axis]-npc_coord[axis] for axis in ('X','Y','Z')}
 return action(51,{'Offset':offset,'PostMoveFacing':5,'IsRelative':False,'TargetMarkerKey':None,'Speed':0.1,'WaitType':1,'CollisionFree':True,'JumpType':None,'TeleportPoint':0})
def outf(name,texture='Actor/Actor_0_M',face=5):
 return {'Condition':cond_default(),'TextureKey':texture,'Name':name,'PlayerCharacterLevel':None,'Facing':face,'ShadowType':2,'AutoStep':False,'VoxelID':None,'VoxelVariantIndex':0,'PlayerCollision':3,'NpcCollision':0,'MountType':15,'JumpType':0,'KeepSpawned':True,'WanderType':0,'WanderSpeed':0.0,'WanderFrequency':0,'WanderRadius':0.0,'WanderRoute':[],'WanderRouteIsLine':False}
def page(actions):return {'Condition':cond_default(),'TriggerType':0,'TriggerProximityRadius':0.0,'TriggerProximityBox':{'XNeg':0.0,'YNeg':0.0,'ZNeg':0.0,'XPos':0.0,'YPos':0.0,'ZPos':0.0},'TriggerOnExitProximity':False,'TriggerTouchType':0,'Actions':actions,'Context':0}
def entity(n,c,key,name,acts,texture='Actor/Actor_0_M',biome=1,face=5):return {'ID':n,'Coord':{'X':c[0],'Y':c[1],'Z':c[2]},'BiomeID':biome,'EntityType':0,'Comments':'The Hollow Star v0.10. Test-only prototype entity.','NpcData':{'Key':key,'LinkedKey':None,'TieToSpawn':False,'UniquePerKey':False,'Outfits':[outf(name,texture,face)],'Pages':[page(acts)]},'SignData':None,'SparkData':None,'DoorData':None,'HomePointData':None,'TreasureData':None,'CrystalData':None,'MarkerData':None}
