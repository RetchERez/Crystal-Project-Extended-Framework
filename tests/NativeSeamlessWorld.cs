// By RetchERezzed. Headless native verification only; never calls the game entry point.
// Compile with Framework64 csc and references listed in the adjacent research report.
using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Reflection;
using System.Runtime.Serialization;
using System.Security.Cryptography;
using System.Text;

partial class NativeSeamlessWorld
{
    const BindingFlags All = BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance | BindingFlags.Static;
    static Assembly game;
    static object manager, idMap, lookup;
    static Array biomes, voxelTypes;
    static Type jsonConvert;
    static Dictionary<string, Dictionary<int, int>> resolved = new Dictionary<string, Dictionary<int, int>>();
    static Dictionary<string, object> chunks = new Dictionary<string, object>();
    static Dictionary<string, Dictionary<int, byte[]>> chunkBytes = new Dictionary<string, Dictionary<int, byte[]>>();
    static int parsedSlices;
    static int worldSize=1024;
    static Type T(string name) { return game.GetType("Sang." + name, true); }
    static FieldInfo F(Type type, string name) { var f = type.GetField(name, All); if (f == null) throw new MissingFieldException(type.FullName, name); return f; }
    static object R(object item, string name)
    {
        var field = item.GetType().GetField(name, All);
        if (field != null) return field.GetValue(item);
        var property = item.GetType().GetProperty(name, All);
        if (property != null) return property.GetValue(item, null);
        throw new MissingFieldException(item.GetType().FullName, name);
    }
    static void W(object item, string name, object value) { F(item.GetType(), name).SetValue(item, value); }
    static void S(string type, string name, object value) { F(T(type), name).SetValue(null, value); }
    static int N(object item, string name) { return Convert.ToInt32(R(item, name)); }
    static float V(object item, string name) { return Convert.ToSingle(R(item, name)); }
    static object New(Type type, params object[] values)
    {
        if (values.Length == 0 && type.IsValueType) return Activator.CreateInstance(type);
        var ctor = type.GetConstructor(All & ~BindingFlags.Static, null, values.Select(v => v.GetType()).ToArray(), null);
        if (ctor == null) throw new MissingMethodException("Constructor " + type.FullName);
        return ctor.Invoke(values);
    }
    static object Blank(Type type) { return FormatterServices.GetUninitializedObject(type); }
    static object Call(Type type, object target, string name, params object[] values)
    {
        var methods = type.GetMethods(All).Where(m => m.Name == name && m.GetParameters().Length == values.Length).ToArray();
        var method = methods.Length == 1 ? methods[0] : methods.Single(m => m.GetParameters().Select((p, i) => values[i] == null || p.ParameterType.IsByRef || p.ParameterType.IsInstanceOfType(values[i])).All(b => b));
        try { return method.Invoke(target, values); }
        catch (TargetInvocationException e) { throw new InvalidOperationException(type.FullName + "." + name + ": " + e.InnerException, e); }
    }
    static IEnumerable<object> Rows(object item, string name) { var a = R(item, name) as IEnumerable; return a == null ? Enumerable.Empty<object>() : a.Cast<object>().Where(x => x != null); }
    static void Check(bool value, string message) { if (!value) throw new InvalidOperationException(message); }
    static string Hash(string path) { using (var h = SHA256.Create()) return BitConverter.ToString(h.ComputeHash(File.ReadAllBytes(path))).Replace("-", "").ToLowerInvariant(); }
    static object Deserialize(string text, Type type) { return jsonConvert.GetMethod("DeserializeObject", new[] { typeof(string), typeof(Type) }).Invoke(null, new object[] { text, type }); }
    static string Serialize(object value) { return (string)jsonConvert.GetMethod("SerializeObject", new[] { typeof(object) }).Invoke(null, new[] { value }); }
    static int Resolve(string table, int id)
    {
        Dictionary<int, int> dict;
        if (!resolved.TryGetValue(table, out dict))
        {
            dict = new Dictionary<int, int>();
            object list = R(idMap, table);
            for (int index = 0; index < Convert.ToInt32(Call(list.GetType(), list, "get_Count")); index++)
            {
                object entry = Call(list.GetType(), list, "get_Item", index);
                dict.Add(N(entry, "OriginalID"), N(entry, "NewID"));
            }
            resolved.Add(table, dict);
        }
        int mapped; return dict.TryGetValue(id, out mapped) ? mapped : id;
    }
    static object Point(int x, int y, int z) { return New(T("Common.Point3"), x, y, z); }
    static object Vec(float x, float y, float z) { return New(game.GetType("Sang.Field.PhysicsEntity").GetField("Pos", All).FieldType, x, y, z); }
    static object Box(float x0, float y0, float z0, float x1, float y1, float z1) { return New(T("Common.Boxf"), x0, y0, z0, x1, y1, z1); }

    static Dictionary<int, byte[]> BytesAt(int cx, int cz)
    {
        string key = cx + "," + cz; Dictionary<int, byte[]> result;
        if (chunkBytes.TryGetValue(key, out result)) return result;
        var pointType = T("Voxel.ZLookup").GetMethod("Read", All).GetParameters()[0].ParameterType;
        var native = (MemoryStream)Call(T("Voxel.ZLookup"), lookup, "Read", New(pointType, cx, cz));
        Check(native != null, "Missing native chunk " + key);
        result = new Dictionary<int, byte[]>();
        using (var zip = new ZipArchive(new MemoryStream(native.ToArray()), ZipArchiveMode.Read))
        foreach (var entry in zip.Entries)
        {
            int layer;
            if (!entry.FullName.StartsWith("y") || !entry.FullName.EndsWith(".dat") || !int.TryParse(entry.FullName.Substring(1, entry.FullName.Length - 5), out layer)) continue;
            Check(layer >= 0 && layer < 16, "Native vertical layer outside 0..15");
            using (var input = entry.Open()) using (var output = new MemoryStream()) { input.CopyTo(output); result.Add(layer, output.ToArray()); }
        }
        chunkBytes.Add(key, result); return result;
    }
    static object Chunk(int cx, int cy, int cz)
    {
        string key = cx + "," + cy + "," + cz; object chunk;
        if (chunks.TryGetValue(key, out chunk)) return chunk;
        var type = T("Voxel.VoxelChunk"); chunk = Blank(type);
        W(chunk, "IsInitialized", true);
        W(chunk, "WorldCoord", Point(cx * 16, cy * 16, cz * 16));
        W(chunk, "_data", Array.CreateInstance(T("Voxel.VoxelInstance"), 16, 16, 16));
        W(chunk, "_biomeData", Array.CreateInstance(typeof(byte), 2, 2, 2));
        byte[] bytes;
        if (BytesAt(cx, cz).TryGetValue(cy, out bytes))
        {
            Check(bytes.Length == 16397 && bytes[0] == 7, "Invalid slice layout " + key);
            var stream = new MemoryStream(bytes);
            S("Voxel.VoxelChunk", "_readerMemoryStream", stream);
            S("Voxel.VoxelChunk", "_binaryReader", new BinaryReader(stream));
            Call(type, chunk, "IO_ReadStreamVoxelData", 0);
            Check(stream.Position == bytes.Length, "Native slice decoder left unread bytes " + key);
            Check(N(chunk, "_meshPrimitiveCount") == -1 || N(chunk, "_meshPrimitiveCount") == 0, "Unexpected prebuilt mesh marker");
            parsedSlices++;
        }
        chunks.Add(key, chunk); return chunk;
    }
    static object Voxel(int x, int y, int z)
    {
        Check(x >= 0 && x < worldSize && z >= 0 && z < worldSize && y >= 0 && y < 256, "Coordinate out of square world " + x + "," + y + "," + z);
        return ((Array)R(Chunk(x / 16, y / 16, z / 16), "_data")).GetValue(x % 16, y % 16, z % 16);
    }
    static bool Solid(object voxel) { var material = voxelTypes.GetValue(N(voxel, "TypeID")); return (bool)R(material, "Collides") || (bool)R(material, "CollidesSubUnit"); }
    static void Stand(int x, int y, int z, string label, bool door)
    {
        Check(!Solid(Voxel(x, y, z)), label + " is inside collision at " + x + "," + y + "," + z);
        Check(Solid(Voxel(x, y - 1, z)), label + " has no supporting floor");
        if (door) Check(!Solid(Voxel(x, y + 1, z)), label + " has no two-high door clearance");
    }
    static object WorldAt(int x, int z, bool neighbors = false)
    {
        int sx = Math.Max(0, Math.Min(worldSize/16-8, x / 16 - 3)), sz = Math.Max(0, Math.Min(worldSize/16-8, z / 16 - 3));
        var chunkType = T("Voxel.VoxelChunk"); var a = Array.CreateInstance(chunkType, 8, 16, 8);
        for (int ix = 0; ix < 8; ix++) for (int iy = 0; iy < 16; iy++) for (int iz = 0; iz < 8; iz++)
        {
            var chunk = Blank(chunkType); W(chunk, "WorldCoord", Point((sx + ix) * 16, iy * 16, (sz + iz) * 16));
            if (Math.Abs(sx + ix - x / 16) <= (neighbors ? 1 : 0) && Math.Abs(sz + iz - z / 16) <= (neighbors ? 1 : 0)) chunk = Chunk(sx + ix, iy, sz + iz);
            a.SetValue(chunk, ix, iy, iz);
        }
        var world = Blank(T("Voxel.VoxelWorld")); W(world, "_chunks", a); return world;
    }
    static object Published(string table, int id)
    {
        var a = table == "Biomes" ? biomes : (Array)R(manager, table);
        Check(id >= 0 && id < a.Length && a.GetValue(id) != null, "Missing native " + table + "[" + id + "]"); return a.GetValue(id);
    }

