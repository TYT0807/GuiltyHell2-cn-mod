using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Mono.Cecil;
using Mono.Cecil.Cil;

// Patch: Airi2.UI.EncyclopediaArticle::Show(StatusData)
//
// Boss-tab rows compute sprite2 = Resources.Load<Sprite>("Textures/Ency/nmob_" + statusData.index).
// Four upstream StatusData.index values (3/4/31/35) collide with normal-monster sheets, and six
// values (1010/0/101/1013/1004/0) have no nmob_* sheet at all, so the boss pages show the wrong
// creature or nothing. The serialized index values stay untouched (ruling #31); instead this patch
// appends a guarded override chain right before `image.sprite = sprite2` that, for num == 2 (boss
// branch) only, swaps in the character's own speaker portrait (600x600 Sprite already registered
// in the Resources container under speaker/...). Unmatched ids fall through to the original sprite.
//
//   personalId   3 -> Speaker/顔_アークラフラン              (A.S.拉弗兰; nmob_3 was the plain succubus)
//   personalId  10 -> Speaker/vortis/ボルティス_通常1          (沃尔提斯; nmob_1010 missing)
//   personalId   5 -> Speaker/mistina/顔_ミスティーナ_通常      (米斯提娜; nmob_0 missing)
//   personalId  12 -> Speaker/vortis/治療後寄生ボルティス_怒り1  (触手沃尔提斯; nmob_4 was a butterfly worm)
//   personalId 101 -> Speaker/guilleria/ギルリア_通常1         (吉尔里亚; nmob_101 missing)
//   personalId  13 -> Speaker/khera/顔_インキュバスケーラ_通常1  (梦魔·凯拉; nmob_1013 missing)
//   personalId  14 -> Speaker/destroyer/顔_デストロイヤー_通常1  (破坏者; nmob_31 was a 16x220 stem)
//   personalId   4 -> index == 1004 ? Speaker/エレアノール_通常1 : Speaker/エレアノール_攻撃1
//   personalId 3501 -> textures/ency/nmob_67   (梅内拉奥斯; nmob_25 duplicated normal row 25 破戒僧.
//                                                nmob_67 is an unused ency slot rebuilt from the same
//                                                render with crimson vestments -- no official art exists)
//   personalId 4501 -> speaker/vampire/吸血鬼_通常1 (爱莲诺鲁的女儿们; nmob_35 duplicated normal row 35 吸血鬼)
//
// Friend tab: Show's num == 3 branch never assigns sprite2 at all, so all ten friend rows render an
// empty frame while their speaker portraits sit unused in the container. This patch adds a num == 3
// guard that loads the matching portrait by personalId:
//
//   personalId 28 (eos) -> speaker/エオス_通常1                  personalId 18 (noir)   -> speaker/noir/ノワール_通常
//   personalId  3 (lafran) -> speaker/顔_ラフラン_通常1           personalId 26 (libre)  -> speaker/libre/顔_リーブル_通常1
//   personalId 27 (midea) -> speaker/顔_ミデア_通常1              personalId  2 (blanc)  -> speaker/blanc/ブラン_通常1
//   personalId 21 (nikita) -> speaker/nikita/ニキータ_通常1       personalId  1 (vivi)   -> speaker/vivi/vivi医師_通常1
//   personalId 23 (mufer) -> speaker/mufer/デブ魔女ムゥフェル_通常1  personalId 5100 (chibigori) -> speaker/chibigori/チビゴリ_通常1
//
// Named tab (num == 1): six rows share one generic sheet per species, so the tab showed duplicate
// orcs and look-alike casters. This patch overrides them by personalId with unused ency slots:
//
//   1502 -> nmob_nd_1502 头铁格尔尔   1503 -> nmob_nd_1503 甩臂布鲁尔   1504 -> nmob_nd_1504 兽人斗士
//   2603 -> nmob_2603 克莱尔          3301 -> nmob_63 咒诅的薇奥蕾特  3302 -> nmob_68 召唤士西特隆
//   3303 -> nmob_52 协会次席露珠
//
// Normal tab (num == 0): rows 32 小史莱姆 / 40 舔舐之木 / 49 吸引穴 have no textures/ency/nmob_32|40|49
// in the container (upstream shipped the rows without art, and 40/49 also have empty EncyInfo text).
// This patch matches by statusData.index and loads art placed into unused ency slots instead:
//
//   index 32 -> textures/ency/nmob_69  (116x140 slot overwritten with the official chibi-slime battle frame)
//   index 40 -> textures/ency/nmob_53  (240x160 slot overwritten with the official licking-tree battle frame)
//   index 49 -> textures/ency/nmob_71  (native unused maw render -- the hole itself has no static sprite)
namespace Gh2Il.S5
{
static class Program
{
    const string P1 = "Speaker/\u9854_\u30A2\u30FC\u30AF\u30E9\u30D5\u30E9\u30F3";                       // 顔_アークラフラン
    const string P2 = "Speaker/vortis/\u30DC\u30EB\u30C6\u30A3\u30B9_\u901A\u5E38" + "1";               // ボルティス_通常1
    const string P3 = "Speaker/mistina/\u9854_\u30DF\u30B9\u30C6\u30A3\u30FC\u30CA_\u901A\u5E38";        // 顔_ミスティーナ_通常
    const string P4 = "Speaker/vortis/\u6CBB\u7642\u5F8C\u5BC4\u751F\u30DC\u30EB\u30C6\u30A3\u30B9_\u6012\u308A" + "1"; // 治療後寄生ボルティス_怒り1
    const string P5 = "Speaker/guilleria/\u30AE\u30EB\u30EA\u30A2_\u901A\u5E38" + "1";                   // ギルリア_通常1
    const string P6 = "Speaker/khera/\u9854_\u30A4\u30F3\u30AD\u30E5\u30D0\u30B9\u30B1\u30FC\u30E9_\u901A\u5E38" + "1"; // 顔_インキュバスケーラ_通常1
    const string P7 = "Speaker/destroyer/\u9854_\u30C7\u30B9\u30C8\u30ED\u30A4\u30E4\u30FC_\u901A\u5E38" + "1"; // 顔_デストロイヤー_通常1
    const string P8 = "Speaker/\u30A8\u30EC\u30A2\u30CE\u30FC\u30EB_\u901A\u5E38" + "1";                 // エレアノール_通常1
    const string P9 = "Speaker/\u30A8\u30EC\u30A2\u30CE\u30FC\u30EB_\u653B\u6483" + "1";                 // エレアノール_攻撃1
    const string P10 = "textures/ency/nmob_67";                                                      // 破戒僧（司教装束）画面
    const string P11 = "speaker/vampire/\u5438\u8840\u9B3C_\u901A\u5E38" + "1";                       // 吸血鬼_通常1

