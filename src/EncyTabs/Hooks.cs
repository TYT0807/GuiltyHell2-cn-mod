using System;
using System.Collections.Generic;
using System.IO;
using System.Reflection;
using System.Text;
using Airi2;
using Airi2.Area;
using Airi2.Area.CharacterSystem;
using Airi2.Minimap;
using Airi2.UI;
using TMPro;
using UnityEngine;
using UnityEngine.UI;
using Object = UnityEngine.Object;
using SM = UnityEngine.SceneManagement.SceneManager;

namespace GH2EncyTabs
{
    public static class Hooks
    {
        public static void OnAwake(EncyclopediaArticle article)
        {
            try
            {
                if (article == null) return;
                var c = article.GetComponent<EncyTabsController>();
                if (c == null) c = article.gameObject.AddComponent<EncyTabsController>();
                c.Setup(article);
            }
            catch (Exception e) { Warn("OnAwake " + e); }
        }

        public static void OnShow(EncyclopediaArticle article, StatusData statusData)
        {
            try
            {
                if (article == null) return;
                var c = article.GetComponent<EncyTabsController>();
                if (c != null) c.OnStatus(statusData);
            }
            catch (Exception e) { Warn("OnShow " + e); }
        }

        public static void OnOpenMinimap()
        {
            try
            {
                var mv = MinimapView.Instance;
                if (mv == null || !mv.IsBuilt)
                {
                    ShowToast(NoMapNotice());
                    return;
                }
                var controller = MenuController.instance;
                if (controller != null)
                    controller.OnMenuClose(delegate { ShowFullMap(); });
                else
                    ShowFullMap();
            }
            catch (Exception e) { Warn("OnOpenMinimap " + e); }
        }

        static string NoMapNotice()
        {
            switch (Airi2.MultilingualSystem.Multilingual.Language)
            {
                case Airi2.MultilingualSystem.Language.Japanese:
                    return "このエリアの地図はありません。";
                case Airi2.MultilingualSystem.Language.English:
                case Airi2.MultilingualSystem.Language.Italian:
                    return "No map is available for this area.";
                case Airi2.MultilingualSystem.Language.Chinese_t:
                    return "此區域沒有地圖資料。";
                default:
                    return "此区域没有地图数据。";
            }
        }

        static GameObject toast;

        static void ShowToast(string text)
        {
            try
            {
                if (toast != null) Object.Destroy(toast);
                var root = new GameObject("GH2EncyTabsToast", typeof(RectTransform), typeof(Canvas), typeof(CanvasScaler));
                Object.DontDestroyOnLoad(root);
                var canvas = root.GetComponent<Canvas>();
                canvas.renderMode = RenderMode.ScreenSpaceOverlay;
                canvas.sortingOrder = 32000;
                var scaler = root.GetComponent<CanvasScaler>();
                scaler.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;
                scaler.referenceResolution = new Vector2(1920f, 1080f);
                scaler.matchWidthOrHeight = 0.5f;

                var panel = new GameObject("Panel", typeof(RectTransform), typeof(Image));
                panel.transform.SetParent(root.transform, false);
                var prt = (RectTransform)panel.transform;
                prt.anchorMin = prt.anchorMax = new Vector2(0.5f, 0f);
                prt.pivot = new Vector2(0.5f, 0f);
                prt.anchoredPosition = new Vector2(0f, 170f);
                prt.sizeDelta = new Vector2(560f, 74f);
                var img = panel.GetComponent<Image>();
                img.color = new Color(0f, 0f, 0f, 0.72f);
                img.raycastTarget = false;

                var tgo = new GameObject("Text", typeof(RectTransform));
                tgo.transform.SetParent(panel.transform, false);
                var trt = (RectTransform)tgo.transform;
                trt.anchorMin = Vector2.zero;
                trt.anchorMax = Vector2.one;
                trt.offsetMin = new Vector2(16f, 8f);
                trt.offsetMax = new Vector2(-16f, -8f);
                trt.localScale = Vector3.one;

                var tmp = tgo.AddComponent<TextMeshProUGUI>();
                tmp.font = Airi2.MultilingualSystem.Multilingual.TmpFont;
                var mat = Airi2.MultilingualSystem.Multilingual.GetTmpFontMaterial("Option");
                if (mat != null) tmp.fontSharedMaterial = mat;
                tmp.text = text;
                tmp.fontSize = 30f;
                tmp.alignment = TextAlignmentOptions.Center;
                tmp.color = Color.white;
                tmp.raycastTarget = false;

                toast = root;
                var timer = root.AddComponent<ToastTimer>();
                timer.life = 1.8f;
            }
            catch (Exception e) { Warn("ShowToast " + e); }
        }

        static void ShowFullMap()
        {
            try
            {
                var ui = GameUIManager.Instance;
                if (ui != null) { ui.ShowFullMinimap(); return; }
                var mv = MinimapView.Instance;
                if (mv == null || !mv.IsBuilt) return;
                if (!mv.gameObject.activeSelf) mv.Show();
                if (!mv.IsFullView) mv.ShowFullView();
            }
            catch (Exception e) { Warn("ShowFullMap " + e); }
        }

        static readonly HashSet<int> mailWired = new HashSet<int>();

        static void OnSceneLoaded(UnityEngine.SceneManagement.Scene scene,
                                  UnityEngine.SceneManagement.LoadSceneMode mode)
        {
            try { MapGen.Hook(scene); }
            catch (Exception e) { Warn("mapgen sceneLoaded " + e); }
            try { WireMailButton(); }
            catch (Exception e) { Warn("sceneLoaded " + e); }
        }

        static void WireMailButton()
        {
            var go = GameObject.Find("MailButtonClick");
            if (go == null) return;
            var b = go.GetComponent<Button>();
            if (b == null) return;
            if (!mailWired.Add(b.GetInstanceID())) return;
            b.onClick.AddListener(delegate { ToggleMail(); });
            Info("mail button wired");
        }

