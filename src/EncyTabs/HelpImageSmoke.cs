using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Reflection;
using System.Text;
using Airi2;
using Airi2.Area.CharacterSystem.PlayerControl;
using Airi2.BookSystem;
using Airi2.MultilingualSystem;
using Airi2.SaveSystems;
using Airi2.UI;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.UI;
using Object = UnityEngine.Object;

namespace GH2EncyTabs
{
    /// <summary>
    /// Boots into the loaded game, opens every help book, steps its pages and
    /// screenshots them, so the Chinese help art swap can be checked on screen.
    /// Reads the save; never writes one.
    /// </summary>
    public sealed class HelpImageSmoke : MonoBehaviour
    {
        static readonly string[] Books = { "camera", "mixer", "quest", "resurrection", "timerewind" };

        public IEnumerator Run(string root)
        {
            var sb = new StringBuilder();
            yield return StartCoroutine(EnterGame(root, sb));

            try { sb.Append("language=").Append(Multilingual.Language).Append("\r\n"); }
            catch (Exception e) { sb.Append("language err ").Append(e.Message).Append("\r\n"); }
            try { sb.Append("help_cn dir=").Append(HelpImageFixer.DirectoryForLog()).Append("\r\n"); }
            catch (Exception e) { sb.Append("dir err ").Append(e.Message).Append("\r\n"); }

            foreach (var book in Books)
            {
                HelpWindow w = null;
                try { w = HelpWindow.Load(book); }
                catch (Exception e) { sb.Append("load ").Append(book).Append(" err ").Append(e.Message).Append("\r\n"); }
                if (w == null) { sb.Append("book ").Append(book).Append(" window null\r\n"); continue; }

                sb.Append("== book ").Append(book);
                if (w.images != null)
                {
                    sb.Append(" images=").Append(w.images.Count).Append(" [");
                    for (int i = 0; i < w.images.Count; i++)
                        sb.Append(w.images[i] != null ? w.images[i].name : "null").Append(",");
                    sb.Append("]");
                }
                sb.Append("\r\n");

                for (int p = 0; p < 12; p++)
                {
                    try { w.ShowPage(); }
                    catch (Exception e) { sb.Append("  page ").Append(p).Append(" err ").Append(e.Message).Append("\r\n"); break; }
                    yield return new WaitForSecondsRealtime(0.4f);
                    if (w == null || w.image == null || w.image.sprite == null)
                    {
                        sb.Append("  page ").Append(p).Append(" window closed\r\n");
                        break;
                    }
                    var sp = w.image.sprite;
                    var tx = sp.texture;
                    sb.Append("  page ").Append(p).Append(" sprite=").Append(sp.name)
                      .Append(" tex=").Append(tx != null ? tx.name : "")
                      .Append(tx != null ? " " + tx.width + "x" + tx.height : "").Append("\r\n");
                    Shot(root, string.Format("_r66_help_live_{0}_{1}.png", book, p), sb);
                    yield return new WaitForEndOfFrame();
                }
                try { if (w != null) Object.Destroy(w.gameObject); } catch { }
                yield return new WaitForSecondsRealtime(0.25f);
            }

            File.WriteAllText(Path.Combine(root, "_r66_help_live.txt"), sb.ToString(), new UTF8Encoding(false));
            yield return new WaitForSecondsRealtime(0.3f);
            Application.Quit();
        }

        IEnumerator EnterGame(string root, StringBuilder sb)
        {
            try { sb.Append("boot scene=").Append(SceneManager.GetActiveScene().name).Append("\r\n"); }
            catch (Exception e) { sb.Append("scene err ").Append(e.Message).Append("\r\n"); }
            yield return new WaitForSecondsRealtime(1f);

            float waited = 0f;
            while (waited < 75f)
            {
                Title t = null;
                try { t = Object.FindObjectOfType<Title>(); } catch { }
                if (t != null) break;
                try
                {
                    var splash = Object.FindObjectOfType<Splash>();
                    if (splash != null) ActivateSceneAsync(splash, "operation");
                    var logo = Object.FindObjectOfType<Logo>();
                    if (logo != null) ActivateSceneAsync(logo, "operation");
                }
                catch (Exception e) { sb.Append("skip err ").Append(e.Message).Append("\r\n"); }
                yield return new WaitForSecondsRealtime(1f);
                waited += 1f;
            }
            sb.Append("title wait=").Append((int)waited).Append(" scene=").Append(SceneManager.GetActiveScene().name).Append("\r\n");
            yield return new WaitForSecondsRealtime(1.5f);

            try
            {
                var title = Object.FindObjectOfType<Title>();
                if (title != null && title.continueButton != null)
                {
                    var btn = title.continueButton.GetComponent<Button>();
                    if (btn != null) { btn.onClick.Invoke(); sb.Append("continue invoked\r\n"); }
                }
            }
            catch (Exception e) { sb.Append("continue err ").Append(e.Message).Append("\r\n"); }
            yield return new WaitForSecondsRealtime(3f);

            try
            {
                var sfw = Object.FindObjectOfType<SaveFileWindow>();
                if (sfw != null && sfw.gameObject.activeInHierarchy)
                {
                    foreach (var s in Resources.FindObjectsOfTypeAll<SaveSlot>())
                    {
                        if (s == null || s.gameObject == null || !s.gameObject.scene.IsValid()) continue;
                        if (!s.gameObject.activeInHierarchy) continue;
                        int idx = GetIntField(s, "m_index");
                        if (idx >= 0 && SaveFileManager.ExistsSaveData(idx)) { s.Load(); sb.Append("slot load=").Append(idx).Append("\r\n"); break; }
                    }
                }
                else
                {
                    var kari = Object.FindObjectOfType<KariGameStarter>();
                    if (kari != null)
                    {
                        int idx = -1;
                        for (int i = 0; i < 32; i++) if (SaveFileManager.ExistsSaveData(i)) { idx = i; break; }
                        if (idx >= 0) { kari.loadIndex = idx; kari.SubmitLoadGame(); sb.Append("direct load=").Append(idx).Append("\r\n"); }
                    }
                }
            }
            catch (Exception e) { sb.Append("load err ").Append(e.Message).Append("\r\n"); }

            float t0 = Time.realtimeSinceStartup;
            while (Time.realtimeSinceStartup - t0 < 90f)
            {
                bool ready = false;
                try { ready = Player.Instance != null && GameUIManager.Instance != null; } catch { }
                if (ready) break;
                yield return new WaitForSecondsRealtime(1f);
            }
            sb.Append("player wait=").Append((int)(Time.realtimeSinceStartup - t0)).Append("\r\n");
            yield return new WaitForSecondsRealtime(6f);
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
                return f == null ? -1 : Convert.ToInt32(f.GetValue(obj));
            }
            catch { return -1; }
        }

        static void Shot(string root, string name, StringBuilder sb)
        {
            try
            {
                ScreenCapture.CaptureScreenshot(Path.Combine(root, name));
                sb.Append("  shot ").Append(name).Append("\r\n");
            }
            catch (Exception e) { sb.Append("  shot err ").Append(e.Message).Append("\r\n"); }
        }
    }
}
