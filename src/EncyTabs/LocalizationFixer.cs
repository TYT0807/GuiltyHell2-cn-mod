using System;
using System.Collections.Generic;
using System.Text.RegularExpressions;
using Airi2.MultilingualSystem;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

namespace GH2EncyTabs
{
    /// <summary>
    /// Rewrites English strings the game builds at runtime (enum names, rebind
    /// prompts) while the current language is Simplified Chinese. Static asset
    /// texts are patched offline; this covers values produced by ToString().
    /// </summary>
    public sealed class LocalizationFixer : MonoBehaviour
    {
        static readonly Dictionary<string, string> Exact = new Dictionary<string, string>(StringComparer.Ordinal)
        {
            { "Chinese_s", "简体中文" },
            { "Chinese_t", "繁体中文" },
            { "Japanese", "日语" },
            { "English", "英语" },
            { "Italian", "意大利语" },

            { "Easy", "简单" },
            { "Normal", "普通" },

            { "Valkry", "女武神" },
            { "Cupid", "丘比特" },
            { "Sorcerer", "魔法师" },
            { "Lilith", "莉莉丝" },
            { "VC", "女武神·丘比特" },
            { "VS", "女武神·魔法师" },
            { "SL", "魔法师·莉莉丝" },
            { "LC", "莉莉丝·丘比特" },
            { "None", "无" },

            { "Exp", "经验" },
            { "Master", "已精通" },

            { "Button", "按钮" },
            { "Option A", "选项 A" },
            { "OK", "确定" },
            { "Toggle", "开关" },
            { "Sound其他", "声音等" },
            { "Zoom↑↓", "缩放↑↓" },
            { "Error", "错误" },
            { "error", "错误" },

            { "Left Click", "鼠标左键" },
            { "Right Click", "鼠标右键" },
            { "Middle Click", "鼠标中键" },

            { "Thank you for your playing!", "感谢游玩！" },
            { "You need to have learned Skill Resurrection from Alfut.", "你需要先从阿尔富特那里学会技能「复活」。" },
            { "Cannot save. Please contact the author.", "无法存档，请联系作者。" },
            { " Cannot save. Please contact the author.", "无法存档，请联系作者。" },
            { "Failed to load saved data. Please report this issue to the author for possible correction.", "读取存档失败。请将此问题报告给作者，以便修复。" },

            { "現在の賭けが終わっていない", "当前赌局尚未结束" },
            { "賭けが決まっていない", "尚未选择赌法" },
            { "賭け金が足りない", "赌金不足" },
            { "賭け金エラー", "赌金输入错误" },
            { "エラー", "错误" },
            { "賭け金", "赌金" },
            { "サイコロを投げた.", "掷出了骰子。" },
            { "シリーズを開始", "开始连续局" },
            { "サイコロを振る", "掷骰子" },
            { "敵に見つからないモード", "不被敌人发现的模式" },
            { "autoボス撃破", "自动击破BOSS" },
            { "ダミー", "假想对象" },
            { "赤ちゃんの名前を入力してください。", "请输入婴儿的名字。" },

            { "Password authentication successful.", "密码验证成功。" },
            { "<color=red>No internet connection.</color>", "<color=red>无法连接网络。</color>" },
            { "<color=red>Server error. Please try again later.</color>", "<color=red>服务器错误，请稍后再试。</color>" },
            { "<color=red>Incorrect password.</color>", "<color=red>密码错误。</color>" },
            { "<color=red>[The password is incorrect.]</color>", "<color=red>[密码不正确。]</color>" },
            { "<color=red>Please enter the passcode!</color>", "<color=red>请输入口令！</color>" },
            { "<color=red>The passcode must be a six-digit number!</color>", "<color=red>口令必须是六位数字！</color>" },
            { "<color=red>The passcode must be a six-digit number.</color>", "<color=red>口令必须是六位数字。</color>" },
            { "<color=red>The passcode must be a six-digit number.!</color>", "<color=red>口令必须是六位数字！</color>" },
            { "<color=red>The passcode is incorrect or invalid.</color>", "<color=red>口令不正确或已失效。</color>" },
            { "<color=red>The passcode is incorrect or invalid.!</color>", "<color=red>口令不正确或已失效！</color>" },
            { "<color=red>No internet connection.!</color>", "<color=red>无法连接网络！</color>" },
            { "<color=red>Device ID has not been generated.</color>", "<color=red>尚未生成设备ID。</color>" },
            { "<color=red>This device ID is not registered.</color>", "<color=red>该设备ID尚未注册。</color>" },
            { "<color=red>Failed to register Device ID. Please contact the developer.</color>", "<color=red>设备ID注册失败，请联系开发者。</color>" },
            { "<color=red>Failed to register Device ID. Please contact the developer.!</color>", "<color=red>设备ID注册失败，请联系开发者！</color>" },
            { "Device ID is already registered.", "设备ID已注册。" },
            { "Device ID has been deleted.", "设备ID已删除。" },
            { "Device ID registered successfully.", "设备ID注册成功。" },
            { "Device ID registered successfully!", "设备ID注册成功！" },
            { "***[Password?]***", "***[密码？]***" },
            { "password:", "密码：" },

            { "<color=yellow>★</color> All Normal Summons Unlocked! <color=yellow>★</color>", "<color=yellow>★</color> 已解锁全部普通召唤！<color=yellow>★</color>" },
            { "<color=yellow>★</color> Airi's body returned to its pure state. <color=yellow>★</color>", "<color=yellow>★</color> 爱莉的身体恢复了纯洁状态。<color=yellow>★</color>" },
            { "<color=yellow>★</color> Airi's body became more sensitive. <color=yellow>★</color>", "<color=yellow>★</color> 爱莉的身体变得更加敏感。<color=yellow>★</color>" },
            { "<color=red>[You cannot level up any further.]</color>", "<color=red>[无法继续升级。]</color>" },
        };

