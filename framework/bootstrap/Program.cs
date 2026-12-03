using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Web.Script.Serialization;
using Mono.Cecil;
using Mono.Cecil.Cil;

namespace ExtendedFramework.Bootstrap
{
    internal static class Program
    {
        private static int Main(string[] args)
        {
            try
            {
                if (args.Length != 3)
                    throw new ArgumentException("Usage: ExtendedFramework.Bootstrap.exe <input exe> <output exe> <runtime DLL>");
                string input = Path.GetFullPath(args[0]);
                string output = Path.GetFullPath(args[1]);
                string runtimePath = Path.GetFullPath(args[2]);
                if (input.Equals(output, StringComparison.OrdinalIgnoreCase) ||
                    runtimePath.Equals(output, StringComparison.OrdinalIgnoreCase))
                    throw new InvalidOperationException("Bootstrap output must be distinct from its inputs.");
                byte[] original = File.ReadAllBytes(input);
                string inputHash = Hash(original);
                byte[] patched;
                var changed = new List<string>();
                bool sangHooks;
                using (var resolver = new DefaultAssemblyResolver())
                {
                    resolver.AddSearchDirectory(Path.GetDirectoryName(input));
                    resolver.AddSearchDirectory(Path.GetDirectoryName(runtimePath));
                    var read = new ReaderParameters { AssemblyResolver = resolver, InMemory = true, ReadSymbols = false };
                    using (var inputStream = new MemoryStream(original, false))
                    using (var game = AssemblyDefinition.ReadAssembly(inputStream, read))
                    using (var runtime = AssemblyDefinition.ReadAssembly(runtimePath, read))
                    {
                        var module = game.MainModule;
                        if (module.AssemblyReferences.Any(a => a.Name == "ExtendedFramework.Runtime"))
                            throw new InvalidOperationException("Input already contains the Extended Framework bootstrap.");
                        MethodDefinition entry = module.EntryPoint;
                        if (entry == null || !entry.HasBody)
                            throw new InvalidDataException("Input has no managed entrypoint.");
                        TypeDefinition host = runtime.MainModule.Types.SingleOrDefault(t => t.FullName == "ExtendedFramework.Runtime.RuntimeHost");
                        if (runtime.Name.Name != "ExtendedFramework.Runtime" || host == null)
                            throw new InvalidDataException("The supplied runtime has no Extended Framework host.");
                        var initialize = Import(module, host, "Initialize");
                        var gameReady = Import(module, host, "GameReady");
                        var frame = Import(module, host, "Frame");
                        Prepend(entry, initialize);
                        changed.Add(entry.FullName);
                        TypeDefinition gameMain = module.Types.SingleOrDefault(t => t.FullName == "Sang.GameMain");
                        sangHooks = gameMain != null;
                        if (sangHooks)
                        {
                            var loads = gameMain.Methods.Where(m => m.Name == "LoadContent" && m.HasBody).ToArray();
                            var updates = gameMain.Methods.Where(m => m.Name == "Update" && m.HasBody).ToArray();
                            if (loads.Length != 1 || updates.Length != 1 || loads[0].ReturnType.MetadataType != MetadataType.Void)
                                throw new InvalidDataException("Sang.GameMain must have exactly one LoadContent and Update body.");
                            AtReturns(loads[0], gameReady);
                            Prepend(updates[0], frame);
                            var bridge = runtime.MainModule.GetType("ExtendedFramework.Runtime.NativeMenuBridge");
                            PrependThis(updates[0], BridgeMethod(module, bridge, "AttachGame"));
                            changed.Add(loads[0].FullName);
                            changed.Add(updates[0].FullName);
                        }
                        ApplyStatus(module, host, changed);
                        ApplyNativeMenu(module, runtime.MainModule.GetType("ExtendedFramework.Runtime.NativeMenuBridge"), changed);
                        using (var stream = new MemoryStream())
                        {
                            game.Write(stream, new WriterParameters { WriteSymbols = false, DeterministicMvid = true, Timestamp = 0 });
                            patched = stream.ToArray();
                        }
                    }
                }
                if (Hash(File.ReadAllBytes(input)) != inputHash)
                    throw new IOException("Input changed during bootstrap generation.");
                Directory.CreateDirectory(Path.GetDirectoryName(output));
                string temporary = output + ".bootstrap-" + Guid.NewGuid().ToString("N");
                try
                {
                    File.WriteAllBytes(temporary, patched);
                    if (File.Exists(output)) File.Replace(temporary, output, null);
                    else File.Move(temporary, output);
                }
                finally { if (File.Exists(temporary)) File.Delete(temporary); }
                Console.WriteLine(new JavaScriptSerializer().Serialize(new {
                    input = input, output = output, inputSha256 = inputHash, outputSha256 = Hash(patched),
                    changedMethods = changed, sangHooks = sangHooks
                }));
                return 0;
            }
            catch (Exception error)
            {
                Console.Error.WriteLine("Extended Framework bootstrap failed: " + error);
                return 1;
            }
        }

