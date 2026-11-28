using System;
using System.Collections.Generic;
using System.Globalization;
using System.Reflection;
using System.Text;
using Airi2.Area.CharacterSystem;

namespace GH2EncyTabs
{
    /// <summary>Text generation for the two upstream-dead encyclopedia tabs.</summary>
    internal static class Content
    {
        static string F(float v)
        {
            if (Math.Abs(v - Mathf_Round(v)) < 0.005f) return ((int)Mathf_Round(v)).ToString(CultureInfo.InvariantCulture);
            return v.ToString("0.##", CultureInfo.InvariantCulture);
        }

        static float Mathf_Round(float v) { return (float)Math.Round(v); }

        // ---------------------------------------------------------------- sex / beauty

        public static string SexCn(Sex s)
        {
            switch (s)
            {
                case Sex.Male: return "男性";
                case Sex.Female: return "女性";
                default: return "不明";
            }
        }

        public static string BeautyCn(Beauty b)
        {
            switch ((int)b)
            {
                case 0: return "极度恶心";
                case 5: return "非常恶心";
                case 10: return "恶心";
                case 15: return "有些恶心";
                case 20: return "普通";
                case 25: return "有些美丽";
                case 30: return "美丽";
                case 35: return "非常美丽";
                case 40: return "绝美";
                default: return ((int)b).ToString(CultureInfo.InvariantCulture);
            }
        }

        static readonly Dictionary<int, string> AttrNames = new Dictionary<int, string>
        {
            { 1, "傀儡" },
            { 2, "重装" },
            { 4, "有槽无敌" },
            { 8, "物件" },
            { 16, "泳者" },
            { 32, "破甲待机" },
            { 64, "破甲击退" },
            { 128, "无视水体" },
            { 256, "无视水抗" },
            { 512, "水中不减" },
            { 1024, "抗招架" },
            { 2048, "无碎裂特效" },
        };

        static string AttrCn(CharacterAttribute a)
        {
            int v = (int)a;
            if (v == 0) return "无";
            var parts = new List<string>();
            foreach (var kv in AttrNames)
                if ((v & kv.Key) != 0) parts.Add(kv.Value);
            return parts.Count == 0 ? "无" : string.Join("、", parts.ToArray());
        }

        static readonly string[] ResistNames = { "无", "致命弱点", "弱点", "略弱", "略抗", "抗性", "强抗", "免疫" };

        static string ResistCn(int v)
        {
            switch (v)
            {
                case 0: return "无";
                case -3: return "致命弱点";
                case -2: return "弱点";
                case -1: return "略弱";
                case 1: return "略抗";
                case 2: return "抗性";
                case 3: return "上位抗性";
                case 4: return "免疫";
                default: return v > 0 ? "抗性" : "弱点";
            }
        }

        static readonly FieldInfo[] ResistPrivate = new FieldInfo[3];
        static readonly string[] ResistPrivateNames = { "火", "闇", "性" };

        static void InitResist()
        {
            if (ResistPrivate[0] != null) return;
            try
            {
                var f = typeof(StatusData).GetField("resist", BindingFlags.Instance | BindingFlags.Public);
                if (f == null) return;
                var t = f.FieldType;
                ResistPrivate[0] = t.GetField("fire", BindingFlags.Instance | BindingFlags.NonPublic);
                ResistPrivate[1] = t.GetField("dark", BindingFlags.Instance | BindingFlags.NonPublic);
                ResistPrivate[2] = t.GetField("sexual", BindingFlags.Instance | BindingFlags.NonPublic);
            }
            catch (Exception e) { Hooks.Warn("InitResist " + e.Message); }
        }

        // ---------------------------------------------------------------- skills

        static FieldInfo _skillBField;
        static FieldInfo SkillBField
        {
            get
            {
                if (_skillBField == null)
                    _skillBField = typeof(StatusData).GetField("skillDataB", BindingFlags.Instance | BindingFlags.NonPublic);
                return _skillBField;
            }
        }

        public static Array GetSkillB(StatusData s)
        {
            try
            {
                var f = SkillBField;
                return f == null ? null : f.GetValue(s) as Array;
            }
            catch { return null; }
        }

        public static int CountSkills(StatusData s)
        {
            int n = s.skillData == null ? 0 : s.skillData.Length;
            var b = GetSkillB(s);
            if (b != null) n += b.Length;
            return n;
        }

        public static string SkillNameCn(string raw, int actionId)
        {
            string cn;
            if (!string.IsNullOrEmpty(raw) && NameCn.TryGetValue(raw, out cn)) return cn;
            string act = ActionCn(actionId);
            if (act != null) return "未公开招式（" + act + "）";
            return "未公开招式";
        }