        static readonly Dictionary<string, string> Functions = new Dictionary<string, string>(StringComparer.Ordinal)
        {
            { "MOVEUP", "上" }, { "MOVEDOWN", "下" }, { "MOVELEFT", "左" }, { "MOVERIGHT", "右" },
            { "ATTACK1", "攻击1" }, { "ATTACK2", "攻击2" }, { "ATTACK3", "攻击3" },
            { "JUMP", "跳跃" }, { "USEITEM", "使用道具" }, { "CHANT", "咏唱" },
            { "ITEMSELECTLEFT", "选择道具(左)" }, { "ITEMSELECTRIGHT", "选择道具(右)" },
            { "CROUCH", "下蹲" }, { "SELECTQUEST", "选择任务" }, { "OPENMENU", "打开菜单" },
            { "OPENHMENU", "打开H菜单" }, { "CAMERA", "镜头" }, { "PAUSE", "暂停" },
            { "SKIP", "跳过" }, { "SHOT", "射击" }, { "DASH", "冲刺" },
            { "OK", "确定" }, { "CANCEL", "取消" }, { "INTERACT", "互动" },
        };

        static readonly Regex KeyUsed = new Regex(
            @"^KEY <b>'(?<key>[^']*)'</b> IS ALREADY USE,\s*PLEASE PRESS ANOTHER KEY FOR REPLACE <b>(?<fn>[^<]*)</b>$",
            RegexOptions.Compiled);
        static readonly Regex KeyPrompt = new Regex(
            @"^PRESS A KEY FOR REPLACE <b>(?<fn>[^<]*)</b>$", RegexOptions.Compiled);
        static readonly Regex Fps = new Regex(@"^FPS: (\d+)$", RegexOptions.Compiled);
        static readonly Regex ErrIndex = new Regex(@"^error (\d+)$", RegexOptions.Compiled);

