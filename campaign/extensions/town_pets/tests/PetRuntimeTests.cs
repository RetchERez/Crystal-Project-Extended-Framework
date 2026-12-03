using System;using System.Collections.Generic;using System.IO;using HollowStar;
namespace Sang { public static class SangServices { public static FakeParty Party=new FakeParty(); } public class FakeParty { public bool Enabled=true;public bool HSIsEnabled(){return Enabled;} } }
namespace Sang.Field.Entity {public class EntityNpc {public string Key;}}
namespace Sang.Audio {
 public static class AudioManager {
  public static int EffectVolume{get;set;}=100;public static object _effectManager=new NAudio.NAudioEffectManager();public static int Calls;public static float LastVolume,LastPan,LastPitch;
  public static void PlayEffect(string key,float volume,float pan,float pitch){Calls++;LastVolume=volume;LastPan=pan;LastPitch=pitch;}
 }
}
namespace Sang.Audio.NAudio {public class CachedEffect {public static int Loads;public CachedEffect(Stream s){if(s.ReadByte()!=82)throw new Exception("WAV missing RIFF");Loads++;}}public class NAudioEffectManager {public Dictionary<string,CachedEffect> _animationCache=new Dictionary<string,CachedEffect>();}}
namespace Sang.Audio.XNA {public class XNAEffectManager {public Dictionary<string,Microsoft.Xna.Framework.Audio.SoundEffect> _animationSoundEffects=new Dictionary<string,Microsoft.Xna.Framework.Audio.SoundEffect>();}}
namespace Microsoft.Xna.Framework.Audio {public class SoundEffect {public static int Loads;public static SoundEffect FromStream(Stream s){if(s.ReadByte()!=82)throw new Exception("WAV missing RIFF");Loads++;return new SoundEffect();}}}
static class PetRuntimeTests {
 static void Check(bool b,string s){if(!b)throw new Exception(s);}
 static void Main(){
  Check(TownPetSfxRuntime.Resolve("HS_TownPet_0_Cat","Meow!")=="Cat","cat");Check(TownPetSfxRuntime.Resolve("HS_TownPet_0_Dog","Bark!")=="Dog","dog");
  Check(TownPetSfxRuntime.Resolve("HS_Ambient_Dog","Bark!")==null,"wildlife");Check(TownPetSfxRuntime.Resolve("HS_TownPet_0_Cat","Bark!")==null,"wrong sound");
  var cat=new Sang.Field.Entity.EntityNpc{Key="HS_TownPet_0_Cat"};var dog=new Sang.Field.Entity.EntityNpc{Key="HS_TownPet_0_Dog"};
  Sang.SangServices.Party.Enabled=false;TownPetSfxRuntime.PetMessage(cat,"Meow!");Check(TownPetSfxRuntime.RequestCount==0,"stock campaign gate");Sang.SangServices.Party.Enabled=true;
  Sang.Audio.AudioManager.EffectVolume=0;TownPetSfxRuntime.PetMessage(cat,"Meow!");Check(TownPetSfxRuntime.PlayCount==0,"muted");Sang.Audio.AudioManager.EffectVolume=100;
  for(int i=0;i<10;i++){TownPetSfxRuntime.PetMessage(cat,"Meow!");TownPetSfxRuntime.PetMessage(dog,"Bark!");}
  Check(TownPetSfxRuntime.PlayCount==20,"one per interaction");Check(Sang.Audio.NAudio.CachedEffect.Loads==2,"NAudio cache bounded");Check(Sang.Audio.AudioManager.LastVolume==.75f&&Sang.Audio.AudioManager.LastPan==0&&Sang.Audio.AudioManager.LastPitch==1,"native effect arguments");
  Sang.Audio.AudioManager._effectManager=new Sang.Audio.XNA.XNAEffectManager();TownPetSfxRuntime.PetMessage(cat,"Meow!");TownPetSfxRuntime.PetMessage(dog,"Bark!");Check(Microsoft.Xna.Framework.Audio.SoundEffect.Loads==2,"XNA cache bounded");
  int before=TownPetSfxRuntime.PlayCount;TownPetSfxRuntime.PetMessage(cat,"Other dialogue");TownPetSfxRuntime.PetMessage(null,"Meow!");Check(TownPetSfxRuntime.PlayCount==before,"unrelated dialogue");Check(TownPetSfxRuntime.ErrorCount==0,"helper error");
  Console.WriteLine("PASS11stand-in contracts: exactspecies/text, unrelatedwildlife, campaigngate, mute, onecallperinteraction, boundedNAudio/XNAcache, nativegainpanpitch, nullsafe, zeroerrors. No native audio, game or CAudio invocation.");
 }
}