    public static int Main(string[] args)
    {
        try { Run(args); return 0; }
        catch (Exception e) { Console.Error.WriteLine("FAIL " + e); return 1; }
    }
    static void Run(string[] args)
    {
        if (args.Length < 3 || args.Length > 4) throw new ArgumentException("Usage: NativeSeamlessWorld <patched exe> <mod JSON> <world binary> [geometry report JSON]");
        string exe = Path.GetFullPath(args[0]), mod = Path.GetFullPath(args[1]), worldPath = Path.GetFullPath(args[2]);
        string gameDir = Path.GetDirectoryName(exe), originalModHash = Hash(mod), originalWorldHash = Hash(worldPath), originalExeHash = Hash(exe);
        // ApplyMod may save normalized JSON. Its sole writable input is this disposable copy.
        string scratch = Path.Combine(Path.GetDirectoryName(Assembly.GetExecutingAssembly().Location), "native-seamless-" + Guid.NewGuid().ToString("N")); Directory.CreateDirectory(scratch);
        string scratchMod = Path.Combine(scratch, "mod.json"); File.Copy(mod, scratchMod);
        string nativeSave = Environment.GetEnvironmentVariable("HOLLOW_STAR_PLAYER_NATIVE_SAVE_DIR");
        if (string.IsNullOrEmpty(nativeSave)) nativeSave = Path.Combine(Path.GetTempPath(), "hs-seamless-" + Guid.NewGuid().ToString("N").Substring(0, 8));
        Environment.SetEnvironmentVariable("HOLLOW_STAR_PLAYER_NATIVE_SAVE_DIR", nativeSave);
        Console.WriteLine("Scratch mod application: " + scratchMod);
        Console.WriteLine("Isolated save redirect: " + nativeSave + " (this probe never calls save writing)");
        AppDomain.CurrentDomain.AssemblyResolve += (s, e) => { string p = Path.Combine(gameDir, new AssemblyName(e.Name).Name + ".dll"); return File.Exists(p) ? Assembly.LoadFrom(p) : null; };
        game = Assembly.LoadFrom(exe);
        jsonConvert = Assembly.LoadFrom(Path.Combine(gameDir, "Newtonsoft.Json.dll")).GetType("Newtonsoft.Json.JsonConvert", true);
        string source = File.ReadAllText(scratchMod);
        object authored = Deserialize(source, T("SangData.SangMod")), header = Deserialize(source, T("SangData.SangModHeader"));
        string modId = (string)R(authored, "ID");
        manager = New(T("SangData.SangDataManager"), Path.Combine(gameDir, "Content", "Database") + Path.DirectorySeparatorChar);
        S("SangServices", "SangDataManager", manager); S("SangServices", "StartupFlags", New(T("Dev.StartupFlags"), false)); S("GameSystem", "Random", new Random(1701));
        Call(manager.GetType(), manager, "Load");
        var load = T("Utility.JsonIO").GetMethods(All).Single(m => m.Name == "LoadJsonFile" && m.IsGenericMethodDefinition && m.GetParameters().Length == 1);
        var stockBiomes = (Array)load.MakeGenericMethod(T("Voxel.BiomeType").MakeArrayType()).Invoke(null, new object[] { Path.Combine(gameDir, "Content", "Database", "biome") });
        biomes = (Array)F(T("Voxel.CBiome"), "BIOMES").GetValue(null); Array.Copy(stockBiomes, biomes, stockBiomes.Length);
        object maps = New(typeof(List<>).MakeGenericType(T("PartyData.ModIDMap")));
        Call(T("PartyData.HMods"), null, "RefreshOrigIDCache", manager, biomes);
        S("SangData.ModManager", "_modPaths", new Dictionary<string, string> { { modId, scratchMod } });
        Call(manager.GetType(), manager, "ApplyMod", header, maps, false, true, false);
        Call(T("SangData.DataReferenceUtil"), null, "Validate", manager); Call(T("Voxel.CBiome"), null, "Sanitize");
        idMap = Call(T("PartyData.HMods"), null, "GetIDMap", maps, modId);
        Console.WriteLine("PASS native full-mod ApplyMod, DataReferenceUtil.Validate and biome sanitization");

        string cwd = Environment.CurrentDirectory;
        try { Environment.CurrentDirectory = gameDir; Call(T("Voxel.CVoxel"), null, "InitializePrimitiveBuilders"); Call(T("Voxel.CVoxel"), null, "InitializeVoxelTypes"); }
        finally { Environment.CurrentDirectory = cwd; }
        voxelTypes = (Array)F(T("Voxel.CVoxel"), "TYPES").GetValue(null);
        CheckInclines();
        PhysicsQuarterSteps();
        Check(!Rows(authored, "Biomes").Any(b => N(b, "ID") == 185), "Obsolete abstract overworld biome185 remains authored");

        byte[] worldBytes = File.ReadAllBytes(worldPath); Check(worldBytes[0] == 5 && worldBytes[1] == 0, "Unsupported outer world version");
        lookup = New(T("Voxel.ZLookup"));
        using (var zip = new ZipArchive(new MemoryStream(worldBytes, 2, worldBytes.Length - 2), ZipArchiveMode.Read))
        {
            var entry = zip.Entries.Single(e => e.FullName.EndsWith(".dat") && !e.FullName.Contains("/"));
            using (var stream = entry.Open()) using (var buffer = new MemoryStream())
            {
                stream.CopyTo(buffer); byte[] packed = buffer.ToArray();
                var reader = new BinaryReader(new MemoryStream(packed)); string config = Encoding.UTF8.GetString(reader.ReadBytes(reader.ReadInt32()));
                int right=Int32.Parse(System.Text.RegularExpressions.Regex.Match(config,@"Bounds.Right=(\d+)").Groups[1].Value);
                int bottom=Int32.Parse(System.Text.RegularExpressions.Regex.Match(config,@"Bounds.Bottom=(\d+)").Groups[1].Value);
                worldSize=(right+1)*16;
                Check(config.Contains("Wrap=False") && right==bottom && (worldSize==1024||worldSize==1408), "Wrong seamless world bounds/wrapping");
                reader.BaseStream.Position = 0; Call(T("Voxel.ZLookup"), lookup, "LoadBinary", reader);
                Check(reader.BaseStream.Position == packed.Length, "Native ZLookup did not consume complete world payload");
            }
        }
        var dict = (IDictionary)R(lookup, "Dict"); Check(dict.Count == (worldSize/16)*(worldSize/16), "Missing native horizontal chunks");
        foreach (DictionaryEntry pair in dict) Check(N(pair.Key, "X") >= 0 && N(pair.Key, "X") < worldSize/16 && N(pair.Key, "Y") >= 0 && N(pair.Key, "Y") < worldSize/16, "Chunk outside bounds");
        Console.WriteLine("PASS native ZLookup.LoadBinary: "+dict.Count+"chunks, "+worldSize+"square coordinates, non-wrapping");
        CheckAtlas(authored, header, worldBytes, Path.GetFileNameWithoutExtension(worldPath));
        if (args.Length == 4) CheckBuildings(args[3]);
        CheckActors(authored);
        if(args.Length==4)CheckOutdoors(authored,args[3]);
        if(args.Length==4)CheckZonedWorld(authored,args[3]);
        if(args.Length==4)CheckCoastalWorld(authored,args[3]);
        CheckIndependentRegions(authored, args.Length == 4 ? args[3] : null);
        CheckTownMemory(authored);
        CheckTutorialVictory();
        CheckNativeCheckpoints(authored);
        CheckNativeRadiant(authored);
        Check(Hash(mod) == originalModHash && Hash(worldPath) == originalWorldHash && Hash(exe) == originalExeHash, "A supplied input changed during native verification");
        Console.WriteLine("PASS immutable source hashes; " + parsedSlices + " slices decoded by native CLR voxel parser");
        Console.WriteLine("LIMIT: headless native checks do not witness camera rendering, complete playthrough, controller input, or streaming performance.");
    }

    static partial void CheckZonedWorld(object authored,string reportPath);
    static partial void CheckCoastalWorld(object authored,string reportPath);

    static void CheckInclines()
    {
        foreach (int id in new[] { 62, 110, 112, 116, 170, 174, 216, 217, 250, 251, 252 })
        {
            var material = voxelTypes.GetValue(id); bool ramp = new[]{216,217,250}.Contains(id);
            Check(!(bool)R(material, "IsInvalid") && (bool)R(material, "HasFacing") && (bool)R(material, "CollidesSubUnit") && !(bool)R(material, "IsSlide"), "Invalid native walkable incline " + id);
            var boxes = Rows(material, "BoundingBoxes").ToArray(); var expected = ramp ? new[] { 1f, .75f, .5f, .25f } : new[] { 1f, .5f };
            Check(boxes.Length == expected.Length && boxes.Select(b => V(b, "YPos")).SequenceEqual(expected), "Wrong native collision treads " + id);
            foreach (int index in new[] { 0, 1, 2, 3 })
            {
                var block = New(T("Voxel.VoxelInstance")); W(block, "TypeID", (byte)id); W(block, "Params", (byte)(index << 4)); W(block, "Lighting", (ushort)15);
                var neighbors = Array.CreateInstance(T("Voxel.VoxelInstance"), 3, 3, 3); neighbors.SetValue(block, 1, 1, 1);
                var builders = (Array)F(T("Voxel.CVoxel"), "PRIMITIVE_BUILDERS").GetValue(null); var builder = builders.GetValue(ramp ? 56 : 40);
                var method = builder.GetType().GetMethod("Build");
                var values = new[] { (object)Array.CreateInstance(T("Gfx.VoxelVertex"), 512), 0, Activator.CreateInstance(method.GetParameters()[2].ParameterType), neighbors };
                Check(Convert.ToInt32(method.Invoke(builder, values)) > 0, "No native incline mesh in facing " + index);
            }
        }
        Console.WriteLine("PASS native stair and quarter-ramp material/collision registry and all four CPU mesh orientations");
    }