        static GameObject FindSceneObject(string name)
        {
            var all = Resources.FindObjectsOfTypeAll<GameObject>();
            foreach (var g in all)
            {
                if (g == null || g.name != name) continue;
                if (!g.scene.IsValid()) continue;
                return g;
            }
            return null;
        }

        static void ToggleMail()
        {
            var cn = FindSceneObject("Mail_chinese");
            var jp = FindSceneObject("Mail_japanese");
            bool japanese = Airi2.MultilingualSystem.Multilingual.Language.ToString() == "Japanese";
            var target = japanese ? jp : cn;
            if (target == null) target = cn != null ? cn : jp;
            if (target == null) return;
            bool show = !target.activeSelf;
            if (cn != null) cn.SetActive(false);
            if (jp != null) jp.SetActive(false);
            if (show) target.SetActive(true);
        }

        internal static void Warn(string msg)
        {
            try { Debug.LogWarning("[EncyTabs] " + msg); } catch { }
        }

        internal static void Info(string msg)
        {
            try { Debug.Log("[EncyTabs] " + msg); } catch { }
        }

        // Invoked from RuntimeInitializeOnLoads.json (AfterSceneLoad).
        public static void Boot()
        {
            try
            {
                try { UnityEngine.SceneManagement.SceneManager.sceneLoaded += OnSceneLoaded; }
                catch (Exception e) { Warn("hook sceneLoaded " + e); }
                try { WireMailButton(); }
                catch (Exception e) { Warn("wire mail " + e); }

                string root = RootDir();
                var host = new GameObject("GH2EncyTabsBoot");
                Object.DontDestroyOnLoad(host);
                if (!File.Exists(Path.Combine(root, "_nolocfix.flag")))
                {
                    try { host.AddComponent<LocalizationFixer>(); }
                    catch (Exception e) { Warn("locfix " + e); }
                    try { host.AddComponent<HelpImageFixer>(); }
                    catch (Exception e) { Warn("helpimg " + e); }
                    try { host.AddComponent<BakedTextFixer>(); }
                    catch (Exception e) { Warn("bakedtext " + e); }
                }
                bool dump = File.Exists(Path.Combine(root, "_encytabs_dump.flag"));
                bool test = File.Exists(Path.Combine(root, "_encytabs_selftest.flag"));
                bool audit = File.Exists(Path.Combine(root, "_uiaudit.flag"));
                bool textaudit = File.Exists(Path.Combine(root, "_uitextaudit.flag"));
                bool mmsmoke = File.Exists(Path.Combine(root, "_minimaptest.flag"));
                bool mailtest = File.Exists(Path.Combine(root, "_mailtest.flag"));
                bool mapgentest = File.Exists(Path.Combine(root, "_mapgentest.flag"));
                bool mapgensweep = File.Exists(Path.Combine(root, "_mapgensweep.flag"));
                bool locfixtest = File.Exists(Path.Combine(root, "_locfixtest.flag"));
                bool liveplay = File.Exists(Path.Combine(root, "_liveplaytest.flag"));
                bool helpimg = File.Exists(Path.Combine(root, "_helpimgtest.flag"));
                bool baked = File.Exists(Path.Combine(root, "_bakedtest.flag"));
                if (!dump && !test && !audit && !textaudit && !mmsmoke && !mailtest && !mapgentest && !mapgensweep && !locfixtest && !liveplay && !helpimg && !baked) return;
                if (baked)
                {
                    var bk = host.AddComponent<BakedTextSmoke>();
                    bk.StartCoroutine(bk.Run(root));
                    return;
                }
                if (helpimg)
                {
                    var hi = host.AddComponent<HelpImageSmoke>();
                    hi.StartCoroutine(hi.Run(root));
                    return;
                }
                if (liveplay)
                {
                    var lp = host.AddComponent<LivePlaySmoke>();
                    lp.StartCoroutine(lp.Run(root));
                    return;
                }
                if (locfixtest)
                {
                    var lf = host.AddComponent<LocFixSmoke>();
                    lf.StartCoroutine(lf.Run(root));
                    return;
                }
                if (mapgentest || mapgensweep)
                {
                    var mg = host.AddComponent<MapGenSmoke>();
                    if (mapgensweep)
                    {
                        var names = new List<string>();
                        var listFile = Path.Combine(root, "_mapgensweep_areas.txt");
                        if (File.Exists(listFile))
                        {
                            foreach (var line in File.ReadAllLines(listFile))
                            {
                                var s = line.Trim();
                                if (s.Length > 0) names.Add(s);
                            }
                        }
                        MapGen.Force = File.Exists(Path.Combine(root, "_mapgenforce.flag"));
                        mg.variants = File.Exists(Path.Combine(root, "_mapgenvariants.flag"));
                        var shotFile = Path.Combine(root, "_mapgenshots_areas.txt");
                        if (File.Exists(shotFile))
                        {
                            var shots = new HashSet<string>(StringComparer.Ordinal);
                            foreach (var line in File.ReadAllLines(shotFile))
                            {
                                var s = line.Trim();
                                if (s.Length > 0) shots.Add(s);
                            }
                            mg.shotAreas = shots;
                        }
                        if (names.Count == 0)
                            names.AddRange(new[]
                            {
                                "A_RoomOfFate", "A_HydelCastle", "A_闘技場", "A_娼館",
                                "A_妖精の森", "A_シロン孤児院", "A_碧霧の森", "A_占領された村",
                                "A_橋の下", "A_ゲラド寺院", "A_Forest_Bandit", "A_地獄"
                            });
                        mg.sweep = names.ToArray();
                    }
                    mg.StartCoroutine(mg.Run(root));
                    return;
                }
                if (mailtest)
                {
                    var mt = host.AddComponent<MailSmoke>();
                    mt.StartCoroutine(mt.Run(root));
                    return;
                }
                if (mmsmoke)
                {
                    var ms = host.AddComponent<MinimapSmoke>();
                    ms.StartCoroutine(ms.Run());
                    return;
                }
                if (audit)
                {
                    var au = host.AddComponent<UiAudit>();
                    au.StartCoroutine(au.Run(root));
                    return;
                }
                if (textaudit)
                {
                    var ut = host.AddComponent<UiTextAudit>();
                    ut.StartCoroutine(ut.Run(root));
                    return;
                }
                var st = host.AddComponent<SelfTest>();
                st.StartCoroutine(st.Run(dump, test, root));
            }
            catch (Exception e) { Warn("Boot " + e); }
        }

