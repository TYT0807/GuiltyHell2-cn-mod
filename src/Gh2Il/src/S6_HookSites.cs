using System;
using System.IO;
using System.Linq;
using Mono.Cecil;
using Mono.Cecil.Cil;

// Injects three call sites into Assembly-CSharp:
//   Airi2.UI.EncyclopediaArticle.Awake()          -> GH2EncyTabs.Hooks.OnAwake(this)
//   Airi2.UI.EncyclopediaArticle.Show(StatusData) -> GH2EncyTabs.Hooks.OnShow(this, statusData)
//   Airi2.UI.MenuUI.OpenMinimap()                 -> GH2EncyTabs.Hooks.OnOpenMinimap()
// The helper assembly wires the dead 基本説明/追加情報/技表 buttons, renders the
// supplementary-info and skill tabs, and implements the empty menu minimap action.
namespace Gh2Il.S6
{
static class Program
{
    const string OutName = "Assembly-CSharp.gh2mod.dll";

    internal static int Run(string[] args)
    {
        // args[0] = Managed directory (only used for the assembly resolver), args[1] = input dll, args[2] = output dll.
        string managed = args.Length > 0 ? args[0] : "";
        string src = args.Length > 1 ? args[1] : Path.Combine(managed, "Assembly-CSharp.dll");
        string dst = args.Length > 2 ? args[2] : Path.Combine(Path.GetDirectoryName(src), OutName);
        Directory.CreateDirectory(Path.GetDirectoryName(dst));

        var resolver = new DefaultAssemblyResolver();
        resolver.AddSearchDirectory(managed);
        var rp = new ReaderParameters { AssemblyResolver = resolver, ReadWrite = false };
        using (var asm = AssemblyDefinition.ReadAssembly(src, rp))
        {
            var article = asm.MainModule.GetType("Airi2.UI.EncyclopediaArticle");
            if (article == null) { Console.WriteLine("ERR: EncyclopediaArticle not found"); return 1; }

            var helperRef = asm.MainModule.AssemblyReferences.FirstOrDefault(r => r.Name == "GH2EncyTabs");
            if (helperRef == null)
            {
                helperRef = new AssemblyNameReference("GH2EncyTabs", new Version(0, 0, 0, 0));
                asm.MainModule.AssemblyReferences.Add(helperRef);
            }
            var hooksType = new TypeReference("GH2EncyTabs", "Hooks", asm.MainModule, helperRef, false);

            var awake = article.Methods.FirstOrDefault(m => m.Name == "Awake" && m.Parameters.Count == 0);
            var show = article.Methods.FirstOrDefault(m => m.Name == "Show" && m.Parameters.Count == 1);
            if (awake == null || show == null) { Console.WriteLine("ERR: Awake/Show not found"); return 1; }

            var statusDataType = show.Parameters[0].ParameterType;

            bool awakePatched = Patch(awake,
                il => new[]
                {
                    il.Create(OpCodes.Ldarg_0),
                },
                hooksType, "OnAwake", asm.MainModule.TypeSystem.Void,
                il => new[] { new ParameterDefinition(article) },
                /*atStart*/ true);

            bool showPatched = Patch(show,
                il => new[]
                {
                    il.Create(OpCodes.Ldarg_0),
                    il.Create(OpCodes.Ldarg_1),
                },
                hooksType, "OnShow", asm.MainModule.TypeSystem.Void,
                il => new[] { new ParameterDefinition(article), new ParameterDefinition(statusDataType) },
                /*atStart*/ true);

            Console.WriteLine("awake patched: " + awakePatched + " (already=" + !awakePatched + ")");
            Console.WriteLine("show  patched: " + showPatched + " (already=" + !showPatched + ")");

            var menuUi = asm.MainModule.GetType("Airi2.UI.MenuUI");
            if (menuUi == null) { Console.WriteLine("ERR: MenuUI not found"); return 1; }
            var openMinimap = menuUi.Methods.FirstOrDefault(m => m.Name == "OpenMinimap" && m.Parameters.Count == 0);
            if (openMinimap == null) { Console.WriteLine("ERR: MenuUI.OpenMinimap not found"); return 1; }

            bool minimapPatched = Patch(openMinimap,
                il => new Instruction[0],
                hooksType, "OnOpenMinimap", asm.MainModule.TypeSystem.Void,
                il => new ParameterDefinition[0],
                /*atStart*/ true);

            Console.WriteLine("minimap patched: " + minimapPatched + " (already=" + !minimapPatched + ")");

            asm.Write(dst);
        }
        Console.WriteLine("written: " + dst);
        return 0;
    }

    static bool Patch(MethodDefinition method, Func<ILProcessor, Instruction[]> loadArgs,
                      TypeReference hooksType, string hookName, TypeReference retType,
                      Func<ILProcessor, ParameterDefinition[]> makeParams, bool atStart)
    {
        if (method.Body == null) throw new InvalidOperationException(method.FullName + " has no body");
        var il = method.Body.GetILProcessor();

        var existing = method.Body.Instructions.FirstOrDefault(i =>
            i.OpCode == OpCodes.Call && i.Operand is MethodReference mr &&
            mr.DeclaringType.FullName == hooksType.FullName && mr.Name == hookName);
        if (existing != null) return false;

        var hook = new MethodReference(hookName, retType, hooksType) { HasThis = false };
        foreach (var p in makeParams(il)) hook.Parameters.Add(p);

        var callArgs = loadArgs(il);
        var call = il.Create(OpCodes.Call, hook);

        if (atStart)
        {
            var first = method.Body.Instructions[0];
            foreach (var a in callArgs) il.InsertBefore(first, a);
            il.InsertBefore(first, call);
        }
        else
        {
            var ret = method.Body.Instructions.Last(i => i.OpCode == OpCodes.Ret);
            foreach (var a in callArgs) il.InsertBefore(ret, a);
            il.InsertBefore(ret, call);
        }
        if (method.Body.MaxStackSize < 8) method.Body.MaxStackSize = 8;
        return true;
    }
}

}