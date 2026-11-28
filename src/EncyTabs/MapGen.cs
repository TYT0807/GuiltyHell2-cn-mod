using System;
using System.Collections.Generic;
using Airi2;
using Airi2.Area;
using Airi2.Minimap;
using Airi2.UI;
using UnityEngine;
using Object = UnityEngine.Object;

namespace GH2EncyTabs
{
    // Builds a MinimapData for areas that ship without one, from the live scene:
    // room colliders (bounds/names), door graph (targets/instant/names) and portals.
    internal static class MapGen
    {
        sealed class Entry
        {
            public string name;
            public Rect bounds;
            public int index;
            public int row;
        }

        static readonly Dictionary<string, MinimapData> cache = new Dictionary<string, MinimapData>();
        static MapGenDriver driver;
        internal static bool Force;

        public static void Hook(UnityEngine.SceneManagement.Scene scene)
        {
            try
            {
                if (!scene.IsValid() || !scene.isLoaded) return;
                AreaSystem area = null;
                foreach (var root in scene.GetRootGameObjects())
                {
                    area = root.GetComponentInChildren<AreaSystem>(true);
                    if (area != null) break;
                }
                if (area == null) return;
                if (area.minimapData != null && !Force) return;

                MinimapData data;
                long ms = 0;
                if (!cache.TryGetValue(scene.name, out data) || data == null)
                {
                    var sw = System.Diagnostics.Stopwatch.StartNew();
                    data = Build(area, scene);
                    sw.Stop();
                    ms = sw.ElapsedMilliseconds;
                    if (data == null || data.rooms.Count == 0)
                    {
                        DumpEmpty(scene, area);
                        return;
                    }
                    cache[scene.name] = data;
                }
                area.minimapData = data;
                int iso = 0;
                var linked = new bool[data.rooms.Count];
                foreach (var c in data.connections)
                {
                    linked[c.roomIndexA] = true;
                    linked[c.roomIndexB] = true;
                }
                for (int i = 0; i < linked.Length; i++) if (!linked[i]) iso++;
                Hooks.Info("mapgen: " + scene.name + " rooms=" + data.rooms.Count +
                           " conns=" + data.connections.Count + " portals=" + data.portals.Count +
                           " iso=" + iso + " ms=" + ms);
                var drv = EnsureDriver();
                if (drv != null) drv.pending = data;
            }
            catch (Exception e) { Hooks.Warn("mapgen hook " + e); }
        }

        static void DumpEmpty(UnityEngine.SceneManagement.Scene scene, AreaSystem area)
        {
            try
            {
                var src = area.Rooms;
                Hooks.Warn("mapgen: " + scene.name + " produced 0 rooms, area.Rooms=" + (src == null ? "null" : src.Length.ToString()));
                if (src == null) return;
                foreach (var r in src)
                {
                    if (r == null) { Hooks.Warn("  room <null>"); continue; }
                    string extra;
                    try
                    {
                        var b = r.GetCameraRect();
                        extra = "rect=" + b.width.ToString("F1") + "x" + b.height.ToString("F1") + " @" + b.center;
                    }
                    catch (Exception e) { extra = "noRect(" + e.GetType().Name + ")"; }
                    Hooks.Warn("  room " + r.RoomName + " internalCamera=" + r.internalCamera + " " + extra);
                }
            }
            catch (Exception e) { Hooks.Warn("dump " + e); }
        }

        static MapGenDriver EnsureDriver()
        {
            if (driver != null) return driver;
            try
            {
                var go = new GameObject("GH2MapGenHost");
                Object.DontDestroyOnLoad(go);
                driver = go.AddComponent<MapGenDriver>();
            }
            catch (Exception e) { Hooks.Warn("mapgen driver " + e); }
            return driver;
        }

        static MinimapData Build(AreaSystem area, UnityEngine.SceneManagement.Scene scene)
        {
            var entries = new List<Entry>();
            var byName = new Dictionary<string, Entry>(StringComparer.Ordinal);
            var byRoom = new Dictionary<Room, Entry>();
            var src = area.Rooms;
            if (src != null)
            {
                foreach (var r in src)
                {
                    if (r == null || r.internalCamera) continue;
                    Rect b;
                    try { b = r.GetCameraRect(); }
                    catch { continue; }
                    if (b.width < 0.5f || b.height < 0.5f) continue;
                    string nm = r.RoomName;
                    if (string.IsNullOrEmpty(nm)) nm = r.gameObject.name;
                    if (IsHelperRoomName(nm)) continue;
                    Entry e;
                    if (byName.TryGetValue(nm, out e))
                    {
                        e.bounds = Union(e.bounds, b);
                        byRoom[r] = e;
                        continue;
                    }
                    e = new Entry { name = nm, bounds = b, index = entries.Count };
                    entries.Add(e);
                    byName[nm] = e;
                    byRoom[r] = e;
                }
            }
            if (entries.Count == 0) return null;

            var doors = new List<Door>();
            foreach (var d in Object.FindObjectsOfType<Door>(true))
                if (d != null && d.gameObject.scene == scene) doors.Add(d);
            var portals = new List<Portal>();
            foreach (var p in Object.FindObjectsOfType<Portal>(true))
                if (p != null && p.gameObject.scene == scene) portals.Add(p);

            var doorRoom = new Dictionary<Door, Entry>();
            foreach (var d in doors)
            {
                var e = ResolveRoom(RoomOfDoor(d), byRoom);
                if (e == null) e = FindByPoint(d.transform.position, entries);
                if (e != null) doorRoom[d] = e;
            }

            AssignRows(entries);

            var view = MinimapView.Instance;
            Vector2 vp = view != null && view.viewportSize.x > 40f && view.viewportSize.y > 40f
                ? view.viewportSize
                : new Vector2(200f, 150f);

            var data = ScriptableObject.CreateInstance<MinimapData>();
            data.name = "GH2Gen_" + scene.name;
            foreach (var e in entries)
            {
                data.rooms.Add(new MinimapData.RoomData
                {
                    roomName = e.name,
                    bounds = e.bounds,
                    unused = false,
                    row = e.row,
                    zoom = ComputeZoom(e.bounds, vp),
                    offset = Vector2.zero
                });
            }
            foreach (var kv in doorRoom)
            {
                var rd = data.rooms[kv.Value.index];
                Vector2 pos = kv.Key.transform.position;
                rd.doors.Add(new MinimapData.DoorData { doorName = kv.Key.gameObject.name, position = pos });
            }

            var seen = new HashSet<long>();
            var best = new Dictionary<long, int>();
            foreach (var d in doors)
            {
                if (d == null || d.portal != null || d.ShortCut) continue;
                Door t;
                try { t = d.Target; }
                catch { continue; }
                if (t == null || t == d || t.ShortCut || t.gameObject.scene != scene) continue;
                Entry ea, eb;
                if (!doorRoom.TryGetValue(d, out ea)) continue;
                if (!doorRoom.TryGetValue(t, out eb))
                {
                    eb = ResolveRoom(RoomOfDoor(t), byRoom) ?? FindByPoint(t.transform.position, entries);
                    if (eb == null) continue;
                }
                long ia = d.GetInstanceID(), ib = t.GetInstanceID();
                long key = ia < ib
                    ? ((long)(uint)ia << 32) | (uint)ib
                    : ((long)(uint)ib << 32) | (uint)ia;
                if (!seen.Add(key)) continue;
                Vector2 pa = d.transform.position;
                Vector2 pb = t.transform.position;
                float dist = Vector2.Distance(pa, pb);
                if (ea == eb) continue;

                if (ea != eb)
                {
                    int lo = Mathf.Min(ea.index, eb.index), hi = Mathf.Max(ea.index, eb.index);
                    long pairKey = ((long)(uint)lo << 32) | (uint)hi;
                    int prev;
                    if (best.TryGetValue(pairKey, out prev))
                    {
                        var c0 = data.connections[prev];
                        if (Vector2.Distance(c0.doorPositionA, c0.doorPositionB) <= dist) continue;
                        c0.roomIndexA = ea.index;
                        c0.roomIndexB = eb.index;
                        c0.doorPositionA = pa;
                        c0.doorPositionB = pb;
                        c0.doorNameA = d.gameObject.name;
                        c0.doorNameB = t.gameObject.name;
                        c0.instantA = d.Instant;
                        c0.instantB = t.Instant;
                        continue;
                    }
                    best[pairKey] = data.connections.Count;
                }

                data.connections.Add(new MinimapData.ConnectionData
                {
                    roomIndexA = ea.index,
                    roomIndexB = eb.index,
                    doorPositionA = pa,
                    doorPositionB = pb,
                    doorNameA = d.gameObject.name,
                    doorNameB = t.gameObject.name,
                    instantA = d.Instant,
                    instantB = t.Instant,
                    diagonalA = false,
                    diagonalB = false,
                    edgeModeA = MinimapData.EdgeMode.Auto,
                    edgeModeB = MinimapData.EdgeMode.Auto,
                    unused = false
                });
            }

            var seenPortals = new HashSet<string>(StringComparer.Ordinal);
            foreach (var p in portals)
            {
                if (p == null || string.IsNullOrEmpty(p.portalTag)) continue;
                Entry e = null;
                var parent = p.transform.parent;
                if (parent != null)
                {
                    var pd = parent.GetComponent<Door>();
                    if (pd != null) doorRoom.TryGetValue(pd, out e);
                }
                if (e == null) e = ResolveRoom(RoomOfPortal(p), byRoom);
                if (e == null) e = FindByPoint(p.transform.position, entries);
                if (e == null) e = FindNearest(p.transform.position, entries);
                if (e == null) continue;
                Vector2 pos = p.transform.position;
                string dedupe = p.portalTag + "|" + Mathf.RoundToInt(pos.x * 10f) + "|" + Mathf.RoundToInt(pos.y * 10f);
                if (!seenPortals.Add(dedupe)) continue;
                data.portals.Add(new MinimapData.PortalData
                {
                    portalTag = p.portalTag,
                    roomIndex = e.index,
                    doorPosition = pos,
                    isUp = false,
                    unused = false
                });
            }
            LayoutMode mode = LayoutMode.Levels;
            if (AreaLayoutModes.TryGetValue(scene.name, out var ov)) mode = ov;
            if (mode != LayoutMode.Original)
            {
                try { MapLayout.Apply(data, mode); }
                catch (Exception e) { Hooks.Warn("mapgen layout " + scene.name + " " + e.Message); }
            }
            return data;
        }