        internal static void Add(List<StatusData> list, StatusData[] arr)
        {
            if (arr == null) return;
            foreach (var s in arr) if (s != null) list.Add(s);
        }

        static string RootDir()
        {
            try { return Path.GetFullPath(Path.Combine(Application.dataPath, "..")); }
            catch { return "."; }
        }
    }

    public sealed class ToastTimer : MonoBehaviour
    {
        public float life = 1.8f;
        float t;

        void Update()
        {
            t += Time.unscaledDeltaTime;
            if (t >= life) Destroy(gameObject);
        }
    }

    public sealed class MinimapSmoke : MonoBehaviour
    {
        public System.Collections.IEnumerator Run()
        {
            yield return new WaitForSeconds(2f);
            Hooks.Info("minimap smoke: calling OnOpenMinimap at title");
            Hooks.OnOpenMinimap();
            yield return new WaitForSeconds(0.4f);
            ScreenCapture.CaptureScreenshot(Path.Combine(Root(), "_minimaptoast.png"));
            yield return new WaitForEndOfFrame();
            Hooks.Info("minimap smoke: done");
            yield return new WaitForSeconds(0.3f);
            Application.Quit();
        }

        static string Root()
        {
            try { return Path.GetFullPath(Path.Combine(Application.dataPath, "..")); }
            catch { return "."; }
        }
    }

    public sealed class MapGenSmoke : MonoBehaviour
    {
        public string[] sweep;
        public bool variants;
        public HashSet<string> shotAreas;

        System.Collections.IEnumerator Sweep(string root)
        {
            var first = SM.GetSceneByName("A_カジノ");
            yield return new WaitForSeconds(0.5f);
            if (first.IsValid() && first.isLoaded)
            {
                var u = SM.UnloadSceneAsync(first);
                while (u != null && !u.isDone) yield return null;
            }
            yield return new WaitForSeconds(0.5f);
            Hooks.Info("mapgen sweep: start count=" + sweep.Length);
            foreach (var name in sweep)
            {
                float w = 0f;
                var op = SM.LoadSceneAsync(name, UnityEngine.SceneManagement.LoadSceneMode.Additive);
                while (op != null && !op.isDone && w < 25f) { w += 0.1f; yield return new WaitForSeconds(0.1f); }
                yield return new WaitForSeconds(1.5f);
                var sc = SM.GetSceneByName(name);
                AreaSystem a = null;
                if (sc.IsValid() && sc.isLoaded)
                {
                    foreach (var r in sc.GetRootGameObjects())
                    {
                        a = r.GetComponentInChildren<AreaSystem>(true);
                        if (a != null) break;
                    }
                }
                if (a == null || a.minimapData == null)
                    Hooks.Warn("mapgen sweep: " + name + " FAILED loaded=" + (sc.IsValid() && sc.isLoaded) + " area=" + (a != null));
                else
                {
                    var d = a.minimapData;
                    var linked = new bool[d.rooms.Count];
                    foreach (var c in d.connections)
                    {
                        linked[c.roomIndexA] = true;
                        linked[c.roomIndexB] = true;
                    }
                    int iso = 0;
                    for (int i = 0; i < linked.Length; i++) if (!linked[i]) iso++;
                    Hooks.Info("mapgen sweep: " + name + " rooms=" + d.rooms.Count +
                               " conns=" + d.connections.Count + " portals=" + d.portals.Count +
                               " iso=" + iso + " zoomMin=" + MinZoom(d).ToString("F2"));
                    var view = MinimapView.Instance;
                    var ui = GameUIManager.Instance;
                    if (view != null) MapPolish.Apply(d, view);
                    DumpArea(root, name, d, view);
                    if (variants && view != null)
                    {
                        try
                        {
                            var pre = MapLayout.Clone(d);
                            foreach (var r in pre.rooms) r.offset = Vector2.zero;
                            MinimapView.SetData(pre);
                            DumpLayout(pre, view, "pre");
                        }
                        catch (Exception e) { Hooks.Warn("variant pre " + e); }
                        try
                        {
                            var sp = MapLayout.Clone(d);
                            MapLayout.Apply(sp, LayoutMode.Spine);
                            MapPolish.Apply(sp, view);
                            DumpLayout(sp, view, "spinep");
                        }
                        catch (Exception e) { Hooks.Warn("variant spinep " + e); }
                        try { MinimapView.SetData(d); } catch { }
                    }
                    File.WriteAllText(Path.Combine(root, "_mapgen_dump.txt"), mapDump.ToString(), new UTF8Encoding(false));
                    if (view != null && view.IsBuilt && d.rooms.Count >= 4 && (shotAreas == null || shotAreas.Contains(name)))
                    {
                        yield return new WaitForSeconds(0.6f);
                        if (ui != null) ui.ShowFullMinimap();
                        else { view.Show(); view.ShowFullView(); }
                        yield return new WaitForSeconds(0.7f);
                        ScreenCapture.CaptureScreenshot(Path.Combine(root, "_r56_sweep_" + name + ".png"));
                        yield return new WaitForEndOfFrame();
                        if (ui != null) ui.ShowFullMinimap();
                        else view.HideFullView();
                        yield return new WaitForSeconds(0.3f);
                    }
                }
                if (sc.IsValid() && sc.isLoaded)
                {
                    var u2 = SM.UnloadSceneAsync(sc);
                    while (u2 != null && !u2.isDone) yield return null;
                }
                yield return new WaitForSeconds(0.4f);
            }
            Hooks.Info("mapgen sweep: done");
        }