        // Skill names stored in StatusData: a mix of ASCII internal ids and Japanese display names.
        static readonly Dictionary<string, string> NameCn = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
        {
            // --- ASCII ids ---
            { "attack", "攻击" },
            { "3stabattack", "三连突刺" },
            { "3stabattackold", "三连突刺·旧" },
            { "JumpGrap", "跳跃擒抱" },
            { "aircombo1", "空中连击一" },
            { "aircombo2", "空中连击二" },
            { "aircombo3", "空中连击三" },
            { "bit", "啃咬" },
            { "blown_away_hit1", "吹飞追击" },
            { "catchmove", "擒抱" },
            { "catchmove_old", "旧式擒抱" },
            { "combo1", "连击一" },
            { "combo2", "连击二" },
            { "combo3", "连击三" },
            { "combo4", "连击四" },
            { "combo4old", "连击四·旧" },
            { "dashkick", "冲刺踢" },
            { "frankensteiner", "弗兰肯斯坦摔" },
            { "frankensteiner_hold", "弗兰肯斯坦摔·压制" },
            { "handstandkick", "倒立踢" },
            { "heavypunch", "重拳" },
            { "hipattack", "臀部攻击" },
            { "homingbullet1", "追踪弹" },
            { "jumparrow", "跳跃箭" },
            { "longtentacle", "长触手" },
            { "lightarrow", "光之箭" },
            { "magnetbeam", "磁力光束" },
            { "rapidkick", "连环踢" },
            { "somerSault", "翻筋斗" },
            { "spin", "旋转" },
            { "swankick", "天鹅踢" },
            { "swankick_aerial", "天鹅踢·空中" },
            { "swankick_charged", "天鹅踢·蓄力" },
            { "thunder", "落雷" },
            { "upper", "上勾拳" },
            { "upperblownoff", "上勾拳·吹飞" },
            { "warp", "瞬移" },
            { "back_flip", "后空翻" },
            { "buff", "强化" },
            { "dumping", "抛摔" },
            { "counterupper", "反击上勾拳" },
            { "temptation", "诱惑" },
            { "hentai", "变态" },
            { "gedatsuso", "解脱" },
            { "hakaiso", "破坏" },
            { "syugoso", "守护" },
            { "yokuso", "欲念" },
            { "ape", "猿击" },
            { "tako", "章鱼" },
            { "mimicl", "拟态" },
            { "kappa", "河童" },
            { "divingForce", "俯冲" },

            // --- Japanese names ---
            { "しっぽ攻撃", "尾巴攻击" },
            { "なでなで", "抚摸" },
            { "のしかかり", "压身" },
            { "あさる", "翻找" },
            { "アックスボンバー", "战斧炸弹" },
            { "アッパー", "上勾拳" },
            { "イラプション", "喷发" },
            { "イラプション2", "喷发二" },
            { "エアキス", "空中之吻" },
            { "キック", "踢击" },
            { "シードガン", "种子枪" },
            { "ジャンプ引っかき", "跳跃抓挠" },
            { "ジャンプ掴み", "跳跃擒抱" },
            { "ジャンプ攻撃", "跳跃攻击" },
            { "ジャンプ斬り", "跳跃斩" },
            { "ジャンプ斬り1", "跳跃斩一" },
            { "ジャンプ斬り2", "跳跃斩二" },
            { "スピンキック1", "旋转踢一" },
            { "スピンキック2", "旋转踢二" },
            { "スピンキック3", "旋转踢三" },
            { "スライムボム", "史莱姆炸弹" },
            { "タックル", "冲撞" },
            { "ダイブアタック", "俯冲攻击" },
            { "ダイブアタック_上昇", "俯冲攻击·上升" },
            { "ダイブアタック_回転", "俯冲攻击·旋转" },
            { "ダッシュ掴み", "冲刺擒抱" },
            { "ダッシュ頭突き", "冲刺头槌" },
            { "チャージビーム", "蓄力光束" },
            { "チャージビームold", "蓄力光束·旧" },
            { "トルネード", "龙卷" },
            { "ドリルアタック", "钻头攻击" },
            { "ハイジャンプ", "高跳" },
            { "パワーショット", "强力射击" },
            { "パンチ", "拳击" },
            { "ファイアキック", "火焰踢" },
            { "フルスイング", "全力挥击" },
            { "ボディプレス", "身体压制" },
            { "ラブプレス", "爱之压制" },
            { "人工精霊", "人工精灵" },
            { "催眠", "催眠" },
            { "切り上げ", "上挑斩" },
            { "前蹴り", "前踢" },
            { "叩きつけ", "砸击" },
            { "咆哮", "咆哮" },
            { "咆哮_old", "咆哮·旧" },
            { "咆哮弾", "咆哮弹" },
            { "唇召喚", "唇之召唤" },
            { "唐竹割", "唐竹劈" },
            { "対空シードガン", "对空种子枪" },
            { "引っかき", "抓挠" },
            { "引っかき1", "抓挠一" },
            { "引っかき2", "抓挠二" },
            { "引っかき3", "抓挠三" },
            { "打撃", "打击" },
            { "打撃old", "打击·旧" },
            { "投げキッス", "飞吻" },
            { "投げキッスビーム", "飞吻光束" },
            { "振り回し後投げ", "回旋后投" },
            { "掴み落下", "擒抱坠落" },
            { "斧投げ", "掷斧" },
            { "斧振り下ろし", "斧头劈落" },
            { "斧攻撃1", "斧击一" },
            { "斧攻撃2", "斧击二" },
            { "斧攻撃3", "斧击三" },
            { "柄殴り", "柄击" },
            { "横斬り", "横斩" },
            { "毒液", "毒液" },
            { "毒液弾", "毒液弹" },
            { "毒液発射", "毒液喷射" },
            { "炎の球", "火焰球" },
            { "炎指", "火焰指" },
            { "炎指old", "火焰指·旧" },
            { "爆弾投げ", "掷炸弹" },
            { "矢", "箭" },
            { "空中投げキッス", "空中飞吻" },
            { "空中突き", "空中突刺" },
            { "突き", "突刺" },
            { "突撃", "突击" },
            { "突進攻撃", "突进攻击" },
            { "糸_end", "蛛丝·终" },
            { "糸_hold", "蛛丝·束缚" },
            { "超頭突き", "超级头槌" },
            { "踏みつけ", "踩踏" },
            { "連続踏みつけ", "连续踩踏" },
            { "上に飛ばす", "向上击飞" },
            { "空中炎ブレス", "空中火焰吐息" },
            { "追加炎", "追加火焰" },
            { "転がり", "翻滚" },
            { "逆風", "逆风" },
            { "闇の炎", "暗之炎" },
            { "霧", "雾" },
            { "頭突き", "头槌" },
            { "風弾", "风弹" },
            { "魅了", "魅惑" },
            { "魅了の瞳", "魅惑之瞳" },
            { "魔方陣拘束", "魔方阵束缚" },
        };