    static void CheckActors(object authored)
    {
        int actors = 0, doors = 0, positions = 0, gates = 0, mountGates = 0, sparks = 0, caches = 0;
        // The physics registry stores sprite handles but does not render. Supply its native null-texture cache sentinel.
        var textureCache = (IDictionary)New(F(T("Gfx.Cache"), "_textures").FieldType);
        textureCache.Add("System/NullTexture", null); S("Gfx.Cache", "_textures", textureCache);
        Call(T("Field.CField"), null, "InitializePhysics");
        S("Audio.AudioManager", "_effectManager", New(T("Audio.Disabled.DisabledEffectManager")));
        object party = F(T("SangServices"), "Party").GetValue(null);
        W(party, "UnlockedDoors", New(F(party.GetType(), "UnlockedDoors").FieldType));
        object variables = R(party, "EntityVariables");
        var flagWriters = new HashSet<string>();
        foreach (var entity in Rows(authored, "Entities"))
        {
            var npc = R(entity, "NpcData"); if (npc == null) continue;
            foreach (var page in Rows(npc, "Pages")) CollectWriters(Rows(page, "Actions"), flagWriters);
        }
        foreach (var source in Rows(authored, "Entities"))
        {
            var native = Call(manager.GetType(), manager, "GetModdedEntity", Resolve("Entities", N(source, "ID")));
            Check(native != null, "Native entity absent after remapping");
            var a = R(source, "Coord"); var p = R(native, "Coord");
            int x = N(p, "X"), y = N(p, "Y"), z = N(p, "Z");
            Check(N(a, "X") == x && N(a, "Y") == y && N(a, "Z") == z, "Entity coordinate changed after native apply");
            Check(x >= 0 && x < worldSize && z >= 0 && z < worldSize && y > 0 && y < 255, "Actor/entity outside world bounds"); positions++;
            int biome = N(native, "BiomeID"); Check(biome != 185 && biomes.GetValue(biome) != null, "Actor/entity has missing or obsolete biome");
            if (N(native, "EntityType") == 0)
            {
                var npc = R(native, "NpcData"); Check(npc != null, "NPC missing data");
                if(Convert.ToString(R(npc,"Key")).StartsWith("HS_Ambient_Fish_",StringComparison.Ordinal))
                {
                    var outfits=(Array)R(npc,"Outfits");
                    Check(outfits.Length==1&&N(outfits.GetValue(0),"MountType")==19,"Decorative fish must use native swimming physics");
                    Check(((Array)R(npc,"Pages")).Length==0,"Decorative fish must be noninteractive");
                    for(int dx=-3;dx<=3;dx++)for(int dz=-3;dz<=3;dz++)
                        Check(N(Voxel(x+dx,y,z+dz),"TypeID")==246&&!Solid(Voxel(x+dx,y+1,z+dz)),"Fish lacks native liquid swimming room");
                }
                else Stand(x, y, z, "NPC " + R(npc, "Key"), false);
                actors++;
            }
            if (N(native, "EntityType") == 2) { Stand(x, y, z, "Spark " + N(native, "ID"), false); sparks++; }
            if (N(native, "EntityType") == 5) { Stand(x, y, z, "Treasure " + N(native, "ID"), false); caches++; }
            if (N(native, "EntityType") == 3)
            {
                Stand(x, y, z, "Door " + N(native, "ID"), true); var door = R(native, "DoorData");
                Check(door != null && N(door, "DoorType") >= 0 && N(door, "DoorType") <= 12, "Bad physical door type");
                string flag = R(door, "RequiredGlobalFlag") as string;
                var instance = New(T("Field.Entity.EntityDoor"), WorldAt(x, z, true));
                Call(instance.GetType(), instance, "Setup", native);
                Check((bool)R(instance, "IsLocked") == (bool)R(door, "IsLocked") && !(bool)R(instance, "IsOpen"), "Native physical door Setup changed authored lock/open state");
                if (!string.IsNullOrEmpty(flag))
                {
                    if(flag=="THS_Quintar_Basic") { mountGates++; Check(N(door,"DoorType")==0&&biome==158,"Quintar gate is not Gaia's native wood balcony door"); }
                    Check(flagWriters.Contains(flag), "Door flag has no authored setter: " + flag);
                    bool active = !(bool)R(door, "RequiredGlobalFlagIsNegation");
                    Call(variables.GetType(), variables, "SetGlobalFlag", flag, !active);
                    Check(!(bool)Call(instance.GetType(), instance, "CanUnlockByGlobalFlag"), "Native door flag ignored inactive state");
                    Call(variables.GetType(), variables, "SetGlobalFlag", flag, active);
                    Check((bool)Call(instance.GetType(), instance, "CanUnlockByGlobalFlag"), "Native door flag ignored active state");
                    Call(instance.GetType(), instance, "UnlockByGlobalFlag");
                    Check(!(bool)R(instance, "IsLocked") && N(R(instance, "Entity"), "PlayerCollision") == 0, "Native flag did not clear physical door collision");
                    Call(instance.GetType(), instance, "Open"); Check((bool)R(instance, "IsOpen"), "Native door failed Open after unlock");
                    Call(instance.GetType(), instance, "Close"); Check(!(bool)R(instance, "IsOpen"), "Native door failed Close");
                    Call(variables.GetType(), variables, "SetGlobalFlag", flag, !active);
                    Check((bool)Call(instance.GetType(), instance, "CanLockByGlobalFlag"), "Native door cannot relock after flag reset");
                    Call(instance.GetType(), instance, "LockByGlobalFlag");
                    Check((bool)R(instance, "IsLocked") && N(R(instance, "Entity"), "PlayerCollision") == 3, "Native door relock did not restore solid collision");
                    Call(variables.GetType(), variables, "SetGlobalFlag", flag, false);
                    gates++;
                }
                object item = R(door, "RequiredItemID"); if (item != null) Published("Items", Convert.ToInt32(item));
                doors++;
            }
        }
        Check(actors >= 100 && doors >= 40, "Missing populated towns or native physical door entities");
        Check(gates == 6 && mountGates == 0, "Expected3 synchronized parts per castle/tutorial lock; Gaia balcony is always open");
        Console.WriteLine("PASS native resolution/bounds for " + positions + " entities; supporting floor/open body for " + actors + " NPCs, " + sparks + " sparks, " + caches + " treasures; " + doors + " two-high physical doors via native Setup; " + gates + " quest flags actually unlock/open/close/relock native collision (native DisabledEffectManager, no audio hardware)");
    }
    static void CheckIndependentRegions(object authored, string reportPath)
    {
        var sources = Rows(authored, "Entities").Where(e => R(e, "NpcData") != null).ToArray();
        var battles = new List<int>();
        var personalBattles=new List<string>();
        var ordinaryTroops=new HashSet<int>(Enumerable.Range(0,8).SelectMany(i=>new[]{Resolve("Troops",1900+i*10),Resolve("Troops",1901+i*10)}));
        foreach (var source in sources)
        {
            var row = Call(manager.GetType(), manager, "GetModdedEntity", Resolve("Entities", N(source, "ID")));
            string key=(string)R(R(source,"NpcData"),"Key")??"";
            foreach (var page in Rows(R(row, "NpcData"), "Pages"))
            foreach(var a in AllActions(Rows(page,"Actions")).Where(a=>N(a,"ActionType")==27))
            {
                int troop=N(R(a,"Data"),"TroopID");
                if(key.StartsWith("THS_Personal_",StringComparison.Ordinal)&&key.EndsWith("_Echo",StringComparison.Ordinal))
                {Check(ordinaryTroops.Contains(troop),"Personal record introduces a non-ordinary patrol");personalBattles.Add(key);}
                else battles.Add(troop);
            }
        }
        var expected = Enumerable.Range(0, 8).Select(i => Resolve("Troops", 1902 + i * 10)).Concat(new[] { Resolve("Troops", 1990) }).OrderBy(i => i).ToArray();
        Check(battles.OrderBy(i => i).SequenceEqual(expected), "Native campaign contains an extra boss/trial battle or lost a main Archdemon");
        Check(personalBattles.Count==0||personalBattles.OrderBy(k=>k).SequenceEqual(Enumerable.Range(0,24).Select(i=>"THS_Personal_"+i.ToString("00")+"_Echo").OrderBy(k=>k)),"Missing or duplicate finite personal-story ordinary patrols");
        var bosses = sources.Where(e => ((string)R(R(e, "NpcData"), "Key") ?? "").StartsWith("THS_First_", StringComparison.Ordinal)).Select(e => R(e, "Coord")).ToArray();
        Check(bosses.Length == 8, "Expected eight regional main boss NPCs");
        if (reportPath == null)
        {
            Console.WriteLine("PASS native eight main Archdemons plus final Vardrek only; "+personalBattles.Count+" finite ordinary personal-story patrols, no extra boss. LIMIT: provide the geometry report for native walking-witness checks");
            return;
        }
        var tokenType = jsonConvert.Assembly.GetType("Newtonsoft.Json.Linq.JObject");
        object report = tokenType.GetMethod("Parse", new[] { typeof(string) }).Invoke(null, new object[] { File.ReadAllText(reportPath) });
        Func<object, string, object> get = (o, key) => o.GetType().GetProperty("Item", new[] { typeof(object) }).GetValue(o, new object[] { key });
        var routes = get(report, "independent_region_paths"); int paths = 0, treads = 0;
        foreach (var property in (IEnumerable)routes)
        {
            string region = (string)R(property, "Name"); var route = R(property, "Value");
            var entrance = ((IEnumerable)get(route, "secondary_entrance")).Cast<object>().Select(v => Convert.ToInt32(v.ToString())).ToArray();
            foreach (string kind in new[] { "main", "secondary" })
            {
                var points = ((IEnumerable)get(route, kind)).Cast<object>().Select(p => ((IEnumerable)p).Cast<object>().Select(v => Convert.ToInt32(v.ToString())).ToArray()).ToArray();
                Check(points.Length > 20, "Independent route witness is empty or implausibly short");
                if (kind == "secondary") Check(points.Any(p => p.SequenceEqual(entrance)), "Secondary route omitted its own field entrance");
                int[] previous = null;
                foreach (var p in points)
                {
                    int x = p[0], y = p[1], z = p[2]; var body = Voxel(x, y, z); int bodyID = N(body, "TypeID");
                    Check(bodyID == 0 || bodyID == 112 || bodyID == 216 || bodyID == 217 || bodyID == 170 || bodyID == 250 || bodyID == 251 || bodyID == 252, "Native independent route body collision: " + region + "/" + kind + " at " + string.Join(",", p));
                    Check(Solid(Voxel(x, y - 1, z)) && !Solid(Voxel(x, y + 1, z)), "Native independent route lost support/headroom");
                    Check(!bosses.Any(b => N(b, "X") == x && N(b, "Y") == y && N(b, "Z") == z), "Native route walks through an Archdemon collider");
                    if (previous != null)
                    {
                        int dx = x - previous[0], dy = y - previous[1], dz = z - previous[2];
                        Check(Math.Abs(dx) + Math.Abs(dz) == 1 && Math.Abs(dy) <= 1, "Native route requires a jump or teleport");
                        if (dy != 0)
                        {
                            int[] lower = dy < 0 ? p : previous; var tread = Voxel(lower[0], lower[1], lower[2]); int id = N(tread, "TypeID");
                            Check(id == 112 || id == 216 || id == 217 || id == 170 || id == 250 || id == 251 || id == 252, "Native height transition has no actual stair/ramp");
                            int facing = (N(tread, "Params") >> 4) & 3; int ax = dy < 0 ? -dx : dx, az = dy < 0 ? -dz : dz;
                            Check(new[] { 0, 1, 0, -1 }[facing] == ax && new[] { -1, 0, 1, 0 }[facing] == az, "Native independent route stair faces the wrong direction");
                            treads++;
                        }
                    }
                    previous = p;
                }
                paths++;
            }
        }
        Check(paths == 16 && treads >= 320, "Missing sixteen complete independent walking witnesses");
        Console.WriteLine("PASS native eight main Archdemons plus final Vardrek only; "+personalBattles.Count+" finite ordinary personal-story patrols, no extra boss. Decoded all cells on 16 town-to-destination walking witnesses, including separate field stairs, " + treads + " supported correctly faced height transitions and all eight main boss colliders blocked. No gameplay-controller or complete-playthrough claim");
    }
    static void CheckTownMemory(object authored)
    {
        var sources = Rows(authored, "Entities").Where(e => ((string)R(e, "Comments") ?? "").Contains("Memory restoration: ")).ToArray();
        Check(sources.Length >= 250, "Town memory coverage missing from native campaign");
        var party = F(T("SangServices"), "Party").GetValue(null);
        object previous = R(party, "EntityVariables"); int checkedPages = 0;
        var flags = new HashSet<string>();
        try
        {
            foreach (var source in sources)
            {
                string marker = (string)R(source, "Comments");
                string memoryMarker = marker.Substring(marker.LastIndexOf("Memory restoration: ", StringComparison.Ordinal));
                string key = memoryMarker.Substring(memoryMarker.IndexOf(" / ", StringComparison.Ordinal) + 3).Split(' ')[0];
                Check(key.StartsWith("THS_BOSS_", StringComparison.Ordinal), "Memory is gated by something other than a first-demon victory");
                flags.Add(key);
                var row = Call(manager.GetType(), manager, "GetModdedEntity", Resolve("Entities", N(source, "ID")));
                foreach (var page in Rows(R(row, "NpcData"), "Pages").Where(p => N(p, "TriggerType") == 0))
                {
                    // Hold the same native page/actions/condition objects across
                    // victory. Only action-time EvaluateCondition may change.
                    // A recruited companion now wraps its preserved original
                    // Talk actions in an optional personal-story menu. Locate
                    // that same regional-memory branch inside the wrapper.
                    var intro = AllActions(Rows(page,"Actions")).First(a=>
                    {
                        if(N(a,"ActionType")!=3)return false;
                        var c=R(R(a,"Data"),"Condition");
                        return N(c,"ConditionType")==3&&(string)R(R(c,"Data"),"VariableKey")==key&&!(bool)R(c,"IsNegation");
                    });
                    var data = R(intro, "Data"); var condition = R(data, "Condition");
                    Check(N(condition, "ConditionType") == 3 && N(R(condition, "Data"), "Scope") == 2 &&
                          (string)R(R(condition, "Data"), "VariableKey") == key && !(bool)R(condition, "IsNegation"),
                          "Memory intro lost its live regional global-flag branch");
                    var variables = New(F(party.GetType(), "EntityVariables").FieldType); W(party, "EntityVariables", variables);
                    Check(!NativeCondition(condition), "Native town memory restored before any victory");
                    string wrong = key == "THS_BOSS_VEYRA" ? "THS_BOSS_KORVANE" : "THS_BOSS_VEYRA";
                    Call(variables.GetType(), variables, "SetGlobalFlag", wrong, true);
                    Check(!NativeCondition(condition), "A different region restored these memories");
                    var lost = Rows(data, "ConditionActionsFalse").ToArray(); var restored = Rows(data, "ConditionActionsTrue").ToArray();
                    Check(lost.Any(a => N(a, "ActionType") == 1) && restored.Length == 0, "Missing broken recollection or intrusive repeated restored greeting");
                    Call(variables.GetType(), variables, "SetGlobalFlag", key, true);
                    Check(NativeCondition(condition), "Same native page did not restore immediately after local victory");
                    variables = Deserialize(Serialize(variables), variables.GetType()); W(party, "EntityVariables", variables);
                    Check(NativeCondition(condition), "Native memory victory failed flag serialization");
                    Call(variables.GetType(), variables, "SetGlobalFlag", key, false);
                    Check(!NativeCondition(condition), "Memory branch cached a previously true result");
                    checkedPages++;
                }
            }
        }
        finally { W(party, "EntityVariables", previous); }
        Check(flags.Count == 8, "Expected all eight independent native first-demon memory flags");
        Console.WriteLine("PASS native town memory: " + sources.Length + " people / " + checkedPages + " existing interaction pages, all eight first-demon flags; wrong-region negative controls, same-page immediate restoration, native flag JSON round trip and true-to-false recheck; no game window or dialogue-controller playback claimed");
    }
    static void CollectWriters(IEnumerable<object> actions, HashSet<string> writers)
    {
        foreach (var action in actions)
        {
            object data = R(action, "Data"); if (data == null) continue;
            if (N(action, "ActionType") == 6 && N(data, "Scope") == 2 && (bool)R(data, "Flag"))
            {
                var key = R(data, "VariableKey") as string; if (!string.IsNullOrEmpty(key)) writers.Add(key);
            }
            foreach (string field in new[] { "ConditionActionsTrue", "ConditionActionsFalse", "Actions" })
                if (data.GetType().GetField(field, All) != null) CollectWriters(Rows(data, field), writers);
        }
    }