        private static MethodReference Import(ModuleDefinition module, TypeDefinition host, string name)
        {
            var method = host.Methods.SingleOrDefault(m => m.Name == name && m.IsPublic && m.IsStatic &&
                m.Parameters.Count == 0 && m.ReturnType.MetadataType == MetadataType.Void);
            if (method == null) throw new InvalidDataException("Runtime method is missing: " + name);
            return module.ImportReference(method);
        }

        private static void Prepend(MethodDefinition method, MethodReference callback)
        {
            ExpandBranches(method);
            var il = method.Body.GetILProcessor();
            il.InsertBefore(method.Body.Instructions[0], il.Create(OpCodes.Call, callback));
        }

        private static void AtReturns(MethodDefinition method, MethodReference callback)
        {
            ExpandBranches(method);
            var returns = method.Body.Instructions.Where(i => i.OpCode == OpCodes.Ret).ToArray();
            if (returns.Length == 0) throw new InvalidDataException("LoadContent has no normal return.");
            var il = method.Body.GetILProcessor();
            foreach (var instruction in returns)
            {
                // Replace the original target so existing branches to ret invoke the callback too.
                instruction.OpCode = OpCodes.Call;
                instruction.Operand = callback;
                il.InsertAfter(instruction, il.Create(OpCodes.Ret));
            }
        }

        private static void ExpandBranches(MethodDefinition method)
        {
            foreach (var instruction in method.Body.Instructions)
            {
                switch (instruction.OpCode.Code)
                {
                    case Code.Br_S: instruction.OpCode = OpCodes.Br; break;
                    case Code.Brfalse_S: instruction.OpCode = OpCodes.Brfalse; break;
                    case Code.Brtrue_S: instruction.OpCode = OpCodes.Brtrue; break;
                    case Code.Beq_S: instruction.OpCode = OpCodes.Beq; break;
                    case Code.Bge_S: instruction.OpCode = OpCodes.Bge; break;
                    case Code.Bgt_S: instruction.OpCode = OpCodes.Bgt; break;
                    case Code.Ble_S: instruction.OpCode = OpCodes.Ble; break;
                    case Code.Blt_S: instruction.OpCode = OpCodes.Blt; break;
                    case Code.Bne_Un_S: instruction.OpCode = OpCodes.Bne_Un; break;
                    case Code.Bge_Un_S: instruction.OpCode = OpCodes.Bge_Un; break;
                    case Code.Bgt_Un_S: instruction.OpCode = OpCodes.Bgt_Un; break;
                    case Code.Ble_Un_S: instruction.OpCode = OpCodes.Ble_Un; break;
                    case Code.Blt_Un_S: instruction.OpCode = OpCodes.Blt_Un; break;
                    case Code.Leave_S: instruction.OpCode = OpCodes.Leave; break;
                }
            }
        }

        private static MethodReference BridgeMethod(ModuleDefinition module, TypeDefinition bridge, string name)
        {
            if (bridge == null) throw new InvalidDataException("The supplied runtime has no native menu bridge.");
            return module.ImportReference(bridge.Methods.Single(m => m.IsPublic && m.IsStatic && m.Name == name));
        }

        private static void PrependThis(MethodDefinition method, MethodReference callback)
        {
            if (!method.HasThis) throw new InvalidDataException("Native game Update must be an instance method.");
            ExpandBranches(method);
            var il = method.Body.GetILProcessor();
            var first = method.Body.Instructions[0];
            il.InsertBefore(first, il.Create(OpCodes.Ldarg_0));
            il.InsertBefore(first, il.Create(OpCodes.Call, callback));
        }