        // Per-area row strategy overrides. Default is Levels (BFS bands).
        static readonly Dictionary<string, LayoutMode> AreaLayoutModes = new Dictionary<string, LayoutMode>(StringComparer.Ordinal)
        {
        };

        static Rect Union(Rect a, Rect b)
        {
            return Rect.MinMaxRect(Mathf.Min(a.xMin, b.xMin), Mathf.Min(a.yMin, b.yMin),
                                   Mathf.Max(a.xMax, b.xMax), Mathf.Max(a.yMax, b.yMax));
        }

        static Room RoomOfDoor(Door d)
        {
            try
            {
                var r = d.GetRoom();
                if (r != null) return r;
            }
            catch { }
            var parent = d.transform.parent;
            if (parent != null)
            {
                try
                {
                    var r = parent.GetComponentInChildren<Room>(true);
                    if (r != null) return r;
                }
                catch { }
            }
            try { return d.GetComponentInParent<Room>(); }
            catch { return null; }
        }

        static Room RoomOfPortal(Portal p)
        {
            try
            {
                var r = p.GetComponentInParent<Room>();
                if (r != null) return r;
            }
            catch { }
            var parent = p.transform.parent;
            if (parent != null)
            {
                try
                {
                    var r = parent.GetComponentInChildren<Room>(true);
                    if (r != null) return r;
                }
                catch { }
            }
            return null;
        }

        static Entry ResolveRoom(Room r, Dictionary<Room, Entry> byRoom)
        {
            int guard = 0;
            while (r != null && guard++ < 5)
            {
                Entry e;
                if (byRoom.TryGetValue(r, out e)) return e;
                if (r.parentRoom != null && r.parentRoom != r) { r = r.parentRoom; continue; }
                break;
            }
            return null;
        }

        static Entry FindByPoint(Vector2 p, List<Entry> entries)
        {
            Entry best = null;
            float bestArea = float.MaxValue;
            foreach (var e in entries)
            {
                var r = e.bounds;
                if (p.x < r.xMin - 3f || p.x > r.xMax + 3f || p.y < r.yMin - 3f || p.y > r.yMax + 3f) continue;
                float a = r.width * r.height;
                if (a < bestArea) { bestArea = a; best = e; }
            }
            return best;
        }

        static Entry FindNearest(Vector2 p, List<Entry> entries)
        {
            Entry best = null;
            float bestD = float.MaxValue;
            foreach (var e in entries)
            {
                var r = e.bounds;
                float dx = Mathf.Max(0f, Mathf.Max(r.xMin - p.x, p.x - r.xMax));
                float dy = Mathf.Max(0f, Mathf.Max(r.yMin - p.y, p.y - r.yMax));
                float d = dx * dx + dy * dy;
                if (d < bestD) { bestD = d; best = e; }
            }
            return best;
        }

        // Rooms whose transform is a collision/floor probe rather than playable space.
        static bool IsHelperRoomName(string nm)
        {
            if (string.IsNullOrEmpty(nm)) return false;
            return nm.Contains("判定") || nm.IndexOf("collision", StringComparison.OrdinalIgnoreCase) >= 0
                || nm.IndexOf("collider", StringComparison.OrdinalIgnoreCase) >= 0;
        }

        static void AssignRows(List<Entry> entries)
        {
            var order = new List<Entry>(entries);
            order.Sort((a, b) => a.bounds.center.y.CompareTo(b.bounds.center.y));
            var heights = new List<float>(order.Count);
            foreach (var e in order) heights.Add(e.bounds.height);
            heights.Sort();
            float median = heights[heights.Count / 2];
            float tol = Mathf.Clamp(median * 0.6f, 3f, 10f);

            int row = 0;
            float bandRef = order[0].bounds.center.y;
            int bandN = 1;
            order[0].row = 0;
            for (int i = 1; i < order.Count; i++)
            {
                float cy = order[i].bounds.center.y;
                if (cy - bandRef > tol)
                {
                    row++;
                    bandRef = cy;
                    bandN = 1;
                }
                else
                {
                    bandRef = (bandRef * bandN + cy) / (bandN + 1);
                    bandN++;
                }
                order[i].row = row;
            }
        }

        static float ComputeZoom(Rect b, Vector2 vp)
        {
            float zx = vp.x * 0.92f / Mathf.Max(1f, b.width);
            float zy = vp.y * 0.92f / Mathf.Max(1f, b.height);
            return Mathf.Clamp(Mathf.Min(zx, zy), 0.3f, 1f);
        }
    }

    internal enum LayoutMode { Original = 0, Flat = 1, BfsHub = 2, BfsPortal = 3, Spine = 4, Bands = 5, Levels = 6 }