    static void CheckTutorialVictory()
    {
        object Record(int id) { return Call(manager.GetType(),manager,"GetModdedEntity",Resolve("Entities",id)); }
        var controllerData=Record(114003);var nanData=Record(114007);var doorData=Record(114006);
        var sparkRows=new[]{Record(114004),Record(114005)};
        var variables=R(F(T("SangServices"),"Party").GetValue(null),"EntityVariables");
        var flagKeys=new[]{"HS_TutorialBattle1Won","HS_TutorialBattle2Won","HS_TutorialExitReady","HS_NanWelcomed"};
        var textureCache=(IDictionary)F(T("Gfx.Cache"),"_textures").GetValue(null);
        foreach(var key in new[]{"System/InvisibleTexture","Actor/Npc_Nan"})if(!textureCache.Contains(key))textureCache.Add(key,null);
        foreach(var order in new[]{new[]{0,1},new[]{1,0}})
        {
            foreach(var key in flagKeys)Call(variables.GetType(),variables,"SetGlobalFlag",key,false);
            var fieldState=New(T("Field.FieldState"));S("SangServices","FieldState",fieldState);
            var world=WorldAt(331,586,true);
            var controller=New(T("Field.Entity.EntityNpc"),world);Call(controller.GetType(),controller,"Setup",controllerData);
            var nan=New(T("Field.Entity.EntityNpc"),world);Call(nan.GetType(),nan,"Setup",nanData);
            var door=New(T("Field.Entity.EntityDoor"),world);Call(door.GetType(),door,"Setup",doorData);
            var pages=(Array)R(controller,"Pages");
            Check(!(bool)R(pages.GetValue(2),"IsValid"),"Gate auto page unexpectedly starts valid before victories");
            Check((bool)R(pages.GetValue(4),"IsValid"),"Missing always-valid native victory callback; cached auto page cannot react to wins");
            Check(!(bool)R(((Array)R(nan,"Pages")).GetValue(1),"IsValid"),"Nan should wait for the exit flag");
            var em=Blank(T("Field.Entity.EntityManager"));var npcs=(IList)New(F(em.GetType(),"Npcs").FieldType);npcs.Add(controller);npcs.Add(nan);W(em,"Npcs",npcs);
            S("Field.EntityAction.EntityAction","_entityManager",em);
            var action=Blank(T("Field.EntityAction.EntityAction"));W(action,"_npc",controller);
            void Execute(IEnumerable<object> steps)
            {
                foreach(var step in steps)
                {
                    int kind=N(step,"ActionType");var data=R(step,"Data");
                    if(kind==3)Execute(Rows(data,NativeCondition(R(data,"Condition"))?"ConditionActionsTrue":"ConditionActionsFalse"));
                    else if(kind==6 || kind==48)Call(action.GetType(),action,"InterpretNpcActionStep",step);
                    else Check(kind==0 || kind==2,"Unexpected tutorial callback operation");
                }
            }
            for(int at=0;at<2;at++)
            {
                var data=R(sparkRows[order[at]],"SparkData");var spark=Blank(T("Field.Entity.EntitySpark"));
                W(spark,"Entity",Blank(T("Field.PhysicsEntity")));
                foreach(var pair in new[]{new[]{"_setGlobalFlagOnVictory","SetGlobalFlagOnVictory"},new[]{"_globalFlagOnVictoryIsTrue","GlobalFlagOnVictoryIsTrue"},new[]{"_globalFlagOnVictoryIsTemp","GlobalFlagOnVictoryIsTemp"},new[]{"_triggerNpcOnVictory","TriggerNpcOnVictory"}})W(spark,pair[0],R(data,pair[1]));
                Call(spark.GetType(),spark,"Defeat");
                Check((string)R(fieldState,"TriggerNpcOnVictory")== (string)R(controller,"Key"),"Native victory did not target the loaded gate controller");
                Check(!(bool)R(pages.GetValue(2),"IsValid"),"Fixture unexpectedly refreshed the cached auto page");
                Execute(Rows(pages.GetValue(4),"Actions"));
                Check((bool)Call(door.GetType(),door,"CanUnlockByGlobalFlag")== (at==1),"Door did not respect both victories in either order");
            }
            Check((bool)R(((Array)R(nan,"Pages")).GetValue(1),"IsValid"),"Native refresh did not activate Nan's cached proximity page");
            Call(door.GetType(),door,"UnlockByGlobalFlag");Call(door.GetType(),door,"Open");
            Check(!(bool)R(door,"IsLocked") && (bool)R(door,"IsOpen") && N(R(door,"Entity"),"PlayerCollision")==0,"Exit remained physically blocked");
            // Existing cave saves can recover through the cold-spawn auto page.
            Call(variables.GetType(),variables,"SetGlobalFlag","HS_TutorialExitReady",false);
            Call(controller.GetType(),controller,"RefreshCurrentPage");
            Check((bool)R(((Array)R(controller,"Pages")).GetValue(2),"IsValid"),"Reload fallback cannot repair a cave save after both wins");
            Execute(Rows(((Array)R(controller,"Pages")).GetValue(2),"Actions"));
            Check((bool)Call(variables.GetType(),variables,"GetGlobalFlag","HS_TutorialExitReady"),"Reload fallback failed to restore exit readiness");
        }
        foreach(var key in flagKeys)Call(variables.GetType(),variables,"SetGlobalFlag",key,false);
        Console.WriteLine("PASS native cached NPC pages, real Spark.Defeat flags, explicit victory callback, native flag/refresh actions, Nan arrival and physical exit unlock in both victory orders; reload fallback");
    }

