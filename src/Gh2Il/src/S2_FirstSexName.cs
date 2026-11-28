using System;
using System.IO;
using System.Linq;
using Mono.Cecil;
using Mono.Cecil.Cil;

// Patch: SexualAchievementRepository.get_FirstCharacterHavingSex
//   before: ((PersonalId)personalId).ToString()        -> raw enum name (e.g. 売春の客)
//   after : ((PersonalId)personalId).PersonalIdToDisplayName(false) -> 暴徒（嫖客） via chinese_s_character
namespace Gh2Il.S2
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

        Console.WriteLine("assembly : " + asm.FullName);
        if (asm.Name.HasPublicKey) { Console.Error.WriteLine("FATAL: strong-named"); return 3; }

        try
        {
            var repo = asm.MainModule.GetType("Airi2.HSystem.SexualAchievementRepository");
            if (repo == null) throw new Exception("repo type not found");
            var getter = repo.Methods.First(m => m.Name == "get_FirstCharacterHavingSex" && m.Parameters.Count == 0);
            var utils = asm.MainModule.GetType("Airi2.PersonalIdUtils");
            if (utils == null) throw new Exception("PersonalIdUtils not found");
            var toDisplay = utils.Methods.First(m => m.Name == "PersonalIdToDisplayName" && m.Parameters.Count == 2);
            var displayRef = asm.MainModule.ImportReference(toDisplay);

            var il = getter.Body.Instructions;
            if (il.Any(i => i.OpCode == OpCodes.Call && (i.Operand as MethodReference)?.Name == "PersonalIdToDisplayName"))
            {
                Console.WriteLine("already patched -- writing unchanged copy");
                if (File.Exists(dst)) File.Delete(dst);
                asm.Write(dst);
                asm.Dispose();
                return 0;
            }
            int idx = -1;
            for (int i = 0; i < il.Count; i++)
            {
                var mr = il[i].Operand as MethodReference;
                if (il[i].OpCode == OpCodes.Callvirt && mr != null && mr.Name == "ToString"
                    && mr.DeclaringType.FullName == "System.Object"
                    && i >= 2 && il[i - 1].OpCode == OpCodes.Constrained && il[i - 2].OpCode == OpCodes.Ldloca_S)
                { idx = i; break; }
            }
            if (idx < 0) throw new Exception("constrained ToString not found");

            var proc = getter.Body.GetILProcessor();
            Instruction ldloca = il[idx - 2];
            Instruction constrained = il[idx - 1];
            Instruction call = il[idx];

            proc.Replace(ldloca, Instruction.Create(OpCodes.Ldloc_0));
            proc.Replace(constrained, Instruction.Create(OpCodes.Ldc_I4_0));
            proc.Replace(call, Instruction.Create(OpCodes.Call, displayRef));

            Console.WriteLine("\n---- PATCH " + repo.FullName + "::get_FirstCharacterHavingSex");
            Console.WriteLine("  IL_" + ldloca.Offset.ToString("x4") + " ldloca.s -> ldloc.0");
            Console.WriteLine("  constrained. -> ldc.i4.0");
            Console.WriteLine("  callvirt Object::ToString -> call PersonalIdUtils::PersonalIdToDisplayName(PersonalId,bool)");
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
            var m = check.MainModule.GetType("Airi2.HSystem.SexualAchievementRepository")
                .Methods.First(x => x.Name == "get_FirstCharacterHavingSex");
            Console.WriteLine("\n--- verify IL ---");
            foreach (var ins in m.Body.Instructions)
                Console.WriteLine("    " + ins);
        }
        return 0;
    }
}

}