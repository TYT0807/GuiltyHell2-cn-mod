using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Reflection;
using System.Text;
using Airi2;
using Airi2.Area.CharacterSystem.PlayerControl;
using Airi2.SaveSystems;
using Airi2.UI;
using TMPro;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.UI;
using Object = UnityEngine.Object;

namespace GH2EncyTabs
{
    public sealed class LivePlaySmoke : MonoBehaviour
    {
        static readonly string[] ShotNames =
        {
            "_r65_live_00_title.png",
            "_r65_live_01_ingame.png",
            "_r65_live_02_menu.png",
            "_r65_live_03_hwindow.png"
        };

        public IEnumerator Run(string root)
        {
            var sb = new StringBuilder();
            try { sb.Append("boot scene=").Append(SceneManager.GetActiveScene().name).Append("\r\n"); }
            catch (Exception e) { sb.Append("scene err ").Append(e.Message).Append("\r\n"); }
            yield return new WaitForSecondsRealtime(1f);

            float titleWait = 0f;
            while (titleWait < 75f)
            {
                Title titleNow = null;
                try { titleNow = Object.FindObjectOfType<Title>(); } catch { }
                if (titleNow != null) break;
                try
                {
                    var splash = Object.FindObjectOfType<Splash>();
                    if (splash != null)
                    {
                        ActivateSceneAsync(splash, "operation");
                        sb.Append("skip splash at ").Append((int)titleWait).Append("s\r\n");
                    }
                    var logo = Object.FindObjectOfType<Logo>();
                    if (logo != null)
                    {
                        ActivateSceneAsync(logo, "operation");
                        sb.Append("skip logo at ").Append((int)titleWait).Append("s\r\n");
                    }
                }
                catch (Exception e) { sb.Append("skip err ").Append(e.Message).Append("\r\n"); }
                yield return new WaitForSecondsRealtime(1f);
                titleWait += 1f;
            }
            sb.Append("title wait seconds=").Append((int)titleWait).Append(" scene=").Append(SceneManager.GetActiveScene().name).Append("\r\n");
            yield return new WaitForSecondsRealtime(1.5f);

            Shot(root, ShotNames[0], sb);
            DumpVisible(sb, "title", 100);

            bool started = false;
            try
            {
                var title = Object.FindObjectOfType<Title>();
                sb.Append("Title found=").Append(title != null).Append("\r\n");
                if (title != null && title.continueButton != null)
                {
                    var btn = title.continueButton.GetComponent<Button>();
                    if (btn != null)
                    {
                        int n = btn.onClick.GetPersistentEventCount();
                        sb.Append("continue onClick persistent=").Append(n).Append("\r\n");
                        for (int i = 0; i < n; i++)
                        {
                            sb.Append("  call ").Append(i).Append(": target=")
                              .Append(btn.onClick.GetPersistentTarget(i))
                              .Append(" method=").Append(btn.onClick.GetPersistentMethodName(i)).Append("\r\n");
                        }
                        btn.onClick.Invoke();
                        started = true;
                        sb.Append("continue invoked\r\n");
                    }
                    else sb.Append("continue has no Button\r\n");
                }
            }
            catch (Exception e) { sb.Append("continue err ").Append(e).Append("\r\n"); }

            yield return new WaitForSecondsRealtime(3f);

            try
            {
                var sfw = Object.FindObjectOfType<SaveFileWindow>();
                sb.Append("SaveFileWindow=").Append(sfw != null).Append("\r\n");
                if (sfw != null && sfw.gameObject.activeInHierarchy)
                {
                    DumpVisible(sb, "loadwin", 60);
                    var slots = Resources.FindObjectsOfTypeAll<SaveSlot>();
                    SaveSlot pick = null;
                    int pickIndex = -1;
                    foreach (var s in slots)
                    {
                        if (s == null || s.gameObject == null || !s.gameObject.scene.IsValid()) continue;
                        if (!s.gameObject.activeInHierarchy) continue;
                        int idx = GetIntField(s, "m_index");
                        bool exists = idx >= 0 && SaveFileManager.ExistsSaveData(idx);
                        sb.Append("slot ").Append(idx).Append(" exists=").Append(exists).Append("\r\n");
                        if (exists) { pick = s; pickIndex = idx; break; }
                    }
                    if (pick != null)
                    {
                        sb.Append("slot load idx=").Append(pickIndex).Append("\r\n");
                        pick.Load();
                        started = true;
                    }
                }
                else
                {
                    var kari = Object.FindObjectOfType<KariGameStarter>();
                    sb.Append("KariGameStarter=").Append(kari != null).Append("\r\n");
                    if (kari != null)
                    {
                        int idx = -1;
                        for (int i = 0; i < 32; i++)
                            if (SaveFileManager.ExistsSaveData(i)) { idx = i; break; }
                        sb.Append("direct load idx=").Append(idx).Append("\r\n");
                        if (idx >= 0)
                        {
                            kari.loadIndex = idx;
                            kari.SubmitLoadGame();
                            started = true;
                        }
                    }
                }
            }
            catch (Exception e) { sb.Append("load err ").Append(e).Append("\r\n"); }

            sb.Append("started=").Append(started).Append("\r\n");

            float t0 = Time.realtimeSinceStartup;
            while (Time.realtimeSinceStartup - t0 < 90f)
            {
                bool ready = false;
                try { ready = Player.Instance != null && GameUIManager.Instance != null; }
                catch { }
                if (ready) break;
                yield return new WaitForSecondsRealtime(1f);
            }
            sb.Append("wait player seconds=").Append((int)(Time.realtimeSinceStartup - t0)).Append("\r\n");

            yield return new WaitForSecondsRealtime(6f);
            try { sb.Append("game scene=").Append(SceneManager.GetActiveScene().name).Append("\r\n"); }
            catch (Exception e) { sb.Append("scene2 err ").Append(e.Message).Append("\r\n"); }
            Shot(root, ShotNames[1], sb);
            DumpVisible(sb, "ingame", 140);

            try
            {
                if (MenuController.instance != null)
                {
                    MenuController.instance.Open();
                    sb.Append("menu opened\r\n");
                }
                else sb.Append("MenuController.instance null\r\n");
            }
            catch (Exception e) { sb.Append("menu err ").Append(e).Append("\r\n"); }
            yield return new WaitForSecondsRealtime(2.5f);
            Shot(root, ShotNames[2], sb);
            DumpVisible(sb, "menu", 140);
            try { if (MenuController.instance != null) MenuController.instance.CloseIfOpened(); }
            catch (Exception e) { sb.Append("menu close err ").Append(e).Append("\r\n"); }

            yield return new WaitForSecondsRealtime(1.2f);
            try
            {
                GameUIManager.Instance.ShowHWindow();
                sb.Append("hwindow opened\r\n");
            }
            catch (Exception e) { sb.Append("hwindow err ").Append(e).Append("\r\n"); }
            yield return new WaitForSecondsRealtime(2.5f);
            Shot(root, ShotNames[3], sb);
            DumpVisible(sb, "hwin", 140);

            try { sb.Append("save files: ").Append(string.Join(", ", SaveFileManager.LoadAllSaveDataHeader().Length.ToString())).Append("\r\n"); }
            catch (Exception e) { sb.Append("savefiles err ").Append(e.Message).Append("\r\n"); }

            File.WriteAllText(Path.Combine(root, "_r65_live.txt"), sb.ToString(), new UTF8Encoding(false));
            yield return new WaitForSecondsRealtime(0.3f);
            Application.Quit();
        }