    // r48: named-tab variants. Upstream ships one illustration per species, so the four named orcs
    // (personalId 1501-1504) all rendered nmob_5, both named badgirls (2601/2603) nmob_16, and the
    // three named witches (3301-3303) nmob_23. No per-character art exists anywhere in the game
    // (the nd_1501-1504 icons are byte copies of nmob_5; nd_2603 == nmob_16), so variants were
    // recoloured from those official sheets and written into unreferenced ency slots.
    const string N_GORURU  = "textures/ency/nd_1502";   // 頭が固いゴルル -- darker green orc
    const string N_BURURU  = "textures/ency/nd_1503";   // 腕ぶんぶんブルル -- grey-blue orc
    const string N_FIGHTER = "textures/ency/nd_1504";   // オークの闘士 -- red-brown orc
    const string N_CLAIRE  = "textures/ency/nd_2603";   // クレア -- blue dress / blonde
    const string N_VIOLET  = "textures/ency/nmob_63";   // 呪われしヴィオレット -- violet robe
    const string N_CITRON  = "textures/ency/nmob_68";   // 召喚士シトロン -- citron robe
    const string N_ROUGE   = "textures/ency/nmob_52";   // 協会次席ルージュ -- crimson robe

    const string S_SLIME = "textures/ency/nmob_69";     // 32.小史莱姆 -- slot 69 overwritten
    const string S_TREE  = "textures/ency/nmob_53";     // 40.舔舐之木 -- slot 53 overwritten
    const string S_HOLE  = "textures/ency/nmob_71";     // 49.吸引穴 -- native slot 71 maw