        static readonly StringBuilder mapDump = new StringBuilder();

        static void DumpArea(string root, string name, MinimapData d, MinimapView view)
        {
            try
            {
                mapDump.Append("### ").Append(name).Append("\r\n");
                for (int i = 0; i < d.rooms.Count; i++)
                {
                    var r = d.rooms[i];
                    mapDump.Append("room ").Append(i).Append(' ').Append(r.roomName)
                        .Append(" rect=").Append(r.bounds.x.ToString("F0")).Append(',')
                        .Append(r.bounds.y.ToString("F0")).Append(',')
                        .Append(r.bounds.width.ToString("F0")).Append('x')
                        .Append(r.bounds.height.ToString("F0"))
                        .Append(" row=").Append(r.row)
                        .Append(" zoom=").Append(r.zoom.ToString("F2"))
                        .Append("\r\n");
                }
                for (int i = 0; i < d.connections.Count; i++)
                {
                    var c = d.connections[i];
                    float dist = Vector2.Distance(c.doorPositionA, c.doorPositionB);
                    mapDump.Append("conn ").Append(i).Append(": ")
                        .Append(c.roomIndexA).Append(' ').Append(d.rooms[c.roomIndexA].roomName)
                        .Append(" <-> ").Append(c.roomIndexB).Append(' ').Append(d.rooms[c.roomIndexB].roomName)
                        .Append(" d=").Append(dist.ToString("F0"))
                        .Append(" pa=").Append(c.doorPositionA.x.ToString("F0")).Append(',').Append(c.doorPositionA.y.ToString("F0"))
                        .Append(" pb=").Append(c.doorPositionB.x.ToString("F0")).Append(',').Append(c.doorPositionB.y.ToString("F0"))
                        .Append(" inst=").Append(c.instantA ? 'A' : '-').Append(c.instantB ? 'B' : '-')
                        .Append(" em=").Append((int)c.edgeModeA).Append((int)c.edgeModeB)
                        .Append(" diag=").Append(c.diagonalA ? 'A' : '-').Append(c.diagonalB ? 'B' : '-')
                        .Append(c.unused ? " UNUSED" : "")
                        .Append("\r\n");
                }
                for (int i = 0; i < d.portals.Count; i++)
                {
                    var p = d.portals[i];
                    mapDump.Append("portal ").Append(i).Append(' ').Append(p.portalTag)
                        .Append(" room=").Append(p.roomIndex)
                        .Append(" pos=").Append(p.doorPosition.x.ToString("F0")).Append(',').Append(p.doorPosition.y.ToString("F0"))
                        .Append("\r\n");
                }
                DumpLayout(d, view, null);
                mapDump.Append("\r\n");
            }
            catch (Exception e) { Hooks.Warn("dump area " + e); }
        }

        static float MinZoom(MinimapData d)
        {
            float m = 9f;
            foreach (var r in d.rooms) if (r.zoom < m) m = r.zoom;
            return m;
        }

        static void DumpLayout(MinimapData d, MinimapView view, string tag)
        {
            string pre = tag == null ? "lay" : "layv " + tag;
            object rend = null;
            try
            {
                if (view != null)
                    rend = typeof(MinimapView).GetField("renderer", BindingFlags.Instance | BindingFlags.NonPublic)?.GetValue(view);
            }
            catch { }
            if (rend == null) { mapDump.Append(pre).Append(" renderer=null\r\n"); return; }
            var t = rend.GetType();
            var mRoom = t.GetMethod("TryGetRoomMapping", BindingFlags.Instance | BindingFlags.Public);
            var mEdge = t.GetMethod("TryGetConnectionEdges", BindingFlags.Instance | BindingFlags.Public);
            if (mRoom != null)
            {
                for (int i = 0; i < d.rooms.Count; i++)
                {
                    var args = new object[] { i, null, null, null };
                    bool ok;
                    try { ok = (bool)mRoom.Invoke(rend, args); } catch { ok = false; }
                    if (!ok) continue;
                    var p = (Vector2)args[1];
                    var s = (Vector2)args[2];
                    mapDump.Append(pre).Append(" room ").Append(i).Append(' ')
                        .Append(p.x.ToString("F1")).Append(',').Append(p.y.ToString("F1"))
                        .Append(" size=").Append(s.x.ToString("F1")).Append('x').Append(s.y.ToString("F1"))
                        .Append("\r\n");
                }
            }
            if (mEdge != null)
            {
                // The displayed frame was drawn with the polish's repicked
                // attachment points, then the data was restored; reproduce the
                // drawn geometry instead of recomputing from the real doors.
                bool drew = MapPolish.drawnData == d && MapPolish.drawnA != null
                            && MapPolish.drawnA.Length == d.connections.Count;
                Vector2[] origA = null, origB = null;
                if (drew)
                {
                    origA = new Vector2[d.connections.Count];
                    origB = new Vector2[d.connections.Count];
                    for (int i = 0; i < d.connections.Count; i++)
                    {
                        origA[i] = d.connections[i].doorPositionA;
                        origB[i] = d.connections[i].doorPositionB;
                        d.connections[i].doorPositionA = MapPolish.drawnA[i];
                        d.connections[i].doorPositionB = MapPolish.drawnB[i];
                    }
                }
                for (int i = 0; i < d.connections.Count; i++)
                {
                    var args = new object[] { d.connections[i], null, null };
                    bool ok;
                    try { ok = (bool)mEdge.Invoke(rend, args); } catch { ok = false; }
                    if (!ok) continue;
                    var ea = (Vector2)args[1];
                    var eb = (Vector2)args[2];
                    mapDump.Append(pre).Append(" conn ").Append(i).Append(' ')
                        .Append(ea.x.ToString("F1")).Append(',').Append(ea.y.ToString("F1"))
                        .Append(" -> ").Append(eb.x.ToString("F1")).Append(',').Append(eb.y.ToString("F1"))
                        .Append("\r\n");
                }
                if (drew)
                {
                    for (int i = 0; i < d.connections.Count; i++)
                    {
                        d.connections[i].doorPositionA = origA[i];
                        d.connections[i].doorPositionB = origB[i];
                    }
                }
            }
        }

