using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Mono.Cecil;
using Mono.Cecil.Cil;

// Patch: Airi2.UI.EncyclopediaArticle::Show
//   before: image.sprite = sprite2;   (sprite2 can be null)
//   after : image.sprite = sprite2;  image.enabled = (sprite2 != null);
//
// Root cause of the stale portrait (friend tab / monsters whose nmob_ sprite is missing):
// Show() starts with Resources.UnloadAsset(image.sprite), which destroys the previously
// displayed Sprite. Image.set_sprite(null) then early-returns, because Unity's == treats the
// destroyed object and null as equal. No rebuild happens, so the CanvasRenderer keeps drawing
// the old portrait forever. Disabling the Graphic when there is no sprite forces a cull and
// clears the stale image; assigning a valid sprite re-enables it.
namespace Gh2Il.S3
{
static class Program
{
    internal static int Run(string[] args)
    {
        string src = args.Length > 0 ? args[0] : "";
        string dst = args.Length > 1 ? args[1] : src + ".patched";
        string managedDir = args.Length > 2 ? args[2] : Path.GetDirectoryName(src);
        Console.OutputEncoding = System.Text.Encoding.UTF8;

        var resolver = new DefaultAssemblyResolver();
        resolver.AddSearchDirectory(managedDir);
        var rp = new ReaderParameters { ReadSymbols = false, InMemory = true, AssemblyResolver = resolver };
        AssemblyDefinition asm;
        try { asm = AssemblyDefinition.ReadAssembly(src, rp); }
        catch (Exception e) { Console.Error.WriteLine("READ FAILED: " + e); return 2; }

        var mod = asm.MainModule;
        Console.WriteLine("assembly : " + asm.FullName);
        Console.WriteLine("source   : " + src);
        if (asm.Name.HasPublicKey) { Console.Error.WriteLine("FATAL: strong-named"); return 3; }

        // idempotency: our own diagnostic string marks a body that already carries the guard. A
        // second pass would append a second one (valid IL, but it doubles the log spam).
        var seen = mod.GetType("Airi2.UI.EncyclopediaArticle")?.Methods
            .FirstOrDefault(m => m.Name == "Show" && m.Parameters.Count == 1 && m.HasBody);
        if (seen != null && seen.Body.Instructions.Any(i =>
                i.OpCode == OpCodes.Ldstr && (i.Operand as string) == "[EncyShow] key="))
        {
            Console.WriteLine("already patched -- writing unchanged copy");
            if (File.Exists(dst)) File.Delete(dst);
            asm.Write(dst);
            asm.Dispose();
            return 0;
        }

        try
        {
            var article = mod.GetType("Airi2.UI.EncyclopediaArticle");
            if (article == null) throw new Exception("EncyclopediaArticle not found");
            var show = article.Methods.FirstOrDefault(m => m.Name == "Show" && m.Parameters.Count == 1 && m.HasBody);
            if (show == null) throw new Exception("Show(StatusData) not found");
            Console.WriteLine("method   : " + show.FullName + "  (" + show.Body.Instructions.Count + " instr)");

            // --- locate instructions / references already used by Show ---
            Instruction setSpriteIns = null;
            MethodReference setSprite = null, getSprite = null, debugLog = null, concat2 = null, intToString = null;
            FieldReference nameKeyField = null, indexField = null, imageField = null;

            foreach (var ins in show.Body.Instructions)
            {
                if (ins.Operand is MethodReference mr)
                {
                    if (mr.Name == "set_sprite" && mr.DeclaringType.FullName == "UnityEngine.UI.Image")
                    { setSpriteIns = ins; setSprite = mr; }
                    if (mr.Name == "get_sprite" && mr.DeclaringType.FullName == "UnityEngine.UI.Image")
                        getSprite = mr;
                    if (mr.Name == "Log" && mr.DeclaringType.FullName == "UnityEngine.Debug" && mr.Parameters.Count == 1)
                        debugLog = mr;
                    if (mr.Name == "Concat" && mr.DeclaringType.FullName == "System.String" && mr.Parameters.Count == 2
                        && mr.Parameters.All(p => p.ParameterType.FullName == "System.String"))
                        concat2 = mr;
                    if (mr.Name == "ToString" && mr.DeclaringType.FullName == "System.Int32" && mr.Parameters.Count == 0)
                        intToString = mr;
                }
                if (ins.Operand is FieldReference fr)
                {
                    if (fr.Name == "nameKey" && fr.DeclaringType.FullName == "Airi2.Area.CharacterSystem.StatusData")
                        nameKeyField = fr;
                    if (fr.Name == "indexNumber")
                        indexField = fr;
                    if (fr.Name == "image" && fr.DeclaringType.FullName == "Airi2.UI.EncyclopediaArticle")
                        imageField = fr;
                }
            }
            if (setSpriteIns == null) throw new Exception("callvirt Image::set_sprite not found");
            if (getSprite == null) throw new Exception("Image::get_sprite not found");
            if (debugLog == null) throw new Exception("Debug::Log(object) not found");
            if (concat2 == null) throw new Exception("String::Concat(string,string) not found");
            if (intToString == null) throw new Exception("Int32::ToString() not found");
            if (nameKeyField == null) throw new Exception("StatusData::nameKey not found");
            if (indexField == null) throw new Exception("display class indexNumber not found");
            if (imageField == null) throw new Exception("EncyclopediaArticle::image not found");

            if (show.Body.Variables.Count < 5) throw new Exception("unexpected locals count");
            var numVar = show.Body.Variables[1];
            var spriteVar = show.Body.Variables[4];
            if (numVar.VariableType.FullName != "System.Int32") throw new Exception("V_1 is not int: " + numVar.VariableType);
            if (spriteVar.VariableType.FullName != "UnityEngine.Sprite") throw new Exception("V_4 is not Sprite: " + spriteVar.VariableType);

            // --- resolve Behaviour::set_enabled(bool) ---
            MethodReference setEnabled = null;
            foreach (var t in mod.GetTypes())
            {
                if (!t.HasMethods) continue;
                foreach (var md in t.Methods)
                {
                    if (!md.HasBody) continue;
                    foreach (var ins in md.Body.Instructions)
                    {
                        if (ins.Operand is MethodReference mr2
                            && mr2.Name == "set_enabled"
                            && mr2.DeclaringType.FullName == "UnityEngine.Behaviour"
                            && mr2.Parameters.Count == 1
                            && mr2.Parameters[0].ParameterType.FullName == "System.Boolean")
                        { setEnabled = mr2; break; }
                    }
                    if (setEnabled != null) break;
                }
                if (setEnabled != null) break;
            }
            if (setEnabled == null)
            {
                var imageDef = imageField.FieldType.Resolve();
                var cur = imageDef;
                while (cur != null && cur.FullName != "UnityEngine.Behaviour") cur = cur.BaseType?.Resolve();
                if (cur == null) throw new Exception("UnityEngine.Behaviour base type not found");
                var enabledProp = cur.Properties.FirstOrDefault(p => p.Name == "enabled");
                if (enabledProp?.SetMethod == null) throw new Exception("Behaviour.enabled setter not found");
                setEnabled = mod.ImportReference(enabledProp.SetMethod);
                Console.WriteLine("set_enabled: resolved via base chain");
            }
            else Console.WriteLine("set_enabled: reused module memberref");

            // --- build injected sequence ---
            // Left-associative concat chain. Each step must consume the previous
            // result: ldstr + Concat, then value + Concat, never two operands at
            // once (a stray stack value at ret => InvalidProgramException).
            var seq = new List<Instruction>
            {
                // Debug.Log("[EncyShow] key=" + statusData.nameKey + " n=" + num + " idx=" + indexNumber);
                Instruction.Create(OpCodes.Ldstr, "[EncyShow] key="),
                Instruction.Create(OpCodes.Ldarg_1),
                Instruction.Create(OpCodes.Ldfld, nameKeyField),
                Instruction.Create(OpCodes.Call, concat2),      // prefix + key
                Instruction.Create(OpCodes.Ldstr, " n="),
                Instruction.Create(OpCodes.Call, concat2),      // + " n="
                Instruction.Create(OpCodes.Ldloca_S, numVar),
                Instruction.Create(OpCodes.Call, intToString),
                Instruction.Create(OpCodes.Call, concat2),      // + num
                Instruction.Create(OpCodes.Ldstr, " idx="),
                Instruction.Create(OpCodes.Call, concat2),      // + " idx="
                Instruction.Create(OpCodes.Ldloc_0),
                Instruction.Create(OpCodes.Ldflda, indexField),
                Instruction.Create(OpCodes.Call, intToString),
                Instruction.Create(OpCodes.Call, concat2),      // + indexNumber
                Instruction.Create(OpCodes.Call, debugLog),
                // Debug.Log(sprite2);
                Instruction.Create(OpCodes.Ldloc_S, spriteVar),
                Instruction.Create(OpCodes.Call, debugLog),
                // Debug.Log(image.sprite);
                Instruction.Create(OpCodes.Ldarg_0),
                Instruction.Create(OpCodes.Ldfld, imageField),
                Instruction.Create(OpCodes.Callvirt, getSprite),
                Instruction.Create(OpCodes.Call, debugLog),
                // image.enabled = (sprite2 != null);
                Instruction.Create(OpCodes.Ldarg_0),
                Instruction.Create(OpCodes.Ldfld, imageField),
                Instruction.Create(OpCodes.Ldloc_S, spriteVar),
                Instruction.Create(OpCodes.Ldnull),
                Instruction.Create(OpCodes.Cgt_Un),
                Instruction.Create(OpCodes.Callvirt, setEnabled),
            };

            int endDepth = Simulate(seq);
            if (endDepth != 0)
                throw new Exception("inserted sequence leaves " + endDepth + " value(s) on the stack");
            Console.WriteLine("stack simulation: OK (depth 0 -> 0)");

            var proc = show.Body.GetILProcessor();
            Instruction anchor = setSpriteIns;
            foreach (var ins in seq)
            {
                proc.InsertAfter(anchor, ins);
                anchor = ins;
            }

            var injected = new HashSet<Instruction>(seq);
            foreach (var ins in show.Body.Instructions)
            {
                if (ins.Operand is Instruction tgt && injected.Contains(tgt))
                    throw new Exception("branch target lands inside injected block: " + ins);
                if (ins.Operand is Instruction[] targets && targets.Any(injected.Contains))
                    throw new Exception("switch target lands inside injected block: " + ins);
            }

            Console.WriteLine("\n---- PATCH " + show.FullName);
            Console.WriteLine("  after callvirt Image::set_sprite: inserted " + seq.Count + " instructions");
            Console.WriteLine("  image.enabled = (sprite2 != null)");
        }
        catch (Exception e)
        {
            Console.Error.WriteLine("PATCH FAILED: " + e);
            return 4;
        }

        if (File.Exists(dst)) File.Delete(dst);
        asm.Write(dst);
        asm.Dispose();
        Console.WriteLine("written : " + dst + "  (" + new FileInfo(dst).Length + " bytes)");

        using (var check = AssemblyDefinition.ReadAssembly(dst, new ReaderParameters { ReadSymbols = false, InMemory = true, AssemblyResolver = resolver }))
        {
            var m = check.MainModule.GetType("Airi2.UI.EncyclopediaArticle")
                .Methods.First(x => x.Name == "Show" && x.HasBody);
            Console.WriteLine("\n--- verify: Show IL around insertion ---");
            var list = m.Body.Instructions;
            int i0 = list.ToList().FindIndex(i => i.Operand is MethodReference mr && mr.Name == "set_sprite");
            for (int i = Math.Max(0, i0 - 2); i < Math.Min(list.Count, i0 + 30); i++)
                Console.WriteLine("    " + list[i]);
        }
        return 0;
    }