    const string F_EOS = "speaker/\u30A8\u30AA\u30B9_\u901A\u5E38" + "1";                              // エオス_通常1
    const string F_LAFRAN = "speaker/\u9854_\u30E9\u30D5\u30E9\u30F3_\u901A\u5E38" + "1";              // 顔_ラフラン_通常1
    const string F_NOIR = "speaker/noir/\u30CE\u30EF\u30FC\u30EB_\u901A\u5E38";                        // ノワール_通常
    const string F_LIBRE = "speaker/libre/\u9854_\u30EA\u30FC\u30D6\u30EB_\u901A\u5E38" + "1";         // 顔_リーブル_通常1
    const string F_MIDEA = "speaker/\u9854_\u30DF\u30C7\u30A2_\u901A\u5E38" + "1";                     // 顔_ミデア_通常1
    const string F_BLANC = "speaker/blanc/\u30D6\u30E9\u30F3_\u901A\u5E38" + "1";                      // ブラン_通常1
    const string F_NIKITA = "speaker/nikita/\u30CB\u30AD\u30FC\u30BF_\u901A\u5E38" + "1";              // ニキータ_通常1
    const string F_VIVI = "speaker/vivi/vivi\u533B\u5E2B_\u901A\u5E38" + "1";                          // vivi医師_通常1
    const string F_MUFER = "speaker/mufer/\u30C7\u30D6\u9B54\u5973\u30E0\u30A5\u30D5\u30A7\u30EB_\u901A\u5E38" + "1"; // デブ魔女ムゥフェル_通常1
    const string F_CHIBIGORI = "speaker/chibigori/\u30C1\u30D3\u30B4\u30EA_\u901A\u5E38" + "1";        // チビゴリ_通常1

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
            var article = mod.GetType("Airi2.UI.EncyclopediaArticle");
            if (article == null) throw new Exception("Airi2.UI.EncyclopediaArticle not found");
            var show = article.Methods.FirstOrDefault(m => m.Name == "Show" && m.HasBody && m.Parameters.Count == 1);
            if (show == null) throw new Exception("EncyclopediaArticle.Show(StatusData) not found");
            Console.WriteLine("method   : " + show.FullName + "  (" + show.Body.Instructions.Count + " instr)");
            if (show.Body.Variables.Count != 13) throw new Exception("unexpected locals: " + show.Body.Variables.Count);

            var body = show.Body;
            var ins = body.Instructions;

