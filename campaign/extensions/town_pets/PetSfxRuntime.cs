using System;using System.Collections;using System.IO;using System.Reflection;
namespace HollowStar {
 public static class TownPetSfxRuntime {
  const BindingFlags All=BindingFlags.Public|BindingFlags.NonPublic|BindingFlags.Instance|BindingFlags.Static;
  public static int RequestCount{get;private set;} public static int PlayCount{get;private set;} public static int ErrorCount{get;private set;}
  public static string LastRequestedKey{get;private set;} public static string LastPlayedKey{get;private set;}
  public static string Resolve(string key,string message){
   if(key==null||!key.StartsWith("HS_TownPet_",StringComparison.Ordinal))return null;
   if(key.EndsWith("_Cat",StringComparison.Ordinal)&&message=="Meow!")return "Cat";
   if(key.EndsWith("_Dog",StringComparison.Ordinal)&&message=="Bark!")return "Dog";
   return null;
  }
  public static void PetMessage(object npc,string message){
   if(npc==null)return;
   try {
    var game=npc.GetType().Assembly;var keyField=npc.GetType().GetField("Key",All);if(keyField==null)return;
    string kind=Resolve(keyField.GetValue(npc)as string,message);if(kind==null)return;
    var services=game.GetType("Sang.SangServices",true);object party=services.GetField("Party",All).GetValue(null);
    if(party==null||!(bool)party.GetType().GetMethod("HSIsEnabled",All).Invoke(party,null))return;
    string cacheKey="HollowStarTownPet"+kind;RequestCount++;LastRequestedKey=cacheKey;
    var audio=game.GetType("Sang.Audio.AudioManager",true);if((int)audio.GetProperty("EffectVolume",All).GetValue(null,null)<=0)return;
    object manager=audio.GetField("_effectManager",All).GetValue(null);if(manager==null)return;
    Type backend=manager.GetType();string field=backend.FullName=="Sang.Audio.NAudio.NAudioEffectManager"?"_animationCache":backend.FullName=="Sang.Audio.XNA.XNAEffectManager"?"_animationSoundEffects":null;
    if(field==null)return;
    IDictionary cache=backend.GetField(field,All).GetValue(manager)as IDictionary;if(cache==null)return;
    if(!cache.Contains(cacheKey)){
     string path=Path.Combine(Path.GetDirectoryName(game.Location),"Content/Audio/SE/HollowStar/Pets/"+kind.ToLowerInvariant()+".wav");
     if(!File.Exists(path))return;
     object effect;
     using(Stream stream=File.OpenRead(path)){
      if(field=="_animationCache")effect=game.GetType("Sang.Audio.NAudio.CachedEffect",true).GetConstructor(All,null,new[]{typeof(Stream)},null).Invoke(new object[]{stream});
      else{Type value=backend.GetField(field,All).FieldType.GetGenericArguments()[1];effect=value.GetMethod("FromStream",All,null,new[]{typeof(Stream)},null).Invoke(null,new object[]{stream});}
     }
     cache.Add(cacheKey,effect);
    }
    audio.GetMethod("PlayEffect",All,null,new[]{typeof(string),typeof(float),typeof(float),typeof(float)},null).Invoke(null,new object[]{cacheKey,.75f,0f,1f});PlayCount++;LastPlayedKey=cacheKey;
   }catch{ErrorCount++;}
  }
 }
}