    // Experimental row strategies: the renderer builds the grid from RoomData.row,
    // so changing row assignment reorganizes the whole map.
    internal static class MapLayout
    {
        internal static MinimapData Clone(MinimapData src)
        {
            var d = ScriptableObject.CreateInstance<MinimapData>();
            d.name = src.name;
            foreach (var r in src.rooms)
                d.rooms.Add(new MinimapData.RoomData
                {
                    roomName = r.roomName, bounds = r.bounds, unused = r.unused,
                    row = r.row, zoom = r.zoom, offset = r.offset
                });
            foreach (var c in src.connections)
                d.connections.Add(new MinimapData.ConnectionData
                {
                    roomIndexA = c.roomIndexA, roomIndexB = c.roomIndexB,
                    doorPositionA = c.doorPositionA, doorPositionB = c.doorPositionB,
                    doorNameA = c.doorNameA, doorNameB = c.doorNameB,
                    instantA = c.instantA, instantB = c.instantB,
                    diagonalA = c.diagonalA, diagonalB = c.diagonalB,
                    edgeModeA = c.edgeModeA, edgeModeB = c.edgeModeB, unused = c.unused
                });
            foreach (var p in src.portals)
                d.portals.Add(new MinimapData.PortalData
                {
                    portalTag = p.portalTag, roomIndex = p.roomIndex,
                    doorPosition = p.doorPosition, isUp = p.isUp, unused = p.unused
                });
            return d;
        }

        static List<int>[] BuildAdj(MinimapData d)
        {
            var adj = new List<int>[d.rooms.Count];
            for (int i = 0; i < adj.Length; i++) adj[i] = new List<int>();
            foreach (var c in d.connections)
            {
                if (c.unused) continue;
                if (c.roomIndexA == c.roomIndexB) continue;
                if (c.roomIndexA < 0 || c.roomIndexB < 0 || c.roomIndexA >= adj.Length || c.roomIndexB >= adj.Length) continue;
                adj[c.roomIndexA].Add(c.roomIndexB);
                adj[c.roomIndexB].Add(c.roomIndexA);
            }
            return adj;
        }

        static int BfsFar(List<int>[] adj, int start, out int[] parent, out int[] dist)
        {
            parent = new int[adj.Length];
            dist = new int[adj.Length];
            for (int i = 0; i < parent.Length; i++) { parent[i] = -1; dist[i] = -1; }
            var q = new Queue<int>();
            q.Enqueue(start); dist[start] = 0;
            int far = start;
            while (q.Count > 0)
            {
                int u = q.Dequeue();
                if (dist[u] > dist[far]) far = u;
                foreach (var v in adj[u])
                    if (dist[v] < 0) { dist[v] = dist[u] + 1; parent[v] = u; q.Enqueue(v); }
            }
            return far;
        }

        internal static void Apply(MinimapData d, LayoutMode mode)
        {
            int n = d.rooms.Count;
            if (n == 0) return;
            var adj = BuildAdj(d);
            if (mode == LayoutMode.Flat)
            {
                for (int i = 0; i < n; i++) d.rooms[i].row = 0;
            }
            else if (mode == LayoutMode.BfsHub || mode == LayoutMode.BfsPortal)
            {
                int root = 0, best = -1;
                if (mode == LayoutMode.BfsHub)
                {
                    for (int i = 0; i < n; i++) if (adj[i].Count > best) { best = adj[i].Count; root = i; }
                }
                else
                {
                    for (int i = 0; i < n; i++)
                    {
                        int cnt = 0;
                        foreach (var p in d.portals) if (p != null && p.roomIndex == i) cnt++;
                        if (cnt > best) { best = cnt; root = i; }
                    }
                    if (best < 0)
                        for (int i = 0; i < n; i++) if (adj[i].Count > best) { best = adj[i].Count; root = i; }
                }
                int[] parent, dist;
                BfsFar(adj, root, out parent, out dist);
                for (int i = 0; i < n; i++) d.rooms[i].row = dist[i] < 0 ? 0 : dist[i];
            }
            else if (mode == LayoutMode.Spine)
            {
                int[] parent, dist;
                int a = BfsFar(adj, 0, out parent, out dist);
                int b = BfsFar(adj, a, out parent, out dist);
                var isSpine = new bool[n];
                for (int x = b; x >= 0; x = parent[x])
                {
                    isSpine[x] = true;
                    if (x == a) break;
                }
                var depth = new int[n];
                var pnode = new int[n];
                for (int i = 0; i < n; i++) { depth[i] = -1; pnode[i] = -1; }
                var q = new Queue<int>();
                for (int i = 0; i < n; i++) if (isSpine[i]) { depth[i] = 0; pnode[i] = i; q.Enqueue(i); }
                while (q.Count > 0)
                {
                    int u = q.Dequeue();
                    foreach (var v in adj[u])
                        if (depth[v] < 0) { depth[v] = depth[u] + 1; pnode[v] = u; q.Enqueue(v); }
                }
                for (int i = 0; i < n; i++)
                {
                    if (isSpine[i]) { d.rooms[i].row = 0; continue; }
                    int p = pnode[i];
                    int sign;
                    if (p >= 0 && p != i)
                    {
                        float dy = d.rooms[i].bounds.center.y - d.rooms[p].bounds.center.y;
                        sign = dy >= 0f ? 1 : -1;
                        if (Mathf.Abs(dy) < 2f) sign = (i & 1) == 0 ? 1 : -1;
                    }
                    else sign = 1;
                    d.rooms[i].row = sign * Mathf.Max(1, depth[i]);
                }
            }
            else if (mode == LayoutMode.Bands)
            {
                int root = 0, best = -1;
                for (int i = 0; i < n; i++)
                {
                    int cnt = 0;
                    foreach (var p in d.portals) if (p != null && p.roomIndex == i) cnt++;
                    int score = adj[i].Count + cnt * 2;
                    if (score > best) { best = score; root = i; }
                }
                var order = DfsOrder(adj, root);
                int k = Mathf.Max(2, Mathf.CeilToInt(Mathf.Sqrt(n)));
                for (int idx = 0; idx < order.Count; idx++)
                    d.rooms[order[idx]].row = idx / k;
            }
            else if (mode == LayoutMode.Levels)
            {
                // BFS layers from a hub: every edge then joins the same or an
                // adjacent band, so no connector can skip a row. Coverage comes
                // first (an isolated portal room as root would flatten the map);
                // the hub score only breaks ties.
                int root = 0, bestCov = -1, bestScore = -1;
                int[] parent = null, dist = null;
                for (int i = 0; i < n; i++)
                {
                    int[] p2, d2;
                    BfsFar(adj, i, out p2, out d2);
                    int cov = 0;
                    for (int j = 0; j < n; j++) if (d2[j] >= 0) cov++;
                    int cnt = 0;
                    foreach (var p in d.portals) if (p != null && p.roomIndex == i) cnt++;
                    int score = adj[i].Count + cnt * 2;
                    if (cov > bestCov || (cov == bestCov && score > bestScore))
                    {
                        bestCov = cov; bestScore = score; root = i;
                        parent = p2; dist = d2;
                    }
                }
                if (dist == null) { parent = new int[n]; dist = new int[n]; }
                for (int i = 0; i < n; i++) d.rooms[i].row = dist[i] < 0 ? 0 : dist[i];
            }
            else return;
            ApplyEdgeModes(d);
        }

        // Depth-first chain order; side branches are deferred so consecutive
        // rooms in the list are usually adjacent in the graph.
        static List<int> DfsOrder(List<int>[] adj, int root)
        {
            var order = new List<int>(adj.Length);
            var seen = new bool[adj.Length];
            var stack = new Stack<int>();
            stack.Push(root);
            while (stack.Count > 0)
            {
                int u = stack.Pop();
                if (seen[u]) continue;
                seen[u] = true;
                order.Add(u);
                var ns = new List<int>(adj[u]);
                ns.Sort((a, b) => adj[b].Count.CompareTo(adj[a].Count));
                for (int i = 0; i < ns.Count; i++)
                    if (!seen[ns[i]]) stack.Push(ns[i]);
            }
            for (int i = 0; i < adj.Length; i++) if (!seen[i]) order.Add(i);
            return order;
        }

