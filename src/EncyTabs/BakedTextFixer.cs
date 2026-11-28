using System;
using System.Collections.Generic;
using System.IO;
using Airi2.MultilingualSystem;
using UnityEngine;
using UnityEngine.UI;
using Object = UnityEngine.Object;

namespace GH2EncyTabs
{
    /// <summary>
    /// Replaces bitmap text that is baked into an art texture with the Chinese
    /// repaint found in _tex_cn next to the executable, keyed on the original
    /// Texture2D name.
    ///
    /// These textures reach the screen two ways and each needs its own handling.
    /// A whole-sheet sprite (town signage, the construction placard, the ending
    /// card) samples the texture at its own rect, so it is replaced by a sprite
    /// cut from the repaint at that rect and anchor. A cell of a packed atlas
    /// (the battle damage numbers) samples a rect that is not its own, so it is
    /// left alone and the atlas texture is rewritten in place instead: the
    /// packing, pivots and rotation then stay exactly as the atlas made them and
    /// only the pixels change.
    ///
    /// Only active for the official Simplified Chinese language setting.
    /// </summary>
    public sealed class BakedTextFixer : MonoBehaviour
    {
        sealed class Entry
        {
            public string path;
            public Texture2D tex;
            public bool tried;
            public readonly Dictionary<string, Sprite> sprites = new Dictionary<string, Sprite>(StringComparer.Ordinal);
        }

        static readonly Dictionary<string, Entry> Cache = new Dictionary<string, Entry>(StringComparer.Ordinal);
        static readonly HashSet<Texture2D> Written = new HashSet<Texture2D>();
        static string dir;
        static HashSet<string> keys;

        internal static int Swapped;
        internal static int WrittenCount;

        int tick;
        int packTick;

        void Update()
        {
            // battle popups live for about a second, so the pass has to be fast
            // enough that the Latin never gets a frame to show itself
            if (++tick < 4) return;
            tick = 0;
            if (!IsChinese() || !Directory.Exists(Dir())) return;
            Pass();
            // a packed atlas cannot be re-cut cell by cell, so its texture is
            // rewritten where it stands; that only needs doing once per object
            // and a scene load is the only thing that makes a new one
            if (++packTick < 40) return;
            packTick = 0;
            try { Packed(); }
            catch (Exception e) { Hooks.Warn("baked atlas " + e); }
        }

        internal static void Pass()
        {
            var self = Instance;
            if (self == null) return;
            try { self.Sprites(); }
            catch (Exception e) { Hooks.Warn("baked sprites " + e); }
        }

        internal static void Pack()
        {
            var self = Instance;
            if (self == null) return;
            try { self.Packed(); }
            catch (Exception e) { Hooks.Warn("baked atlas " + e); }
        }

        static BakedTextFixer Instance;

        void Awake()
        {
            Instance = this;
        }

        void Sprites()
        {
            var srs = Object.FindObjectsOfType<SpriteRenderer>();
            for (int i = 0; i < srs.Length; i++)
            {
                var sr = srs[i];
                if (sr == null) continue;
                var s = sr.sprite;
                var rep = ResolveSprite(s);
                if (rep != null && !ReferenceEquals(rep, s)) { sr.sprite = rep; Swapped++; }
            }
            var imgs = Object.FindObjectsOfType<Image>();
            for (int i = 0; i < imgs.Length; i++)
            {
                var im = imgs[i];
                if (im == null) continue;
                var s = im.sprite;
                var rep = ResolveSprite(s);
                if (rep != null && !ReferenceEquals(rep, s)) { im.sprite = rep; Swapped++; }
            }
        }

        static Sprite ResolveSprite(Sprite orig)
        {
            if (orig == null) return null;
            var tex = orig.texture;
            if (tex == null) return null;
            Entry e;
            string key = tex.name;
            // A sprite whose uv does not land on its own rect has been repacked
            // into an atlas sheet; cutting it would sample the wrong pixels, and
            // those are served by rewriting the atlas texture in place instead.
            if (!SamplesOwnRect(orig, tex.width, tex.height)) return null;
            if (!Cache.TryGetValue(key, out e))
            {
                e = new Entry { path = Path.Combine(Dir(), key + ".png") };
                Cache[key] = e;
            }
            var rep = Resolve(key);
            if (rep == null) return null;
            var r = orig.rect;
            string skey = ((int)r.x) + "," + ((int)r.y) + "," + ((int)r.width) + "," + ((int)r.height);
            Sprite s;
            if (e.sprites.TryGetValue(skey, out s)) return s;
            var ppu = orig.pixelsPerUnit;
            if (ppu <= 0f) ppu = 100f;
            // Sprite.Create takes the anchor as a fraction of the rect while
            // Sprite.pivot hands back pixels of a space that need not be the one
            // being cut from, so recover the fraction from the original bounds:
            // bounds.min is where the rect sits under a zero anchor.
            var b = orig.bounds;
            var pv = new Vector2((r.x - b.min.x * ppu) / Mathf.Max(1e-6f, r.width),
                                 (r.y - b.min.y * ppu) / Mathf.Max(1e-6f, r.height));
            s = Sprite.Create(rep, r, pv, ppu, 0, SpriteMeshType.FullRect);
            s.name = orig.name;
            s.hideFlags = HideFlags.DontSave;
            e.sprites[skey] = s;
            Hooks.Info("baked sprite " + orig.name + " from " + key + " " + s.bounds + " vs " + b);
            return s;
        }