        static Component FindLive(string typeName)
        {
            var active = UnityEngine.SceneManagement.SceneManager.GetActiveScene();
            foreach (var mb in Resources.FindObjectsOfTypeAll<MonoBehaviour>())
            {
                if (mb == null) continue;
                var t = mb.GetType();
                if (t.Name != typeName && t.FullName != typeName) continue;
                if (mb.gameObject.scene != active) continue;
                return mb;
            }
            return null;
        }

        static object GetPrivate(object o, string field)
        {
            if (o == null) return null;
            var f = o.GetType().GetField(field, BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic);
            return f != null ? f.GetValue(o) : null;
        }

        static void SetPrivate(object o, string field, object v)
        {
            if (o == null) return;
            var f = o.GetType().GetField(field, BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic);
            if (f != null) f.SetValue(o, v);
        }

        static string ActiveScene()
        {
            try { return UnityEngine.SceneManagement.SceneManager.GetActiveScene().name; }
            catch { return ""; }
        }

        public System.Collections.IEnumerator Run(string root)
        {
            yield return new WaitForSeconds(1f);
            Hooks.Info("mapgen smoke: advancing splash (scene=" + ActiveScene() + ")");
            float t = 0f;
            while (t < 45f && ActiveScene() != "Logo")
            {
                var sp = FindLive("Splash");
                if (sp != null) SetPrivate(sp, "isOKButtonInputted", true);
                t += 0.25f;
                yield return new WaitForSeconds(0.25f);
            }
            Hooks.Info("mapgen smoke: logo stage t=" + t.ToString("F1") + " scene=" + ActiveScene());
            t = 0f;
            while (t < 45f && ActiveScene() != "Title")
            {
                var lg = FindLive("Logo");
                if (lg != null)
                {
                    var op = GetPrivate(lg, "operation") as AsyncOperation;
                    if (op != null) op.allowSceneActivation = true;
                }
                t += 0.25f;
                yield return new WaitForSeconds(0.25f);
            }
            yield return new WaitForSeconds(0.8f);
            Hooks.Info("mapgen smoke: title stage t=" + t.ToString("F1") + " scene=" + ActiveScene() + ", starting new game at A_カジノ");
            var prefab = Resources.Load<GameObject>("GameStarter");
            if (prefab == null)
            {
                Hooks.Warn("mapgen smoke: GameStarter prefab missing");
                Application.Quit();
                yield break;
            }
            var starter = Object.Instantiate(prefab);
            Object.DontDestroyOnLoad(starter);
            var gs = starter.GetComponent<GameStarter>();
            if (gs != null) gs.firstArea = "A_カジノ";
            Hooks.Info("mapgen smoke: GameStarter instantiated, firstArea=" + (gs != null ? gs.firstArea : "?"));

            float waited = 0f;
            AreaSystem area = null;
            while (waited < 90f)
            {
                foreach (var a in Resources.FindObjectsOfTypeAll<AreaSystem>())
                {
                    if (a != null && a.gameObject.scene.IsValid() && a.gameObject.scene.name == "A_カジノ") { area = a; break; }
                }
                if (area != null && MinimapView.Instance != null) break;
                waited += 0.5f;
                yield return new WaitForSeconds(0.5f);
            }
            yield return new WaitForSeconds(3f);

            Hooks.Info("mapgen smoke: waited=" + waited.ToString("F1") + " area=" + (area != null) +
                       " data=" + (area != null && area.minimapData != null));
            if (area != null && area.minimapData != null)
            {
                var d = area.minimapData;
                Hooks.Info("mapgen smoke: rooms=" + d.rooms.Count + " conns=" + d.connections.Count + " portals=" + d.portals.Count);
            }
            var mv = MinimapView.Instance;
            Hooks.Info("mapgen smoke: mv=" + (mv != null) + " built=" + (mv != null && mv.IsBuilt) +
                       " viewport=" + (mv != null ? mv.viewportSize.ToString() : "?"));
            if (sweep != null && sweep.Length > 0)
            {
                yield return Sweep(root);
                Application.Quit();
                yield break;
            }
            if (mv != null && mv.IsBuilt)
            {
                if (GameUIManager.Instance != null) GameUIManager.Instance.ShowFullMinimap();
                else { mv.Show(); mv.ShowFullView(); }
            }
            yield return new WaitForSeconds(0.8f);
            ScreenCapture.CaptureScreenshot(Path.Combine(root, "_r56_mapgen_casino_full.png"));
            yield return new WaitForEndOfFrame();
            yield return new WaitForSeconds(0.3f);
            Hooks.Info("mapgen smoke: done");
            Application.Quit();
        }
    }

    public sealed class MailSmoke : MonoBehaviour
    {
        public System.Collections.IEnumerator Run(string root)
        {
            yield return new WaitForSeconds(2f);
            var go = GameObject.Find("MailButtonClick");
            if (go == null) { Hooks.Warn("mail smoke: button not found"); Application.Quit(); yield break; }
            var b = go.GetComponent<Button>();
            Hooks.Info("mail smoke: language=" + Airi2.MultilingualSystem.Multilingual.Language
                + " persistent=" + b.onClick.GetPersistentEventCount());
            ScreenCapture.CaptureScreenshot(Path.Combine(root, "_mailtest_before.png"));
            yield return new WaitForEndOfFrame();
            b.onClick.Invoke();
            yield return new WaitForSeconds(0.35f);
            var cn = Find("Mail_chinese"); var jp = Find("Mail_japanese");
            Hooks.Info("mail smoke: after1 cn=" + (cn != null && cn.activeSelf) + " jp=" + (jp != null && jp.activeSelf));
            ScreenCapture.CaptureScreenshot(Path.Combine(root, "_mailtest_after.png"));
            yield return new WaitForEndOfFrame();
            b.onClick.Invoke();
            yield return new WaitForSeconds(0.2f);
            cn = Find("Mail_chinese"); jp = Find("Mail_japanese");
            Hooks.Info("mail smoke: after2 cn=" + (cn != null && cn.activeSelf) + " jp=" + (jp != null && jp.activeSelf));
            yield return new WaitForSeconds(0.3f);
            Application.Quit();
        }