        static readonly Regex BitVersion = new Regex(@"^(\d+)bit Version$", RegexOptions.Compiled);
        static readonly Regex PointPt = new Regex(@"^(\d+) pt$", RegexOptions.Compiled);
        static readonly Regex SaveFailed = new Regex(@"^error (\d+) Cannot save\. Please contact the author\.$", RegexOptions.Compiled);
        static readonly Regex LoadFailed = new Regex(@"^error (\d+) Failed to load saved data\. Please report this issue to the author for possible correction\.$", RegexOptions.Compiled);
        static readonly Regex ErrAny = new Regex(@"^error (\d+)(.*)$", RegexOptions.Compiled);
        static readonly Regex EquipChange = new Regex(@"^装備変更 武器:(.*?) カード:(.*?) アクセ:(.*)$", RegexOptions.Compiled);
        static readonly Regex BetEvenOdd = new Regex(@"^(偶数|奇数)に賭け$", RegexOptions.Compiled);
        static readonly Regex BetTotalWin = new Regex(@"^合計額は(\d+)で(偶数|奇数): (\d+)を獲得$", RegexOptions.Compiled);
        static readonly Regex BetTotalLose = new Regex(@"^合計額は(\d+)で(偶数|奇数): 賭金(\d+)を失った$", RegexOptions.Compiled);
        static readonly Regex PokerWin = new Regex(@"^自分は(\w+)/ 相手は(\w+) \(([\d,]+)\)なので (\*勝ち\*|\*負け\*|引き分け): (\d+)を獲得$", RegexOptions.Compiled);
        static readonly Regex PokerLose = new Regex(@"^自分は(\w+)/ 相手は(\w+) \(([\d,]+)\)なので (\*勝ち\*|\*負け\*|引き分け): 賭金(\d+)を失った$", RegexOptions.Compiled);
        static readonly Regex ChinDrop = new Regex(@"^(.+)のサイコロの目は(\d+) \((\d+), (\d+), (\d+)\)$", RegexOptions.Compiled);
        static readonly Regex ChinEyes3 = new Regex(@"^サイコロの目は(\d+), (\d+), (\d+)$", RegexOptions.Compiled);
        static readonly Regex ChinEyes2 = new Regex(@"^サイコロの目は(\d+), (\d+)$", RegexOptions.Compiled);
        static readonly Regex ChinBiggest = new Regex(@"^(.+)の目が一番大きい\. (\d+)$", RegexOptions.Compiled);
        static readonly Regex ChinBanker = new Regex(@"^ゲーム開始: (.+)が親$", RegexOptions.Compiled);

        readonly List<TMP_Text> tmp = new List<TMP_Text>();
        readonly List<Text> txt = new List<Text>();
        readonly HashSet<int> skipTmp = new HashSet<int>();
        readonly HashSet<int> skipTxt = new HashSet<int>();
        float nextScan;
        bool announced;
        Font legacyFont;

        void Start()
        {
            Scan();
        }

        void LateUpdate()
        {
            if (!IsChinese()) return;
            if (!announced)
            {
                announced = true;
                Hooks.Info("locfix active");
            }
            if (Time.unscaledTime >= nextScan)
            {
                nextScan = Time.unscaledTime + 0.5f;
                Scan();
            }
            for (int i = 0; i < tmp.Count; i++)
            {
                var t = tmp[i];
                if (t == null || !t.isActiveAndEnabled) continue;
                if (skipTmp.Contains(t.GetInstanceID())) continue;
                FixTmp(t);
            }
            for (int i = 0; i < txt.Count; i++)
            {
                var t = txt[i];
                if (t == null || !t.isActiveAndEnabled) continue;
                if (skipTxt.Contains(t.GetInstanceID())) continue;
                FixLegacy(t);
            }
        }

        static bool IsChinese()
        {
            try { return Multilingual.Language == Language.Chinese_s; }
            catch { return false; }
        }