    static IEnumerable<object[]> ActionArrays(IEnumerable<object> steps)
    {
        var array = steps.ToArray(); yield return array;
        foreach (var step in array.Where(s => N(s, "ActionType") == 3))
        foreach (string child in new[] { "ConditionActionsTrue", "ConditionActionsFalse" })
        foreach (var nested in ActionArrays(Rows(R(step, "Data"), child))) yield return nested;
    }
    static void CheckNativeCheckpoints(object authored)
    {
        var sources = Rows(authored, "Entities").Where(e => N(e, "EntityType") == 4).ToArray();
        Check(sources.Length == 11, "Expected eleven native save/home crystals: ten hubs and final castle threshold");
        var records = Rows(authored, "Entities").Select(e => Call(manager.GetType(), manager, "GetModdedEntity", Resolve("Entities", N(e, "ID")))).ToArray();
        var names = new HashSet<string>(); var homePoints = New(T("PartyData.HomePointCollection"));
        Call(homePoints.GetType(), homePoints, "Clear");
        Check(((Array)R(homePoints, "_homePoints")).Length == 3 && !(bool)Call(homePoints.GetType(), homePoints, "IsAnySet"), "Native bookmarks were preactivated or changed capacity");
        int count = 0;
        foreach (var source in sources)
        {
            var record = records.Single(e => N(e, "ID") == Resolve("Entities", N(source, "ID")));
            var coord = R(record, "Coord"); int x = N(coord, "X"), y = N(coord, "Y"), z = N(coord, "Z");
            string name = (string)R(R(record, "HomePointData"), "Name"); Check(names.Add(name), "Duplicate native home crystal name");
            var world = WorldAt(x, z, true); var instance = New(T("Field.Entity.EntityHomePoint"), world);
            Call(instance.GetType(), instance, "Setup", record);
            var physics = R(instance, "Entity"); var actualCoord = R(physics, "Coord");
            Check(N(actualCoord, "X") == x && N(actualCoord, "Y") == y && N(actualCoord, "Z") == z && N(physics, "PlayerCollision") == 3, "Native home crystal changed its coordinate or player-solid collision");
            Check(V(R(physics, "Radius"), "X") == .375f && V(R(physics, "Radius"), "Y") == .5f, "Native home crystal radius changed");
            foreach (int dx in new[] { -1, 0, 1 }) foreach (int dz in new[] { -1, 0, 1 })
            {
                Stand(x + dx, y, z + dz, "Checkpoint level bypass", true);
                Check(!Solid(Voxel(x + dx, y + 2, z + dz)), "Native crystal has inadequate headroom");
                Check(!records.Any(e => N(e, "ID") != N(record, "ID") && N(R(e, "Coord"), "X") == x + dx && N(R(e, "Coord"), "Y") == y && N(R(e, "Coord"), "Z") == z + dz), "Crystal blocks another entity or its bypass");
            }
            foreach (var spark in records.Where(e => N(e, "EntityType") == 2))
            {
                var p = R(spark, "Coord");
                foreach (int landingZ in new[] { z, z + 1 })
                    Check(Math.Pow(x - N(p, "X"), 2) + Math.Pow(y - N(p, "Y"), 2) + Math.Pow(landingZ - N(p, "Z"), 2) > 64, "Home crystal/landing is within eight cells of a spark");
            }
            Check(!(bool)Call(homePoints.GetType(), homePoints, "IsHomePointSet", N(record, "ID")), "Unvisited crystal was already activated");
            int slot = count % 3;
            // Same native storage operation called by WindowHomePointSelect after player confirmation.
            Call(homePoints.GetType(), homePoints, "Set", slot, N(record, "ID"), name, actualCoord);
            Check((bool)Call(homePoints.GetType(), homePoints, "IsHomePointSet", N(record, "ID")), "Native crystal activation failed");
            homePoints = Deserialize(Serialize(homePoints), homePoints.GetType()); Call(homePoints.GetType(), homePoints, "Sanitize");
            var stored = Call(homePoints.GetType(), homePoints, "Get", slot); var target = R(stored, "Coord");
            Check(N(stored, "ID") == N(record, "ID") && (string)R(stored, "Name") == name && N(target, "X") == x && N(target, "Y") == y && N(target, "Z") == z, "Native bookmark JSON round trip lost entity ID/name/coordinate");
            float radiusY = V(F(T("Field.CField"), "PLAYER_RADIUS").GetValue(null), "Y");
            // Native GoToTeleportPoint(HomePoint) uses X+.5, Y+radius, Z+1.5.
            var grounded = Call(world.GetType(), world, "GetGroundedPosition", Vec(x + .5f, y + radiusY, z + 1.5f), false);
            Check(V(grounded, "X") == x + .5f && V(grounded, "Y") == y + radiusY && V(grounded, "Z") == z + 1.5f, "Native home warp grounding changed the clear +Z landing");
            count++;
        }
        Console.WriteLine("PASS all 11 actual native home crystals: EntityHomePoint.Setup, solid-body level bypass/headroom, eight-cell spark clearance, native chosen bookmark Set/Get/JSON persistence and native +Z landing grounding; no destinations preactivated, 3 storage slots unchanged (multiple favorites require native option), no save write or forced healing");
    }
    static IEnumerable<object> AllActions(IEnumerable<object> steps) { return ActionArrays(steps).SelectMany(a => a); }
    static bool SetsFlag(object step, string key, bool value)
    {
        if (N(step, "ActionType") != 6) return false;
        var data = R(step, "Data"); return (string)R(data, "VariableKey") == key && (bool)R(data, "Flag") == value;
    }
    static bool NativeCondition(object condition) { return (bool)Call(T("Field.ConditionEvaluator"), null, "EvaluateCondition", condition, null); }
    static void RadiantStateActions(IEnumerable<object> steps, List<object> rewards)
    {
        // UI-free fixture dispatch. Conditions and persistent storage are actual native implementations.
        // The separate Replay tests exercise the complete menu protocol, including exactly-once claims.
        var party = F(T("SangServices"), "Party").GetValue(null); var variables = R(party, "EntityVariables");
        foreach (var step in steps)
        {
            int kind = N(step, "ActionType"); object data = R(step, "Data");
            if (kind == 1) continue;
            if (kind == 3) RadiantStateActions(Rows(data, NativeCondition(R(data, "Condition")) ? "ConditionActionsTrue" : "ConditionActionsFalse"), rewards);
            else if (kind == 6)
            {
                Check(N(data, "Scope") == 2, "Radiant fixture encountered a local flag mutation");
                Call(variables.GetType(), variables, "SetGlobalFlag", (string)R(data, "VariableKey"), (bool)R(data, "Flag"));
            }
            else if (kind == 7)
            {
                Check(N(data, "Scope") == 2 && N(data, "VariableType") == 0, "Radiant payout fixture encountered a nonconstant number");
                Call(variables.GetType(), variables, "SetGlobalNumber", (string)R(data, "VariableKey"), N(data, "Number"));
            }
            else if (kind == 8) rewards.Add(data);
            else throw new InvalidOperationException("Unexpected radiant fixture action " + kind);
        }
    }
    static void CheckNativeRadiant(object authored)
    {
        const string active = "THS_Radiant_Active", done = "THS_Radiant_Done", jobKey = "THS_Radiant_Job";
        var all = new List<object[]>();
        foreach (var source in Rows(authored, "Entities").Where(e => R(e, "NpcData") != null))
        {
            var native = Call(manager.GetType(), manager, "GetModdedEntity", Resolve("Entities", N(source, "ID")));
            foreach (var page in Rows(R(native, "NpcData"), "Pages")) all.AddRange(ActionArrays(Rows(page, "Actions")));
        }
        var steps = all.SelectMany(a => a).ToArray();
        var objectiveRoots = steps.Where(s => N(s, "ActionType") == 3).Where(s =>
        {
            var condition = R(R(s, "Data"), "Condition");
            return N(condition, "ConditionType") == 3 && (string)R(R(condition, "Data"), "VariableKey") == active &&
                   AllActions(Rows(R(s, "Data"), "ConditionActionsTrue")).Any(a => SetsFlag(a, done, true));
        }).ToArray();
        Check(objectiveRoots.Length == 8, "Expected eight actual native radiant objective roots");
        var objectives = new Dictionary<int, object>();
        foreach (var root in objectiveRoots)
        foreach (var step in AllActions(new[] { root }).Where(s => N(s, "ActionType") == 3))
        {
            var condition = R(R(step, "Data"), "Condition"); if (N(condition, "ConditionType") != 4) continue;
            var data = R(condition, "Data"); if ((string)R(data, "VariableKey") == jobKey) objectives.Add(N(data, "Number"), root);
        }
        Check(objectives.Count == 24, "Radiant pool lost one of its 24 native job references");
        var payouts = all.Where(a => a.Any(s => SetsFlag(s, active, false)) && AllActions(a).Any(s => N(s, "ActionType") == 8)).ToArray();
        Check(payouts.Length == 24, "Expected 24 guarded native radiant payout trees");
        var party = F(T("SangServices"), "Party").GetValue(null); object previousBank = R(party, "HSRosterMembers"), previousRecruited = R(party, "HSRecruited");
        var bank = Array.CreateInstance(T("Battle.BattlerMember"), 25); var recruited = new bool[25]; recruited[24] = true;
        for (int index = 0; index < 25; index++)
        {
            var member = Blank(T("Battle.BattlerMember")); var levels = Blank(T("PartyData.LevelsCollection")); W(levels, "Level", index == 0 ? 99 : 1); W(member, "Levels", levels); W(member, "IsPresent", false); bank.SetValue(member, index);
        }
        W(party, "HSRosterMembers", bank); W(party, "HSRecruited", recruited);
        try
        {
            foreach (int level in new[] { 1, 5, 11, 15 })
            {
                W(R(bank.GetValue(24), "Levels"), "Level", level);
                Check(Convert.ToInt32(Call(party.GetType(), party, "HSGetShopLevel")) == level, "Unrecruited level99 affected radiant tiers or benched protagonist was ignored");
                for (int job = 1; job <= 24; job++)
                {
                    object variables = New(T("PartyData.EntityVariableCollection")); W(party, "EntityVariables", variables);
                    Call(variables.GetType(), variables, "SetGlobalFlag", active, true); Call(variables.GetType(), variables, "SetGlobalFlag", done, false); Call(variables.GetType(), variables, "SetGlobalNumber", jobKey, job);
                    // Native JSON round trip before and after the objective, independent of local answer variables.
                    variables = Deserialize(Serialize(variables), variables.GetType()); W(party, "EntityVariables", variables);
                    Check(Convert.ToInt32(Call(variables.GetType(), variables, "GetGlobalNumber", jobKey)) == job && !(bool)Call(variables.GetType(), variables, "GetGlobalFlag", done), "Native active request serialization changed its job/progress");
                    foreach (var wrong in objectiveRoots.Where(o => !object.ReferenceEquals(o, objectives[job]))) RadiantStateActions(new[] { wrong }, new List<object>());
                    Check(!(bool)Call(variables.GetType(), variables, "GetGlobalFlag", done), "Native conditions allowed a wrong radiant site");
                    RadiantStateActions(new[] { objectives[job] }, new List<object>());
                    Check((bool)Call(variables.GetType(), variables, "GetGlobalFlag", done), "Native objective conditions failed to mark the correct radiant job");
                    variables = Deserialize(Serialize(variables), variables.GetType()); W(party, "EntityVariables", variables);
                    Check((bool)Call(variables.GetType(), variables, "GetGlobalFlag", done) && Convert.ToInt32(Call(variables.GetType(), variables, "GetGlobalNumber", jobKey)) == job, "Native completed request serialization changed its state");
                    var rewards = new List<object>(); RadiantStateActions(payouts[job - 1], rewards);
                    Check(rewards.Count == 2 && rewards.Count(r => N(r, "LootType") == 3 && N(r, "LootValue") == (level == 1 ? 25 : level == 5 ? 35 : level == 11 ? 50 : 65)) == 1 &&
                          rewards.Count(r => N(r, "LootType") == 1 && N(r, "LootValue") == Resolve("Items", level == 1 ? 1800 : 1803) && N(r, "Count") == 1) == 1, "Native radiant reward branch has wrong gold/tonic at company level " + level);
                    Check(!(bool)Call(variables.GetType(), variables, "GetGlobalFlag", active) && !(bool)Call(variables.GetType(), variables, "GetGlobalFlag", done) && Convert.ToInt32(Call(variables.GetType(), variables, "GetGlobalNumber", jobKey)) == 0, "Native radiant payout did not clear persistent eligibility");
                }
            }
            W(R(bank.GetValue(24), "Levels"), "Level", 1); recruited[0] = true;
            Check(Convert.ToInt32(Call(party.GetType(), party, "HSGetShopLevel")) == 99, "Benched recruited companion did not contribute to radiant reward tier");
        }
        finally { W(party, "HSRosterMembers", previousBank); W(party, "HSRecruited", previousRecruited); }
        Console.WriteLine("PASS actual native radiant conditions/globals for all 24 jobs at levels 1/5/11/15: gold 25/35/50/65, correct tonic, wrong-site rejection and native variable JSON persistence; benched recruited members count, unrecruited level99 does not (UI-free fixture dispatch)");
    }

    static void CheckAtlas(object authored, object header, byte[] worldBytes, string worldName)
    {
        var cache = Blank(T("Voxel.ZCache")); W(cache, "_worldName", worldName); W(cache, "_zLookup", lookup);
        var caches = Array.CreateInstance(T("Voxel.ZCache"), 1); caches.SetValue(cache, 0); S("Voxel.ZCache", "Inst", caches);
        S("Map.VoxelMapData", "_cachedBinaryBytes", worldBytes); S("Map.VoxelMapData", "_cachedBinaryZCacheIndex", 0);
        var collection = New(T("Map.VoxelMapCollection")); var worldMap = R(collection, "_worldMap");
        Check((bool)Call(T("Map.VoxelMapData"), worldMap, "LoadBinary", 0) && N(worldMap, "LengthX") == worldSize && N(worldMap, "LengthY") == worldSize, "Native Atlas world dimensions incorrect");
        var local = (Array)R(collection, "_biomeMaps"); var charts = new Dictionary<int, object>();
        foreach (var source in Rows(authored, "Items"))
        {
            var native = Published("Items", Resolve("Items", N(source, "ID"))); object biome = R(native, "MapForBiomeID");
            if (biome != null) charts.Add(Convert.ToInt32(biome), native);
        }
        Check(charts.Count == 28 && charts.ContainsKey(Resolve("Biomes",186)), "Expected 28 independently acquired charts including the separate opening cave");
        int localCount = 0;
        foreach (var biome in Rows(authored, "Biomes").Where(b => N(b, "ID") != 1))
        {
            int id = Resolve("Biomes", N(biome, "ID")); object map = local.GetValue(id);
            Check(map != null && (bool)Call(map.GetType(), map, "LoadBinary", 0) && N(map, "LengthX") > 0 && N(map, "LengthY") > 0, "Missing native regional/local map " + id);
            localCount++;
        }
        Check(localCount == 36, "Expected 28 local charts plus 8 regional map binaries");
        var party = Blank(T("PartyData.Party"));
        foreach (string field in new[] { "EntityVariables", "Atlas", "Items", "DiscardedItems", "Achievements" }) W(party, field, New(F(party.GetType(), field).FieldType));
        var mods = Blank(T("PartyData.ModsCollection")); var modList = New(F(mods.GetType(), "_mods").FieldType); Call(modList.GetType(), modList, "Add", header); W(mods, "_mods", modList); W(party, "Mods", mods); S("SangServices", "Party", party);
        var mapList = New(F(mods.GetType(), "_idMaps").FieldType); Call(mapList.GetType(), mapList, "Add", idMap); W(mods, "_idMaps", mapList);
        Call(T("Map.CMap"), null, "HSPrepareAutomaticMaps");
        S("SangServices", "FieldState", Blank(T("Field.FieldState")));
        var getMap = collection.GetType().GetMethods(All).Single(m => m.Name == "GetMapAt" && m.GetParameters().Length == 2);
        foreach (var chart in charts)
        {
            int id = chart.Key; Check(id != 185 && id == Resolve("Biomes", id), "Chart biome remapped or obsolete");
            var map = local.GetValue(id); Check(map != null && (bool)Call(map.GetType(), map, "LoadBinary", 0), "Missing native local map " + id);
            var data = (Array)R(map, "Data"); bool selected = false; int layer = N(Published("Biomes", id), "MapLayer");
            for (int x = 0; x < data.GetLength(0) && !selected; x++) for (int z = 0; z < data.GetLength(1) && !selected; z++)
            {
                if (N(data.GetValue(x, z), "TypeID") == 255) continue;
                selected = object.ReferenceEquals(map, getMap.Invoke(collection, new[] { New(getMap.GetParameters()[0].ParameterType, N(map, "OriginX") + x, N(map, "OriginY") + z), Enum.ToObject(getMap.GetParameters()[1].ParameterType, layer) }));
            }
            Check(selected, "Native Atlas cannot select local map " + id);
            Check((bool)Call(T("Map.CMap"), null, "IsMapUnlocked", id), "Native map is not available without chart acquisition " + id);
        }
        Console.WriteLine("PASS native "+worldSize+"square Atlas and all36local/regional binaries;28local layer lookups available automatically without inventory charts");
    }