        static GameObject Find(string name)
        {
            var all = Resources.FindObjectsOfTypeAll<GameObject>();
            foreach (var g in all)
            {
                if (g == null || g.name != name || !g.scene.IsValid()) continue;
                return g;
            }
            return null;
        }
    }

    public sealed class SelfTest : MonoBehaviour
    {
        public System.Collections.IEnumerator Run(bool dump, bool test, string root)
        {
            yield return null;
            if (dump)
            {
                try { DumpSkills(root); }
                catch (Exception e) { Hooks.Warn("dump " + e); }
            }
            if (test) yield return StartCoroutine(VisualTest(root));
        }

        void DumpSkills(string root)
        {
            var prefab = Resources.Load<GameObject>("UI/Window/EncyclopediaCanvas");
            if (prefab == null) { Hooks.Warn("dump: EncyclopediaCanvas not found"); return; }
            var ency = prefab.GetComponent<Encyclopedia>();
            if (ency == null) { Hooks.Warn("dump: Encyclopedia component missing"); return; }

            var all = new List<StatusData>();
            Hooks.Add(all, ency.normalMonsters);
            Hooks.Add(all, ency.namedMonsters);
            Hooks.Add(all, ency.bossMonsters);
            Hooks.Add(all, ency.friends);

            var sb = new StringBuilder();
            var seenNames = new SortedSet<string>(StringComparer.Ordinal);
            sb.Append("status count: ").Append(all.Count).Append("\r\n");
            foreach (var s in all)
            {
                if (s == null) continue;
                sb.Append("### ").Append(s.nameKey)
                  .Append(" personalId=").Append((int)s.personalId)
                  .Append(" index=").Append(s.index)
                  .Append(" sex=").Append((int)s.sex)
                  .Append(" lv=").Append(s.level)
                  .Append(" hp=").Append(s.hp)
                  .Append(" mp=").Append(s.mp)
                  .Append("\r\n");
                sb.Append("  resist: ").Append(Content.ResistDump(s)).Append("\r\n");
                int n = 0;
                if (s.skillData != null)
                {
                    foreach (var sk in s.skillData)
                    {
                        if (sk == null) continue;
                        n++;
                        sb.Append("  skill ").Append(n).Append(": ").Append(sk.skillName)
                          .Append(" act=").Append((int)sk.actionId)
                          .Append(" mp=").Append(sk.mpCost)
                          .Append(" cool=").Append(sk.coolTime)
                          .Append(" sealed=").Append(sk.Sealed)
                          .Append("\r\n");
                        if (!string.IsNullOrEmpty(sk.skillName)) seenNames.Add(sk.skillName);
                    }
                }
                if (n == 0) sb.Append("  skill: <none>\r\n");
                var b = Content.GetSkillB(s);
                if (b != null && b.Length > 0)
                {
                    for (int i = 0; i < b.Length; i++)
                    {
                        object e = b.GetValue(i);
                        string nm = Content.GetString(e, "skillName");
                        sb.Append("  skillB ").Append(i + 1).Append(": ").Append(nm)
                          .Append(" mp=").Append(Content.GetInt(e, "mpCost"))
                          .Append(" act=").Append(Content.GetInt(e, "actionId")).Append("\r\n");
                        if (!string.IsNullOrEmpty(nm)) seenNames.Add(nm);
                    }
                }
            }
            sb.Append("\r\n===== distinct names =====\r\n");
            foreach (var n in seenNames) sb.Append(n).Append("\r\n");
            File.WriteAllText(Path.Combine(root, "_encytabs_skills.txt"), sb.ToString(), new UTF8Encoding(false));
            Hooks.Info("dump written, statuses=" + all.Count + " names=" + seenNames.Count);
        }

        static void Topmost(Canvas c)
        {
            if (c == null) return;
            c.renderMode = RenderMode.ScreenSpaceOverlay;
            c.overrideSorting = true;
            c.sortingOrder = 32000;
        }