        void Scan()
        {
            tmp.Clear();
            txt.Clear();
            skipTmp.Clear();
            skipTxt.Clear();
            try
            {
                foreach (var t in Resources.FindObjectsOfTypeAll<TMP_Text>())
                {
                    if (t == null || t.gameObject == null) continue;
                    if (!t.gameObject.scene.IsValid()) continue;
                    tmp.Add(t);
                }
                foreach (var t in Resources.FindObjectsOfTypeAll<Text>())
                {
                    if (t == null || t.gameObject == null) continue;
                    if (!t.gameObject.scene.IsValid()) continue;
                    txt.Add(t);
                }
                foreach (var f in Resources.FindObjectsOfTypeAll<TMP_InputField>())
                {
                    if (f != null && f.textComponent != null) skipTmp.Add(f.textComponent.GetInstanceID());
                }
                foreach (var f in Resources.FindObjectsOfTypeAll<InputField>())
                {
                    if (f != null && f.textComponent != null) skipTxt.Add(f.textComponent.GetInstanceID());
                }
            }
            catch (Exception e) { Hooks.Warn("locfix scan " + e.Message); }
        }

        static string Fix(string s)
        {
            string key = s.TrimEnd(' ');
            string v;
            if (Exact.TryGetValue(key, out v)) return v + s.Substring(key.Length);

            Match m = KeyUsed.Match(s);
            if (m.Success) return "按键 <b>'" + m.Groups["key"].Value + "'</b> 已被占用，\n请按其他按键替换 <b>" + Fn(m.Groups["fn"].Value) + "</b>";
            m = KeyPrompt.Match(s);
            if (m.Success) return "请按下新的按键以替换 <b>" + Fn(m.Groups["fn"].Value) + "</b>";
            m = Fps.Match(s);
            if (m.Success) return "帧率: " + m.Groups[1].Value;
            m = ErrIndex.Match(s);
            if (m.Success) return "错误 " + m.Groups[1].Value;

            m = BitVersion.Match(s);
            if (m.Success) return m.Groups[1].Value + "位版本";
            m = PointPt.Match(s);
            if (m.Success) return m.Groups[1].Value + "点";
            m = SaveFailed.Match(s);
            if (m.Success) return "错误 " + m.Groups[1].Value + " 无法存档，请联系作者。";
            m = LoadFailed.Match(s);
            if (m.Success) return "错误 " + m.Groups[1].Value + " 读取存档失败。请将此问题报告给作者，以便修复。";
            m = ErrAny.Match(s);
            if (m.Success) return "错误 " + m.Groups[1].Value + m.Groups[2].Value;

            if (HasKana(s)) return FixJapanese(s);
            return null;
        }

        static string FixJapanese(string s)
        {
            Match m = EquipChange.Match(s);
            if (m.Success)
                return "装备变更 武器：" + m.Groups[1].Value + " 卡片：" + m.Groups[2].Value + " 饰品：" + m.Groups[3].Value;
            m = BetEvenOdd.Match(s);
            if (m.Success) return "押注" + m.Groups[1].Value;
            m = BetTotalWin.Match(s);
            if (m.Success)
                return "合计点数 " + m.Groups[1].Value + "（" + m.Groups[2].Value + "）：获得 " + m.Groups[3].Value;
            m = BetTotalLose.Match(s);
            if (m.Success)
                return "合计点数 " + m.Groups[1].Value + "（" + m.Groups[2].Value + "）：失去赌金 " + m.Groups[3].Value;
            m = PokerWin.Match(s);
            if (m.Success)
                return "我方" + RoleName(m.Groups[1].Value) + "／对方" + RoleName(m.Groups[2].Value) +
                       "（" + m.Groups[3].Value + "）：" + DiceResult(m.Groups[4].Value) + "，获得 " + m.Groups[5].Value;
            m = PokerLose.Match(s);
            if (m.Success)
                return "我方" + RoleName(m.Groups[1].Value) + "／对方" + RoleName(m.Groups[2].Value) +
                       "（" + m.Groups[3].Value + "）：" + DiceResult(m.Groups[4].Value) + "，失去赌金 " + m.Groups[5].Value;
            m = ChinDrop.Match(s);
            if (m.Success)
                return ChrName(m.Groups[1].Value) + " 的骰子点数为 " + m.Groups[2].Value + "（" +
                       m.Groups[3].Value + ", " + m.Groups[4].Value + ", " + m.Groups[5].Value + "）";
            m = ChinEyes3.Match(s);
            if (m.Success)
                return "骰子点数为 " + m.Groups[1].Value + ", " + m.Groups[2].Value + ", " + m.Groups[3].Value;
            m = ChinEyes2.Match(s);
            if (m.Success)
                return "骰子点数为 " + m.Groups[1].Value + ", " + m.Groups[2].Value;
            m = ChinBiggest.Match(s);
            if (m.Success)
                return ChrName(m.Groups[1].Value) + " 的点数最大。" + m.Groups[2].Value;
            m = ChinBanker.Match(s);
            if (m.Success)
                return "游戏开始：" + ChrName(m.Groups[1].Value) + " 坐庄";
            return null;
        }