        static void ActivateSceneAsync(object comp, string fieldName)
        {
            var f = comp.GetType().GetField(fieldName, BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public);
            if (f == null) return;
            var op = f.GetValue(comp) as AsyncOperation;
            if (op != null) op.allowSceneActivation = true;
        }

        static int GetIntField(object obj, string name)
        {
            try
            {
                var f = obj.GetType().GetField(name, BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public);
                if (f == null) return -1;
                return Convert.ToInt32(f.GetValue(obj));
            }
            catch { return -1; }
        }

        static void Shot(string root, string name, StringBuilder sb)
        {
            try
            {
                ScreenCapture.CaptureScreenshot(Path.Combine(root, name));
                sb.Append("shot ").Append(name).Append("\r\n");
            }
            catch (Exception e) { sb.Append("shot err ").Append(e.Message).Append("\r\n"); }
        }

        static void DumpVisible(StringBuilder sb, string tag, int max)
        {
            int shown = 0, total = 0, kanaCount = 0, latinCount = 0;
            try
            {
                foreach (var t in Resources.FindObjectsOfTypeAll<TMP_Text>())
                {
                    if (t == null || t.gameObject == null || !t.gameObject.scene.IsValid()) continue;
                    if (!t.isActiveAndEnabled) continue;
                    string s = t.text;
                    if (string.IsNullOrEmpty(s)) continue;
                    total++;
                    bool kana = HasKana(s);
                    bool latin = HasLatinRun(s);
                    if (kana) kanaCount++;
                    if (latin) latinCount++;
                    if ((kana || latin) && shown < max)
                    {
                        sb.Append(tag).Append(" TMP ").Append(PathOf(t.transform)).Append(" font=")
                          .Append(t.font != null ? t.font.name : "").Append(" text=").Append(Flat(s)).Append("\r\n");
                        shown++;
                    }
                }
                foreach (var t in Resources.FindObjectsOfTypeAll<Text>())
                {
                    if (t == null || t.gameObject == null || !t.gameObject.scene.IsValid()) continue;
                    if (!t.isActiveAndEnabled) continue;
                    string s = t.text;
                    if (string.IsNullOrEmpty(s)) continue;
                    total++;
                    bool kana = HasKana(s);
                    bool latin = HasLatinRun(s);
                    if (kana) kanaCount++;
                    if (latin) latinCount++;
                    if ((kana || latin) && shown < max)
                    {
                        sb.Append(tag).Append(" TXT ").Append(PathOf(t.transform)).Append(" font=")
                          .Append(t.font != null ? t.font.name : "").Append(" text=").Append(Flat(s)).Append("\r\n");
                        shown++;
                    }
                }
            }
            catch (Exception e) { sb.Append(tag).Append(" dump err ").Append(e.Message).Append("\r\n"); }
            sb.Append(tag).Append(" summary total=").Append(total).Append(" kana=").Append(kanaCount)
              .Append(" latin=").Append(latinCount).Append(" shown=").Append(shown).Append("\r\n");
        }

        static bool HasKana(string s)
        {
            for (int i = 0; i < s.Length; i++)
            {
                char c = s[i];
                if (c >= '\u3040' && c <= '\u309F') return true;
                if (c >= '\u30A0' && c <= '\u30FF') return true;
                if (c >= '\uFF66' && c <= '\uFF9D') return true;
            }
            return false;
        }

        static bool HasLatinRun(string s)
        {
            int run = 0;
            for (int i = 0; i < s.Length; i++)
            {
                char c = s[i];
                if ((c >= 'A' && c <= 'Z') || (c >= 'a' && c <= 'z')) { run++; if (run >= 3) return true; }
                else run = 0;
            }
            return false;
        }

        static string Flat(string s)
        {
            if (s == null) return "";
            s = s.Replace("\r", "\\r").Replace("\n", "\\n");
            return s.Length > 160 ? s.Substring(0, 160) + "..." : s;
        }

        static string PathOf(Transform t)
        {
            var parts = new List<string>();
            var cur = t;
            int guard = 0;
            while (cur != null && guard++ < 20) { parts.Add(cur.name); cur = cur.parent; }
            parts.Reverse();
            return string.Join("/", parts.ToArray());
        }
    }
}