        static void ApplyEdgeModes(MinimapData d)
        {
            foreach (var c in d.connections)
            {
                if (c.unused) continue;
                bool same = d.rooms[c.roomIndexA].row == d.rooms[c.roomIndexB].row;
                c.edgeModeA = same ? MinimapData.EdgeMode.Horizontal : MinimapData.EdgeMode.Auto;
                c.edgeModeB = c.edgeModeA;
                c.diagonalA = false;
                c.diagonalB = false;
            }
        }

        internal static string Name(LayoutMode m)
        {
            switch (m)
            {
                case LayoutMode.Flat: return "flat";
                case LayoutMode.BfsHub: return "bfshub";
                case LayoutMode.BfsPortal: return "bfsportal";
                case LayoutMode.Spine: return "spine";
                case LayoutMode.Bands: return "bands";
                case LayoutMode.Levels: return "levels";
                default: return "orig";
            }
        }
    }

    // Exact final placement. Rows stay as bands (the renderer derives connector
    // direction from them), but room centers are solved so every cross-band
    // connector is a straight vertical: a child is shifted until its door
    // attachment x matches its parent's. The renderer applies RoomData.offset
    // only after its alignment passes, so offsets are found by measuring the
    // rendered result and correcting; the offset chain is triangular, hence the
    // correction converges in at most (band count + 1) rounds.
    internal static class MapPolish
    {
        const float Eps = 0.6f;
        const int MaxRounds = 40;

        static System.Reflection.FieldInfo fRend;
        static System.Reflection.MethodInfo mMap;
        static System.Reflection.MethodInfo mSync;

        // Door fractions used by the last successful render, kept so the sweep
        // can dump the drawn geometry even though the data holds originals.
        internal static MinimapData drawnData;
        internal static Vector2[] drawnA, drawnB;

        internal static void NormalizeRows(MinimapData d)
        {
            var rows = new List<int>();
            foreach (var r in d.rooms)
                if (!r.unused && !rows.Contains(r.row)) rows.Add(r.row);
            rows.Sort();
            foreach (var r in d.rooms)
                if (!r.unused) r.row = rows.IndexOf(r.row);
        }

        internal static bool Apply(MinimapData d, MinimapView view)
        {
            if (d == null || view == null || d.rooms.Count < 2) return false;
            if (fRend == null)
                fRend = typeof(MinimapView).GetField("renderer", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic);
            object rend = fRend?.GetValue(view);
            if (rend == null) return false;
            if (mMap == null)
                mMap = rend.GetType().GetMethod("TryGetRoomMapping", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.Public);
            if (mMap == null) return false;

            NormalizeRows(d);
            foreach (var r in d.rooms) r.offset = Vector2.zero;
            var sw = System.Diagnostics.Stopwatch.StartNew();

            int n = d.rooms.Count;
            int nc = d.connections.Count;
            var ok = new bool[n];
            var pos = new Vector2[n];
            var size = new Vector2[n];
            var origA = new Vector2[nc];
            var origB = new Vector2[nc];
            for (int i = 0; i < nc; i++)
            {
                origA[i] = d.connections[i].doorPositionA;
                origB[i] = d.connections[i].doorPositionB;
            }
            bool rendered = false;
            drawnData = null; drawnA = null; drawnB = null;

            try
            {
                ApplyAndMeasure(d, rend, ok, pos, size);
                rendered = true;
                Vector2[] target;
                int[] band;
                List<List<int>> bands;
                if (!ComputeTargets(d, ok, pos, size, out target, out band, out bands)) return false;

                int rounds;
                float err = SolveOffsets(d, rend, ok, pos, size, target, Mathf.Min(MaxRounds, bands.Count + 24), out rounds);
                if (float.IsPositiveInfinity(err)) return false;

                // Option C: with the room placement settled, move the connector
                // attachment points instead of the rooms. Same-band links get
                // one shared y so they draw flat, cross-band links one shared x
                // inside both rooms so they draw vertical. Re-solving against
                // the same target keeps every room where it was; only the line
                // ends move. The fractions are a rendering aid and are restored
                // once the final frame is drawn.
                bool repicked = RepickDoors(d, band, target, size);
                if (repicked)
                {
                    ApplyAndMeasure(d, rend, ok, pos, size);
                    int rounds2;
                    err = SolveOffsets(d, rend, ok, pos, size, target, Mathf.Min(MaxRounds, bands.Count + 12), out rounds2);
                    rounds += rounds2;
                }
                drawnData = d;
                drawnA = new Vector2[nc];
                drawnB = new Vector2[nc];
                for (int i = 0; i < nc; i++)
                {
                    drawnA[i] = d.connections[i].doorPositionA;
                    drawnB[i] = d.connections[i].doorPositionB;
                }
                Hooks.Info("mapgen polish: bands=" + bands.Count + " rounds=" + rounds + " err=" + err.ToString("F2") +
                           " repick=" + repicked + " ms=" + sw.ElapsedMilliseconds);
                return true;
            }
            catch (Exception e) { Hooks.Warn("mapgen polish " + e); return false; }
            finally
            {
                for (int i = 0; i < nc; i++)
                {
                    d.connections[i].doorPositionA = origA[i];
                    d.connections[i].doorPositionB = origB[i];
                }
                // The frame on screen was drawn with repicked fractions, so the
                // scene sync that ran during those renders saw no match. Re-run
                // it against the real positions to restore door hiding.
                if (rendered)
                {
                    try
                    {
                        if (mSync == null)
                            mSync = view.GetType().GetMethod("SyncDoorAndPortalStatesFromScene",
                                System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic);
                        mSync?.Invoke(view, null);
                    }
                    catch (Exception e) { Hooks.Warn("mapgen door sync " + e); }
                }
            }
        }

        static void ApplyAndMeasure(MinimapData d, object rend, bool[] ok, Vector2[] pos, Vector2[] size)
        {
            MinimapView.SetData(d);
            for (int i = 0; i < d.rooms.Count; i++)
            {
                var args = new object[] { i, null, null, null };
                try { ok[i] = (bool)mMap.Invoke(rend, args); }
                catch { ok[i] = false; }
                if (!ok[i]) continue;
                pos[i] = (Vector2)args[1];
                size[i] = (Vector2)args[2];
            }
        }

        // Push each room's offset toward its target until the rendered error is
        // within Eps or the round budget runs out; the best offsets seen are
        // kept. Returns +Infinity when nothing could be measured.
        static float SolveOffsets(MinimapData d, object rend, bool[] ok, Vector2[] pos, Vector2[] size,
                                  Vector2[] target, int limit, out int rounds)
        {
            rounds = 0;
            int n = d.rooms.Count;
            var bestOff = new Vector2[n];
            float omega = 1.5f;
            float prevErr = float.MaxValue;
            float bestErr = float.MaxValue;
            bool any = false;
            for (int i = 0; i < n; i++) if (ok[i]) { any = true; break; }
            if (!any) return float.PositiveInfinity;
            float err = 0f;
            for (; rounds < limit; rounds++)
            {
                // CenterView recenters every room after offsets are applied, so
                // only the relative layout is controllable: compare in a frame
                // whose origin is the mean of (measured - target).
                float sx = 0f, sy = 0f;
                int cnt = 0;
                for (int i = 0; i < n; i++)
                {
                    if (!ok[i]) continue;
                    sx += pos[i].x - target[i].x;
                    sy += pos[i].y - target[i].y;
                    cnt++;
                }
                if (cnt == 0) return float.PositiveInfinity;
                sx /= cnt;
                sy /= cnt;
                err = 0f;
                for (int i = 0; i < n; i++)
                {
                    if (!ok[i]) continue;
                    err = Mathf.Max(err, Mathf.Max(Mathf.Abs(pos[i].x - target[i].x - sx), Mathf.Abs(pos[i].y - target[i].y - sy)));
                }
                if (err < bestErr)
                {
                    bestErr = err;
                    for (int i = 0; i < n; i++) bestOff[i] = d.rooms[i].offset;
                }
                if (err <= Eps) break;
                if (err > prevErr) omega = Mathf.Max(1f, omega * 0.5f);
                prevErr = err;
                for (int i = 0; i < n; i++)
                {
                    if (!ok[i]) continue;
                    d.rooms[i].offset += omega * new Vector2(target[i].x + sx - pos[i].x, target[i].y + sy - pos[i].y);
                }
                ApplyAndMeasure(d, rend, ok, pos, size);
            }
            if (bestErr < err)
            {
                for (int i = 0; i < n; i++) d.rooms[i].offset = bestOff[i];
                ApplyAndMeasure(d, rend, ok, pos, size);
                err = bestErr;
            }
            return err;
        }