        private static void ApplyNativeMenu(ModuleDefinition module, TypeDefinition bridge, List<string> changed)
        {
            var manager = module.GetType("Sang.SangData.ModManager");
            var window = module.GetType("Sang.Window.Title.WindowModSelect");
            if (manager == null && window == null) return;
            if (manager == null || window == null) throw new InvalidDataException("Incomplete native Mods menu API.");
            var headers = manager.Methods.Single(m => m.Name == "LoadAllHeaders" && m.Parameters.Count == 0 && m.HasBody);
            var refreshes = window.Methods.Where(m => (m.Name == "RefreshContent" || m.Name == "RefreshContents") && m.HasBody).ToArray();
            var apply = window.Methods.Single(m => m.Name == "AsyncApplyMods" && m.Parameters.Count == 0 && m.HasBody);
            if (refreshes.Length == 0 || apply.ReturnType.MetadataType != MetadataType.Void)
                throw new InvalidDataException("Native Mods menu methods do not match the supported contract.");
            CallbackAtReturns(headers, BridgeMethod(module, bridge, "AppendHeaders"), true);
            changed.Add(headers.FullName);
            foreach (var refresh in refreshes)
            {
                if (refresh.ReturnType.MetadataType != MetadataType.Void || !refresh.HasThis)
                    throw new InvalidDataException("Native Mods refresh must be a void instance method.");
                CallbackAtReturns(refresh, BridgeMethod(module, bridge, "ApplySelection"), false);
                changed.Add(refresh.FullName);
            }
            var selectedCalls = apply.Body.Instructions.Where(i => i.Operand is MethodReference &&
                ((MethodReference)i.Operand).DeclaringType.FullName == window.FullName &&
                ((MethodReference)i.Operand).Name == "RefreshSelectedMods").ToArray();
            if (selectedCalls.Length != 2) throw new InvalidDataException("Native Mods apply selection layout is unsupported.");
            foreach (var call in selectedCalls)
            {
                call.OpCode = OpCodes.Call;
                call.Operand = BridgeMethod(module, bridge, "RefreshSelectedMods");
            }
            ExpandBranches(apply);
            var il = apply.Body.GetILProcessor();
            var first = apply.Body.Instructions[0];
            il.InsertBefore(first, il.Create(OpCodes.Ldarg_0));
            il.InsertBefore(first, il.Create(OpCodes.Call, BridgeMethod(module, bridge, "TrySwitch")));
            il.InsertBefore(first, il.Create(OpCodes.Brfalse, first));
            il.InsertBefore(first, il.Create(OpCodes.Ret));
            changed.Add(apply.FullName);
            var loadWindow = module.GetType("Sang.Window.Title.WindowLoad");
            if (loadWindow != null)
            {
                var load = loadWindow.Methods.Single(m => m.Name == "AsyncLoad" && m.Parameters.Count == 0 && m.HasBody);
                PrependThis(load, BridgeMethod(module, bridge, "ValidateSaveLoad"));
                changed.Add(load.FullName);
            }
        }

        private static void CallbackAtReturns(MethodDefinition method, MethodReference callback, bool retainReturnValue)
        {
            ExpandBranches(method);
            var il = method.Body.GetILProcessor();
            foreach (var instruction in method.Body.Instructions.Where(i => i.OpCode == OpCodes.Ret).ToArray())
            {
                // Preserve native branch targets and the returned List<T> already on the stack.
                instruction.OpCode = retainReturnValue ? OpCodes.Dup : OpCodes.Ldarg_0;
                instruction.Operand = null;
                var call = il.Create(OpCodes.Call, callback);
                il.InsertAfter(instruction, call);
                il.InsertAfter(call, il.Create(OpCodes.Ret));
            }
        }