        static readonly Dictionary<int, string> ActionNames = new Dictionary<int, string>
        {
            { 0, "睡眠" }, { 1, "站立" }, { 2, "行走" }, { 3, "冲刺" }, { 4, "疾跑" },
            { 10, "下蹲" }, { 15, "后撤步" }, { 16, "后空翻" }, { 20, "跳跃" }, { 21, "滞空" },
            { 25, "高跳" }, { 50, "防御" }, { 55, "招架" }, { 92, "奥义" },
            { 100, "站立主攻" }, { 101, "站立副攻" }, { 102, "站立三攻" }, { 103, "站立四攻" },
            { 111, "站立副攻·蓄" }, { 112, "站立三攻·蓄" }, { 120, "必擒一" }, { 121, "必擒二" },
            { 150, "特殊攻击" }, { 201, "站立上挑" },
            { 300, "站立擒抱一" }, { 301, "站立擒抱二" }, { 302, "站立擒抱三" }, { 303, "站立擒抱四" }, { 304, "站立擒抱五" },
            { 500, "空中攻击" }, { 501, "空中副攻" }, { 601, "空中上挑" },
            { 1001, "连段一" }, { 1002, "连段二" }, { 1003, "连段三" }, { 1004, "连段四" },
            { 1501, "空中连段一" }, { 1502, "空中连段二" }, { 1503, "空中连段三" },
            { 2000, "挑衅" }, { 3001, "副释放" }, { 4000, "咏唱" }, { 4300, "施法" }, { 4500, "使用道具" },
            { 4901, "移动至一点" }, { 4902, "移动至二点" }, { 4920, "事件高跳" }, { 4921, "固定跳跃" },
            { 5000, "踢击" }, { 5001, "追踪冲刺" }, { 5002, "弗兰肯斯坦摔" }, { 5003, "冲锋" },
            { 5004, "倒立踢" }, { 5005, "连环踢" }, { 5006, "蓄力攻击" }, { 5010, "龙卷" },
            { 5100, "跳跃射击" }, { 5200, "魔法飞弹" }, { 5500, "臀部攻击" }, { 5600, "亲吻" },
            { 6001, "绝招一" }, { 6002, "绝招二" }, { 6003, "绝招三" },
        };