        struct Edge
        {
            public int a, b;
            public float fa, fb;
            public float ga, gb;
            public bool sideA, sideB;
            public int ba, bb;
            public int rowA, rowB;
            public bool ia, ib;
            public int emA, emB;
        }

        static float Frac(float x, Rect b)
        {
            return b.width > 0f ? Mathf.Clamp01((x - b.xMin) / b.width) : 0.5f;
        }

        static float FracY(float y, Rect b)
        {
            return b.height > 0f ? Mathf.Clamp01((y - b.yMin) / b.height) : 0.5f;
        }

        static float Median(List<float> xs)
        {
            if (xs.Count == 0) return 0f;
            xs.Sort();
            return xs[xs.Count / 2];
        }

        static int[] BandMap(MinimapData d, out List<List<int>> bands)
        {
            var rows = new List<int>();
            foreach (var r in d.rooms)
                if (!r.unused && !rows.Contains(r.row)) rows.Add(r.row);
            rows.Sort();
            int n = d.rooms.Count;
            var band = new int[n];
            for (int i = 0; i < n; i++) band[i] = rows.IndexOf(d.rooms[i].row);
            bands = new List<List<int>>(rows.Count);
            for (int b = 0; b < rows.Count; b++) bands.Add(new List<int>());
            return band;
        }

        static List<Edge> BuildEdges(MinimapData d, bool[] ok, int[] band)
        {
            int n = d.rooms.Count;
            var edges = new List<Edge>();
            foreach (var c in d.connections)
            {
                if (c.unused) continue;
                int a = c.roomIndexA, b = c.roomIndexB;
                if (a == b || a < 0 || b < 0 || a >= n || b >= n || !ok[a] || !ok[b]) continue;
                var ra = d.rooms[a].bounds;
                var rb = d.rooms[b].bounds;
                edges.Add(new Edge
                {
                    a = a, b = b,
                    fa = Frac(c.doorPositionA.x, ra),
                    fb = Frac(c.doorPositionB.x, rb),
                    ga = FracY(c.doorPositionA.y, ra),
                    gb = FracY(c.doorPositionB.y, rb),
                    sideA = c.doorPositionA.x >= ra.center.x,
                    sideB = c.doorPositionB.x >= rb.center.x,
                    ba = band[a], bb = band[b],
                    rowA = d.rooms[a].row, rowB = d.rooms[b].row,
                    ia = c.instantA, ib = c.instantB,
                    emA = (int)c.edgeModeA, emB = (int)c.edgeModeB
                });
            }
            return edges;
        }

        static bool Gaps(bool[] ok, Vector2[] size, out float gapX, out float gapY)
        {
            var ws = new List<float>();
            var hs = new List<float>();
            for (int i = 0; i < size.Length; i++)
                if (ok[i]) { ws.Add(size[i].x); hs.Add(size[i].y); }
            gapX = ws.Count == 0 ? 10f : Mathf.Clamp(Median(ws) * 0.14f, 10f, 60f);
            gapY = hs.Count == 0 ? 30f : Mathf.Clamp(Median(hs) * 0.55f, 30f, 110f);
            return ws.Count > 0;
        }

        // Re-pick connector attachment points for rendering. Same-band links
        // share one y (flat line); cross-band links share one x clamped into
        // the overlap of both rooms (vertical line). Both are biased toward
        // the original points so the quest arrow, which still matches scene
        // door world positions, lands on the same spot of the room edge.
        static bool RepickDoors(MinimapData d, int[] band, Vector2[] t, Vector2[] size)
        {
            bool changed = false;
            foreach (var c in d.connections)
            {
                if (c.unused) continue;
                int a = c.roomIndexA, b = c.roomIndexB;
                if (a == b || a < 0 || b < 0 || a >= t.Length || b >= t.Length) continue;
                var ra = d.rooms[a].bounds;
                var rb = d.rooms[b].bounds;
                if (ra.width <= 0f || ra.height <= 0f || rb.width <= 0f || rb.height <= 0f) continue;
                if (size[a].x < 4f || size[b].x < 4f || size[a].y < 4f || size[b].y < 4f) continue;

                Vector2 na = c.doorPositionA, nb = c.doorPositionB;
                if (band[a] == band[b])
                {
                    float ya = t[a].y + (FracY(c.doorPositionA.y, ra) - 0.5f) * size[a].y;
                    float yb = t[b].y + (FracY(c.doorPositionB.y, rb) - 0.5f) * size[b].y;
                    float lo = Mathf.Max(t[a].y - size[a].y * 0.5f, t[b].y - size[b].y * 0.5f) + 2f;
                    float hi = Mathf.Min(t[a].y + size[a].y * 0.5f, t[b].y + size[b].y * 0.5f) - 2f;
                    float faY, fbY;
                    if (lo <= hi)
                    {
                        float y = Mathf.Clamp((ya + yb) * 0.5f, lo, hi);
                        faY = YFracAt(y, t[a].y, size[a].y);
                        fbY = YFracAt(y, t[b].y, size[b].y);
                    }
                    else { faY = 0.5f; fbY = 0.5f; }
                    // Attach to the facing side so the line never doubles back.
                    bool aLeft = t[a].x <= t[b].x;
                    float faX = aLeft ? 0.9f : 0.1f;
                    float fbX = aLeft ? 0.1f : 0.9f;
                    na = new Vector2(ra.xMin + faX * ra.width, ra.yMin + faY * ra.height);
                    nb = new Vector2(rb.xMin + fbX * rb.width, rb.yMin + fbY * rb.height);
                }
                else
                {
                    float xa = t[a].x + (Frac(c.doorPositionA.x, ra) - 0.5f) * size[a].x;
                    float xb = t[b].x + (Frac(c.doorPositionB.x, rb) - 0.5f) * size[b].x;
                    float lo = Mathf.Max(t[a].x - size[a].x * 0.5f, t[b].x - size[b].x * 0.5f) + 2f;
                    float hi = Mathf.Min(t[a].x + size[a].x * 0.5f, t[b].x + size[b].x * 0.5f) - 2f;
                    float fa, fb;
                    if (lo <= hi)
                    {
                        float x = Mathf.Clamp((xa + xb) * 0.5f, lo, hi);
                        fa = XFracAt(x, t[a].x, size[a].x);
                        fb = XFracAt(x, t[b].x, size[b].x);
                    }
                    else
                    {
                        bool aLeft = t[a].x <= t[b].x;
                        fa = aLeft ? 0.98f : 0.02f;
                        fb = aLeft ? 0.02f : 0.98f;
                    }
                    na = new Vector2(ra.xMin + fa * ra.width, c.doorPositionA.y);
                    nb = new Vector2(rb.xMin + fb * rb.width, c.doorPositionB.y);
                }
                if ((na - c.doorPositionA).sqrMagnitude > 0.0001f || (nb - c.doorPositionB).sqrMagnitude > 0.0001f)
                {
                    c.doorPositionA = na;
                    c.doorPositionB = nb;
                    changed = true;
                }
            }
            return changed;
        }

        static float YFracAt(float y, float cy, float h)
        {
            return h > 0f ? Mathf.Clamp((y - cy) / h + 0.5f, 0.03f, 0.97f) : 0.5f;
        }

