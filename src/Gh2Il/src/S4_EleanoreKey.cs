using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Mono.Cecil;
using Mono.Cecil.Cil;

// Patch: Airi2.PersonalIdUtils::PersonalIdToNameKey(PersonalId, bool)
//
// PersonalId.エレアノール = 4 has no case in the 87-entry switch, so the default branch
// throws ArgumentOutOfRangeException("Unsupported PersonalId エレアノール"). The two
// Eleanore rows in the boss tab (EleanoreStatusBoss index=0, EleanoreStatus index=1004,
// both personalId=4) are created with the prefab placeholder label ("1. 神圣鬼火" in the
// Chinese build), and clicking them throws inside EncyclopediaArticle.Show after the stat
// fields were already written, leaving the previous page's title/portrait on screen.
// Japanese and English throw identically -- upstream data has no mapping for this id.
//
// The character table already carries CharacterName["eleanore"] = 爱莲诺鲁 and EncyInfo
// carries the full Eleanore bio under the same key, so the fix is a single early return:
//
//     if (personalId == PersonalId.エレアノール) return "eleanore";
//
// injected at method entry, ahead of the binary-search switch.
namespace Gh2Il.S4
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

        try
        {
            var utils = mod.GetType("Airi2.PersonalIdUtils");
            if (utils == null) throw new Exception("Airi2.PersonalIdUtils not found");
            var pidType = mod.GetType("Airi2.PersonalId");
            if (pidType == null) throw new Exception("Airi2.PersonalId not found");
            var pidField = pidType.Fields.FirstOrDefault(f => f.Name == "エレアノール");
            if (pidField == null) throw new Exception("PersonalId.エレアノール field not found");
            int pidValue = pidField.Constant is int ci ? ci : -999;
            Console.WriteLine("PersonalId.エレアノール = " + pidValue);
            if (pidValue != 4) throw new Exception("unexpected enum value: " + pidValue);

            var key = utils.Methods.FirstOrDefault(m => m.Name == "PersonalIdToNameKey"
                && m.HasBody
                && m.Parameters.Count == 2
                && m.Parameters[0].ParameterType.FullName == "Airi2.PersonalId"
                && m.Parameters[1].ParameterType.FullName == "System.Boolean");
            if (key == null) throw new Exception("PersonalIdToNameKey(PersonalId,bool) not found");
            Console.WriteLine("method   : " + key.FullName + "  (" + key.Body.Instructions.Count + " instr)");
            if (key.Body.ExceptionHandlers.Count != 0)
                throw new Exception("unexpected exception handlers: " + key.Body.ExceptionHandlers.Count);

            var first = key.Body.Instructions[0];
            bool alreadyPatched = key.Body.Instructions.Count >= 5
                && key.Body.Instructions[0].OpCode == OpCodes.Ldarg_0
                && key.Body.Instructions[1].OpCode == OpCodes.Ldc_I4_4
                && key.Body.Instructions[2].OpCode == OpCodes.Bne_Un
                && key.Body.Instructions[3].OpCode == OpCodes.Ldstr
                && (string)key.Body.Instructions[3].Operand == "eleanore"
                && key.Body.Instructions[4].OpCode == OpCodes.Ret;

            if (alreadyPatched)
            {
                Console.WriteLine("already patched -- writing unchanged copy");
            }
            else
            {
                foreach (var ins in key.Body.Instructions)
                {
                    if (ins.Operand is Instruction tgt && tgt == first)
                        throw new Exception("a branch targets the method's first instruction: " + ins);
                    if (ins.Operand is Instruction[] targets && targets.Contains(first))
                        throw new Exception("a switch target is the method's first instruction: " + ins);
                }

                var seq = new List<Instruction>
                {
                    Instruction.Create(OpCodes.Ldarg_0),
                    Instruction.Create(OpCodes.Ldc_I4_4),
                    Instruction.Create(OpCodes.Bne_Un, first),
                    Instruction.Create(OpCodes.Ldstr, "eleanore"),
                    Instruction.Create(OpCodes.Ret),
                };

                int depth = Simulate(seq);
                if (depth != 0) throw new Exception("injected sequence leaves " + depth + " value(s) on the stack");

                // InsertBefore(first, X) keeps X immediately ahead of the original entry, so
                // inserting all five in order before the same anchor preserves the sequence.
                var proc = key.Body.GetILProcessor();
                foreach (var ins in seq)
                    proc.InsertBefore(first, ins);
                // inserting before the old first instruction recomputes branch offsets on write;
                // verify the explicit Bne target is still the original first instruction
                var bne = key.Body.Instructions[2];
                if ((Instruction)bne.Operand != first)
                    throw new Exception("bne target drifted: " + bne);

                Console.WriteLine("\n---- PATCH " + key.FullName);
                Console.WriteLine("  inserted 5 instructions at method entry:");
                foreach (var ins in seq) Console.WriteLine("    " + ins);
            }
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
            var m = check.MainModule.GetType("Airi2.PersonalIdUtils")
                .Methods.First(x => x.Name == "PersonalIdToNameKey" && x.HasBody && x.Parameters.Count == 2);
            Console.WriteLine("\n--- verify: PersonalIdToNameKey first instructions ---");
            var list = m.Body.Instructions;
            for (int i = 0; i < Math.Min(10, list.Count); i++)
                Console.WriteLine("    " + list[i]);
            if (!(list[0].OpCode == OpCodes.Ldarg_0 && list[1].OpCode == OpCodes.Ldc_I4_4
                  && list[2].OpCode == OpCodes.Bne_Un && list[3].OpCode == OpCodes.Ldstr
                  && (string)list[3].Operand == "eleanore" && list[4].OpCode == OpCodes.Ret))
                throw new Exception("readback does not start with the injected sequence");
            var bneTarget = (Instruction)list[2].Operand;
            if (bneTarget != list[5]) throw new Exception("readback bne does not skip exactly the injected block");
            Console.WriteLine("readback: OK (bne skips to original entry)");
        }
        return 0;
    }

    static int Simulate(List<Instruction> seq)
    {
        int depth = 0;
        foreach (var ins in seq)
        {
            var oc = ins.OpCode;
            if (oc == OpCodes.Ldarg_0 || oc == OpCodes.Ldc_I4_4 || oc == OpCodes.Ldstr)
            {
                depth += 1;
            }
            else if (oc == OpCodes.Bne_Un)
            {
                if (depth < 2) throw new Exception("stack underflow at: " + ins);
                depth -= 2;
            }
            else if (oc == OpCodes.Ret)
            {
                if (depth != 1) throw new Exception("ret with " + depth + " value(s) on the stack");
                depth = 0;
            }
            else throw new Exception("unhandled opcode in stack simulation: " + ins);
        }
        return depth;
    }
}

}