        System.Collections.IEnumerator VisualTest(string root)
        {
            yield return new WaitForSeconds(2f);
            var prefab = Resources.Load<GameObject>("UI/Window/EncyclopediaCanvas");
            if (prefab == null) { Hooks.Warn("selftest: prefab missing"); yield break; }
            GameObject go = null;
            try { go = Object.Instantiate(prefab); }
            catch (Exception e) { Hooks.Warn("selftest instantiate " + e); yield break; }
            var canvas = go.GetComponent<Canvas>();
            if (canvas != null)
            {
                canvas.renderMode = RenderMode.ScreenSpaceOverlay;
                canvas.overrideSorting = true;
                canvas.sortingOrder = 32000;
            }
            yield return null;
            yield return null;

            var art = go.GetComponent<EncyclopediaArticle>();
            var ency = go.GetComponent<Encyclopedia>();
            if (art == null || ency == null) { Hooks.Warn("selftest: components missing"); yield break; }

            var all = new List<StatusData>();
            Hooks.Add(all, ency.normalMonsters);
            Hooks.Add(all, ency.namedMonsters);
            Hooks.Add(all, ency.bossMonsters);
            Hooks.Add(all, ency.friends);
            StatusData best = null; int bestN = -1;
            foreach (var x in all)
            {
                int n = Content.CountSkills(x);
                if (n > bestN) { bestN = n; best = x; }
            }
            if (best == null) { Hooks.Warn("selftest: no status"); yield break; }

            var sb = new StringBuilder();
            sb.Append("status=").Append(best.nameKey).Append(" skills=").Append(bestN).Append("\r\n");
            art.Show(best);
            yield return null;
            yield return null;

            var ctrl = go.GetComponent<EncyTabsController>();
            if (ctrl == null) { Hooks.Warn("selftest: controller missing"); yield break; }

            ctrl.TestClick(1);
            yield return new WaitForSeconds(0.35f);
            sb.Append("--- tab1 追加情报 ---\r\n").Append(ctrl.CurrentText()).Append("\r\n\r\n");
            sb.Append(ctrl.Geometry()).Append("\r\n");
            Topmost(canvas);
            ScreenCapture.CaptureScreenshot(Path.Combine(root, "_encytabs_tab1.png"));
            yield return new WaitForEndOfFrame();
            yield return null;

            ctrl.TestClick(2);
            yield return new WaitForSeconds(0.35f);
            sb.Append("--- tab2 招式 ---\r\n").Append(ctrl.CurrentText()).Append("\r\n\r\n");
            Topmost(canvas);
            ScreenCapture.CaptureScreenshot(Path.Combine(root, "_encytabs_tab2.png"));
            yield return new WaitForEndOfFrame();
            yield return null;

            ctrl.TestClick(0);
            yield return new WaitForSeconds(0.3f);
            Topmost(canvas);
            ScreenCapture.CaptureScreenshot(Path.Combine(root, "_encytabs_tab0.png"));
            yield return new WaitForEndOfFrame();
            yield return null;

            File.WriteAllText(Path.Combine(root, "_encytabs_selftest.txt"), sb.ToString(), new UTF8Encoding(false));
            Hooks.Info("selftest done " + best.nameKey);
            Object.Destroy(go);
            yield return new WaitForSeconds(0.5f);
            Application.Quit();
        }
    }

    public sealed class EncyTabsController : MonoBehaviour
    {
        static readonly string[] TabGO = { "基本説明", "追加情報", "技表" };

        EncyclopediaArticle article;
        Transform articleRoot;
        Transform charArea;
        GameObject detailsArea;
        GameObject linesArea;
        readonly Button[] buttons = new Button[3];
        readonly TMP_Text[] labels = new TMP_Text[3];
        GameObject overlay;
        TextMeshProUGUI overlayText;
        int tab;
        bool ready;
        StatusData status;

        static readonly Color ActiveColor = new Color(1f, 0.86f, 0.47f);
        static readonly Color IdleColor = new Color(0.84f, 0.82f, 0.78f);

        public void Setup(EncyclopediaArticle a)
        {
            if (ready) return;
            article = a;
            articleRoot = a.transform.Find("記事");
            if (articleRoot == null) return;
            charArea = articleRoot.Find("キャラ用");
            if (charArea == null) return;
            var btnRoot = charArea.Find("情報ボタン");
            if (btnRoot == null) return;
            var da = charArea.Find("詳細説明エリア");
            detailsArea = da == null ? null : da.gameObject;
            var la = charArea.Find("記事ライン");
            linesArea = la == null ? null : la.gameObject;

            for (int i = 0; i < 3; i++)
            {
                var tb = btnRoot.Find(TabGO[i]);
                if (tb == null) { Hooks.Warn("tab missing: " + TabGO[i]); return; }
                buttons[i] = tb.GetComponent<Button>();
                labels[i] = tb.GetComponentInChildren<TMP_Text>(true);
                var slash = tb.Find("斜線");
                if (slash != null) slash.gameObject.SetActive(false);
                if (buttons[i] == null) { Hooks.Warn("button missing: " + TabGO[i]); return; }
                buttons[i].transition = Selectable.Transition.None;
                int idx = i;
                buttons[i].onClick.AddListener(delegate { OnTabClicked(idx); });
            }
            ready = true;
            UpdateTabVisuals();
            Hooks.Info("tabs wired on " + a.gameObject.name);
        }

        public void OnStatus(StatusData sd)
        {
            status = sd;
            if (tab != 0) { ApplyBase(false); Render(); }
        }

        void ApplyBase(bool show)
        {
            if (detailsArea != null && detailsArea.activeSelf != show) detailsArea.SetActive(show);
            if (linesArea != null && linesArea.activeSelf != show) linesArea.SetActive(show);
        }

        void OnTabClicked(int i)
        {
            tab = i;
            UpdateTabVisuals();
            try
            {
                var es = UnityEngine.EventSystems.EventSystem.current;
                if (es != null && buttons[i] != null) es.SetSelectedGameObject(buttons[i].gameObject);
            }
            catch { }
            if (i == 0)
            {
                if (overlay != null) overlay.SetActive(false);
                ApplyBase(true);
                return;
            }
            ApplyBase(false);
            EnsureOverlay();
            if (overlay == null) return;
            overlay.SetActive(true);
            Render();
        }

        void UpdateTabVisuals()
        {
            for (int i = 0; i < 3; i++)
                if (labels[i] != null) labels[i].color = i == tab ? ActiveColor : IdleColor;
        }

        void LateUpdate()
        {
            if (!ready) return;
            UpdateTabVisuals();
        }

        public void SimClick(int i) { OnTabClicked(i); }

        public void TestClick(int i)
        {
            var es = UnityEngine.EventSystems.EventSystem.current;
            if (es == null || buttons[i] == null) { OnTabClicked(i); return; }
            var ped = new UnityEngine.EventSystems.PointerEventData(es);
            UnityEngine.EventSystems.ExecuteEvents.Execute(buttons[i].gameObject, ped,
                UnityEngine.EventSystems.ExecuteEvents.pointerClickHandler);
        }

        public string CurrentText() { return overlayText == null ? "<null>" : overlayText.text; }