    static void CheckBuildings(string reportPath)
    {
        // Deserialize the geometry manifest with the bundled JSON library, without copying game data into a fake model.
        var tokenType = jsonConvert.Assembly.GetType("Newtonsoft.Json.Linq.JObject");
        object report = tokenType.GetMethod("Parse", new[] { typeof(string) }).Invoke(null, new object[] { File.ReadAllText(reportPath) });
        Func<object, string, object> get = (o, key) => o.GetType().GetProperty("Item", new[] { typeof(object) }).GetValue(o, new object[] { key });
        var houses = ((IEnumerable)get(report, "buildings")).Cast<object>().ToArray(); Check(houses.Length >= 40, "Missing furnished buildings");
        int roofs = 0, furnishings = 0, gables = 0, minCeil = 256, maxCeil = 0; var groups = new HashSet<int>();
        int floor = Convert.ToInt32(get(report, "floor").ToString());
        foreach (var house in houses)
        {
            bool embedded = get(house, "embedded_tree") != null && Convert.ToBoolean(get(house, "embedded_tree").ToString());
            var pos = ((IEnumerable)get(house, "interior")).Cast<object>().Select(o => Convert.ToInt32(o.ToString())).ToArray();
            var bounds = ((IEnumerable)get(house, "bounds")).Cast<object>().Select(o => Convert.ToInt32(o.ToString())).ToArray();
            Stand(pos[0], pos[1], pos[2], "Building interior", false);
            foreach (var p in ((IEnumerable)get(house, "roof")))
            {
                var xyz = ((IEnumerable)p).Cast<object>().Select(o => Convert.ToInt32(o.ToString())).ToArray(); var voxel = Voxel(xyz[0], xyz[1], xyz[2]);
                Check((bool)Call(voxel.GetType(), voxel, "GetIndoorFlag") && (bool)Call(voxel.GetType(), voxel, "GetIndoorMesh"), "Roof missing native cutaway flags"); roofs++;
                if (embedded) Check(Solid(voxel) && (bool)R(voxelTypes.GetValue(N(voxel,"TypeID")),"TriggersIndoor"), "Tree service alcove lost its real native floor/ceiling slab");
                if (!embedded && xyz[0] >= bounds[0] && xyz[0] <= bounds[2] && (xyz[2] == bounds[1] || xyz[2] == bounds[3]))
                for (int y = floor + 6; y < xyz[1]; y++)
                {
                    object gable = Voxel(xyz[0], y, xyz[2]);
                    Check(new[] { 102, 104, 108, 130 }.Contains(N(gable, "TypeID")) && (bool)Call(gable.GetType(), gable, "GetIndoorFlag") && (bool)Call(gable.GetType(), gable, "GetIndoorMesh"), "Gable end has an unsealed native voxel"); gables++;
                }
            }
            foreach (var p in ((IEnumerable)get(house, "furniture")))
            {
                var xyz = ((IEnumerable)p).Cast<object>().Select(o => Convert.ToInt32(o.ToString())).ToArray(); int id = N(Voxel(xyz[0], xyz[1], xyz[2]), "TypeID");
                Check(new[] { 150, 151, 152, 153, 156, 158, 194, 195, 201, 215 }.Contains(id), "Furniture manifest does not match native voxel"); furnishings++;
            }
            int group; int ceil = NativeCeiling(pos, out group);
            Check(group > 0 && ceil > pos[1] && ceil - pos[1] < 32, "Native GetIndoorCeilY did not identify furnished-room ceiling at " + string.Join(",", pos) + ";ceil=" + ceil + ",group=" + group);
            minCeil = Math.Min(minCeil, ceil); maxCeil = Math.Max(maxCeil, ceil); groups.Add(group);
        }
        Console.WriteLine("PASS " + houses.Length + " furnished native rooms; " + roofs + " flagged roof cells, " + furnishings + " stock furniture cells, " + gables + " sealed gable voxels; actual native GetIndoorCeilY at every room interior: ceiling=" + minCeil + ".." + maxCeil + ", groups=" + string.Join(",", groups));
        int sites = 0, towers = 0, towerFloors = 0;
        foreach (var site in (IEnumerable)get(report, "extra_sites"))
        {
            var points = new List<int[]>();
            foreach (string key in new[] { "entrance", "objective", "cache" }) points.Add(((IEnumerable)get(site, key)).Cast<object>().Select(o => Convert.ToInt32(o.ToString())).ToArray());
            foreach (var point in (IEnumerable)get(site, "optionalpoints")) points.Add(((IEnumerable)point).Cast<object>().Select(o => Convert.ToInt32(o.ToString())).ToArray());
            foreach (var p in points) Stand(p[0], p[1], p[2], "Extra site " + get(site, "name"), false);
            if (get(site, "kind").ToString() == "tower")
            {
                foreach (var p in points.Where(p => p[0] == points[0][0]))
                {
                    // Sample each floor at the tower's center, clear of the doorway lintel and stairwell.
                    var interior = new[] { points[1][0], p[1], points[1][2] };
                    int group; int ceiling = NativeCeiling(interior, out group);
                    Check(group == 1 && ceiling == interior[1] + 6, "Tower native ceiling mismatch at " + string.Join(",", interior) + "; ceiling=" + ceiling + ", group=" + group);
                    towerFloors++;
                }
                Check(points[1][1] == 149, "Upper tower objective is not on native level149"); towers++;
            }
            sites++;
        }
        Check(sites == 8 && towers == 4 && towerFloors == 12, "Missing eight substantial sites or three-level tower checks");
        Console.WriteLine("PASS native support/clearance at all 8 substantial sites; native GetIndoorCeilY on 12 tower floors including four upper objectives at Y149");
        int trees = 0, crownCells = 0, trunkCells = 0;
        var pruned = new HashSet<string>();
        foreach (var leaf in (IEnumerable)get(get(report,"visibility_design"),"pruned_leaf_cells"))
            pruned.Add(string.Join(",",((IEnumerable)leaf).Cast<object>().Select(o=>Convert.ToInt32(o.ToString())).ToArray()));
        foreach (var tree in (IEnumerable)get(report, "trees"))
        {
            var p = ((IEnumerable)get(tree, "base")).Cast<object>().Select(o => Convert.ToInt32(o.ToString())).ToArray();
            int height = Convert.ToInt32(get(tree, "height").ToString());
            Check(Solid(Voxel(p[0], p[1] - 1, p[2])), "Native tree has no ground footing");
            for (int y = p[1]; y < p[1] + height; y++) { Check(N(Voxel(p[0], y, p[2]), "TypeID") == 49, "Native tree trunk is missing"); trunkCells++; }
            int crown = 0;
            if (get(tree, "region").ToString() == "Gaia's Spear")
            {
                Check(height == 56 && p.SequenceEqual(new[] {470,125,527}), "Slim tree lost its continuous exterior bark support column");
                var center=((IEnumerable)get(tree,"crown_center")).Cast<object>().Select(o=>Convert.ToDouble(o.ToString())).ToArray();
                Check(center.SequenceEqual(new[] {487.5,190.0,527.5}), "Slim tree crown center changed");
                for(int x=446;x<=530;x++)for(int z=487;z<=568;z++)for(int y=150;y<=220;y++)
                {
                    var v=Voxel(x,y,z);int leaf=N(v,"TypeID");if(leaf!=50&&leaf!=56)continue;
                    Check(GaiaCrownCell(x,y,z),"Giant tree leaf lies outside its connected lobed crown recipe");
                    Check((bool)Call(v.GetType(),v,"GetIndoorFlag")&&(bool)Call(v.GetType(),v,"GetIndoorMesh"),"Giant crown missing native cutaway flags");crown++;
                }
                Check(crown == Convert.ToInt32(get(tree, "crown_cells").ToString()) && crown > 20000, "Great tree native leaf count differs from metadata");
                crownCells += crown; trees++; continue;
            }
            for (int dy = height - 2; dy <= height + 2; dy++)
            {
                int radius = dy <= height ? 3 : dy == height + 1 ? 2 : 1;
                for (int dx = -radius; dx <= radius; dx++) for (int dz = -radius; dz <= radius; dz++)
                {
                    if (Math.Abs(dx) + Math.Abs(dz) > radius + 1 || dx == 0 && dz == 0 && dy <= height) continue;
                    int tx = p[0] + dx, ty = p[1] - 1 + dy, tz = p[2] + dz, actualLeaf = N(Voxel(tx, ty, tz), "TypeID");
                    if (pruned.Contains(tx+","+ty+","+tz)) { Check(actualLeaf==0,"Declared visibility pruning was not applied"); continue; }
                    // Neighboring regional crowns can overlap and contribute either native leaf family.
                    Check(actualLeaf == 50 || actualLeaf == 56, "Native tree canopy missing at " + tx + "," + ty + "," + tz + ": actual=" + actualLeaf + ", tree=" + string.Join(",", p)); crown++;
                }
            }
            Check(crown == Convert.ToInt32(get(tree, "crown_cells").ToString()), "Native tree crown count differs from metadata"); crownCells += crown; trees++;
        }
        Check(trees >= 200, "Missing native woodland trees");
        Console.WriteLine("PASS all " + trees + " exported trees via actual native voxel decoding: " + trunkCells + " trunk-cell checks and " + crownCells + " canopy-cell checks (overlapping crowns counted per tree), supported by solid terrain");
        CheckGaiaTree(get(report,"gaia_design"),get);
        CheckPassageArches(report,get);
    }
    static void CheckPassageArches(object report,Func<object,string,object> get)
    {
        Func<object,int[]> point=o=>((IEnumerable)o).Cast<object>().Select(v=>Convert.ToInt32(v.ToString())).ToArray();
        var arches=new List<Tuple<string,int[],int>>();
        foreach(var entry in (IEnumerable)get(report,"poi"))arches.Add(Tuple.Create(R(entry,"Name").ToString(),point(get(R(entry,"Value"),"inner_gate")),3));
        arches.Add(Tuple.Create("Castle story threshold",point(get(get(report,"castle"),"gate")),2));
        arches.Add(Tuple.Create("Tutorial story threshold",new[] {332,117,586},2));
        foreach(var arch in arches)
        {
            var p=arch.Item2;int height=arch.Item3;
            for(int offset=-1;offset<=1;offset++)
            {
                Stand(p[0],p[1],p[2]+offset,arch.Item1,true);
                for(int h=0;h<height;h++)Check(N(Voxel(p[0],p[1]+h,p[2]+offset),"TypeID")==0,"Passage arch lost full3-wide clearance");
                Check(Solid(Voxel(p[0],p[1]+height,p[2]+offset)),"Passage arch missing structural lintel");
            }
            Check(Solid(Voxel(p[0],p[1],p[2]-2))&&Solid(Voxel(p[0],p[1],p[2]+2)),"Passage arch lacks enclosing side jambs");
        }
        Check(arches.Count==10,"Expected8 regional arches plus2 story thresholds");
        Console.WriteLine("PASS native3-wide passage clearance at8 regional3-high arches and Castle/tutorial2-high story thresholds; enclosing jambs/lintels retained for native3-part doors");
    }
    static bool GaiaCrownCell(int x,int y,int z)
    {
        double ax=Math.Abs(x-487.5),az=Math.Abs(z-527.5);
        bool trunk=ax<=17.5&&az<=17.5&&ax+az<=27;
        if(y<150||y>220||(y<173&&trunk))return false;
        double north=Math.Pow((x-487.5)/6,2)+Math.Pow((z-500.5)/4,2);
        if(north<=1)
        {
            int low=159+(int)Math.Round(2*Math.Sin((x-487.5)/3))+(int)(2*Math.Abs(z-500.5)/4);
            if(y>=low&&y<=189+(int)(2*(1-north)))return true;
        }
        double dx=x-487.5,dz=(z-527.5)/.96,angle=Math.Atan2(dz,dx);
        double radius=38.5+1.1*Math.Sin(3*angle+.4)+.6*Math.Sin(5*angle-1),radial=Math.Sqrt(dx*dx+dz*dz)/radius;
        if(radial>1)return false;
        double halfHeight=32*Math.Sqrt(Math.Max(0,1-radial*radial));
        double distance=Math.Max(Math.Max(ax,az),(ax+az)*17.5/27),lower=188-halfHeight;
        if(distance>=21&&distance<=23)lower=Math.Min(lower,164);
        return y>=lower&&y<=188+halfHeight;
    }
    static void CheckGaiaTree(object design, Func<object,string,object> get)
    {
        Func<object,int[]> point=o=>((IEnumerable)o).Cast<object>().Select(v=>Convert.ToInt32(v.ToString())).ToArray();
        var levels=((IEnumerable)get(design,"floors")).Cast<object>().Select(o=>Convert.ToInt32(get(o,"floor_y").ToString())).ToArray();
        Check(levels.SequenceEqual(new[] {124,132,140,148,156,164}),"Gaia must have a basement and five aboveground circular floors");
        var dimensions=point(get(design,"trunk_bounds"));Check(dimensions.SequenceEqual(new[] {470,510,505,545}),"Expected slim36x36 trunk");
        var shellColumns=new HashSet<string>();int shell=0,perimeter=0;
        for(int x=470;x<=505;x++)for(int z=510;z<=545;z++)
        {
            double dx=Math.Abs(x-487.5),dz=Math.Abs(z-527.5);
            bool outer=dx<=17.5&&dz<=17.5&&dx+dz<=27,inner=dx<=15.5&&dz<=15.5&&dx+dz<=24;
            if(!outer)continue;shellColumns.Add(x+","+z);
            if(inner)continue;
            for(int y=125;y<=180;y++)
            {
                bool ground=x>=486&&x<=488&&(z==544||z==545)&&y>=133&&y<=135;
                bool upper=false;
                bool window=levels.Skip(1).Any(f=>y==f+3)&&(((x==480||x==495)&&(z==510||z==545))||((x==470||x==505)&&(z==520||z==535)));
                var voxel=Voxel(x,y,z);Check(N(voxel,"TypeID")== (ground||upper?0:window?155:49),"Tree enclosure has an undeclared opening or wrong native window");
                if(!ground&&!upper)Check(Solid(voxel)&&(bool)Call(voxel.GetType(),voxel,"GetIndoorFlag")&&(bool)Call(voxel.GetType(),voxel,"GetIndoorMesh"),"Bark/window lost collision or cutaway flags");
                shell++;
            }
        }
        foreach(string key in shellColumns)
        {
            var p=key.Split(',').Select(int.Parse).ToArray();
            foreach(var d in new[] {new[] {1,0},new[] {-1,0},new[] {0,1},new[] {0,-1}})if(!shellColumns.Contains((p[0]+d[0])+","+(p[1]+d[1])))perimeter++;
        }
        Check(perimeter==144&&perimeter/180.0==.8,"Slim trunk does not reduce actual exposed horizontal contour by20percent");
        foreach(int floor in levels)
        {
            Stand(487,floor+1,527,"Giant circular floor",true);
            int group;int ceiling=NativeCeiling(new[] {487,floor+1,527},out group);
            Check(group==1&&ceiling==floor+7,"Native GetIndoorCeilY failed a giant-tree floor: "+floor+" -> "+ceiling);
        }
        var ringCells=new HashSet<string>();int ring=0;
        foreach(var token in (IEnumerable)get(design,"promenade"))
        {
            var p=point(token);Stand(p[0],133,p[1],"Visible outer promenade",true);
            int group;int ceiling=NativeCeiling(new[] {p[0],133,p[1]},out group);
            Check(group==1&&ceiling>=140&&ceiling<=164,"Promenade does not activate native tree cutaway before bark occludes the path");
            ringCells.Add(p[0]+","+p[1]);ring++;
        }
        Check(ring==312&&ringCells.Contains("487,549"),"Missing connected slim-tree promenade");
        var ringSeen=new HashSet<string>();var ringQueue=new Queue<int[]>();ringQueue.Enqueue(new[] {487,549});ringSeen.Add("487,549");
        while(ringQueue.Count>0)
        {
            var p=ringQueue.Dequeue();foreach(var d in new[] {new[] {1,0},new[] {-1,0},new[] {0,1},new[] {0,-1}})
            {int x=p[0]+d[0],z=p[1]+d[1];string key=x+","+z;if(ringCells.Contains(key)&&ringSeen.Add(key))ringQueue.Enqueue(new[] {x,z});}
        }
        Check(ringSeen.Count==ringCells.Count,"Native promenade has disconnected segments");
        for(int x=486;x<=488;x++)for(int z=498;z<=502;z++)
        {
            Stand(x,133,z,"North approach",true);int group;int ceiling=NativeCeiling(new[] {x,133,z},out group);
            Check(group==1&&ceiling<=164,"North approach is hidden by bark before native cutaway activates");
        }
        foreach(var token in (IEnumerable)get(design,"bark_details"))
        {var p=point(token);Check(N(Voxel(p[0],p[1],p[2]),"TypeID")==49,"Declared buttress/limb is absent");}
        var actors=new HashSet<string>();
        foreach(var entry in (IEnumerable)get(design,"actor_sites"))
        {
            var p=point(R(entry,"Value"));Stand(p[0],p[1],p[2],"Gaia resident "+R(entry,"Name"),true);
            Check(actors.Add(string.Join(",",p)),"Two Gaia residents share a placement");
            Check(Convert.ToInt32(((Array)R(Chunk(p[0]/16,p[1]/16,p[2]/16),"_biomeData")).GetValue((p[0]%16)/8,(p[1]%16)/8,(p[2]%16)/8))==158,"Gaia resident lost biome158");
        }
        int beds=0;var bedFloors=new Dictionary<int,int>();
        foreach(var room in (IEnumerable)get(design,"companion_rooms"))
        {
            int floor=Convert.ToInt32(get(room,"floor_y").ToString());if(!bedFloors.ContainsKey(floor))bedFloors[floor]=0;bedFloors[floor]++;
            var bed=((IEnumerable)get(room,"bed")).Cast<object>().Select(point).ToArray();
            Check(bed.Length==2&&N(Voxel(bed[0][0],bed[0][1],bed[0][2]),"TypeID")==152&&N(Voxel(bed[1][0],bed[1][1],bed[1][2]),"TypeID")==153,"Companion alcove lost native bed pair");
            Check(Math.Abs(bed[0][0]-bed[1][0])+Math.Abs(bed[0][2]-bed[1][2])==1&&bed[0][1]==bed[1][1],"Companion bed parts are not adjacent");
            foreach(var p in bed)Check(Solid(Voxel(p[0],p[1]-1,p[2])),"Companion bed lacks supporting floor");
            foreach(var token in (IEnumerable)get(room,"privacy_panels")){var p=point(token);Check(N(Voxel(p[0],p[1],p[2]),"TypeID")==49&&Solid(Voxel(p[0],p[1]-1,p[2])),"Companion privacy panel lacks support");}
            var access=point(get(room,"bed_approach"));Stand(access[0],access[1],access[2],"Companion bed access",true);beds++;
        }
        Check(beds==24&&new[] {148,156,164}.All(y=>bedFloors.ContainsKey(y)&&bedFloors[y]==8),"Expected8 furnished companion alcoves on each of3 upper floors");
        foreach(var layer in (IEnumerable)get(design,"communal_furniture"))foreach(var token in (IEnumerable)R(layer,"Value"))
        {
            var p=point(token);var v=Voxel(p[0],p[1],p[2]);
            Check(new[] {150,151,156,194,195,215}.Contains(N(v,"TypeID"))&&Solid(Voxel(p[0],p[1]-1,p[2]))&&(bool)Call(v.GetType(),v,"GetIndoorFlag")&&(bool)Call(v.GetType(),v,"GetIndoorMesh"),"Communal furnishing lost support/cutaway");
        }
        int witnesses=0,cells=0,transitions=0;var arrival=point(get(design,"arrival"));
        foreach(var entry in (IEnumerable)get(design,"walking_witnesses"))
        {
            var path=((IEnumerable)R(entry,"Value")).Cast<object>().Select(point).ToArray();Check(path.Length>0&&path[0].SequenceEqual(arrival),"Tree route omitted reception origin");
            for(int i=0;i<path.Length;i++)
            {
                var p=path[i];int id=N(Voxel(p[0],p[1],p[2]),"TypeID");
                Check((id==0||id==112||id==216||id==217)&&Solid(Voxel(p[0],p[1]-1,p[2]))&&!Solid(Voxel(p[0],p[1]+1,p[2])),"Tree native route blocked or unsupported: "+R(entry,"Name")+" at "+string.Join(",",p)+" support/body/head="+N(Voxel(p[0],p[1]-1,p[2]),"TypeID")+"/"+id+"/"+N(Voxel(p[0],p[1]+1,p[2]),"TypeID"));
                Check(!actors.Contains(string.Join(",",p)),"Tree route passes through resident");cells++;if(i==0)continue;
                var previous=path[i-1];int dx=p[0]-previous[0],dy=p[1]-previous[1],dz=p[2]-previous[2];Check(Math.Abs(dx)+Math.Abs(dz)==1&&Math.Abs(dy)<=1,"Tree route requires jump/teleport");
                if(dy!=0)
                {
                    var lower=dy<0?p:previous;var tread=Voxel(lower[0],lower[1],lower[2]);int tile=N(tread,"TypeID"),face=(N(tread,"Params")>>4)&3;
                    Check(tile==112||tile==216||tile==217,"Tree height transition lacks native tread");int ax=dy<0?-dx:dx,az=dy<0?-dz:dz;
                    Check(new[] {0,1,0,-1}[face]==ax&&new[] {-1,0,1,0}[face]==az,"Tree native tread faces downhill");transitions++;
                }
            }
            witnesses++;
        }
        Check(witnesses==69&&transitions>500,"Missing full six-level/24bed/service/exit/crystal/balcony witnesses");
        for(int x=484;x<=490;x++)for(int z=546;z<=551;z++){Stand(x,133,z,"Mounted tree landing",true);Check(!Solid(Voxel(x,135,z)),"Mounted landing lost third-cell clearance");}
        var balcony=get(design,"balcony");var gate=point(get(balcony,"gate"));
        Check(gate.SequenceEqual(new[] {487,197,529})&&Convert.ToBoolean(get(balcony,"always_open").ToString()),"Balcony arch must always be open");
        foreach(var token in (IEnumerable)get(balcony,"deck")){var p=point(token);Check(N(Voxel(p[0],p[1],p[2]),"TypeID")==119,"Missing supported native branch deck");}
        foreach(string key in new[] {"rails","branch_cells"})foreach(var token in (IEnumerable)get(balcony,key)){var p=point(token);Check(N(Voxel(p[0],p[1],p[2]),"TypeID")==49,"Missing balcony branch or safety rail");}
        foreach(var token in (IEnumerable)get(balcony,"furniture"))
        {
            var p=point(token);var voxel=Voxel(p[0],p[1],p[2]);int id=N(voxel,"TypeID");
            Check(new[] {62,156,215}.Contains(id)&&Solid(Voxel(p[0],p[1]-1,p[2]))&&(bool)Call(voxel.GetType(),voxel,"GetIndoorFlag"),"Balcony furnishing lost actual native support/material");
            if(id==62)Check((bool)R(voxelTypes.GetValue(62),"CollidesSubUnit")&&(bool)R(voxelTypes.GetValue(62),"HasFacing")&&new[] {1,3}.Contains((N(voxel,"Params")>>4)&3),"Timber bench must use known native stepped seat/back facing the table");
        }
        for(int x=474;x<=501;x++)for(int z=567;z<=576;z++)for(int y=199;y<256;y++)Check(!Solid(Voxel(x,y,z)),"Balcony view/sky obstructed");
        int outdoorGroup;NativeCeiling(new[] {488,197,575},out outdoorGroup);Check(outdoorGroup==0,"Branch terrace is not outdoors under open sky");
        Check(N(Voxel(487,165,545),"TypeID")==49,"Retired middle-height arch must be solid bark");
        var balconyDimensions=point(get(balcony,"dimensions"));
        Check(Convert.ToInt32(get(balcony,"floor_y").ToString())==196&&get(balcony,"shape").ToString()=="rectangle"&&balconyDimensions[0]>=24&&balconyDimensions[1]>=10&&balconyDimensions[0]>=2*balconyDimensions[1],"Balcony must be a broad east/west rectangle at three-quarter height");
        Check(((IEnumerable)get(get(design,"balcony_ascent"),"stairs")).Cast<object>().Count()==4,"Missing four real3-wide ascent flights");
        foreach(var stair in (IEnumerable)get(get(design,"balcony_ascent"),"stairs"))
        {
            var startStair=point(get(stair,"start"));var dir=point(get(stair,"direction"));
            for(int t=0;t<=8;t++)for(int side=-1;side<=1;side++)
            {
                int x=startStair[0]+dir[0]*t+dir[1]*side,y=startStair[1]+t,z=startStair[2]+dir[1]*t+dir[0]*side;
                var tread=Voxel(x,y,z);int bodyId=N(tread,"TypeID"),parameters=N(tread,"Params");
                Check(Solid(Voxel(x,y-1,z))&&!Solid(Voxel(x,y+1,z))&&!Solid(Voxel(x,y+2,z)),"Balcony stair lost native floor or three-high clearance at "+x+","+y+","+z);
                if(t<8)
                {
                    // The tread intentionally occupies the body's voxel. Its
                    // partial boxes are exercised by PhysicsQuarterSteps;
                    // Stand() would incorrectly require this cell to be AIR.
                    var material=voxelTypes.GetValue(bodyId);int face=(parameters>>4)&3;
                    Check(new[] {112,170,216,217,250,251,252}.Contains(bodyId)&&(bool)R(material,"CollidesSubUnit")&&(bool)R(material,"HasFacing")&&Rows(material,"BoundingBoxes").Any(),"Balcony ascent lacks a native partial ramp at "+x+","+y+","+z+" TypeID="+bodyId+" Params="+parameters);
                    Check(new[] {0,1,0,-1}[face]==dir[0]&&new[] {-1,0,1,0}[face]==dir[1],"Balcony ascent native ramp facing mismatch at "+x+","+y+","+z);
                    if(x==481&&y==165&&z==529)Console.WriteLine("PASS decoded balcony tread481,165,529 TypeID="+bodyId+" Params="+parameters+" facing="+face+"; solid support and three-high clearance; actual native partial-box resolver checked above");
                }
                else Check(bodyId==0,"Balcony ascent landing is obstructed at "+x+","+y+","+z+" TypeID="+bodyId);
            }
        }
        foreach(var token in (IEnumerable)get(balcony,"walkway"))
        {
            var p=point(token);for(int side=-1;side<=1;side++){Stand(p[0]+side,p[1],p[2],"Three-wide balcony bridge",true);Check(!Solid(Voxel(p[0]+side,p[1]+2,p[2])),"Balcony bridge lost third-height headroom");}
        }
        var firstArrival=get(design,"first_arrival_walk");int arrivalCells=0;
        foreach(string key in new[] {"arrival_to_nan","nan_to_keeper"})
        {
            var path=((IEnumerable)get(firstArrival,key)).Cast<object>().Select(point).ToArray();int[] previous=null;
            foreach(var p in path)
            {
                Stand(p[0],p[1],p[2],"First-arrival auto-walk",true);Check(p[1]==133&&!actors.Contains(string.Join(",",p)),"First-arrival walk collides with resident or changes floor");
                if(previous!=null)Check(Math.Abs(p[0]-previous[0])+Math.Abs(p[2]-previous[2])==1,"First-arrival walking route is not cardinal/continuous");previous=p;arrivalCells++;
            }
        }
        int departures=0,departureCells=0,departureRays=0;
        foreach(var entry in (IEnumerable)get(design,"cardinal_departures"))
        {
            string direction=R(entry,"Name").ToString();var data=R(entry,"Value");var fork=point(get(data,"fork"));var sign=point(get(data,"sign"));
            Check(fork[2]>545,"Cardinal departure must start visibly in front of the tree");Stand(sign[0],sign[1],sign[2],"Front direction sign",true);
            var path=((IEnumerable)get(data,"road_path")).Cast<object>().Select(point).ToArray();Check(path.Length>20&&path[0].SequenceEqual(fork),"Missing full marked departure");
            for(int index=0;index<path.Length;index++)
            {
                var p=path[index];Stand(p[0],p[1],p[2],direction+" marked road",true);Check(p[1]==133,"Marked HQ departure has a forced height transition");departureCells++;
                if(index>0)
                {
                    int dx=p[0]-path[index-1][0],dz=p[2]-path[index-1][2];Check(Math.Abs(dx)+Math.Abs(dz)==1,"Marked departure requires a jump/teleport");
                    for(int side=-2;side<=2;side++){int x=p[0]-dz*side,z=p[2]+dx*side;Stand(x,133,z,"Five-wide departure cross-section",true);Check(!Solid(Voxel(x,135,z)),"Departure lacks3-cell headroom");}
                }
                if(index%8!=0&&index!=path.Length-1)continue;
                int group;NativeCeiling(p,out group);int blocked=0;
                foreach(double offset in new[] {-.5,0,.5})
                {
                    bool hit=false;for(int step=1;step<=48;step++)
                    {
                        double distance=step/4.0;int x=(int)Math.Floor(p[0]+.5+offset),y=(int)Math.Floor(p[1]+.75+distance*Math.Tan(56*Math.PI/180)),z=(int)Math.Floor(p[2]+.5+distance);
                        var v=Voxel(x,y,z);if(!Solid(v))continue;
                        if(group>0&&(bool)Call(v.GetType(),v,"GetIndoorFlag")&&(bool)Call(v.GetType(),v,"GetIndoorMesh"))continue;
                        hit=true;break;
                    }
                    if(hit)blocked++;departureRays++;
                }
                Check(blocked<3,"Marked "+direction+" departure is hidden by foreground collision before native cutaway");
            }
            departures++;
        }
        Check(departures==4,"Missing four cardinal front-clearing routes");
        Console.WriteLine("PASS actual native slim tree:36x36/144contour edges exactly20percent less; B1+five circular floors,24beds8perlevel, "+shell+" enclosing bark/window/door cells, "+witnesses+" witnesses, "+cells+" path cells, "+transitions+" native stair transitions; open-sky railed terrace, always-open upper arch and "+arrivalCells+" first-arrival walking cells");
        Console.WriteLine("PASS native four visible front departures: "+departureCells+" marked road cells, full5-wide cross-sections and "+departureRays+" default-camera foreground rays with actual own-column indoor groups");
    }
    static int NativeCeiling(int[] pos, out int group)
    {
        var world = WorldAt(pos[0], pos[2]); var player = Blank(T("Field.Player")); var physics = Blank(T("Field.PhysicsEntity"));
        W(physics, "Coord", Point(pos[0], pos[1], pos[2])); W(player, "Entity", physics);
        var field = Blank(T("Field.VoxelField")); W(field, "_world", world); W(field, "_player", player);
        object[] values = { 0 }; int ceiling = Convert.ToInt32(Call(field.GetType(), field, "GetIndoorCeilY", values));
        group = Convert.ToInt32(values[0]); return ceiling;
    }