        public static string ActionCn(int id)
        {
            if (id < 50) return null;   // locomotion states are not attack actions
            string s;
            return ActionNames.TryGetValue(id, out s) ? s : null;
        }

        // ---------------------------------------------------------------- tab 2: extra info

        public static string BuildExtra(StatusData s)
        {
            InitResist();
            var sb = new StringBuilder();
            sb.Append("<b>【基本资料】</b>\n");
            sb.Append("性别：").Append(SexCn(s.sex));
            sb.Append("　　美貌：").Append(BeautyCn(s.beauty));
            sb.Append("　　等级：").Append(s.level).Append("\n");
            sb.Append("体力：").Append(s.hp);
            sb.Append("　　魔力：").Append(s.mp);
            sb.Append("　　魔力回复：").Append(F(s.mpRecoveryPerSec)).Append("／秒\n\n");

            sb.Append("<b>【战斗能力】</b>\n");
            sb.Append("护甲值：").Append(s.armorPoint);
            sb.Append("　　破甲时长：").Append(F(s.armorBreakTime)).Append(" 秒");
            sb.Append("　　破甲恢复：").Append(F(s.armorBreakRecoveryTime)).Append(" 秒\n");
            sb.Append("击倒值：").Append(s.downPoint);
            sb.Append("　　被击倒恢复：").Append(F(s.downDamageRecovery)).Append(" 秒");
            sb.Append("　　防御值：").Append(s.guardPoint).Append("\n");
            sb.Append("移动速度：").Append(F(s.moveSpeed));
            sb.Append("　　冲刺速度：").Append(F(s.dashSpeed));
            sb.Append("　　跳跃力：").Append(F(s.jumpForce));
            sb.Append("　　跳跃次数：").Append(s.maxJumpCount).Append("\n");
            sb.Append("属性：").Append(AttrCn(s.attribute)).Append("\n\n");

            sb.Append("<b>【耐性】</b>\n");
            sb.Append(BuildResist(s)).Append("\n\n");

            sb.Append("<b>【特征】</b>\n");
            foreach (var line in Traits(s)) sb.Append("· ").Append(line).Append("\n");

            int n = CountSkills(s);
            sb.Append("\n<b>【招式】</b>\n");
            sb.Append(n <= 0 ? "该角色没有记录在案的招式。" : "共 " + n + " 式，可在「招式」页查看。");
            return sb.ToString();
        }

        static string BuildResist(StatusData s)
        {
            var parts = new List<string>();
            object resist = null;
            try { resist = typeof(StatusData).GetField("resist", BindingFlags.Instance | BindingFlags.Public).GetValue(s); }
            catch (Exception e) { Hooks.Warn("resist get " + e.Message); }
            if (resist != null)
            {
                var rt = resist.GetType();
                for (int i = 0; i < 3; i++)
                {
                    try
                    {
                        var f = ResistPrivate[i];
                        if (f == null) continue;
                        int v = Convert.ToInt32(f.GetValue(resist), CultureInfo.InvariantCulture);
                        if (v != 0) parts.Add(ResistPrivateNames[i] + "：" + ResistCn(v));
                    }
                    catch { }
                }
                string[] pub = { "hly", "drk", "lov", "dst" };
                string[] pubCn = { "圣", "暗", "爱", "破" };
                for (int i = 0; i < pub.Length; i++)
                {
                    try
                    {
                        var f = rt.GetField(pub[i], BindingFlags.Instance | BindingFlags.Public);
                        if (f == null) continue;
                        int v = Convert.ToInt32(f.GetValue(resist), CultureInfo.InvariantCulture);
                        if (v != 0) parts.Add(pubCn[i] + "：" + ResistCn(v));
                    }
                    catch { }
                }
            }
            return parts.Count == 0 ? "无特殊耐性。" : string.Join("　", parts.ToArray()) + "。";
        }

