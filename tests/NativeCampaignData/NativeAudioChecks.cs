using System;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Runtime.Serialization;

internal static class NativeAudioChecks
{
    internal static void Run(Assembly game, string directory, object party, object state, object authored, object manager)
    {
        const BindingFlags flags = BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance | BindingFlags.Static;
        Type T(string name) => game.GetType("Sang." + name, true);
        FieldInfo F(Type type, string name) => type.GetField(name, flags) ?? throw new MissingFieldException(type.Name, name);
        object R(object owner, string name) => F(owner.GetType(), name).GetValue(owner);
        void W(object owner, string name, object value) => F(owner.GetType(), name).SetValue(owner, value);
        void S(string owner, string name, object value) => F(T(owner), name).SetValue(null, value);
        object Call(object owner, string name, params object[] values) => owner.GetType().GetMethods(flags)
            .Single(m => m.Name == name && m.GetParameters().Length == values.Length).Invoke(owner, values);
        object Static(string type, string name, params object[] values) => T(type).GetMethods(flags)
            .Single(m => m.Name == name && m.GetParameters().Length == values.Length).Invoke(null, values);
        void Check(bool pass, string why) { if (!pass) throw new InvalidOperationException(why); }
        var previousDirectory = Directory.GetCurrentDirectory();
        Directory.SetCurrentDirectory(directory);
        try
        {
            S("SangServices", "FieldState", state);
            Static("Audio.CAudio", "Initialize");
            Static("Audio.CAudio", "Validate");
            var tracks = (Array)F(T("Audio.CAudio"), "TRACKS").GetValue(null);
            Check(tracks.Length == 127, "Native audio table did not extend to all custom cues");
            var system = FormatterServices.GetUninitializedObject(T("PartyData.SystemData"));
            W(system, "ForceManagedMp3FrameDecompressor", true);
            S("SangServices", "SystemData", system);
            for (var cue = 112; cue <= 126; cue++)
            {
                var metadata = tracks.GetValue(cue);
                var path = (string)R(metadata, "Path");
                Check((bool)R(metadata, "IsAmbience") && !(bool)R(metadata, "IsMusic") && File.Exists(path),
                      "Custom cue is not an existing ambience file: " + cue);
                var loop = R(metadata, "LoopPoint");
                Check((double)R(loop, "Start") == 0 && (double)R(loop, "End") == 20 &&
                      (float)R(metadata, "Volume") > 0 && (float)R(metadata, "Volume") < .4f,
                      "Unsafe ambience loop/mix config: " + cue);
                var arguments = new object[] { path, 0, 0, null, null, false };
                Static("Audio.MCache", "GetWaveStream", arguments);
                using (var decoded = (Stream)arguments[4])
                {
                    var duration = (TimeSpan)decoded.GetType().GetProperty("TotalTime").GetValue(decoded, null);
                    var format = decoded.GetType().GetProperty("WaveFormat").GetValue(decoded, null);
                    var bits = (int)format.GetType().GetProperty("BitsPerSample").GetValue(format, null);
                    Check(duration.TotalSeconds >= 20 && duration.TotalSeconds < 20.2 && (bits == 16 || bits == 32),
                          "Audio duration/PCM format differs: " + cue);
                    var buffer = new byte[32768];
                    long count = 0, clipped = 0; double squares = 0, peak = 0;
                    int n;
                    while ((n = decoded.Read(buffer, 0, buffer.Length)) > 0)
                        for (int i = 0; i + bits / 8 <= n; i += bits / 8)
                        {
                            var sample = bits == 16 ? BitConverter.ToInt16(buffer, i) / 32768.0 : BitConverter.ToSingle(buffer, i);
                            peak = Math.Max(peak, Math.Abs(sample)); squares += sample * sample; count++;
                            if (Math.Abs(sample) > .999) clipped++;
                        }
                    var rms = Math.Sqrt(squares / count);
                    Check(count > 500000 && rms > .001 && clipped < count / 10000,
                          "Silent or persistently clipped generated ambience: " + cue);
                    Console.WriteLine($"AUDIO cue={cue} seconds={duration.TotalSeconds:F3} rms={rms:F4} peak={peak:F4} clipped={clipped}");
                }
                (arguments[3] as IDisposable)?.Dispose();
            }
            Console.WriteLine("PASS fifteen native MP3 decodes, loop bounds, background levels and no sustained clipping");
            Check((double)R(tracks.GetValue(21), "PlayStart") == 86.236 &&
                  Math.Abs((float)R(tracks.GetValue(21), "Volume") - .85f) < .0001,
                  "Final combat track has wrong starting section/volume");

            var randomizer = FormatterServices.GetUninitializedObject(T("PartyData.Randomizer"));
            S("SangServices", "Randomizer", randomizer);
            var mapping = FormatterServices.GetUninitializedObject(T("PartyData.RandomizerMapping"));
            W(mapping, "Music", Enumerable.Range(0, 112).ToArray());
            W(party, "RandomizerMapping", mapping);
            var trackType = T("Audio.TrackCue");
            object Cue(int value) => Enum.ToObject(trackType, value);
            var authoredBiomes = ((Array)R(authored, "Biomes")).Cast<object>();
            var nativeBiomes = (Array)F(T("Voxel.CBiome"), "BIOMES").GetValue(null);
            foreach (var biome in authoredBiomes.Where(b => Convert.ToInt32(R(b, "ID")) >= 150))
            {
                var id = Convert.ToInt32(R(biome, "ID"));
                var nativeBiome = nativeBiomes.GetValue(id);
                Check(Equals(R(nativeBiome, "MusicCue"), R(biome, "MusicCue")) &&
                      Equals(R(nativeBiome, "BattleMusicCue"), R(biome, "BattleMusicCue")),
                      "Native mod application lost the authored soundtrack/silence: " + id);
                W(state, "BiomeID", (byte)id); W(state, "_biome", nativeBiome); W(state, "_weatherCue", null);
                var cue = Convert.ToInt32(Call(state, "GetWeatherCue"));
                Check(cue == 96 || cue >= 112 && cue <= 126, "Map has no selected ambient bed: " + id);
                if (cue != 96) Check(cue != Convert.ToInt32(R(biome, "MusicCue")), "Score and ambience use the same cue");
                // Old 112-entry mapping is intentional: custom cues must never index it.
                W(state, "_weatherCue", Cue(98));
                Check(Convert.ToInt32(Call(state, "GetWeatherCue")) == 98, "Rain lost priority");
                W(state, "_weatherCue", Cue(99));
                Check(Convert.ToInt32(Call(state, "GetWeatherCue")) == 99, "Sandstorm lost priority");
            }
            W(state, "BiomeID", (byte)178); W(state, "_weatherCue", null);
            Check(Convert.ToInt32(Call(state, "GetWeatherCue")) == 96, "Bells sound before restoration");
            Call(R(party, "EntityVariables"), "SetGlobalFlag", "THS_Activity_Bellsunder_Done", true);
            Check(Convert.ToInt32(Call(state, "GetWeatherCue")) == 119, "Restored Bellsunder lacks its bells");
            Call(R(party, "EntityVariables"), "SetGlobalFlag", "THS_Activity_Bellsunder_Done", false);
            W(state, "BiomeID", (byte)1); W(state, "_weatherCue", Cue(100));
            Check(Convert.ToInt32(Call(state, "GetWeatherCue")) == 100, "Unauthored biome changed");
            S("SangServices", "Party", null);
            Check((int)Call(state, "HSGetAmbienceCue") == -1, "Title/vanilla was given campaign ambience");
            S("SangServices", "Party", party);
            Console.WriteLine("PASS all authored map beds, weather priority, restored bells, old mapping bounds and title/vanilla fallback");

            var castle = authoredBiomes.Single(b => Convert.ToInt32(R(b, "ID")) == 184);
            W(state, "_biome", castle);
            var finalTroop = ((Array)R(manager, "Troops")).Cast<object>().First(t => t != null &&
                ((Array)R(t, "Members")).Cast<object>().Any(m => {
                    var monster = ((Array)R(manager, "Monsters")).GetValue((int)R(m, "MonsterID"));
                    return (string)R(monster, "Name") == "Vardrek";
                }));
            Check(Call(state, "GetFieldCue") == null, "Castle should use ambience between battles");
            Call(state, "SetMusicCueOverride", Cue(21), true, true);
            Check(Convert.ToInt32(Call(state, "GetBattleCue", finalTroop)) == 21 &&
                  Convert.ToInt32(Call(state, "GetFanfareCue", finalTroop)) == 13,
                  "Final confrontation/victory cue routing failed");
            Call(state, "ClearMusicCueOverride");
            Check(Call(state, "GetFieldCue") == null &&
                  Convert.ToInt32(Call(state, "GetBattleCue", finalTroop)) == 20,
                  "Final battle override did not clean up");
            Console.WriteLine("PASS final battle score, native boss victory fanfare and field cue restoration");
        }
        finally { Directory.SetCurrentDirectory(previousDirectory); }
    }
}
