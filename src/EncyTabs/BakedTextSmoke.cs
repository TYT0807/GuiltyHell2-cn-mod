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
    /// Boots into the loaded game, proves that the _tex_cn repaints actually
    /// reach live sprites, and screenshots them. Reads the save; never writes one.
    ///
    /// The town signage lives in sharedassets that the loaded area does not pull
    /// in, so the proof cannot rely on walking what happens to be on screen: the
    /// probe mounts original sprites on its own renderers, runs the fixer pass by
    /// hand and checks that the sprite and its geometry came across unchanged.
    /// </summary>
    public sealed class BakedTextSmoke : MonoBehaviour
    {
        public IEnumerator Run(string root)
        {
            var sb = new StringBuilder();
            sb.Append("dir=").Append(BakedTextFixer.DirectoryForLog()).Append("\r\n");
            yield return StartCoroutine(EnterGame(root, sb));
            try { sb.Append("language=").Append(Multilingual.Language).Append("\r\n"); }
            catch (Exception e) { sb.Append("language err ").Append(e.Message).Append("\r\n"); }
            yield return new WaitForSecondsRealtime(2f);

            try { sb.Append("scene=").Append(SceneManager.GetActiveScene().name).Append("\r\n"); }
            catch (Exception e) { sb.Append("scene err ").Append(e.Message).Append("\r\n"); }

            PartNames(sb);
            Audit(sb);
            Shot(root, "_r68_live_00_field.png", sb);

            var probes = Probe(sb);
            yield return new WaitForSecondsRealtime(0.2f);
            Shot(root, "_r68_live_01_probe.png", sb);
            yield return new WaitForSecondsRealtime(0.3f);
            foreach (var o in probes) if (o != null) Object.Destroy(o);
            yield return new WaitForSecondsRealtime(0.2f);
            Shot(root, "_r68_live_02_field.png", sb);

            var p1 = Popup("Critical", sb);
            yield return new WaitForSecondsRealtime(0.5f);
            Shot(root, "_r68_live_03_critical.png", sb);
            if (p1 != null) Object.Destroy(p1);

            File.WriteAllText(Path.Combine(root, "_r68_baked.txt"), sb.ToString(), new UTF8Encoding(false));
            yield return new WaitForSecondsRealtime(0.4f);
            Application.Quit();
        }

        // ----------------------------------------------------------------------
        // evidence
        // ----------------------------------------------------------------------

        void PartNames(StringBuilder sb)
        {
            try
            {
                var hits = new List<string>();
                foreach (var go in Resources.FindObjectsOfTypeAll<GameObject>())
                {
                    if (go == null) continue;
                    var n = go.name;
                    if (n.Length == 0 || n.Length > 40) continue;
                    if (!(n.IndexOf("ritical", StringComparison.Ordinal) >= 0
                          || n.IndexOf("iss", StringComparison.Ordinal) >= 0
                          || n.IndexOf("amage", StringComparison.Ordinal) >= 0
                          || n.IndexOf("Number", StringComparison.Ordinal) >= 0)) continue;
                    hits.Add(n + (go.scene.IsValid() ? "" : " [asset]"));
                    if (hits.Count >= 20) break;
                }
                sb.Append("popup name candidates: ").Append(hits.Count == 0 ? "none" : string.Join(" / ", hits)).Append("\r\n");
            }
            catch (Exception e) { sb.Append("partnames err ").Append(e.Message).Append("\r\n"); }
        }

        void Audit(StringBuilder sb)
        {
            var keys = new List<string>();
            try
            {
                foreach (var f in Directory.GetFiles(BakedTextFixer.DirPath(), "*.png"))
                    keys.Add(Path.GetFileNameWithoutExtension(f));
            }
            catch (Exception e) { sb.Append("keys err ").Append(e.Message).Append("\r\n"); return; }
            keys.Sort(StringComparer.Ordinal);

            Sprite[] allSpr;
            try { allSpr = Resources.FindObjectsOfTypeAll<Sprite>(); }
            catch { allSpr = new Sprite[0]; }
            var srs = Resources.FindObjectsOfTypeAll<SpriteRenderer>();
            var imgs = Resources.FindObjectsOfTypeAll<Image>();

            for (int k = 0; k < keys.Count; k++)
            {
                var key = keys[k];
                int spr = 0, users = 0, swapped = 0;
                for (int i = 0; i < allSpr.Length; i++)
                {
                    var s = allSpr[i];
                    if (s == null || s.texture == null) continue;
                    if (s.texture.name != key && s.texture.name != key + "_cn") continue;
                    spr++;
                    // one geometry line per key is enough to check the cut
                    if (spr == 1)
                        sb.Append("   geom ").Append(s.name).Append(" rect=").Append(s.rect)
                          .Append(" texRect=").Append(s.textureRect).Append(" pivot=").Append(s.pivot)
                          .Append(" bounds=").Append(s.bounds).Append(" ppu=").Append(s.pixelsPerUnit)
                          .Append(" tex=").Append(s.texture.width).Append("x").Append(s.texture.height)
                          .Append(" uv=").Append(Uv(s, 0)).Append(Uv(s, 1)).Append(Uv(s, 2)).Append(Uv(s, 3))
                          .Append("\r\n");
                }
                for (int i = 0; i < srs.Length; i++)
                {
                    var sr = srs[i];
                    if (sr == null || sr.sprite == null || sr.sprite.texture == null) continue;
                    var t = sr.sprite.texture.name;
                    if (t == key) users++;
                    else if (t == key + "_cn") { users++; swapped++; }
                }
                for (int i = 0; i < imgs.Length; i++)
                {
                    var im = imgs[i];
                    if (im == null || im.sprite == null || im.sprite.texture == null) continue;
                    var t = im.sprite.texture.name;
                    if (t == key) users++;
                    else if (t == key + "_cn") { users++; swapped++; }
                }
                sb.Append("KEY ").Append(key).Append(" spr=").Append(spr)
                  .Append(" users=").Append(users).Append(" swapped=").Append(swapped).Append("\r\n");
            }
        }

        /// <summary>
        /// Mounts one original sprite per repaint, runs the fixer pass by hand,
        /// and reports whether the replacement carries the repaint with the same
        /// geometry. Returns the probe objects so the caller can take them down.
        /// </summary>
        List<GameObject> Probe(StringBuilder sb)
        {
            var made = new List<GameObject>();
            var renderers = new List<SpriteRenderer>();
            try
            {
                var keys = new List<string>();
                foreach (var f in Directory.GetFiles(BakedTextFixer.DirPath(), "*.png"))
                    keys.Add(Path.GetFileNameWithoutExtension(f));
                keys.Sort(StringComparer.Ordinal);

                var picked = new List<Sprite>();
                foreach (var key in keys)
                {
                    var byRatio = new List<Sprite>();
                    foreach (var s in Resources.FindObjectsOfTypeAll<Sprite>())
                    {
                        if (s == null || s.texture == null || s.texture.name != key) continue;
                        if (s.rect.width < 8f || s.rect.height < 8f) continue;
                        byRatio.Add(s);
                    }
                    // prefer short wide cells: that is where the text is
                    byRatio.Sort((a, b) => (b.rect.width / Mathf.Max(1f, b.rect.height))
                        .CompareTo(a.rect.width / Mathf.Max(1f, a.rect.height)));
                    for (int i = 0; i < byRatio.Count && i < 2; i++) picked.Add(byRatio[i]);
                }
                sb.Append("probe picked=").Append(picked.Count).Append("\r\n");
                if (picked.Count == 0) return made;

                var camGo = new GameObject("GH2BakedCam");
                var cam = camGo.AddComponent<Camera>();
                cam.orthographic = true;
                cam.orthographicSize = 5f;
                cam.clearFlags = CameraClearFlags.Depth;
                cam.depth = 32000f;
                camGo.transform.position = new Vector3(0f, 0f, -10f);
                made.Add(camGo);

                var rootGo = new GameObject("GH2BakedProbes");
                made.Add(rootGo);

                for (int i = 0; i < picked.Count; i++)
                {
                    var orig = picked[i];
                    var go = new GameObject("GH2Probe" + i, typeof(SpriteRenderer));
                    go.transform.SetParent(rootGo.transform, false);
                    var col = i % 4;
                    var row = i / 4;
                    go.transform.localPosition = new Vector3((col - 1.5f) * 3.4f, -row * 2.4f, 0f);
                    var sr = go.GetComponent<SpriteRenderer>();
                    sr.sprite = orig;
                    sr.sortingOrder = 32000;
                    made.Add(go);
                    renderers.Add(sr);
                    sb.Append("PROBE ").Append(orig.name).Append(" tex=").Append(orig.texture.name)
                      .Append(" rect=").Append(orig.rect).Append(" bounds=").Append(orig.bounds)
                      .Append(" uv=").Append(Uv(orig, 0)).Append(Uv(orig, 1)).Append(Uv(orig, 2)).Append(Uv(orig, 3))
                      .Append("\r\n");
                }

                BakedTextFixer.Swapped = 0;
                BakedTextFixer.Pack();
                BakedTextFixer.Pass();
                sb.Append("atlas overwritten=").Append(BakedTextFixer.WrittenCount).Append("\r\n");
                for (int i = 0; i < renderers.Count; i++)
                {
                    var now = renderers[i].sprite;
                    var was = picked[i];
                    if (now == null) { sb.Append("   -> null\r\n"); continue; }
                    var shift = now.bounds.center - was.bounds.center;
                    sb.Append("   -> tex=").Append(now.texture == null ? "?" : now.texture.name)
                      .Append(" bounds=").Append(now.bounds)
                      .Append(" shift=").Append(shift.magnitude)
                      .Append(" size=" + (now.rect.size - was.rect.size).magnitude).Append("\r\n");
                }
                sb.Append("probe swapped=").Append(BakedTextFixer.Swapped).Append("\r\n");
            }
            catch (Exception e) { sb.Append("probe err ").Append(e.Message).Append("\r\n"); }
            return made;
        }

        GameObject Popup(string part, StringBuilder sb)
        {
            try
            {
                var rt = Type.GetType("Airi2.ResourceManager, Assembly-CSharp");
                if (rt == null) { sb.Append("popup no ResourceManager\r\n"); return null; }
                MethodInfo mi = null;
                foreach (var m in rt.GetMethods(BindingFlags.Public | BindingFlags.Static | BindingFlags.NonPublic | BindingFlags.InvokeMethod))
                    if (m.Name == "LoadUIPart" && m.GetParameters().Length == 1 && m.GetParameters()[0].ParameterType == typeof(string)) { mi = m; break; }
                if (mi == null) { sb.Append("popup no LoadUIPart\r\n"); return null; }
                var prefab = mi.Invoke(null, new object[] { part }) as GameObject;
                if (prefab == null) { sb.Append("popup ").Append(part).Append(" null\r\n"); return null; }
                var canvas = Object.FindObjectOfType<Canvas>();
                if (canvas == null)
                {
                    var go0 = new GameObject("GH2BakedCanvas");
                    var cc = go0.AddComponent<Canvas>();
                    cc.overrideSorting = true;
                    cc.sortingOrder = 32000;
                    canvas = cc;
                }
                var go = Object.Instantiate(prefab, canvas.transform, false);
                go.name = "GH2BakedPopup";
                var im = go.GetComponentInChildren<Image>(true);
                if (im != null && im.sprite != null)
                {
                    sb.Append("popup ").Append(part).Append(" image sprite=").Append(im.sprite.name)
                      .Append(" tex=").Append(im.sprite.texture.name).Append(" rect=").Append(im.sprite.rect).Append("\r\n");
                }
                else
                {
                    var sr = go.GetComponentInChildren<SpriteRenderer>(true);
                    if (sr == null || sr.sprite == null)
                    {
                        sb.Append("popup ").Append(part).Append(" no graphic\r\n");
                        Object.Destroy(go);
                        return null;
                    }
                    sb.Append("popup ").Append(part).Append(" sprite renderer=").Append(sr.sprite.name)
                      .Append(" tex=").Append(sr.sprite.texture.name).Append(" rect=").Append(sr.sprite.rect).Append("\r\n");
                }
                go.SetActive(true);
                return go;
            }
            catch (Exception e) { sb.Append("popup ").Append(part).Append(" err ").Append(e.Message).Append("\r\n"); }
            return null;
        }

        // ----------------------------------------------------------------------
        // boot
        // ----------------------------------------------------------------------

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

        static string Uv(Sprite s, int i)
        {
            try
            {
                var u = s.uv;
                return i < u.Length ? u[i].x.ToString("F3") + "," + u[i].y.ToString("F3") + " " : "?";
            }
            catch { return "err"; }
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