        static float XFracAt(float x, float cx, float w)
        {
            return w > 0f ? Mathf.Clamp((x - cx) / w + 0.5f, 0.02f, 0.98f) : 0.5f;
        }

        static bool ComputeTargets(MinimapData d, bool[] ok, Vector2[] pos, Vector2[] size,
                                   out Vector2[] target, out int[] band, out List<List<int>> bands)
        {
            target = null;
            band = null;
            bands = null;
            int n = d.rooms.Count;

            band = BandMap(d, out bands);
            if (bands.Count == 0) return false;
            for (int i = 0; i < n; i++) if (ok[i]) bands[band[i]].Add(i);

            var edges = BuildEdges(d, ok, band);

            float gapX, gapY;
            if (!Gaps(ok, size, out gapX, out gapY)) return false;

            foreach (var list in bands) list.Sort((x, y) => pos[x].x.CompareTo(pos[y].x));

            var best = Layout(bands, band, size, edges, gapX, gapY, pos);
            float bestCost = Cost(edges, best, size);
            var hint = best;
            for (int it = 0; it < 10; it++)
            {
                SortByMedian(bands, edges, hint);
                Improve(bands, band, size, edges, gapX, gapY, ref best, ref bestCost);
                hint = best;
                var cand = Layout(bands, band, size, edges, gapX, gapY, hint);
                float c = Cost(edges, cand, size);
                if (c < bestCost) { bestCost = c; best = cand; }
                hint = best;
            }

            RefineOrder(bands, band, size, edges, gapX, gapY, ref best, ref bestCost);

            AlignSpans(bands, size, edges, gapX, ref best);

            target = best;
            return true;
        }

        // Rendered attachment point for one end of a connector: repick the door
        // the same way RepickDoors does, then resolve it through the renderer's
        // own rules (ResolveEdge/MapDoorToEdge/MapDoorToVerticalEdge).
        static Vector2 DrawnPoint(Vector2[] t, Vector2[] size, Edge e, bool atA)
        {
            int i = atA ? e.a : e.b;
            int rowI = atA ? e.rowA : e.rowB;
            int rowO = atA ? e.rowB : e.rowA;
            int em = atA ? e.emA : e.emB;
            bool inst = atA ? e.ia : e.ib;

            Vector2 door;
            if (e.ba == e.bb)
            {
                float ya = t[e.a].y + (e.ga - 0.5f) * size[e.a].y;
                float yb = t[e.b].y + (e.gb - 0.5f) * size[e.b].y;
                float lo = Mathf.Max(t[e.a].y - size[e.a].y * 0.5f, t[e.b].y - size[e.b].y * 0.5f) + 2f;
                float hi = Mathf.Min(t[e.a].y + size[e.a].y * 0.5f, t[e.b].y + size[e.b].y * 0.5f) - 2f;
                float y = lo <= hi ? Mathf.Clamp((ya + yb) * 0.5f, lo, hi) : t[i].y;
                bool aLeft = t[e.a].x <= t[e.b].x;
                door = new Vector2(t[i].x + ((atA == aLeft) ? 0.4f : -0.4f) * size[i].x, y);
            }
            else
            {
                float wa = size[e.a].x, wb = size[e.b].x;
                float lo = Mathf.Max(t[e.a].x - wa * 0.5f, t[e.b].x - wb * 0.5f) + 2f;
                float hi = Mathf.Min(t[e.a].x + wa * 0.5f, t[e.b].x + wb * 0.5f) - 2f;
                float x;
                if (lo <= hi)
                    x = Mathf.Clamp((t[e.a].x + (e.fa - 0.5f) * wa + t[e.b].x + (e.fb - 0.5f) * wb) * 0.5f, lo, hi);
                else
                {
                    bool aLeft = t[e.a].x <= t[e.b].x;
                    x = atA == aLeft ? t[i].x + 0.48f * size[i].x : t[i].x - 0.48f * size[i].x;
                }
                float g = atA ? e.ga : e.gb;
                door = new Vector2(x, t[i].y + (g - 0.5f) * size[i].y);
            }

            if (em == 3) return new Vector2(t[i].x - 0.5f * size[i].x, door.y);
            if (em == 4) return new Vector2(t[i].x + 0.5f * size[i].x, door.y);
            bool horizontal = em == 1 || (em == 0 && rowI == rowO && inst);
            if (horizontal)
                return new Vector2(t[i].x + (door.x >= t[i].x ? 0.5f : -0.5f) * size[i].x, door.y);
            return new Vector2(door.x, t[i].y + (rowO >= rowI ? 0.5f : -0.5f) * size[i].y);
        }

        static float DrawnCost(List<Edge> edges, Vector2[] t, Vector2[] size)
        {
            int m = edges.Count;
            var pa = new Vector2[m];
            var pb = new Vector2[m];
            float sum = 0f;
            for (int i = 0; i < m; i++)
            {
                pa[i] = DrawnPoint(t, size, edges[i], true);
                pb[i] = DrawnPoint(t, size, edges[i], false);
                float dx = Mathf.Abs(pa[i].x - pb[i].x);
                float dy = Mathf.Abs(pa[i].y - pb[i].y);
                // A flat link reads clean even when long; a diagonal is what
                // looks messy, so slant dx must outweigh saved horizontal span.
                sum += dx * (dx > 1.5f && dy > 1.5f ? 4f : 1f);
            }
            int cross = 0;
            for (int i = 0; i < m; i++)
            {
                var p = edges[i];
                for (int j = i + 1; j < m; j++)
                {
                    var q = edges[j];
                    if (p.a == q.a || p.a == q.b || p.b == q.a || p.b == q.b) continue;
                    if (SegCross(pa[i], pb[i], pa[j], pb[j])) cross++;
                }
            }
            int thru = 0;
            for (int i = 0; i < m; i++)
            {
                for (int r = 0; r < t.Length; r++)
                {
                    if (r == edges[i].a || r == edges[i].b) continue;
                    if (size[r].x < 3f || size[r].y < 3f) continue;
                    if (SegHitsRect(pa[i], pb[i], t[r], size[r])) { thru++; break; }
                }
            }
            return sum + 150f * cross + 300f * thru;
        }

        // Free the horizontal room positions inside their bands: shift a room
        // anywhere its neighbours' gaps allow (bounded) when that shortens the
        // connectors actually drawn. Accepts a move only on a strict decrease.
        static void AlignSpans(List<List<int>> bands, Vector2[] size, List<Edge> edges, float gapX, ref Vector2[] t)
        {
            float start = DrawnCost(edges, t, size);
            float best = start;
            for (int pass = 0; pass < 3; pass++)
            {
                bool moved = false;
                foreach (var list in bands)
                {
                    for (int k = 0; k < list.Count; k++)
                    {
                        int i = list[k];
                        float w = size[i].x;
                        float lo = k > 0
                            ? t[list[k - 1]].x + size[list[k - 1]].x * 0.5f + gapX + w * 0.5f
                            : t[i].x - 240f;
                        float hi = k + 1 < list.Count
                            ? t[list[k + 1]].x - size[list[k + 1]].x * 0.5f - gapX - w * 0.5f
                            : t[i].x + 240f;
                        lo = Mathf.Max(lo, t[i].x - 240f);
                        hi = Mathf.Min(hi, t[i].x + 240f);
                        if (hi <= lo) continue;
                        float ox = t[i].x;
                        float bx = ox, bc = best;
                        for (float x = lo; x <= hi; x += 4f)
                        {
                            t[i].x = x;
                            float c = DrawnCost(edges, t, size);
                            if (c < bc - 0.01f) { bc = c; bx = x; }
                        }
                        t[i].x = hi;
                        float ch = DrawnCost(edges, t, size);
                        if (ch < bc - 0.01f) { bc = ch; bx = hi; }
                        t[i].x = bx;
                        if (Mathf.Abs(bx - ox) > 0.01f)
                        {
                            best = bc;
                            moved = true;
                        }
                    }
                }
                if (!moved) break;
            }
            Hooks.Info("mapgen align: cost " + start.ToString("F0") + "->" + best.ToString("F0"));
        }