        public string Geometry()
        {
            if (overlay == null) return "overlay=null";
            var rt = (RectTransform)overlay.transform;
            var area = charArea as RectTransform;
            var sb = new StringBuilder();
            sb.Append("charArea=").Append(area == null ? "?" : area.rect.ToString()).Append("\r\n");
            sb.Append("overlay rect=").Append(rt.rect.ToString())
              .Append(" offsetMin=").Append(rt.offsetMin.ToString("F1"))
              .Append(" offsetMax=").Append(rt.offsetMax.ToString("F1")).Append("\r\n");
            var c = GetComponentInParent<Canvas>();
            sb.Append("canvas=").Append(c == null ? "null" : c.name + " scale=" + c.scaleFactor).Append("\r\n");
            sb.Append("font=").Append(overlayText == null || overlayText.font == null ? "null" : overlayText.font.name);
            sb.Append(" fontSize=").Append(overlayText == null ? -1f : overlayText.fontSize);
            sb.Append(" color=").Append(overlayText == null ? "?" : overlayText.color.ToString()).Append("\r\n");
            sb.Append("selected=").Append(UnityEngine.EventSystems.EventSystem.current == null ? "noES" :
                (UnityEngine.EventSystems.EventSystem.current.currentSelectedGameObject == null ? "null" :
                 UnityEngine.EventSystems.EventSystem.current.currentSelectedGameObject.name)).Append("\r\n");
            sb.Append("btnRoot children: ");
            var br = charArea.Find("情報ボタン");
            if (br != null)
                for (int i = 0; i < br.childCount; i++)
                {
                    var ch = br.GetChild(i);
                    sb.Append(ch.name).Append("(act=").Append(ch.gameObject.activeSelf).Append(") ");
                }
            sb.Append("\r\nbasic children: ");
            var bb = charArea.Find("情報ボタン/基本説明");
            if (bb != null)
                for (int i = 0; i < bb.childCount; i++)
                {
                    var ch = bb.GetChild(i);
                    var comps = ch.GetComponents<Component>();
                    sb.Append(ch.name).Append("(act=").Append(ch.gameObject.activeSelf).Append(",n=").Append(comps.Length).Append(") ");
                }
            sb.Append("\r\ntabs: ");

            for (int i = 0; i < 3; i++)
            {
                var b = buttons[i];
                if (b == null) { sb.Append("null  "); continue; }
                var brt = (RectTransform)b.transform;
                var p = charArea.InverseTransformPoint(brt.position);
                sb.Append(TabGO[i]).Append(" center=").Append(p.ToString("F0"))
                  .Append(" size=").Append(brt.rect.size.ToString("F0")).Append("  ");
            }
            return sb.ToString();
        }

        void EnsureOverlay()
        {
            if (overlay != null) return;
            if (charArea == null || articleRoot == null) return;
            try
            {
                var area = (RectTransform)charArea;
                float x0 = area.rect.xMin + 7f;
                float y0 = area.rect.yMin + 22f;
                float x1 = area.rect.xMax - 409f;
                float y1 = area.rect.yMax - 200f;
                Vector3 wBL = area.TransformPoint(new Vector3(x0, y0, 0f));
                Vector3 wTR = area.TransformPoint(new Vector3(x1, y1, 0f));

                overlay = new GameObject("GH2EncyTabsOverlay", typeof(RectTransform));
                var rt = (RectTransform)overlay.transform;
                rt.SetParent(articleRoot, false);
                rt.anchorMin = Vector2.zero;
                rt.anchorMax = Vector2.zero;
                rt.pivot = Vector2.zero;
                rt.position = wBL;
                var size = articleRoot.InverseTransformVector(wTR - wBL);
                rt.sizeDelta = new Vector2(Math.Abs(size.x), Math.Abs(size.y));
                rt.localScale = Vector3.one;

                // Draw above the portrait and the base description, below the item list.
                var list = articleRoot.Find("項目選択エリア");
                if (list != null) rt.SetSiblingIndex(list.GetSiblingIndex());

                var img = overlay.AddComponent<Image>();
                img.raycastTarget = false;
                img.color = new Color(0.976f, 0.945f, 0.878f, 0.985f);
                var outline = overlay.AddComponent<Outline>();
                outline.effectColor = new Color(0.42f, 0.35f, 0.26f, 0.85f);
                outline.effectDistance = new Vector2(1.5f, 1.5f);

                var tgo = new GameObject("Text", typeof(RectTransform));
                tgo.transform.SetParent(overlay.transform, false);
                var trt = (RectTransform)tgo.transform;
                trt.anchorMin = Vector2.zero;
                trt.anchorMax = Vector2.one;
                trt.offsetMin = new Vector2(30f, 14f);
                trt.offsetMax = new Vector2(-30f, -12f);
                trt.localScale = Vector3.one;

                overlayText = tgo.AddComponent<TextMeshProUGUI>();
                if (article != null && article.details != null)
                {
                    overlayText.font = article.details.font;
                    overlayText.fontSharedMaterial = article.details.fontSharedMaterial;
                    overlayText.color = article.details.color;
                }
                overlayText.fontSize = 26f;
                overlayText.enableAutoSizing = true;
                overlayText.fontSizeMin = 14f;
                overlayText.fontSizeMax = 26f;
                overlayText.alignment = TextAlignmentOptions.TopLeft;
                overlayText.lineSpacing = 4f;
                overlayText.richText = true;
                overlayText.raycastTarget = false;
                overlayText.text = "";
            }
            catch (Exception e)
            {
                Hooks.Warn("overlay " + e);
                overlay = null;
            }
        }

        void Render()
        {
            if (overlayText == null) return;
            if (status == null)
            {
                overlayText.text = "请先从右侧列表选择一名角色。";
                return;
            }
            try
            {
                overlayText.text = tab == 1 ? Content.BuildExtra(status) : Content.BuildSkills(status);
            }
            catch (Exception e)
            {
                Hooks.Warn("render " + e);
                overlayText.text = "内容生成失败：" + e.Message;
            }
        }
    }
}
