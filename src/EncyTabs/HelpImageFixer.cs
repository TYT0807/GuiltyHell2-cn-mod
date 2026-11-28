using System;
using System.Collections.Generic;
using System.IO;
using Airi2.BookSystem;
using Airi2.MultilingualSystem;
using UnityEngine;
using UnityEngine.UI;

namespace GH2EncyTabs
{
    /// <summary>
    /// Replaces the help book page art with the Chinese repaints found in
    /// _help_cn next to the executable. Those pages are gameplay screenshots
    /// with the original text baked into the bitmap, so no string table reaches
    /// them; the repaints keep every other pixel of the composition.
    /// </summary>
    public sealed class HelpImageFixer : MonoBehaviour
    {
        sealed class Entry
        {
            public string path;
            public Sprite sprite;
            public bool tried;
        }

        static readonly Dictionary<string, Entry> Cache = new Dictionary<string, Entry>(StringComparer.Ordinal);
        static string dir;

        int tick;

        void Update()
        {
            if (++tick < 12) return;
            tick = 0;
            if (!IsChinese()) return;
            try
            {
                var wins = UnityEngine.Object.FindObjectsOfType<HelpWindow>();
                for (int i = 0; i < wins.Length; i++) Fix(wins[i]);
            }
            catch (Exception e) { Hooks.Warn("helpimg " + e); }
        }

        void Fix(HelpWindow w)
        {
            if (w == null || !w.gameObject.activeInHierarchy) return;
            var list = w.images;
            if (list != null)
            {
                for (int i = 0; i < list.Count; i++)
                {
                    var rep = Resolve(list[i]);
                    if (rep != null && !ReferenceEquals(rep, list[i])) list[i] = rep;
                }
            }
            if (w.image != null)
            {
                var rep = Resolve(w.image.sprite);
                if (rep != null && !ReferenceEquals(rep, w.image.sprite)) w.image.sprite = rep;
            }
        }

        static Sprite Resolve(Sprite orig)
        {
            if (orig == null) return null;
            string key = orig.name;
            if (string.IsNullOrEmpty(key)) return null;
            Entry e;
            if (!Cache.TryGetValue(key, out e))
            {
                e = new Entry { path = Path.Combine(Dir(), key + ".png") };
                Cache[key] = e;
            }
            if (e.sprite != null || e.tried) return e.sprite;
            e.tried = true;
            try
            {
                if (File.Exists(e.path))
                {
                    var tex = new Texture2D(2, 2, TextureFormat.RGBA32, false);
                    if (ImageConversion.LoadImage(tex, File.ReadAllBytes(e.path)) && tex.width > 8)
                    {
                        // Two sprites in resources.assets are both named "resurrection1" -- a
                        // 740x416 book page and a 160x160 icon. The cache key is the sprite name, so
                        // without this gate the page repaint gets stretched onto the icon.
                        var r = orig.rect;
                        if (Mathf.Abs(tex.width - r.width) > 2 || Mathf.Abs(tex.height - r.height) > 2)
                        {
                            Hooks.Warn("help art size " + key + " sprite " + (int)r.width + "x"
                                       + (int)r.height + " != png " + tex.width + "x" + tex.height);
                            UnityEngine.Object.Destroy(tex);
                            return null;
                        }
                        tex.name = key + "_cn";
                        tex.hideFlags = HideFlags.DontSave;
                        var s = Sprite.Create(tex, new Rect(0f, 0f, tex.width, tex.height),
                                              new Vector2(0.5f, 0.5f), orig.pixelsPerUnit, 0,
                                              SpriteMeshType.FullRect);
                        s.name = key;
                        s.hideFlags = HideFlags.DontSave;
                        e.sprite = s;
                        Hooks.Info("help art " + key + " -> " + tex.width + "x" + tex.height);
                    }
                }
            }
            catch (Exception ex) { Hooks.Warn("helpimg load " + key + " " + ex); }
            return e.sprite;
        }

        static string Dir()
        {
            if (dir == null)
            {
                try { dir = Path.GetFullPath(Path.Combine(Application.dataPath, "..", "_help_cn")); }
                catch { dir = "_help_cn"; }
            }
            return dir;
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