    static (int pop, int push) Effect(Instruction ins)
    {
        var oc = ins.OpCode;
        if (oc == OpCodes.Ldstr || oc == OpCodes.Ldarg_0 || oc == OpCodes.Ldarg_1 || oc == OpCodes.Ldnull
            || oc == OpCodes.Ldloc_0 || oc == OpCodes.Ldloc_S || oc == OpCodes.Ldloca_S)
            return (0, 1);
        if (oc == OpCodes.Ldfld || oc == OpCodes.Ldflda) return (1, 1);
        if (oc == OpCodes.Cgt_Un) return (2, 1);
        if (oc == OpCodes.Call || oc == OpCodes.Callvirt)
        {
            var mr = (MethodReference)ins.Operand;
            int pop = mr.Parameters.Count + (mr.HasThis ? 1 : 0);
            int push = mr.ReturnType.MetadataType == MetadataType.Void ? 0 : 1;
            return (pop, push);
        }
        throw new Exception("unhandled opcode in stack simulation: " + ins);
    }

    static int Simulate(List<Instruction> seq)
    {
        int depth = 0;
        foreach (var ins in seq)
        {
            var (pop, push) = Effect(ins);
            if (depth < pop) throw new Exception("stack underflow at: " + ins);
            depth += push - pop;
        }
        return depth;
    }
}

}