        // Total connector length (same-band spans and cross-band slants alike)
        // plus a penalty per crossing; used to pick band orders and positions.
        static float AttachX(Vector2[] t, Vector2[] size, int i, float f)
        {
            return t[i].x + (f - 0.5f) * size[i].x;
        }

        static float Cost(List<Edge> edges, Vector2[] t, Vector2[] size)
        {
            float sum = 0f;
            foreach (var e in edges)
                sum += Mathf.Abs(AttachX(t, size, e.a, e.fa) - AttachX(t, size, e.b, e.fb));
            return sum + 150f * Crossings(edges, t) + 300f * ThroughHits(edges, t, size);
        }

        // Rendered connector endpoints, matching MapDoorToEdge /
        // MapDoorToVerticalEdge: same-band links attach to the room side
        // chosen by the door's world x, cross-band links attach to the
        // vertical edge at the door's x fraction.
        static Vector2 EdgePoint(Vector2[] t, Vector2[] size, Edge e, bool atA)
        {
            int i = atA ? e.a : e.b;
            if (e.ba == e.bb)
            {
                bool right = atA ? e.sideA : e.sideB;
                float f = atA ? e.ga : e.gb;
                return new Vector2(
                    t[i].x + (right ? 0.5f : -0.5f) * size[i].x,
                    t[i].y + (f - 0.5f) * size[i].y);
            }
            float fx = atA ? e.fa : e.fb;
            bool up = atA ? e.bb > e.ba : e.ba > e.bb;
            return new Vector2(
                t[i].x + (fx - 0.5f) * size[i].x,
                t[i].y + (up ? 0.5f : -0.5f) * size[i].y);
        }

        // Count connectors that cut through an unrelated room. The rectangle
        // is inset and the segment is trimmed so a line grazing a taller
        // neighbour's edge does not count.
        static int ThroughHits(List<Edge> edges, Vector2[] t, Vector2[] size)
        {
            int hits = 0;
            foreach (var e in edges)
            {
                var pa = EdgePoint(t, size, e, true);
                var pb = EdgePoint(t, size, e, false);
                for (int i = 0; i < t.Length; i++)
                {
                    if (i == e.a || i == e.b) continue;
                    if (size[i].x < 3f || size[i].y < 3f) continue;
                    if (SegHitsRect(pa, pb, t[i], size[i])) { hits++; break; }
                }
            }
            return hits;
        }

        static bool SegHitsRect(Vector2 p, Vector2 q, Vector2 c, Vector2 s)
        {
            float loX = c.x - s.x * 0.5f + 4f, hiX = c.x + s.x * 0.5f - 4f;
            float loY = c.y - s.y * 0.5f + 4f, hiY = c.y + s.y * 0.5f - 4f;
            if (loX >= hiX || loY >= hiY) return false;
            float x0 = p.x, y0 = p.y, x1 = q.x, y1 = q.y;
            float ddx = x1 - x0, ddy = y1 - y0;
            float len = Mathf.Sqrt(ddx * ddx + ddy * ddy);
            if (len > 8f)
            {
                float k = 3f / len;
                x0 += ddx * k; y0 += ddy * k;
                x1 -= ddx * k; y1 -= ddy * k;
            }
            float dx = x1 - x0, dy = y1 - y0;
            float t0 = 0f, t1 = 1f;
            if (Mathf.Abs(dx) < 1e-6f)
            {
                if (x0 < loX || x0 > hiX) return false;
            }
            else
            {
                float a = (loX - x0) / dx, b = (hiX - x0) / dx;
                if (a > b) { float tmp = a; a = b; b = tmp; }
                t0 = Mathf.Max(t0, a); t1 = Mathf.Min(t1, b);
                if (t0 > t1) return false;
            }
            if (Mathf.Abs(dy) < 1e-6f)
            {
                if (y0 < loY || y0 > hiY) return false;
            }
            else
            {
                float a = (loY - y0) / dy, b = (hiY - y0) / dy;
                if (a > b) { float tmp = a; a = b; b = tmp; }
                t0 = Mathf.Max(t0, a); t1 = Mathf.Min(t1, b);
                if (t0 > t1) return false;
            }
            return true;
        }

        static void SortByMedian(List<List<int>> bands, List<Edge> edges, Vector2[] hint)
        {
            foreach (var list in bands)
            {
                var med = new float[hint.Length];
                foreach (int i in list)
                {
                    var xs = new List<float>();
                    foreach (var e in edges)
                    {
                        if (e.ba == e.bb) continue;
                        if (e.a == i) xs.Add(hint[e.b].x);
                        else if (e.b == i) xs.Add(hint[e.a].x);
                    }
                    med[i] = xs.Count > 0 ? Median(xs) : hint[i].x;
                }
                var idx = new Dictionary<int, int>();
                for (int k = 0; k < list.Count; k++) idx[list[k]] = k;
                list.Sort((x, y) =>
                {
                    int c = med[x].CompareTo(med[y]);
                    return c != 0 ? c : idx[x].CompareTo(idx[y]);
                });
            }
        }

        static void Improve(List<List<int>> bands, int[] bandOf, Vector2[] size, List<Edge> edges,
                            float gapX, float gapY, ref Vector2[] best, ref float bestCost)
        {
            for (int pass = 0; pass < 4; pass++)
            {
                bool moved = false;
                for (int b = 0; b < bands.Count; b++)
                {
                    var list = bands[b];
                    for (int k = 0; k + 1 < list.Count; k++)
                    {
                        int tmp = list[k];
                        list[k] = list[k + 1];
                        list[k + 1] = tmp;
                        var cand = Layout(bands, bandOf, size, edges, gapX, gapY, best);
                        float c = Cost(edges, cand, size);
                        if (c + 0.01f < bestCost)
                        {
                            bestCost = c;
                            best = cand;
                            moved = true;
                        }
                        else
                        {
                            int t2 = list[k];
                            list[k] = list[k + 1];
                            list[k + 1] = t2;
                        }
                    }
                }
                if (!moved) break;
            }
        }

        // Exhaustive order refinement after the local search: band sizes are
        // small, so the full product of per-band permutations is scored when
        // it fits the cap; otherwise bands are improved in pairs.
        static void RefineOrder(List<List<int>> bands, int[] bandOf, Vector2[] size, List<Edge> edges,
                                float gapX, float gapY, ref Vector2[] best, ref float bestCost)
        {
            int m = bands.Count;
            double combos = 1.0;
            for (int b = 0; b < m; b++)
            {
                combos *= Fact(bands[b].Count);
                if (combos > 20000.0) break;
            }
            if (combos <= 20000.0)
            {
                var all = new int[m];
                for (int b = 0; b < m; b++) all[b] = b;
                SearchSubset(all, bands, bandOf, size, edges, gapX, gapY, ref best, ref bestCost);
                return;
            }
            for (int pass = 0; pass < 2; pass++)
            {
                bool moved = false;
                for (int b1 = 0; b1 < m; b1++)
                {
                    for (int b2 = b1 + 1; b2 < m; b2++)
                    {
                        if (Fact(bands[b1].Count) * Fact(bands[b2].Count) > 20000.0) continue;
                        float before = bestCost;
                        SearchSubset(new[] { b1, b2 }, bands, bandOf, size, edges, gapX, gapY, ref best, ref bestCost);
                        if (bestCost + 0.01f < before) moved = true;
                    }
                }
                if (!moved) break;
            }
        }