        static bool SamplesOwnRect(Sprite orig, int w, int h)
        {
            var uvs = orig.uv;
            if (uvs == null || uvs.Length == 0) return false;
            float u0 = 1f, v0 = 1f, u1 = 0f, v1 = 0f;
            for (int i = 0; i < uvs.Length; i++)
            {
                if (uvs[i].x < u0) u0 = uvs[i].x;
                if (uvs[i].x > u1) u1 = uvs[i].x;
                if (uvs[i].y < v0) v0 = uvs[i].y;
                if (uvs[i].y > v1) v1 = uvs[i].y;
            }
            var r = orig.rect;
            // uv runs bottom up, the rect runs top down
            return Mathf.Abs(u0 * w - r.x) <= 2f
                && Mathf.Abs((1f - v1) * h - r.y) <= 2f
                && Mathf.Abs((u1 - u0) * w - r.width) <= 2f
                && Mathf.Abs((v1 - v0) * h - r.height) <= 2f;
        }

        /// <summary>
        /// Rewrites the texture an atlas was packed into, in place, so that every
        /// cell keeps its own rect, pivot and rotation and only the pixels change.
        /// </summary>
        void Packed()
        {
            var texs = Resources.FindObjectsOfTypeAll<Texture2D>();
            for (int i = 0; i < texs.Length; i++)
            {
                var t = texs[i];
                if (t == null || Written.Contains(t)) continue;
                Written.Add(t);
                if (!t.name.StartsWith("sactx-", StringComparison.Ordinal)) continue;
                if (!Keys().Contains(t.name)) continue;
                try
                {
                    var p = Path.Combine(Dir(), t.name + ".png");
                    if (!File.Exists(p)) continue;
                    var w0 = t.width;
                    var h0 = t.height;
                    if (!t.LoadImage(File.ReadAllBytes(p))) continue;
                    if (t.width != w0 || t.height != h0)
                    {
                        Hooks.Warn("baked atlas resized " + t.name + " " + w0 + "x" + h0
                                   + " -> " + t.width + "x" + t.height);
                        continue;
                    }
                    WrittenCount++;
                    Hooks.Info("baked atlas overwritten " + t.name + " " + w0 + "x" + h0);
                }
                catch (Exception e) { Hooks.Warn("baked atlas " + t.name + " " + e); }
            }
        }

        static Texture2D Resolve(string key)
        {
            if (string.IsNullOrEmpty(key) || !Keys().Contains(key)) return null;
            Entry e;
            if (!Cache.TryGetValue(key, out e))
            {
                e = new Entry { path = Path.Combine(Dir(), key + ".png") };
                Cache[key] = e;
            }
            if (e.tex != null || e.tried) return e.tex;
            e.tried = true;
            try
            {
                if (!File.Exists(e.path)) return null;
                var tmp = new Texture2D(2, 2, TextureFormat.RGBA32, false);
                if (!ImageConversion.LoadImage(tmp, File.ReadAllBytes(e.path)) || tmp.width <= 8)
                {
                    Object.Destroy(tmp);
                    return null;
                }
                // the originals are mipmapped scene art; a decoded PNG is not,
                // and without the chain the town signage shimmers when the
                // camera moves
                var tex = new Texture2D(tmp.width, tmp.height, TextureFormat.RGBA32, true, false);
                tex.SetPixels(tmp.GetPixels());
                tex.Apply(true);
                Object.Destroy(tmp);
                tex.name = key + "_cn";
                tex.wrapMode = TextureWrapMode.Clamp;
                tex.hideFlags = HideFlags.DontSave;
                e.tex = tex;
                Hooks.Info("baked art " + key + " -> " + tex.width + "x" + tex.height);
            }
            catch (Exception ex) { Hooks.Warn("baked load " + key + " " + ex); }
            return e.tex;
        }

        static HashSet<string> Keys()
        {
            if (keys != null) return keys;
            var set = new HashSet<string>(StringComparer.Ordinal);
            try
            {
                foreach (var f in Directory.GetFiles(Dir(), "*.png"))
                    set.Add(Path.GetFileNameWithoutExtension(f));
            }
            catch (Exception e) { Hooks.Warn("baked keys " + e); }
            keys = set;
            return keys;
        }

        static string Dir()
        {
            if (dir == null)
            {
                try { dir = Path.GetFullPath(Path.Combine(Application.dataPath, "..", "_tex_cn")); }
                catch { dir = "_tex_cn"; }
            }
            return dir;
        }

        internal static string DirPath()
        {
            return Dir();
        }

        internal static string DirectoryForLog()
        {
            var d = Dir();
            var names = Directory.Exists(d) ? Directory.GetFiles(d, "*.png") : new string[0];
            return d + " exists=" + Directory.Exists(d) + " png=" + names.Length;
        }

        static bool IsChinese()
        {
            try { return Multilingual.Language == Language.Chinese_s; }
            catch { return false; }
        }
    }
}
