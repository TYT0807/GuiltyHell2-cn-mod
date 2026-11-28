using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Reflection;
using System.Text;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;
using Object = UnityEngine.Object;

namespace GH2EncyTabs
{
    public sealed class UiAudit : MonoBehaviour
    {
        static readonly string[] Paths =
        {
            "UI/Window/EncyclopediaCanvas",
            "UI/Window/BookWindow",
            "UI/Window/HelpWindow",
            "UI/Window/オプションCanvas",
            "UI/Window/GrowTreeBase",
            "UI/GrowWindow",
            "UI/ShopWindow",
            "UI/セーブダイアログ",
            "UI/テキスト入力ウィンドウ",
            "UI/メニューダイアログB",
            "UI/メニューダイアログC",
            "UI/QuestRow",
            "UI/HelpRow",
            "UI/WarpDest",
            "UI/ItemName",
            "UI/CharacterName",
            "UI/HeadIconSlot",
            "UI/EnemyHpBar",
            "UI/PlayerArmorBar",
            "UI/EmotionGuage",
            "UI/EmotionBalloon",
            "UI/RebagachaIcon",
            "UI/RayCastBlockCanvas",
        };

        public IEnumerator Run(string root)
        {
            yield return new WaitForSeconds(1.5f);
            var sb = new StringBuilder();
            int prefabs = 0, total = 0, dead = 0;
            sb.Append("=== live scene buttons ===\r\n");
            foreach (var b in Object.FindObjectsOfType<Button>())
            {
                if (b == null) continue;
                total++;
                if (!Audit(sb, "scene", b)) dead++;
            }
            foreach (var path in Paths)
            {
                GameObject prefab = null;
                try { prefab = Resources.Load<GameObject>(path); }
                catch (Exception e) { sb.Append("!! load ").Append(path).Append(" ").Append(e.Message).Append("\r\n"); continue; }
                if (prefab == null) { sb.Append("!! missing ").Append(path).Append("\r\n"); continue; }
                prefabs++;
                GameObject go = null;
                try { go = Instantiate(prefab); }
                catch (Exception e)
                {
                    sb.Append("!! instantiate ").Append(path).Append(" ").Append(e.GetType().Name)
                      .Append(": ").Append(e.Message).Append("\r\n");
                    continue;
                }
                try
                {
                    var cg = go.GetComponent<CanvasGroup>();
                    if (cg == null) cg = go.AddComponent<CanvasGroup>();
                    cg.alpha = 0f;
                    cg.blocksRaycasts = false;
                    cg.interactable = false;
                }
                catch { }
                yield return null;
                yield return null;
                sb.Append("=== ").Append(path).Append("\r\n");
                if (go == null)
                {
                    sb.Append("!! destroyed during awake\r\n");
                    yield return null;
                    continue;
                }
                Button[] btns = null;
                try { btns = go.GetComponentsInChildren<Button>(true); }
                catch (Exception e) { sb.Append("!! scan ").Append(e.GetType().Name).Append(": ").Append(e.Message).Append("\r\n"); }
                if (btns != null)
                {
                    foreach (var b in btns)
                    {
                        if (b == null) continue;
                        total++;
                        try { if (!Audit(sb, path, b)) dead++; }
                        catch (Exception e) { sb.Append("!! audit ").Append(e.GetType().Name).Append("\r\n"); }
                    }
                }
                if (go != null) Object.Destroy(go);
                try
                {
                    File.WriteAllText(Path.Combine(root, "_uiaudit.txt"),
                        "prefabs=" + prefabs + " buttons=" + total + " dead=" + dead + "\r\n" + sb,
                        new UTF8Encoding(false));
                }
                catch { }
                yield return null;
            }
            sb.Insert(0, "prefabs=" + prefabs + " buttons=" + total + " dead=" + dead + "\r\n");
            File.WriteAllText(Path.Combine(root, "_uiaudit.txt"), sb.ToString(), new UTF8Encoding(false));
            Hooks.Info("uiaudit done prefabs=" + prefabs + " buttons=" + total + " dead=" + dead);
            yield return new WaitForSeconds(0.3f);
            Application.Quit();
        }

        static bool Audit(StringBuilder sb, string tag, Button b)
        {
            int pc = 0, rc = 0, et = 0;
            try { pc = b.onClick.GetPersistentEventCount(); } catch { }
            rc = RuntimeCount(b.onClick);
            var handlers = new List<string>();
            try
            {
                foreach (var mb in b.GetComponents<MonoBehaviour>())
                {
                    if (mb == null || mb is Button) continue;
                    string n = mb.GetType().Name;
                    if (n == "SoundButton" || n == "MenuButton" || n == "IconButton" || n == "TabButton") continue;
                    if (mb is IPointerClickHandler || mb is ISubmitHandler || mb is ISelectHandler)
                        handlers.Add(n);
                }
            }
            catch { }
            et = EventTriggerCalls(b.gameObject);
            bool live = pc + rc + et > 0 || handlers.Count > 0;
            if (!live)
            {
                sb.Append("DEAD ").Append(Rel(b.transform)).Append(" int=").Append(b.interactable ? 1 : 0).Append("\r\n");
            }
            else if (pc + rc == 0 && et == 0)
            {
                sb.Append("sel  ").Append(Rel(b.transform)).Append(" h=[").Append(string.Join(",", handlers.ToArray())).Append("]\r\n");
            }
            else
            {
                sb.Append("ok   ").Append(Rel(b.transform)).Append(" pc=").Append(pc).Append(" rc=").Append(rc)
                  .Append(" et=").Append(et).Append(" h=[").Append(string.Join(",", handlers.ToArray())).Append("]\r\n");
            }
            return live;
        }

        static string Rel(Transform t)
        {
            var parts = new List<string>();
            var cur = t;
            int guard = 0;
            while (cur != null && guard++ < 40)
            {
                parts.Add(cur.name);
                cur = cur.parent;
            }
            parts.Reverse();
            return string.Join("/", parts.ToArray());
        }

        internal static int RuntimeCount(UnityEngine.Events.UnityEventBase ev)
        {
            try
            {
                var f = typeof(UnityEngine.Events.UnityEventBase).GetField("m_Calls",
                    BindingFlags.Instance | BindingFlags.NonPublic);
                if (f == null) return 0;
                object calls = f.GetValue(ev);
                if (calls == null) return 0;
                var lf = calls.GetType().GetField("m_RuntimeCalls", BindingFlags.Instance | BindingFlags.NonPublic);
                if (lf == null) return 0;
                var list = lf.GetValue(calls) as System.Collections.ICollection;
                return list == null ? 0 : list.Count;
            }
            catch { return 0; }
        }

        static int EventTriggerCalls(GameObject go)
        {
            try
            {
                var et = go.GetComponent<EventTrigger>();
                if (et == null) return 0;
                int n = 0;
                foreach (var e in et.triggers)
                {
                    if (e.eventID != EventTriggerType.PointerClick && e.eventID != EventTriggerType.Submit
                        && e.eventID != EventTriggerType.PointerDown) continue;
                    n += e.callback.GetPersistentEventCount() + RuntimeCount(e.callback);
                }
                return n;
            }
            catch { return 0; }
        }
    }
}
