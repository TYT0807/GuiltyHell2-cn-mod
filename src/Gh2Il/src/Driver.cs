using System;
using System.Collections.Generic;
using System.IO;
using System.Security.Cryptography;

namespace Gh2Il
{
    // Ordered driver for the Assembly-CSharp IL patches.
    //
    //   gh2il apply <ManagedDir> <InputDll> <OutputDll> [--expect <sha256>]
    //   gh2il inspect <ManagedDir> <InputDll>
    //
    // Exit codes: 0 wrote the output, 2 unreadable arguments, 4 the version gate refused,
    // 6 the input already carries the GH2EncyTabs reference (the chain ran on it before), and any
    // other non-zero value is the failing stage's own code. No failure path writes the output.
    //
    // Stage order is fixed by the IL each stage assumes:
    //   S1  friend self-labels (NotifyStatusData + Show's friend route)  -> appends a local to Show,
    //       so Show goes 12 -> 13 locals. S5 hard-gates on 13, therefore S1 must precede it.
    //   S2, S4  touch other types; they must simply come after S1 so a failed earlier stage aborts.
    //   S3  image.enabled guard, anchored on the last Image::set_sprite in Show.
    //   S5  portrait override chain inserted immediately before `image.sprite = sprite2`; it must
    //       run after S3 because S3 sits between the chain anchor and set_sprite.
    //   S6  prepends instructions to Awake/Show/OpenMinimap, which invalidates every positional
    //       anchor the earlier stages read, so it runs last.
    internal static class Driver
    {
        delegate int Stage(string[] args);

        static readonly Stage[] Stages =
        {
            S1.Program.Run, S2.Program.Run, S3.Program.Run, S4.Program.Run, S5.Program.Run, S6.Program.Run,
        };

        static readonly string[] StageNames =
        {
            "S1 friend-row self-labels",
            "S2 first-sex partner name",
            "S3 stale portrait (image.enabled)",
            "S4 Eleanore PersonalId -> nameKey",
            "S5 encyclopedia portrait overrides",
            "S6 GH2EncyTabs hook sites",
        };

        [STAThread]
        static int Main(string[] argv)
        {
            Console.OutputEncoding = System.Text.Encoding.UTF8;
            var rest = new List<string>(argv);
            string expect = Opt(ref rest, "--expect");

            if (rest.Count < 2)
            {
                Console.Error.WriteLine("usage: gh2il apply <ManagedDir> <InputDll> <OutputDll> [--expect sha256]");
                Console.Error.WriteLine("       gh2il inspect <ManagedDir> <InputDll>");
                return 64;
            }
            string mode = rest[0];
            string managed = Path.GetFullPath(rest[1]);
            string input = Path.GetFullPath(rest[2]);

            if (!Directory.Exists(managed)) { Fail("Managed directory not found: " + managed); return 2; }
            if (!File.Exists(input)) { Fail("assembly not found: " + input); return 2; }

            if (mode == "inspect")
            {
                Console.WriteLine("input  : " + input);
                Console.WriteLine("sha256 : " + Sha256(input));
                Console.WriteLine("stages : run `apply` against a pristine copy to see the per-stage report");
                return 0;
            }
            if (mode != "apply") { Fail("unknown mode: " + mode); return 64; }

            if (expect != null)
            {
                // The installer hands us a temporary copy whose #US heap it has already rewritten
                // (equal-length literal swaps), so hashing that copy says nothing about the game's
                // version. Gate on the assembly that is actually installed in Managed/, which is
                // what the copy was made from.
                string gateFile = Path.Combine(managed, Path.GetFileName(input));
                if (!File.Exists(gateFile)) gateFile = input;
                string actual = Sha256(gateFile);
                if (!string.Equals(actual, expect, StringComparison.OrdinalIgnoreCase))
                {
                    Fail("the assembly does not match the version this MOD supports.");
                    Fail("  checked " + gateFile);
                    Fail("  expected sha256 " + expect);
                    Fail("  found    sha256 " + actual);
                    Fail("  If the game is already patched, restore it first, then install again.");
                    return 4;
                }
                Console.WriteLine("version gate: ok");
            }
            else
            {
                Console.WriteLine("version gate: SKIPPED (no --expect supplied)");
            }

            // S6 adds an assembly reference to the helper, so a copy that already carries it has
            // been through this chain. Re-running would nest the injected calls; refuse instead.
            if (HasHelperReference(input))
            {
                Fail("this assembly already carries the GH2EncyTabs reference - the IL chain ran on it before.");
                Fail("nothing has been written; the game files are untouched.");
                return 6;
            }

            string outDir = Path.GetDirectoryName(Path.GetFullPath(rest.Count > 3 ? rest[3] : input + ".gh2mod.dll"));
            Directory.CreateDirectory(outDir);
            string work = Path.Combine(Path.GetTempPath(), "gh2il-" + Guid.NewGuid().ToString("N").Substring(0, 8));
            Directory.CreateDirectory(work);

            try
            {
                string current = input;
                for (int i = 0; i < Stages.Length; i++)
                {
                    string next = Path.Combine(work, "stage" + (i + 1) + ".dll");
                    Console.WriteLine("--- " + StageNames[i]);
                    // S6 keeps the (managedDir, input, output) order it was written with; the other
                    // five take (input, output, managedDir).
                    string[] stageArgs = i == 5
                        ? new[] { managed, current, next }
                        : new[] { current, next, managed };
                    int rc;
                    try
                    {
                        rc = Stages[i](stageArgs);
                    }
                    catch (Exception e)
                    {
                        Fail(StageNames[i] + " threw: " + e.Message);
                        Fail("nothing has been written; the game files are untouched.");
                        return 5;
                    }
                    if (rc != 0)
                    {
                        Fail(StageNames[i] + " failed with exit code " + rc);
                        Fail("nothing has been written; the game files are untouched.");
                        return rc;
                    }
                    current = next;
                }

                string final = Path.GetFullPath(rest.Count > 3 ? rest[3] : input + ".gh2mod.dll");
                File.Copy(current, final, true);
                Console.WriteLine("output : " + final);
                Console.WriteLine("sha256 : " + Sha256(final));
                Console.WriteLine("all 6 stages applied");
                return 0;
            }
            finally
            {
                try { Directory.Delete(work, true); } catch { }
            }
        }

        static string Opt(ref List<string> argv, string name)
        {
            for (int i = 0; i < argv.Count; i++)
            {
                if (argv[i] == name && i + 1 < argv.Count)
                {
                    string v = argv[i + 1];
                    argv.RemoveAt(i + 1);
                    argv.RemoveAt(i);
                    return v;
                }
            }
            return null;
        }

        static void Fail(string msg) { Console.Error.WriteLine("FATAL: " + msg); }

        static bool HasHelperReference(string path)
        {
            try
            {
                var rp = new Mono.Cecil.ReaderParameters { ReadWrite = false, ReadSymbols = false };
                using (var asm = Mono.Cecil.AssemblyDefinition.ReadAssembly(path, rp))
                {
                    foreach (var r in asm.MainModule.AssemblyReferences)
                        if (r.Name == "GH2EncyTabs") return true;
                }
                return false;
            }
            catch (Exception)
            {
                // an unreadable input fails later, inside the first stage, with a better message
                return false;
            }
        }

        static string Sha256(string path)
        {
            using (var s = SHA256.Create())
            using (var f = File.OpenRead(path))
            {
                var b = s.ComputeHash(f);
                return BitConverter.ToString(b).Replace("-", "").ToLowerInvariant();
            }
        }
    }
}