        static void SearchSubset(int[] subset, List<List<int>> bands, int[] bandOf, Vector2[] size,
                                 List<Edge> edges, float gapX, float gapY, ref Vector2[] best, ref float bestCost)
        {
            var keep = new int[bands.Count][];
            foreach (int b in subset) keep[b] = bands[b].ToArray();
            EnumerateOrders(subset, 0, bands, bandOf, size, edges, gapX, gapY, ref best, ref bestCost, keep);
            foreach (int b in subset)
            {
                var list = bands[b];
                list.Clear();
                list.AddRange(keep[b]);
            }
        }

        static void EnumerateOrders(int[] subset, int pos, List<List<int>> bands, int[] bandOf, Vector2[] size,
                                    List<Edge> edges, float gapX, float gapY, ref Vector2[] best, ref float bestCost,
                                    int[][] keep)
        {
            if (pos == subset.Length)
            {
                var t = Layout(bands, bandOf, size, edges, gapX, gapY, best);
                float c = Cost(edges, t, size);
                if (c + 0.01f < bestCost)
                {
                    bestCost = c;
                    best = t;
                    for (int b = 0; b < bands.Count; b++)
                        if (keep[b] != null) keep[b] = bands[b].ToArray();
                }
                return;
            }
            int bi = subset[pos];
            var list = bands[bi];
            var orig = list.ToArray();
            var perm = new int[orig.Length];
            for (int k = 0; k < perm.Length; k++) perm[k] = k;
            do
            {
                for (int k = 0; k < list.Count; k++) list[k] = orig[perm[k]];
                EnumerateOrders(subset, pos + 1, bands, bandOf, size, edges, gapX, gapY, ref best, ref bestCost, keep);
            } while (NextPerm(perm));
            for (int k = 0; k < list.Count; k++) list[k] = orig[k];
        }

        static double Fact(int n)
        {
            double f = 1.0;
            for (int i = 2; i <= n; i++) { f *= i; if (f > 1e9) return f; }
            return f;
        }

        static bool NextPerm(int[] a)
        {
            int i = a.Length - 2;
            while (i >= 0 && a[i] >= a[i + 1]) i--;
            if (i < 0) return false;
            int j = a.Length - 1;
            while (a[j] <= a[i]) j--;
            int tmp = a[i]; a[i] = a[j]; a[j] = tmp;
            System.Array.Reverse(a, i + 1, a.Length - i - 1);
            return true;
        }

        // Least-squares band placement: rooms keep the order chosen above and
        // sit as close as possible to their door-aligned targets subject to the
        // no-overlap chain (isotonic regression, PAVA).
        static void AssignBand(List<int> list, Vector2[] size, float[] ideal, bool[] has, float gapX, float bandY, Vector2[] t)
        {
            int n = list.Count;
            if (n == 0) return;
            var cum = new float[n];
            var y = new float[n];
            for (int k = 0; k < n; k++)
            {
                cum[k] = k == 0 ? 0f : cum[k - 1] + (size[list[k - 1]].x + size[list[k]].x) * 0.5f + gapX;
                y[k] = (has[list[k]] ? ideal[list[k]] : t[list[k]].x) - cum[k];
            }
            var v = new float[n];
            var cnt = new int[n];
            int m = 0;
            for (int k = 0; k < n; k++)
            {
                v[m] = y[k];
                cnt[m] = 1;
                m++;
                while (m >= 2 && v[m - 2] > v[m - 1])
                {
                    float nv = (v[m - 2] * cnt[m - 2] + v[m - 1] * cnt[m - 1]) / (cnt[m - 2] + cnt[m - 1]);
                    int nc = cnt[m - 2] + cnt[m - 1];
                    m--;
                    v[m - 1] = nv;
                    cnt[m - 1] = nc;
                }
            }
            int idx = 0;
            for (int b = 0; b < m; b++)
            {
                for (int c = 0; c < cnt[b]; c++)
                {
                    t[list[idx]] = new Vector2(v[b] + cum[idx], bandY);
                    idx++;
                }
            }
        }

        static Vector2[] Layout(List<List<int>> bands, int[] bandOf, Vector2[] size, List<Edge> edges, float gapX, float gapY, Vector2[] hint)
        {
            int n = bandOf.Length;
            var t = new Vector2[n];
            int m = bands.Count;
            var bh = new float[m];
            var by = new float[m];
            for (int b = 0; b < m; b++)
            {
                float h = 0f;
                foreach (int i in bands[b]) h = Mathf.Max(h, size[i].y);
                bh[b] = h;
                by[b] = b == 0 ? 0f : by[b - 1] + (bh[b - 1] + h) * 0.5f + gapY;
            }
            var ideal = new float[n];
            var has = new bool[n];
            for (int b = 0; b < m; b++)
            {
                var list = bands[b];
                for (int k = 0; k < list.Count; k++)
                {
                    int i = list[k];
                    var xs = new List<float>();
                    foreach (var e in edges)
                    {
                        if (e.ba == e.bb) continue;
                        int o;
                        float fi, fo;
                        if (e.a == i) { o = e.b; fi = e.fa; fo = e.fb; }
                        else if (e.b == i) { o = e.a; fi = e.fb; fo = e.fa; }
                        else continue;
                        if (bandOf[o] >= b) continue;
                        xs.Add(t[o].x + (fo - 0.5f) * size[o].x - (fi - 0.5f) * size[i].x);
                    }
                    has[i] = xs.Count > 0;
                    ideal[i] = has[i] ? Median(xs) : hint[i].x;
                }
                AssignBand(list, size, ideal, has, gapX, by[b], t);
            }
            return t;
        }

        static int Crossings(List<Edge> edges, Vector2[] t)
        {
            var ce = new List<Edge>();
            foreach (var e in edges) if (e.ba != e.bb) ce.Add(e);
            int c = 0;
            for (int i = 0; i < ce.Count; i++)
            {
                for (int j = i + 1; j < ce.Count; j++)
                {
                    var p = ce[i];
                    var q = ce[j];
                    if (p.a == q.a || p.a == q.b || p.b == q.a || p.b == q.b) continue;
                    if (SegCross(t[p.a], t[p.b], t[q.a], t[q.b])) c++;
                }
            }
            return c;
        }

        static bool SegCross(Vector2 p1, Vector2 p2, Vector2 p3, Vector2 p4)
        {
            float d1 = Cross(p3, p4, p1);
            float d2 = Cross(p3, p4, p2);
            float d3 = Cross(p1, p2, p3);
            float d4 = Cross(p1, p2, p4);
            return ((d1 > 0f && d2 < 0f) || (d1 < 0f && d2 > 0f)) &&
                   ((d3 > 0f && d4 < 0f) || (d3 < 0f && d4 > 0f));
        }

        static float Cross(Vector2 a, Vector2 b, Vector2 p)
        {
            return (b.x - a.x) * (p.y - a.y) - (b.y - a.y) * (p.x - a.x);
        }
    }

    public sealed class MapGenDriver : MonoBehaviour
    {
        internal MinimapData pending;
        int frames;
        int attempts;

        void Update()
        {
            if (pending == null) return;
            var view = MinimapView.Instance;
            if (view == null) return;
            if (view.data != pending)
            {
                if (++frames < 2) return;
                try
                {
                    var ui = GameUIManager.Instance;
                    if (ui != null) ui.ReadyMinimapData(pending);
                    else MinimapView.SetData(pending);
                    Hooks.Info("mapgen: applied via driver (" + (ui != null ? "GameUIManager" : "MinimapView") + ")");
                }
                catch (Exception e) { Hooks.Warn("mapgen apply " + e); }
            }
            // The minimap view may not be built yet; retry a few frames before
            // giving up so the polished placement is not lost.
            bool polished = false;
            try { polished = MapPolish.Apply(pending, view); }
            catch (Exception e) { Hooks.Warn("mapgen polish " + e); }
            if (!polished && pending.rooms.Count >= 2 && ++attempts < 8)
            {
                frames = 0;
                return;
            }
            pending = null;
        }
    }
}
