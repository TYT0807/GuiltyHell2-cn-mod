using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Text;
using TMPro;
using UnityEngine;
using UnityEngine.UI;
using Object = UnityEngine.Object;

namespace GH2EncyTabs
{
    public sealed class UiTextAudit : MonoBehaviour
    {
        public IEnumerator Run(string root)
        {
            yield return new WaitForSeconds(1.5f);
            var sb = new StringBuilder();
            int prefabs = 0, texts = 0, latin = 0;

            sb.Append("=== scene texts ===\r\n");
            try { ScanScene(sb, ref texts, ref latin); }
            catch (Exception e) { sb.Append("!! scene ").Append(e).Append("\r\n"); }

            var holder = new GameObject("GH2EncyTabsAuditHolder");
            holder.SetActive(false);
            Object.DontDestroyOnLoad(holder);

            GameObject[] all = null;
            try { all = Resources.LoadAll<GameObject>("UI"); }
            catch (Exception e) { sb.Append("!! LoadAll ").Append(e).Append("\r\n"); }

            if (all != null)
            {
                foreach (var prefab in all)
                {
                    if (prefab == null) continue;
                    prefabs++;
                    GameObject go = null;
                    try { go = Object.Instantiate(prefab, holder.transform); }
                    catch (Exception e) { sb.Append("!! inst ").Append(prefab.name).Append(" ").Append(e.GetType().Name).Append("\r\n"); continue; }
                    try
                    {
                        sb.Append("=== ").Append(prefab.name).Append("\r\n");
                        ScanGo(sb, go.transform, go, ref texts, ref latin);
                    }
                    catch (Exception e) { sb.Append("!! scan ").Append(prefab.name).Append(" ").Append(e.GetType().Name).Append("\r\n"); }
                    Object.DestroyImmediate(go);
                    yield return null;
                }
            }

            sb.Insert(0, "prefabs=" + prefabs + " texts=" + texts + " latin=" + latin + "\r\n");
            File.WriteAllText(Path.Combine(root, "_uitextaudit.txt"), sb.ToString(), new UTF8Encoding(false));
            Hooks.Info("uitextaudit done prefabs=" + prefabs + " texts=" + texts + " latin=" + latin);
            yield return new WaitForSeconds(0.2f);
            Application.Quit();
        }

        static void ScanScene(StringBuilder sb, ref int texts, ref int latin)
        {
            var seen = new HashSet<int>();
            foreach (var t in Resources.FindObjectsOfTypeAll<TextMeshProUGUI>())
            {
                if (t == null || t.gameObject == null) continue;
                if (!t.gameObject.scene.IsValid()) continue;
                if (!seen.Add(t.GetInstanceID())) continue;
                Emit(sb, "TMP", t.transform, t.text, t.font != null ? t.font.name : "", ref texts, ref latin);
            }
            foreach (var t in Resources.FindObjectsOfTypeAll<Text>())
            {
                if (t == null || t.gameObject == null) continue;
                if (!t.gameObject.scene.IsValid()) continue;
                if (!seen.Add(t.GetInstanceID())) continue;
                Emit(sb, "TXT", t.transform, t.text, t.font != null ? t.font.name : "", ref texts, ref latin);
            }
        }

        static void ScanGo(StringBuilder sb, Transform tr, GameObject root, ref int texts, ref int latin)
        {
            foreach (var t in root.GetComponentsInChildren<TMP_Text>(true))
            {
                if (t == null) continue;
                Emit(sb, "TMP", t.transform, t.text, t.font != null ? t.font.name : "", ref texts, ref latin, tr);
            }
            foreach (var t in root.GetComponentsInChildren<Text>(true))
            {
                if (t == null) continue;
                Emit(sb, "TXT", t.transform, t.text, t.font != null ? t.font.name : "", ref texts, ref latin, tr);
            }
            var img = root.GetComponentsInChildren<Image>(true);
            foreach (var im in img)
            {
                if (im == null || im.sprite == null) continue;
                string sn = im.sprite.name;
                if (sn.IndexOf("skip", StringComparison.OrdinalIgnoreCase) >= 0)
                {
                    var mat = im.material;
                    sb.Append("IMG ").Append(Rel(tr, im.transform)).Append(" sprite=").Append(sn)
                      .Append(" color=").Append(im.color).Append(" mat=").Append(mat != null ? mat.name : "")
                      .Append(" shader=").Append(mat != null && mat.shader != null ? mat.shader.name : "")
                      .Append(" act=").Append(ActiveChain(im.transform, tr)).Append("\r\n");
                }
            }
        }

        static int ActiveChain(Transform t, Transform root)
        {
            int act = 1;
            var cur = t;
            int guard = 0;
            while (cur != null && guard++ < 40)
            {
                if (!cur.gameObject.activeSelf) act = 0;
                if (cur == root) break;
                cur = cur.parent;
            }
            return act;
        }

        static void Emit(StringBuilder sb, string kind, Transform tr, string text, string font, ref int texts, ref int latin, Transform stop = null)
        {
            if (string.IsNullOrEmpty(text)) return;
            texts++;
            string flat = text.Replace("\r", "\\r").Replace("\n", "\\n");
            bool hasLatin = false;
            int run = 0;
            for (int i = 0; i < flat.Length; i++)
            {
                char c = flat[i];
                if ((c >= 'A' && c <= 'Z') || (c >= 'a' && c <= 'z')) { run++; if (run >= 2) { hasLatin = true; break; } }
                else run = 0;
            }
            if (hasLatin) latin++;
            if (flat.Length > 160) flat = flat.Substring(0, 160) + "...";
            sb.Append(kind).Append(hasLatin ? "* " : "  ").Append(Rel(null, tr)).Append(" font=").Append(font)
              .Append(" act=").Append(ActiveChain(tr, stop)).Append(" text=").Append(flat).Append("\r\n");
        }

        static string Rel(Transform root, Transform t)
        {
            var parts = new List<string>();
            var cur = t;
            int guard = 0;
            while (cur != null && guard++ < 40)
            {
                parts.Add(cur.name);
                if (cur == root) break;
                cur = cur.parent;
            }
            parts.Reverse();
            return string.Join("/", parts.ToArray());
        }
    }
}