        private static void ApplyStatus(ModuleDefinition module, TypeDefinition host, List<string> changed)
        {
            var footerType = module.GetType("Sang.Window.Title.WindowTitleFooter");
            if (footerType == null) return;
            var footer = footerType.Methods.SingleOrDefault(m => m.Name == "Draw" && m.Parameters.Count == 0 && m.HasBody);
            if (footer == null) throw new InvalidDataException("Native title footer Draw method is unavailable.");
            var status = host.Methods.SingleOrDefault(m => m.Name == "StatusText" && m.IsPublic && m.IsStatic &&
                m.Parameters.Count == 0 && m.ReturnType.MetadataType == MetadataType.String);
            if (status == null) throw new InvalidDataException("Runtime StatusText method is unavailable.");
            var statusCall = module.ImportReference(status);
            ExpandBranches(footer);
            var existing = footer.Body.Instructions.Where(i => i.OpCode == OpCodes.Ldstr &&
                (i.Operand as string == "Extension activated!" || i.Operand as string == "Extended Framework active!")).ToArray();
            if (existing.Length > 0)
            {
                if (existing.Length != 1) throw new InvalidDataException("Native title contains duplicate activation badges.");
                existing[0].OpCode = OpCodes.Call;
                existing[0].Operand = statusCall;
            }
            else
            {
                // Keep the game's own font, fade, safe anchors and drawing setup.
                var version = footer.Body.Instructions.SingleOrDefault(i => i.Operand is MethodReference &&
                    ((MethodReference)i.Operand).Name == "get_VersionString");
                if (version == null || version.Previous == null)
                    throw new InvalidDataException("Native title version drawing block is unavailable.");
                var draw = footer.Body.Instructions.SkipWhile(i => i != version).FirstOrDefault(i =>
                    i.Operand is MethodReference && ((MethodReference)i.Operand).DeclaringType.FullName == "Sang.Gfx.Fonts" &&
                    ((MethodReference)i.Operand).Name == "Draw");
                if (draw == null || draw.Next == null)
                    throw new InvalidDataException("Native title font drawing block is unavailable.");
                var anchorType = module.GetType("Sang.Window.CAnchor");
                var windowType = module.GetType("Sang.Window.CWindow");
                var right = anchorType == null ? null : anchorType.Fields.SingleOrDefault(f => f.Name == "TopRight");
                var yellow = windowType == null ? null : windowType.Fields.SingleOrDefault(f => f.Name == "COLOR_GUI_YELLOW");
                if (right == null || yellow == null)
                    throw new InvalidDataException("Native title safe anchor or yellow color is unavailable.");
                var block = new List<Instruction>();
                for (var instruction = version.Previous; instruction != draw.Next; instruction = instruction.Next)
                {
                    if (instruction.OpCode.FlowControl == FlowControl.Branch || instruction.OpCode.FlowControl == FlowControl.Cond_Branch ||
                        instruction.OpCode.FlowControl == FlowControl.Return || instruction.OpCode.FlowControl == FlowControl.Throw)
                        throw new InvalidDataException("Native version drawing block has unsupported control flow.");
                    block.Add(instruction);
                }
                var target = draw.Next;
                var il = footer.Body.GetILProcessor();
                foreach (var original in block)
                {
                    var copy = Instruction.Create(OpCodes.Nop);
                    copy.OpCode = original.OpCode; copy.Operand = original.Operand;
                    if (original == version) { copy.OpCode = OpCodes.Call; copy.Operand = statusCall; }
                    var field = original.Operand as FieldReference;
                    if (field != null && field.FullName.Contains("CAnchor::BotLeft")) copy.Operand = right;
                    if (field != null && field.FullName.Contains("CWindow::COLOR_GUI_GRAY")) copy.Operand = yellow;
                    if ((original.OpCode == OpCodes.Ldc_I4_S && (sbyte)original.Operand == 42) ||
                        (original.OpCode == OpCodes.Ldc_I4 && (int)original.Operand == 42))
                    { copy.OpCode = OpCodes.Ldc_I4_0; copy.Operand = null; }
                    if (original == draw.Previous) { copy.OpCode = OpCodes.Ldc_I4_2; copy.Operand = null; }
                    il.InsertBefore(target, copy);
                }
                footer.Body.MaxStackSize = Math.Max(footer.Body.MaxStackSize, 8);
            }
            changed.Add(footer.FullName);
        }

        private static string Hash(byte[] bytes)
        {
            using (var sha = SHA256.Create())
                return BitConverter.ToString(sha.ComputeHash(bytes)).Replace("-", "").ToLowerInvariant();
        }
    }
}
