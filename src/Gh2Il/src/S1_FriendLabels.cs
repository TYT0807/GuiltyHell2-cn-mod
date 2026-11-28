using System;
using System.IO;
using System.Linq;
using Mono.Cecil;
using Mono.Cecil.Cil;

// Patch 1: EncyclopediaItem.NotifyStatusData -> every friend row labels itself with
//           CharacterName[nameKey] (fixes "41. 小孩哥布林" -> "小孩哥布林"; the override has to
//           sit before the flag test, chibigori's personalId 5100 keeps flag == false)
// Patch 2: EncyclopediaArticle.Show -> a StatusData that is in encyclopedia.friends takes the
//           friend route (no portrait, title/details from nameKey, area "?")
namespace Gh2Il.S1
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
        Console.WriteLine("has public key : " + asm.Name.HasPublicKey);
        if (asm.Name.HasPublicKey)
        {
            Console.Error.WriteLine("FATAL: strong-named assembly, refusing to rewrite");
            return 3;
        }

        try
        {
            PatchNotifyStatusData(asm);
            PatchShow(asm);
        }
        catch (Exception e)
        {
            Console.Error.WriteLine("PATCH FAILED: " + e);
            return 4;
        }

        if (File.Exists(dst)) File.Delete(dst);
        asm.Write(dst);
        asm.Dispose();
        Console.WriteLine("\nwritten : " + dst + "  (" + new FileInfo(dst).Length + " bytes)");

        Console.WriteLine("\n===== verify: re-read the written file and dump the two methods =====");
        using (var check = AssemblyDefinition.ReadAssembly(dst, new ReaderParameters { ReadSymbols = false, InMemory = true, AssemblyResolver = resolver }))
        {
            DumpMethod(check.MainModule.GetType("Airi2.UI.EncyclopediaItem"), "NotifyStatusData");
            DumpMethod(check.MainModule.GetType("Airi2.UI.EncyclopediaArticle"), "Show");
        }
        return 0;
    }

    // ---------------------------------------------------------------- patch 1
    static void PatchNotifyStatusData(AssemblyDefinition asm)
    {
        var type = asm.MainModule.GetType("Airi2.UI.EncyclopediaItem");
        if (type == null) throw new Exception("type Airi2.UI.EncyclopediaItem not found");
        var m = type.Methods.First(x => x.Name == "NotifyStatusData" && x.Parameters.Count == 2);
        var body = m.Body;
        var il = body.Instructions;
        Console.WriteLine("\n---- PATCH 1: " + type.FullName + "::" + m.Name
            + " (locals " + body.Variables.Count + ", ins " + il.Count + ")");

        int brfalseIdx = -1;
        for (int i = 0; i < il.Count; i++)
        {
            if (il[i].OpCode == OpCodes.Brfalse && il[i].Operand is Instruction t && t.OpCode == OpCodes.Ldstr)
            { brfalseIdx = i; break; }
        }
        if (brfalseIdx < 0) throw new Exception("flag brfalse not found");
        // the flag test is `ldloc.2 / brfalse <else>`; the override has to sit BEFORE the
        // flag load, otherwise a friend whose personalId % 100 == 0 (chibigori, 5100)
        // keeps flag == false and never reaches the friend label.
        Instruction flagLoad = il[brfalseIdx - 1];
        if (flagLoad.OpCode != OpCodes.Ldloc_2) throw new Exception("flag load is not ldloc.2: " + flagLoad.OpCode);

        Instruction setText = null, nameKeyField = null;
        for (int i = 0; i < il.Count; i++)
        {
            var fr = il[i].Operand as FieldReference;
            if (fr == null) continue;
            if (fr.Name == "itemName" && il[i].OpCode == OpCodes.Ldfld && setText == null) setText = il[i - 1];
            if (fr.Name == "nameKey" && il[i].OpCode == OpCodes.Ldfld && nameKeyField == null) nameKeyField = il[i];
        }
        if (setText == null || nameKeyField == null) throw new Exception("itemName/nameKey not found");
        if (setText.OpCode != OpCodes.Ldarg_0) throw new Exception("setText is not ldarg.0: " + setText.OpCode);
        if (body.Variables.Count < 4 || body.Variables[3].VariableType.FullName != "System.String")
            throw new Exception("local 3 is not the text string");

        var proc = body.GetILProcessor();
        // A second pass would insert the override a second time. The marker is the branch we add:
        // `brfalse` whose target is the ldloc.2 flag load, which no compiler emits.
        for (int i = 0; i + 1 < il.Count; i++)
        {
            if (il[i].OpCode == OpCodes.Ldarg_2 && il[i + 1].OpCode == OpCodes.Brfalse
                && il[i + 1].Operand is Instruction back && back.OpCode == OpCodes.Ldloc_2)
            {
                Console.WriteLine("  already applied - the friend override block is present");
                return;
            }
        }
        proc.InsertBefore(flagLoad, Instruction.Create(OpCodes.Ldarg_2));                       // isFriend
        proc.InsertBefore(flagLoad, Instruction.Create(OpCodes.Brfalse, flagLoad));              // not a friend -> original path
        proc.InsertBefore(flagLoad, Instruction.Create(OpCodes.Ldarg_1));
        proc.InsertBefore(flagLoad, Instruction.Create(OpCodes.Ldfld, (FieldReference)nameKeyField.Operand));
        proc.InsertBefore(flagLoad, Instruction.Create(OpCodes.Stloc_3));                        // text = nameKey
        proc.InsertBefore(flagLoad, Instruction.Create(OpCodes.Br, setText));                     // -> itemName.text = GetText(...)

        Console.WriteLine("  inserted: ldarg.2 / brfalse flagLoad / ldarg.1 ldfld nameKey / stloc.3 / br setText");
    }

    // ---------------------------------------------------------------- patch 2
    static void PatchShow(AssemblyDefinition asm)
    {
        var type = asm.MainModule.GetType("Airi2.UI.EncyclopediaArticle");
        if (type == null) throw new Exception("type Airi2.UI.EncyclopediaArticle not found");
        var m = type.Methods.First(x => x.Name == "Show" && x.Parameters.Count == 1);
        var body = m.Body;
        var il = body.Instructions;
        Console.WriteLine("\n---- PATCH 2: " + type.FullName + "::" + m.Name
            + " (locals " + body.Variables.Count + ", ins " + il.Count + ")");

        if (il.Count < 6) throw new Exception("Show has no room for the patch");
        // The hoist leaves this shape anywhere in the body: ldarg.0 / ldfld / ldfld / ldarg.1 /
        // call / stloc. It cannot be anchored to the method start because S6 prepends its own hook
        // call later in the chain, and the original Contains call has been removed by then, so a
        // second pass would otherwise just report a confusing "not found".
        for (int i = 0; i + 5 < il.Count; i++)
        {
            if (il[i].OpCode == OpCodes.Ldarg_0 && il[i + 1].OpCode == OpCodes.Ldfld && il[i + 2].OpCode == OpCodes.Ldfld
                && il[i + 3].OpCode == OpCodes.Ldarg_1 && il[i + 4].OpCode == OpCodes.Call && il[i + 5].OpCode == OpCodes.Stloc)
            {
                Console.WriteLine("  already applied - friends.Contains is hoisted into a local");
                return;
            }
        }

        int callIdx = -1;
        for (int i = 0; i < il.Count; i++)
        {
            var mr = il[i].Operand as MethodReference;
            var gim = mr as GenericInstanceMethod;
            if (il[i].OpCode == OpCodes.Call && mr != null && gim != null && mr.Name == "Contains"
                && mr.DeclaringType.FullName == "System.Linq.Enumerable"
                && gim.GenericArguments.Count == 1
                && gim.GenericArguments[0].FullName.EndsWith("StatusData"))
            { callIdx = i; break; }
        }
        if (callIdx < 0) throw new Exception("Enumerable.Contains<StatusData> not found");

        // capture every instruction reference BEFORE mutating the list
        Instruction insThis = il[callIdx - 4];
        Instruction insEncy = il[callIdx - 3];
        Instruction insFriends = il[callIdx - 2];
        Instruction insArg1 = il[callIdx - 1];
        Instruction insCall = il[callIdx];
        Instruction first = il[0];

        var friendsField = insFriends.Operand as FieldReference;
        var encyclopediaField = insEncy.Operand as FieldReference;
        var containsMethod = insCall.Operand as MethodReference;
        if (friendsField == null || encyclopediaField == null || containsMethod == null)
            throw new Exception("field/method operands not found");
        if (friendsField.Name != "friends" || encyclopediaField.Name != "encyclopedia")
            throw new Exception("unexpected fields: " + friendsField.Name + " / " + encyclopediaField.Name);
        if (insThis.OpCode != OpCodes.Ldarg_0 || insArg1.OpCode != OpCodes.Ldarg_1)
            throw new Exception("unexpected receiver/argument");

        Instruction remIns = null, elseTarget = null;
        for (int i = 0; i < il.Count; i++)
        {
            if (il[i].OpCode == OpCodes.Rem) { if (remIns != null) throw new Exception("multiple rem"); remIns = il[i]; }
            if (remIns == null && (il[i].OpCode == OpCodes.Ble_S || il[i].OpCode == OpCodes.Ble)
                && il[i].Operand is Instruction t) elseTarget = t;
        }
        if (remIns == null || elseTarget == null) throw new Exception("rem / else target not found");

        // the %100 test reads: ldloc.0 / ldfld idNumber / ldc.i4.s 100 / rem
        // the new test must be inserted BEFORE that whole sequence, so that the
        // branch to the else block leaves an empty stack (as the other branches do).
        int remIdx = il.IndexOf(remIns);
        if (remIdx < 3) throw new Exception("rem too early");
        Instruction divIns = il[remIdx - 1];
        Instruction fldIns = il[remIdx - 2];
        Instruction locIns = il[remIdx - 3];
        if (divIns.OpCode != OpCodes.Ldc_I4_S || Convert.ToInt32(divIns.Operand) != 100)
            throw new Exception("unexpected divisor: " + divIns.OpCode);
        if (fldIns.OpCode != OpCodes.Ldfld) throw new Exception("unexpected ldfld: " + fldIns.OpCode);
        if (locIns.OpCode != OpCodes.Ldloc_0) throw new Exception("unexpected ldloc: " + locIns.OpCode);

        var proc = body.GetILProcessor();
        var isFriendVar = new VariableDefinition(asm.MainModule.TypeSystem.Boolean);
        body.Variables.Add(isFriendVar);

        // hoist the Contains call to the top of the method
        proc.InsertBefore(first, Instruction.Create(OpCodes.Ldarg_0));
        proc.InsertBefore(first, Instruction.Create(OpCodes.Ldfld, encyclopediaField));
        proc.InsertBefore(first, Instruction.Create(OpCodes.Ldfld, friendsField));
        proc.InsertBefore(first, Instruction.Create(OpCodes.Ldarg_1));
        proc.InsertBefore(first, Instruction.Create(OpCodes.Call, containsMethod));
        proc.InsertBefore(first, Instruction.Create(OpCodes.Stloc, isFriendVar));

        // the else branch now reads the cached flag
        proc.Replace(insThis, Instruction.Create(OpCodes.Ldloc, isFriendVar));
        proc.Remove(insEncy);
        proc.Remove(insFriends);
        proc.Remove(insArg1);
        proc.Remove(insCall);

        // route friends into the else branch: idNumber > 1000 && != 4501 && != 3501 && !isFriend
        proc.InsertBefore(locIns, Instruction.Create(OpCodes.Ldloc, isFriendVar));
        proc.InsertBefore(locIns, Instruction.Create(OpCodes.Brtrue, elseTarget));

        Console.WriteLine("  hoisted friends.Contains -> local isFriend; condition gained && !isFriend");
    }

    // ---------------------------------------------------------------- dump
    static void DumpMethod(TypeDefinition type, string name)
    {
        var m = type.Methods.First(x => x.Name == name);
        var ins = m.Body.Instructions;
        Console.WriteLine("\n--- " + type.FullName + "::" + name
            + "  (locals " + m.Body.Variables.Count + ", ins " + ins.Count + ")");
        for (int i = 0; i < ins.Count; i++)
        {
            var o = ins[i].Operand;
            string op = o is Instruction tgt ? "-> IL_" + ins.IndexOf(tgt).ToString("x4")
                       : o is string s ? "\"" + s + "\""
                       : o is FieldReference fr ? fr.DeclaringType.Name + "::" + fr.Name
                       : o is MethodReference mr ? mr.DeclaringType.Name + "::" + mr.Name
                       : o is VariableDefinition v ? "V_" + v.Index
                       : o == null ? "" : o.ToString();
            Console.WriteLine("    {0,4}  {1,-12} {2}", i, ins[i].OpCode.Name, op);
        }
    }
}

}