        static IEnumerable<string> Traits(StatusData s)
        {
            var list = new List<string>();
            if (s.armorPoint >= 30) list.Add("护甲厚重，轻攻击难以破防。");
            else if (s.armorPoint <= 0) list.Add("没有护甲保护，任何攻击都能造成完整伤害。");
            if (s.hp >= 500) list.Add("体力充沛，能够承受长时间的消耗战。");
            else if (s.hp <= 80) list.Add("体力偏低，速战速决是它的弱点。");
            if (s.moveSpeed >= 5f) list.Add("移动迅速，很难与它拉开距离。");
            else if (s.moveSpeed <= 2.5f) list.Add("行动迟缓，可以用走位周旋。");
            if (s.mp >= 200) list.Add("魔力充沛，会频繁使用强力招式。");
            if ((int)s.beauty >= 30) list.Add("外貌出众，在图鉴中格外醒目。");
            if (s.guardPoint >= 50) list.Add("擅长防御，正面硬拼并不划算。");
            if (s.downPoint >= 100) list.Add("不易被击倒，需要累计足够的击倒值。");
            if (list.Count == 0) list.Add("能力均衡，没有明显的长处或短板。");
            if (list.Count > 4) list.RemoveRange(4, list.Count - 4);
            return list;
        }

        public static string ResistDump(StatusData s)
        {
            InitResist();
            var sb = new StringBuilder();
            try
            {
                object resist = typeof(StatusData).GetField("resist", BindingFlags.Instance | BindingFlags.Public).GetValue(s);
                if (resist == null) return "resist=null";
                var rt = resist.GetType();
                string[] priv = { "fire", "dark", "sexual" };
                for (int i = 0; i < priv.Length; i++)
                    sb.Append(priv[i]).Append('=').Append(ResistPrivate[i] == null ? "?" : Convert.ToInt32(ResistPrivate[i].GetValue(resist), CultureInfo.InvariantCulture).ToString()).Append(' ');
                string[] pub = { "hly", "drk", "lov", "dst" };
                for (int i = 0; i < pub.Length; i++)
                {
                    var f = rt.GetField(pub[i], BindingFlags.Instance | BindingFlags.Public);
                    sb.Append(pub[i]).Append('=').Append(f == null ? "?" : Convert.ToInt32(f.GetValue(resist), CultureInfo.InvariantCulture).ToString()).Append(' ');
                }
            }
            catch (Exception e) { sb.Append("err:").Append(e.Message); }
            return sb.ToString();
        }

        // ---------------------------------------------------------------- tab 3: skills

        public static string BuildSkills(StatusData s)
        {
            var names = new List<string>();
            if (s.skillData != null)
            {
                foreach (var sk in s.skillData)
                {
                    if (sk == null) continue;
                    string nm = SkillNameCn(sk.skillName, (int)sk.actionId);
                    var tags = new List<string>();
                    if (sk.Sealed) tags.Add("封印");
                    if (sk.mpCost != 0) tags.Add("魔力" + sk.mpCost);
                    if (sk.coolTime > 1.5f) tags.Add("冷却" + F(sk.coolTime) + "秒");
                    if (tags.Count > 0) nm += "（" + string.Join("·", tags.ToArray()) + "）";
                    names.Add(nm);
                }
            }

            var extra = new List<string>();
            var b = GetSkillB(s);
            if (b != null)
            {
                for (int i = 0; i < b.Length; i++)
                {
                    object e = b.GetValue(i);
                    if (e == null) continue;
                    string nm = SkillNameCn(GetString(e, "skillName"), -1);
                    int mp = GetInt(e, "mpCost");
                    if (mp != 0) nm += "（魔力" + mp + "）";
                    extra.Add(nm);
                }
            }

            if (names.Count == 0 && extra.Count == 0)
                return "<b>【招式一览】</b>\n该角色没有记录在案的招式。";

            var sb = new StringBuilder();
            sb.Append("<b>【招式一览】</b> 共 ").Append(names.Count).Append(" 式\n");
            sb.Append(names.Count == 0 ? "（无）" : string.Join("、", names.ToArray())).Append("。");
            if (extra.Count > 0)
            {
                sb.Append("\n\n<b>【追加招式】</b> 共 ").Append(extra.Count).Append(" 式\n");
                sb.Append(string.Join("、", extra.ToArray())).Append("。");
            }
            return sb.ToString();
        }

        public static string GetString(object o, string field)
        {
            try
            {
                var f = o.GetType().GetField(field, BindingFlags.Instance | BindingFlags.Public);
                return f == null ? null : f.GetValue(o) as string;
            }
            catch { return null; }
        }

        public static int GetInt(object o, string field)
        {
            try
            {
                var f = o.GetType().GetField(field, BindingFlags.Instance | BindingFlags.Public);
                return f == null ? 0 : Convert.ToInt32(f.GetValue(o), CultureInfo.InvariantCulture);
            }
            catch { return 0; }
        }
    }
}