        static string RoleName(string name)
        {
            switch (name)
            {
                case "Bust": return "爆掉";
                case "OnePair": return "一对";
                case "TwoPair": return "两对";
                case "Threes": return "三条";
                case "Fullhouse": return "葫芦";
                case "Straight": return "顺子";
                case "Four": return "四条";
                case "AllFive": return "五条";
                default: return name;
            }
        }

        static string DiceResult(string s)
        {
            if (s == "*勝ち*") return "胜利";
            if (s == "*負け*") return "失败";
            return "平局";
        }

        static string ChrName(string name)
        {
            switch (name)
            {
                case "アイリ": return "爱莉";
                case "ごろつき": return "暴徒";
                case "ニキータ": return "尼基塔";
                case "ブラン": return "布兰";
                default: return name;
            }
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

        static string Fn(string name)
        {
            string v;
            return Functions.TryGetValue(name, out v) ? v : name;
        }

        static bool HasAll(TMP_FontAsset f, string s)
        {
            for (int i = 0; i < s.Length; i++)
            {
                char c = s[i];
                if (c == '\n' || c == '\r' || c == '\t') continue;
                if (char.IsHighSurrogate(c)) { i++; continue; }
                if (!f.HasCharacter(c)) return false;
            }
            return true;
        }

        static bool HasAll(Font f, string s)
        {
            for (int i = 0; i < s.Length; i++)
            {
                char c = s[i];
                if (c == '\n' || c == '\r' || c == '\t') continue;
                if (char.IsHighSurrogate(c)) { i++; continue; }
                if (!f.HasCharacter(c)) return false;
            }
            return true;
        }

        void FixTmp(TMP_Text t)
        {
            string s = t.text;
            if (string.IsNullOrEmpty(s)) return;
            string v = Fix(s);
            if (v == null) return;
            if (t.font == null || !HasAll(t.font, v))
            {
                var nf = Multilingual.TmpFont;
                if (nf != null && nf != t.font)
                {
                    t.font = nf;
                    var mat = Multilingual.GetTmpFontMaterial("Option");
                    if (mat == null) mat = nf.material;
                    if (mat != null) t.fontSharedMaterial = mat;
                }
            }
            t.text = v;
        }

        void FixLegacy(Text t)
        {
            string s = t.text;
            if (string.IsNullOrEmpty(s)) return;
            string v = Fix(s);
            if (v == null) return;
            if (t.font == null || !HasAll(t.font, v))
            {
                if (legacyFont == null)
                {
                    try { legacyFont = Resources.Load<Font>("Fonts/SourceHanSerifSC-Light"); }
                    catch { }
                }
                if (legacyFont != null) t.font = legacyFont;
            }
            t.text = v;
        }
    }
}
