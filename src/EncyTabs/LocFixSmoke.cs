using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Text;
using Airi2.MultilingualSystem;
using Airi2.UI;
using Airi2.SaveSystems;
using TMPro;
using UnityEngine;
using UnityEngine.UI;
using Object = UnityEngine.Object;

namespace GH2EncyTabs
{
    public sealed class LocFixSmoke : MonoBehaviour
    {
        public IEnumerator Run(string root)
        {
            yield return new WaitForSeconds(2.5f);
            var sb = new StringBuilder();
            try { sb.Append("Multilingual.Language=").Append(Multilingual.Language).Append("\r\n"); }
            catch (Exception e) { sb.Append("lang err ").Append(e).Append("\r\n"); }
            try { sb.Append("save language=").Append((Language)CommonSaveSystem.Data.language).Append("\r\n"); }
            catch (Exception e) { sb.Append("savelang err ").Append(e).Append("\r\n"); }

            TMP_FontAsset oldTmp = null;
            foreach (var f in Resources.FindObjectsOfTypeAll<TMP_FontAsset>())
                if (f != null && f.name.IndexOf("Liberation", StringComparison.OrdinalIgnoreCase) >= 0) { oldTmp = f; break; }
            sb.Append("oldTmp=").Append(oldTmp != null ? oldTmp.name : "none").Append("\r\n");
            Font oldFont = null;
            foreach (var f in Resources.FindObjectsOfTypeAll<Font>())
                if (f != null && f.name.IndexOf("Arial", StringComparison.OrdinalIgnoreCase) >= 0) { oldFont = f; break; }
            sb.Append("oldFont=").Append(oldFont != null ? oldFont.name : "none").Append("\r\n");

            var canvasGo = new GameObject("LocFixSmokeCanvas", typeof(RectTransform), typeof(Canvas), typeof(CanvasScaler));
            Object.DontDestroyOnLoad(canvasGo);
            var canvas = canvasGo.GetComponent<Canvas>();
            canvas.renderMode = RenderMode.ScreenSpaceOverlay;
            canvas.sortingOrder = 29000;
            var scaler = canvasGo.GetComponent<CanvasScaler>();
            scaler.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;
            scaler.referenceResolution = new Vector2(1920f, 1080f);
            scaler.matchWidthOrHeight = 0.5f;

            string[] samples =
            {
                "Chinese_s", "Normal", "Easy", "Exp", "Master", "Valkry", "VC",
                "KEY <b>'A'</b> IS ALREADY USE,\nPLEASE PRESS ANOTHER KEY FOR REPLACE <b>ATTACK1</b>",
                "PRESS A KEY FOR REPLACE <b>SKIP</b>",
                "FPS: 60", "error 3", "Toggle", "Zoom↑↓", "Language: English",
                "Thank you for your playing!",
                "現在の賭けが終わっていない", "賭け金", "偶数に賭け",
                "合計額は12で偶数: 100を獲得", "合計額は9で奇数: 賭金50を失った",
                "自分はTwoPair/ 相手はFullhouse (3,3,4,4,6)なので *負け*: 賭金50を失った",
                "自分はStraight/ 相手はBust (1,2,3,4,5)なので *勝ち*: 100を獲得",
                "アイリのサイコロの目は12 (4, 4, 4)", "サイコロの目は3, 5, 2",
                "アイリの目が一番大きい. 15", "ゲーム開始: アイリが親",
                "装備変更 武器:鉄の剣 カード:なし アクセ:指輪",
                "64bit Version", "12 pt", "エラー", "シリーズを開始", "サイコロを振る",
                "<color=red>Incorrect password.</color>", "***[Password?]***",
                "<color=yellow>★</color> All Normal Summons Unlocked! <color=yellow>★</color>",
                "<color=red>[You cannot level up any further.]</color>",
                "ダミー", "敵に見つからないモード", "autoボス撃破", "Left Click",
                "You need to have learned Skill Resurrection from Alfut.",
                "error 2412310 Cannot save. Please contact the author.",
                "error 2411061 Failed to load saved data. Please report this issue to the author for possible correction.",
                "error 2505140 CasinoGame",
                "赤ちゃんの名前を入力してください。"
            };
            var made = new List<TMP_Text>();
            for (int i = 0; i < samples.Length; i++)
            {
                var go = new GameObject("s" + i, typeof(RectTransform));
                go.transform.SetParent(canvasGo.transform, false);
                var rt = (RectTransform)go.transform;
                rt.anchorMin = rt.anchorMax = new Vector2(0f, 1f);
                rt.pivot = new Vector2(0f, 1f);
                rt.anchoredPosition = new Vector2(20f, -12f - i * 46f);
                rt.sizeDelta = new Vector2(1100f, 44f);
                var t = go.AddComponent<TextMeshProUGUI>();
                if (oldTmp != null) t.font = oldTmp;
                t.fontSize = 24f;
                t.color = Color.white;
                t.alignment = TextAlignmentOptions.Left;
                t.text = samples[i];
                made.Add(t);
            }

            string[] legacySamples =
            {
                "Exp", "Master", "Valkry", "Chinese_s",
                "サイコロを投げた.", "アイリのサイコロの目は12 (4, 4, 4)", "エラー",
                "64bit Version", "<color=red>Incorrect password.</color>", "12 pt"
            };
            var legacyMade = new List<Text>();
            for (int i = 0; i < legacySamples.Length; i++)
            {
                var lgo = new GameObject("legacy" + i, typeof(RectTransform));
                lgo.transform.SetParent(canvasGo.transform, false);
                var lrt = (RectTransform)lgo.transform;
                lrt.anchorMin = lrt.anchorMax = new Vector2(0f, 1f);
                lrt.pivot = new Vector2(0f, 1f);
                lrt.anchoredPosition = new Vector2(20f, -12f - samples.Length * 46f - 10f - i * 46f);
                lrt.sizeDelta = new Vector2(1100f, 44f);
                var ltext = lgo.AddComponent<Text>();
                ltext.font = oldFont != null ? oldFont : Resources.GetBuiltinResource<Font>("Arial.ttf");
                ltext.fontSize = 24;
                ltext.color = Color.white;
                ltext.text = legacySamples[i];
                legacyMade.Add(ltext);
            }

            yield return new WaitForSeconds(2.2f);

            for (int i = 0; i < made.Count; i++)
            {
                var t = made[i];
                sb.Append("tmp: ").Append(samples[i].Replace("\n", "\\n")).Append(" => ")
                  .Append(t != null ? t.text.Replace("\n", "\\n") : "null")
                  .Append(" font=").Append(t != null && t.font != null ? t.font.name : "").Append("\r\n");
            }
            for (int i = 0; i < legacyMade.Count; i++)
            {
                var t = legacyMade[i];
                sb.Append("legacy: ").Append(legacySamples[i]).Append(" => ").Append(t.text)
                  .Append(" font=").Append(t.font != null ? t.font.name : "").Append("\r\n");
            }

            sb.Append("=== scene latin texts (post) ===\r\n");
            int n = 0;
            foreach (var t in Resources.FindObjectsOfTypeAll<TMP_Text>())
            {
                if (t == null || t.gameObject == null || !t.gameObject.scene.IsValid()) continue;
                if (!HasLatin(t.text)) continue;
                sb.Append("TMP ").Append(PathOf(t.transform)).Append(" font=")
                  .Append(t.font != null ? t.font.name : "").Append(" act=").Append(t.isActiveAndEnabled ? 1 : 0)
                  .Append(" text=").Append(Flat(t.text)).Append("\r\n");
                if (++n >= 160) break;
            }
            foreach (var t in Resources.FindObjectsOfTypeAll<Text>())
            {
                if (t == null || t.gameObject == null || !t.gameObject.scene.IsValid()) continue;
                if (!HasLatin(t.text)) continue;
                sb.Append("TXT ").Append(PathOf(t.transform)).Append(" font=")
                  .Append(t.font != null ? t.font.name : "").Append(" act=").Append(t.isActiveAndEnabled ? 1 : 0)
                  .Append(" text=").Append(Flat(t.text)).Append("\r\n");
                if (++n >= 260) break;
            }

            ScreenCapture.CaptureScreenshot(Path.Combine(root, "_r65_samples.png"));
            yield return new WaitForEndOfFrame();

            GameObject inst = null;
            try
            {
                var prefab = Resources.Load<GameObject>("UI/SkipUICanvas");
                sb.Append("skip prefab=").Append(prefab != null).Append("\r\n");
                if (prefab != null)
                {
                    inst = Object.Instantiate(prefab);
                    var sk = inst.GetComponentInChildren<Skip>(true);
                    if (sk != null) sk.enabled = false;
                    foreach (var im in inst.GetComponentsInChildren<Image>(true))
                    {
                        sb.Append("skip img sprite=").Append(im.sprite != null ? im.sprite.name : "")
                          .Append(" tex=").Append(im.sprite != null && im.sprite.texture != null ? im.sprite.texture.name : "")
                          .Append("\r\n");
                        if (im.sprite != null && im.sprite.texture != null)
                        {
                            try
                            {
                                File.WriteAllBytes(Path.Combine(root, "_r64_skip_ingame.png"), im.sprite.texture.EncodeToPNG());
                                sb.Append("skip tex dumped\r\n");
                            }
                            catch (Exception e) { sb.Append("skip dump err ").Append(e.Message).Append("\r\n"); }
                        }
                    }
                }
            }
            catch (Exception e) { sb.Append("skip err ").Append(e).Append("\r\n"); }

            try
            {
                var inputPrefab = Resources.Load<GameObject>("UI/テキスト入力ウィンドウ");
                sb.Append("input prefab=").Append(inputPrefab != null).Append("\r\n");
                if (inputPrefab != null)
                {
                    var iw = Object.Instantiate(inputPrefab);
                    iw.SetActive(false);
                    DumpTexts(iw, "inputui", sb);
                    Object.Destroy(iw);
                }
            }
            catch (Exception e) { sb.Append("input ui err ").Append(e).Append("\r\n"); }

            if (inst != null)
            {
                yield return new WaitForSeconds(1f);
                ScreenCapture.CaptureScreenshot(Path.Combine(root, "_r64_skipui.png"));
                yield return new WaitForEndOfFrame();
                Object.Destroy(inst);
            }

            File.WriteAllText(Path.Combine(root, "_r65_runtime.txt"), sb.ToString(), new UTF8Encoding(false));
            yield return new WaitForSeconds(0.3f);
            Application.Quit();
        }

        static void DumpTexts(GameObject go, string tag, StringBuilder sb)
        {
            foreach (var t in go.GetComponentsInChildren<TMP_Text>(true))
                sb.Append(tag).Append(" TMP ").Append(PathOf(t.transform)).Append(" text=").Append(Flat(t.text)).Append("\r\n");
            foreach (var t in go.GetComponentsInChildren<Text>(true))
                sb.Append(tag).Append(" TXT ").Append(PathOf(t.transform)).Append(" text=").Append(Flat(t.text)).Append("\r\n");
        }

        static bool HasLatin(string s)
        {
            if (string.IsNullOrEmpty(s)) return false;
            int run = 0;
            for (int i = 0; i < s.Length; i++)
            {
                char c = s[i];
                if ((c >= 'A' && c <= 'Z') || (c >= 'a' && c <= 'z')) { run++; if (run >= 2) return true; }
                else run = 0;
            }
            return false;
        }

        static string Flat(string s)
        {
            if (s == null) return "";
            s = s.Replace("\r", "\\r").Replace("\n", "\\n");
            return s.Length > 140 ? s.Substring(0, 140) + "..." : s;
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