            // idempotency
            bool hasR43 = ins.Any(i => i.OpCode == OpCodes.Ldstr && string.Equals((string)i.Operand, P1, StringComparison.Ordinal));
            bool hasR44 = ins.Any(i => i.OpCode == OpCodes.Ldstr && string.Equals((string)i.Operand, P10, StringComparison.Ordinal));
            bool hasR45 = ins.Any(i => i.OpCode == OpCodes.Ldstr && string.Equals((string)i.Operand, F_EOS, StringComparison.Ordinal));
            bool hasR48 = ins.Any(i => i.OpCode == OpCodes.Ldstr && string.Equals((string)i.Operand, N_GORURU, StringComparison.Ordinal));
            bool hasR49 = ins.Any(i => i.OpCode == OpCodes.Ldstr && string.Equals((string)i.Operand, S_SLIME, StringComparison.Ordinal));
            int chainCount = (hasR43 ? 1 : 0) + (hasR44 ? 1 : 0) + (hasR45 ? 1 : 0) + (hasR48 ? 1 : 0) + (hasR49 ? 1 : 0);
            if (chainCount > 0 && chainCount < 5)
                throw new Exception("source carries " + chainCount + "/5 chains -- rebuild from the clean baseline, not from a partially patched DLL");
            if (chainCount == 5)
            {
                Console.WriteLine("already patched -- writing unchanged copy");
            }
            else
            {
                // anchor: image.sprite = sprite2;  (ldarg.0 / ldfld image / ldloc V_4 / callvirt set_sprite)
                var setSprite = ins.FirstOrDefault(i => i.OpCode == OpCodes.Callvirt
                    && i.Operand is MethodReference mr && mr.Name == "set_sprite" && mr.DeclaringType.Name == "Image");
                if (setSprite == null) throw new Exception("callvirt Image::set_sprite not found");
                var anchor = setSprite.Previous.Previous.Previous;
                if (anchor.OpCode != OpCodes.Ldarg_0
                    || anchor.Next.OpCode != OpCodes.Ldfld
                    || !(anchor.Next.Next.OpCode == OpCodes.Ldloc_S || anchor.Next.Next.OpCode == OpCodes.Ldloc)
                    || anchor.Next.Next.Next != setSprite)
                    throw new Exception("anchor sequence mismatch: " + anchor + " / " + anchor.Next + " / " + anchor.Next.Next);

                foreach (var h in body.ExceptionHandlers)
                {
                    if (InRange(anchor, h.TryStart, h.TryEnd) || InRange(anchor, h.HandlerStart, h.HandlerEnd))
                        throw new Exception("anchor sits inside an exception handler range");
                }

                var vNum = body.Variables[1];     // int num (1 named / 2 boss / 3 friend)
                var vSprite = body.Variables[4];  // Sprite sprite2

                var pidField = ins.Select(i => i.Operand).OfType<FieldReference>()
                    .FirstOrDefault(f => f.Name == "personalId" && f.DeclaringType.Name == "StatusData");
                var idxField = ins.Select(i => i.Operand).OfType<FieldReference>()
                    .FirstOrDefault(f => f.Name == "index" && f.DeclaringType.Name == "StatusData");
                if (pidField == null) throw new Exception("StatusData::personalId fieldref not found");
                if (idxField == null) throw new Exception("StatusData::index fieldref not found");

                var loadSprite = ins.Select(i => i.Operand).OfType<MethodReference>()
                    .FirstOrDefault(m => m.Name == "Load" && m.DeclaringType.FullName == "UnityEngine.Resources" && m.Parameters.Count == 1);
                if (loadSprite == null) throw new Exception("Resources::Load<Sprite>(string) call not found");

                var seq = new List<Instruction>();
                Instruction endLabel = anchor;

                Action<int, string> block = (pid, path) =>
                {
                    var next = Instruction.Create(OpCodes.Nop);
                    seq.Add(Instruction.Create(OpCodes.Ldarg_1));
                    seq.Add(Instruction.Create(OpCodes.Ldfld, pidField));
                    seq.Add(Instruction.Create(OpCodes.Ldc_I4, pid));
                    seq.Add(Instruction.Create(OpCodes.Bne_Un, next));
                    seq.Add(Instruction.Create(OpCodes.Ldstr, path));
                    seq.Add(Instruction.Create(OpCodes.Call, loadSprite));
                    seq.Add(Instruction.Create(OpCodes.Stloc, vSprite));
                    seq.Add(Instruction.Create(OpCodes.Br, endLabel));
                    seq.Add(next);
                };

                // normal chain: num == 0 rows whose upstream sheet is missing, matched by
                // statusData.index (personalId is ambiguous here: 24 is both the absorb hole
                // and the chibi orc, and 5000/4200 are not serialized on the row)
                var namedGuard = Instruction.Create(OpCodes.Ldloc, vNum);
                seq.Add(Instruction.Create(OpCodes.Ldloc, vNum));
                seq.Add(Instruction.Create(OpCodes.Ldc_I4_0));
                seq.Add(Instruction.Create(OpCodes.Bne_Un, namedGuard));
                Action<int, string> idxBlock = (idx, path) =>
                {
                    var next = Instruction.Create(OpCodes.Nop);
                    seq.Add(Instruction.Create(OpCodes.Ldarg_1));
                    seq.Add(Instruction.Create(OpCodes.Ldfld, idxField));
                    seq.Add(Instruction.Create(OpCodes.Ldc_I4, idx));
                    seq.Add(Instruction.Create(OpCodes.Bne_Un, next));
                    seq.Add(Instruction.Create(OpCodes.Ldstr, path));
                    seq.Add(Instruction.Create(OpCodes.Call, loadSprite));
                    seq.Add(Instruction.Create(OpCodes.Stloc, vSprite));
                    seq.Add(Instruction.Create(OpCodes.Br, endLabel));
                    seq.Add(next);
                };
                idxBlock(32, S_SLIME);
                idxBlock(40, S_TREE);
                idxBlock(49, S_HOLE);

                // named chain: only the named tab (num == 1) gets per-character variant art
                var namedEnd = Instruction.Create(OpCodes.Nop);
                seq.Add(namedGuard);
                seq.Add(Instruction.Create(OpCodes.Ldc_I4_1));
                seq.Add(Instruction.Create(OpCodes.Bne_Un, namedEnd));
                block(1502, N_GORURU);
                block(1503, N_BURURU);
                block(1504, N_FIGHTER);
                block(2603, N_CLAIRE);
                block(3301, N_VIOLET);
                block(3302, N_CITRON);
                block(3303, N_ROUGE);
                seq.Add(namedEnd);

                // guard: num == 2 -> boss chain, num == 3 -> friend chain, else skip everything
                var friendGuard = Instruction.Create(OpCodes.Ldloc, vNum);
                seq.Add(Instruction.Create(OpCodes.Ldloc, vNum));
                seq.Add(Instruction.Create(OpCodes.Ldc_I4_2));
                seq.Add(Instruction.Create(OpCodes.Bne_Un, friendGuard));

                block(3, P1);
                block(10, P2);
                block(5, P3);
                block(12, P4);
                block(101, P5);
                block(13, P6);
                block(14, P7);
                block(3501, P10);
                block(4501, P11);

                // personalId 4 has two boss rows: index 1004 (succubus form) vs index 0 (boss form)
                {
                    var alt = Instruction.Create(OpCodes.Nop);
                    seq.Add(Instruction.Create(OpCodes.Ldarg_1));
                    seq.Add(Instruction.Create(OpCodes.Ldfld, pidField));
                    seq.Add(Instruction.Create(OpCodes.Ldc_I4_4));
                    seq.Add(Instruction.Create(OpCodes.Bne_Un, endLabel));
                    seq.Add(Instruction.Create(OpCodes.Ldarg_1));
                    seq.Add(Instruction.Create(OpCodes.Ldfld, idxField));
                    seq.Add(Instruction.Create(OpCodes.Ldc_I4, 1004));
                    seq.Add(Instruction.Create(OpCodes.Bne_Un, alt));
                    seq.Add(Instruction.Create(OpCodes.Ldstr, P8));
                    seq.Add(Instruction.Create(OpCodes.Call, loadSprite));
                    seq.Add(Instruction.Create(OpCodes.Stloc, vSprite));
                    seq.Add(Instruction.Create(OpCodes.Br, endLabel));
                    seq.Add(alt);
                    seq.Add(Instruction.Create(OpCodes.Ldstr, P9));
                    seq.Add(Instruction.Create(OpCodes.Call, loadSprite));
                    seq.Add(Instruction.Create(OpCodes.Stloc, vSprite));
                    seq.Add(Instruction.Create(OpCodes.Br, endLabel));
                }

                // guard: only the friend branch (num == 3) -- upstream never loads art there
                seq.Add(friendGuard);
                seq.Add(Instruction.Create(OpCodes.Ldc_I4_3));
                seq.Add(Instruction.Create(OpCodes.Bne_Un, endLabel));

                block(28, F_EOS);
                block(3, F_LAFRAN);
                block(18, F_NOIR);
                block(26, F_LIBRE);
                block(27, F_MIDEA);
                block(2, F_BLANC);
                block(21, F_NIKITA);
                block(1, F_VIVI);
                block(23, F_MUFER);
                block(5100, F_CHIBIGORI);

                // stack simulation: every path must end at depth 0
                {
                    int depth = 0;
                    var labels = new HashSet<Instruction>(seq.Where(x => x.OpCode == OpCodes.Nop && x.Operand == null));
                    var targets = new HashSet<Instruction>(seq.Select(x => x.Operand).OfType<Instruction>());
                    foreach (var x in seq)
                    {
                        var oc = x.OpCode;
                        if (targets.Contains(x) && depth != 0)
                            throw new Exception("stack depth " + depth + " at merge label " + x);
                        if (oc == OpCodes.Ldarg_1 || oc == OpCodes.Ldloc || oc == OpCodes.Ldstr || oc == OpCodes.Nop) depth += (oc == OpCodes.Nop ? 0 : 1);
                        else if (oc == OpCodes.Ldfld) { if (depth < 1) throw new Exception("underflow at " + x); }
                        else if (oc == OpCodes.Ldc_I4_0 || oc == OpCodes.Ldc_I4_1 || oc == OpCodes.Ldc_I4_2 || oc == OpCodes.Ldc_I4_3 || oc == OpCodes.Ldc_I4_4 || oc == OpCodes.Ldc_I4) depth += 1;
                        else if (oc == OpCodes.Bne_Un) { if (depth < 2) throw new Exception("underflow at " + x); depth -= 2; }
                        else if (oc == OpCodes.Call) { if (depth < 1) throw new Exception("underflow at " + x); }
                        else if (oc == OpCodes.Stloc) { if (depth < 1) throw new Exception("underflow at " + x); depth -= 1; }
                        else if (oc == OpCodes.Br) { if (depth != 0) throw new Exception("br with stack " + depth + " at " + x); }
                        else throw new Exception("unhandled opcode in simulation: " + x);
                    }
                    if (depth != 0) throw new Exception("injected sequence leaves " + depth + " value(s) on the stack");
                }

                // branch-target guard: the anchor must not be the target of an existing branch
                // (inserting in front of it is only safe when control cannot enter mid-stack)
                foreach (var x in ins)
                {
                    if (x.Operand is Instruction t && t == anchor)
                        throw new Exception("existing branch targets the anchor: " + x);
                    if (x.Operand is Instruction[] ts && ts.Contains(anchor))
                        throw new Exception("existing switch targets the anchor: " + x);
                }

                var proc = body.GetILProcessor();
                foreach (var x in seq) proc.InsertBefore(anchor, x);

                // short-branch range re-check on the final order
                int bad = 0;
                var order = body.Instructions.ToList();
                var offsets = new Dictionary<Instruction, int>();
                int off = 0;
                foreach (var x in order) { offsets[x] = off; off += SizeOf(x); }
                foreach (var x in order)
                {
                    if (x.OpCode.OperandType != OperandType.ShortInlineBrTarget) continue;
                    int delta = offsets[(Instruction)x.Operand] - (offsets[x] + SizeOf(x));
                    if (delta < -128 || delta > 127) { bad++; Console.Error.WriteLine("BAD SHORT BRANCH: " + x + " delta " + delta); }
                }
                if (bad != 0) throw new Exception(bad + " short branch(es) out of range after insertion");

                Console.WriteLine("\n---- PATCH " + show.FullName);
                Console.WriteLine("  anchor: " + anchor);
                Console.WriteLine("  inserted " + seq.Count + " instructions (+" + (off - (off - seq.Sum(SizeOf))) + " bytes)");
                foreach (var x in seq) Console.WriteLine("    " + x);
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
            var m = check.MainModule.GetType("Airi2.UI.EncyclopediaArticle")
                .Methods.First(x => x.Name == "Show" && x.HasBody && x.Parameters.Count == 1);
            var list = m.Body.Instructions;
            Console.WriteLine("\n--- verify: Show first injected instructions ---");
            var firstPath = list.ToList().FindIndex(i => i.OpCode == OpCodes.Ldstr && string.Equals((string)i.Operand, P1, StringComparison.Ordinal));
            if (firstPath < 3) throw new Exception("readback: injected chain not found");
            for (int i = firstPath - 3; i < Math.Min(firstPath + 20, list.Count); i++) Console.WriteLine("    " + list[i]);

            var paths = new[] { P1, P2, P3, P4, P5, P6, P7, P8, P9, P10, P11,
                                N_GORURU, N_BURURU, N_FIGHTER, N_CLAIRE, N_VIOLET, N_CITRON, N_ROUGE,
                                S_SLIME, S_TREE, S_HOLE,
                                F_EOS, F_LAFRAN, F_NOIR, F_LIBRE, F_MIDEA, F_BLANC, F_NIKITA, F_VIVI, F_MUFER, F_CHIBIGORI };
            foreach (var p in paths)
            {
                int n = list.Count(i => i.OpCode == OpCodes.Ldstr && string.Equals((string)i.Operand, p, StringComparison.Ordinal));
                if (n != 1) throw new Exception("readback: path appears " + n + " times: " + p);
            }
            // pid comparisons
            var wantPids = new[] { 3, 10, 5, 12, 101, 13, 14, 3501, 4501, 1502, 1503, 1504, 2603, 3301, 3302, 3303, 28, 18, 26, 27, 2, 21, 1, 23, 5100, 32, 40, 49 };
            int pids = list.Count(i => i.OpCode == OpCodes.Ldc_I4 && i.Operand is int v && wantPids.Contains(v));
            if (pids < wantPids.Length) throw new Exception("readback: pid comparisons missing (" + pids + "/" + wantPids.Length + ")");
            // normal chain: each index compare must be immediately followed by its art path
            foreach (var pair in new[] { Tuple.Create(32, S_SLIME), Tuple.Create(40, S_TREE), Tuple.Create(49, S_HOLE) })
            {
                bool ok = false;
                for (int i = 0; i + 4 < list.Count; i++)
                {
                    if (list[i].OpCode == OpCodes.Ldarg_1
                        && list[i + 1].OpCode == OpCodes.Ldfld && list[i + 1].Operand is FieldReference f && f.Name == "index"
                        && list[i + 2].OpCode == OpCodes.Ldc_I4 && list[i + 2].Operand is int v && v == pair.Item1
                        && list[i + 3].OpCode == OpCodes.Bne_Un
                        && list[i + 4].OpCode == OpCodes.Ldstr && string.Equals((string)list[i + 4].Operand, pair.Item2, StringComparison.Ordinal))
                    { ok = true; break; }
                }
                if (!ok) throw new Exception("readback: index " + pair.Item1 + " block not found");
            }
            // the num==0 guard must fall through to the num==1 guard, and the normal chain
            // must sit ahead of the named chain
            {
                int gi = -1;
                for (int i = 0; i < list.Count - 2; i++)
                {
                    if (list[i].OpCode == OpCodes.Ldloc && list[i].Operand is VariableDefinition v0 && v0 == m.Body.Variables[1]
                        && list[i + 1].OpCode == OpCodes.Ldc_I4_0 && list[i + 2].OpCode == OpCodes.Bne_Un)
                    {
                        var t = list[i + 2].Operand as Instruction;
                        if (t != null && t.OpCode == OpCodes.Ldloc && t.Operand is VariableDefinition v1 && v1 == m.Body.Variables[1]
                            && t.Next != null && t.Next.OpCode == OpCodes.Ldc_I4_1
                            && t.Next.Next != null && t.Next.Next.OpCode == OpCodes.Bne_Un)
                        { gi = i; break; }
                    }
                }
                if (gi < 0) throw new Exception("readback: num==0 guard does not fall through to the num==1 guard (normal chain unreachable)");
                int si = list.ToList().FindIndex(i => i.OpCode == OpCodes.Ldstr && string.Equals((string)i.Operand, S_SLIME, StringComparison.Ordinal));
                int ni = list.ToList().FindIndex(i => i.OpCode == OpCodes.Ldstr && string.Equals((string)i.Operand, N_GORURU, StringComparison.Ordinal));
                if (si < 0 || ni < 0 || si > ni) throw new Exception("readback: normal chain not ahead of named chain");
            }
            // reachability: the num==2 guard must branch to the num==3 guard, not past it
            {
                int gi = -1;
                for (int i = 0; i < list.Count - 2; i++)
                {
                    if (list[i].OpCode == OpCodes.Ldloc && list[i].Operand is VariableDefinition v0 && v0 == m.Body.Variables[1]
                        && list[i + 1].OpCode == OpCodes.Ldc_I4_2 && list[i + 2].OpCode == OpCodes.Bne_Un)
                    { gi = i; break; }
                }
                if (gi < 0) throw new Exception("readback: num==2 guard not found");
                var tgt = (Instruction)list[gi + 2].Operand;
                if (!(tgt.OpCode == OpCodes.Ldloc && tgt.Operand is VariableDefinition v1 && v1 == m.Body.Variables[1]
                      && tgt.Next != null && tgt.Next.OpCode == OpCodes.Ldc_I4_3 && tgt.Next.Next != null && tgt.Next.Next.OpCode == OpCodes.Bne_Un))
                    throw new Exception("readback: num==2 guard does not fall through to the num==3 guard (friend chain unreachable)");
            }
            // named chain: the num==1 guard must fall through to the num==2 guard, and the variant
            // paths must sit ahead of the boss chain
            {
                int gi = -1;
                for (int i = 0; i < list.Count - 2; i++)
                {
                    if (list[i].OpCode == OpCodes.Ldloc && list[i].Operand is VariableDefinition v0 && v0 == m.Body.Variables[1]
                        && list[i + 1].OpCode == OpCodes.Ldc_I4_1 && list[i + 2].OpCode == OpCodes.Bne_Un)
                    { gi = i; break; }
                }
                if (gi < 0) throw new Exception("readback: num==1 guard not found");
                var tgt = (Instruction)list[gi + 2].Operand;
                if (!(tgt.OpCode == OpCodes.Nop && tgt.Next != null && tgt.Next.OpCode == OpCodes.Ldloc
                      && tgt.Next.Operand is VariableDefinition v2 && v2 == m.Body.Variables[1]
                      && tgt.Next.Next != null && tgt.Next.Next.OpCode == OpCodes.Ldc_I4_2
                      && tgt.Next.Next.Next != null && tgt.Next.Next.Next.OpCode == OpCodes.Bne_Un))
                    throw new Exception("readback: num==1 guard does not fall through to the num==2 guard (boss chain unreachable)");
                int ni = list.ToList().FindIndex(i => i.OpCode == OpCodes.Ldstr && string.Equals((string)i.Operand, N_GORURU, StringComparison.Ordinal));
                int bi = list.ToList().FindIndex(i => i.OpCode == OpCodes.Ldstr && string.Equals((string)i.Operand, P1, StringComparison.Ordinal));
                if (ni < 0 || bi < 0 || ni > bi) throw new Exception("readback: named chain not ahead of boss chain");
            }
            // short-branch audit on readback offsets
            int bad2 = 0;
            foreach (var x in list)
            {
                if (x.OpCode.OperandType != OperandType.ShortInlineBrTarget) continue;
                int delta = ((Instruction)x.Operand).Offset - x.Next.Offset;
                if (delta < -128 || delta > 127) { bad2++; Console.Error.WriteLine("READBACK BAD SHORT BRANCH: " + x + " delta " + delta); }
            }
            if (bad2 != 0) throw new Exception(bad2 + " short branch(es) out of range in readback");
            Console.WriteLine("readback: OK (" + list.Count + " instr, " + paths.Length + " art paths, " + pids + " pid compares, short branches in range)");
        }
        return 0;
    }

    static bool InRange(Instruction target, Instruction start, Instruction end)
    {
        if (start == null) return false;
        var x = start;
        while (x != null && x != end)
        {
            if (x == target) return true;
            x = x.Next;
        }
        return false;
    }

    static int SizeOf(Instruction x)
    {
        int s = x.OpCode.Size;
        switch (x.OpCode.OperandType)
        {
            case OperandType.InlineNone: break;
            case OperandType.ShortInlineBrTarget:
            case OperandType.ShortInlineI:
            case OperandType.ShortInlineVar: s += 1; break;
            case OperandType.InlineVar: s += 2; break;
            case OperandType.InlineI8:
            case OperandType.InlineR: s += 8; break;
            case OperandType.InlineSwitch: s += 4 + 4 * ((Instruction[])x.Operand).Length; break;
            default: s += 4; break;
        }
        return s;
    }
}

}