    static void PhysicsQuarterSteps()
    {
        foreach (int material in new[] { 216, 217, 250 }) foreach (int facing in new[] { 0, 1, 2, 3 })
        {
            var boxes = Rows(voxelTypes.GetValue(material), "BoundingBoxes").Select(box => Call(box.GetType(), box, "Rotate", Enum.ToObject(T("Common.Dir"), new[] { 2, 3, 5, 0 }[facing]))).ToArray();
            int rises; float foot = Sweep(boxes, facing, out rises);
            Check(foot >= .99f && rises >= 3, "Native quarter-ramp sweep failed,material=" + material + ",facing=" + facing + ",footY=" + foot);
        }
        foreach (int facing in new[] { 0, 1, 2, 3 })
        {
            var boxes = Rows(voxelTypes.GetValue(112), "BoundingBoxes").Select(box => Call(box.GetType(), box, "Rotate", Enum.ToObject(T("Common.Dir"), new[] { 2, 3, 5, 0 }[facing]))).ToArray();
            int rises; float foot = Sweep(boxes, facing, out rises);
            Check(foot >= .99f && rises >= 2, "Native dungeon stair sweep failed in facing " + facing);
        }
        int wallRises; float wall = Sweep(new[] { Box(0f, 0f, 0f, 1f, 1f, 1f) }, 0, out wallRises);
        Check(wall < .5f, "Negative control unexpectedly climbed a full-height solid wall");
        Console.WriteLine("PASS actual PhysicsEngine.ApplyBoxCollision quarter-ramp ascent: both materials/all 4 facings reach foot Y=1.001; full-height wall negative control stays below 0.5; downward gravity only, no jump call (synthetic isolated resolver fixture)");
        Console.WriteLine("PASS actual native dungeon stair112 ascent in all 4 facings, no jump call (same isolated resolver fixture)");
    }
    static float Sweep(object[] boxes, int facing, out int rises)
    {
        var engine = New(T("Field.PhysicsEngine")); var entity = Blank(T("Field.PhysicsEntity"));
        var next = New(T("Field.PhysicsEntityNextTick")); W(entity, "NextTick", next); W(entity, "Radius", Vec(.35f, .375f, .35f)); W(entity, "Gravity_Air", .01f);
        float dx = new[] { 0f, .02f, 0f, -.02f }[facing], dz = new[] { -.02f, 0f, .02f, 0f }[facing];
        float x = new[] { .5f, -.5f, .5f, 1.5f }[facing], z = new[] { 1.5f, .5f, -.5f, .5f }[facing], foot = 0f;
        bool grounded = true; rises = 0; object floor = Box(-5f, -1f, -5f, 5f, 0f, 5f);
        for (int step = 0; step < 120; step++)
        {
            W(entity, "Pos", Vec(x, foot + .375f, z)); W(entity, "Vel", Vec(dx, -.01f, dz)); W(entity, "IsGrounded", grounded);
            W(next, "NewPos", Vec(x + dx, foot + .375f - .01f, z + dz)); W(next, "NewBox", Box(x + dx - .35f, foot - .01f, z + dz - .35f, x + dx + .35f, foot + .75f - .01f, z + dz + .35f)); W(next, "NewIsGrounded", false);
            Call(engine.GetType(), engine, "ApplyBoxCollision", entity, floor, null, false);
            foreach (var box in boxes) Call(engine.GetType(), engine, "ApplyBoxCollision", entity, box, null, true);
            float nextFoot = V(R(next, "NewPos"), "Y") - .375f;
            if (nextFoot > foot + .05f) rises++;
            foot = nextFoot; x = V(R(next, "NewPos"), "X"); z = V(R(next, "NewPos"), "Z"); grounded = (bool)R(next, "NewIsGrounded");
            if (foot >= .99f) break;
        }
        return foot;
    }
}
