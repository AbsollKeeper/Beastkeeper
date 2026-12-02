using UnityEngine;

namespace Beastkeeper
{
    // The game's look for the window (the user, 2026-11-26: "fix the Recipe Book's HUD", step 1): the game's own
    // font (AveriaSerifLibre, as Warband and Sea Legs use) and a search box and scrollbar in the window's colours
    // instead of Unity's grey ones. The skin is shared with every other mod's window, so ours is put in only while
    // the book draws (Push) and the old one goes back after (Pop).
    // Every mod with an IMGUI window has this same file (only the namespace differs): shared/Skin.cs in the mods folder.
    // Change it there, then regenerate every copy: sed "s/Beastkeeper/<Namespace>/g" shared/Skin.cs > <Mod>/src/Skin.cs
    internal static class Skin
    {
        private static Font _font;
        private static float _nextLook;

        internal static Font Font()
        {
            if (_font != null || Time.realtimeSinceStartup < _nextLook) return _font;
            _nextLook = Time.realtimeSinceStartup + 2f;
            foreach (Font f in Resources.FindObjectsOfTypeAll<Font>())
                if (f.name == "AveriaSerifLibre-Bold") { _font = f; break; }
            return _font;
        }

        // the game's font on these styles, once it is loaded; true when done
        internal static bool Fonts(params GUIStyle[] styles)
        {
            Font f = Font();
            if (f == null) return false;
            foreach (GUIStyle s in styles) if (s != null) s.font = f;
            return true;
        }

        private static GUIStyle _field, _bar, _thumb, _oldField, _oldBar, _oldThumb;

        private static void Make()
        {
            if (_field != null && _field.normal.background != null) return;
            Color gold = new Color(0.95f, 0.72f, 0.3f);
            _field = new GUIStyle(GUI.skin.textField)
            {
                fontSize = 15, padding = new RectOffset(8, 8, 5, 5), border = new RectOffset(2, 2, 2, 2),
                normal = { background = Framed(new Color(0f, 0f, 0f, 0.55f), new Color(gold.r, gold.g, gold.b, 0.35f)), textColor = new Color(0.92f, 0.9f, 0.85f) },
                hover = { background = Framed(new Color(0f, 0f, 0f, 0.6f), new Color(gold.r, gold.g, gold.b, 0.6f)), textColor = Color.white },
                focused = { background = Framed(new Color(0f, 0f, 0f, 0.7f), new Color(gold.r, gold.g, gold.b, 0.95f)), textColor = Color.white }
            };
            _field.active = _field.focused;
            _field.onNormal = _field.normal; _field.onHover = _field.hover; _field.onFocused = _field.focused; _field.onActive = _field.focused;
            // step 3 (2026-12-01): the bar is a groove cut into the panel, the thumb a little button like the others
            _bar = new GUIStyle(GUI.skin.verticalScrollbar)
            {
                fixedWidth = 12f, margin = new RectOffset(4, 0, 0, 0), padding = new RectOffset(1, 1, 1, 1), border = new RectOffset(3, 3, 3, 3),
                normal = { background = Groove() }
            };
            Color tf = new Color(0.46f, 0.37f, 0.2f), tr = new Color(0.86f, 0.68f, 0.38f);
            _thumb = new GUIStyle(GUI.skin.verticalScrollbarThumb)
            {
                fixedWidth = 10f, padding = new RectOffset(0, 0, 0, 0), border = new RectOffset(4, 4, 4, 4),
                normal = { background = GameButton(tf, tr) },
                hover = { background = GameButton(tf * 1.3f, tr * 1.1f) },
                active = { background = GameButton(tf * 1.5f, tr * 1.15f) }
            };
        }

        internal static void Push()
        {
            Make();
            Fonts(_field);
            GUISkin k = GUI.skin;
            _oldField = k.textField; _oldBar = k.verticalScrollbar; _oldThumb = k.verticalScrollbarThumb;
            k.textField = _field; k.verticalScrollbar = _bar; k.verticalScrollbarThumb = _thumb;
        }

        internal static void Pop()
        {
            GUISkin k = GUI.skin;
            if (_oldField != null) k.textField = _oldField;
            if (_oldBar != null) k.verticalScrollbar = _oldBar;
            if (_oldThumb != null) k.verticalScrollbarThumb = _oldThumb;
        }

        internal static GUIStyle Bar { get { Make(); return _bar; } }

        internal static Texture2D Flat(Color c)
        {
            Texture2D t = new Texture2D(1, 1);
            t.SetPixel(0, 0, c);
            t.Apply();
            t.hideFlags = HideFlags.HideAndDontSave;   // else the game's clean-up of unused textures deletes it
            return t;
        }

        // step 2 (borders): the gold of the window, a line, and a framed slot behind an icon
        internal static readonly Color Gold = new Color(0.95f, 0.72f, 0.3f);
        private static Texture2D _white, _slot;

        internal static void Line(Rect r, Color c)
        {
            if (_white == null) _white = Flat(Color.white);
            Color keep = GUI.color;
            GUI.color = c;
            GUI.DrawTexture(r, _white);
            GUI.color = keep;
        }

        internal static void Slot(Rect r)
        {
            if (_slot == null) _slot = Framed(new Color(0f, 0f, 0f, 0.45f), new Color(Gold.r, Gold.g, Gold.b, 0.3f));
            GUI.Box(r, GUIContent.none, SlotStyle());
        }

        private static GUIStyle _slotStyle;
        private static GUIStyle SlotStyle()
        {
            if (_slotStyle == null || _slotStyle.normal.background == null)
                _slotStyle = new GUIStyle { border = new RectOffset(2, 2, 2, 2), normal = { background = _slot } };
            return _slotStyle;
        }

        // ---- step 3 (2026-12-01, the user: the window's background is still flat, and the scrollbar too): the window
        // gets the buttons' finish. Its back has a faint grain and darkens towards the edges; the panels inside are sunk
        // in (a shadow along their top); the scrollbar is a groove. Kept faint so small text stays easy to read.
        private static Texture2D _fill, _grain, _shade, _inset, _groove;
        private static GUIStyle _edgeStyle;

        // the window's back, in place of the two GUI.Box calls with the flat background
        internal static void Back(Rect r)
        {
            if (Event.current.type != EventType.Repaint) return;
            if (_fill == null) _fill = Flat(new Color(0.075f, 0.066f, 0.056f, 0.985f));
            if (_grain == null) _grain = Grain();
            if (_shade == null) _shade = Shade();
            if (_edgeStyle == null || _edgeStyle.normal.background == null)
                _edgeStyle = new GUIStyle { border = new RectOffset(2, 2, 2, 2), normal = { background = Framed(new Color(0f, 0f, 0f, 0f), new Color(Gold.r, Gold.g, Gold.b, 0.55f)) } };
            Color keep = GUI.color;
            GUI.color = Color.white;
            GUI.DrawTexture(r, _fill);
            GUI.DrawTextureWithTexCoords(r, _grain, new Rect(0f, 0f, r.width / 128f, r.height / 128f));
            GUI.DrawTexture(r, _shade);
            GUI.Box(r, GUIContent.none, _edgeStyle);
            GUI.color = keep;
        }

        // a sunk-in panel (list, details): the style's background, with border = Skin.InsetBorder
        internal static Texture2D Inset()
        {
            if (_inset != null) return _inset;
            const int n = 16;
            _inset = new Texture2D(n, n, TextureFormat.RGBA32, false);
            for (int y = 0; y < n; y++)
                for (int x = 0; x < n; x++)
                {
                    int top = n - 1 - y;   // texture rows go up
                    float a = 0.35f + (top < 5 ? (5 - top) * 0.05f : 0f) + (x < 3 ? (3 - x) * 0.03f : 0f);
                    Color c = new Color(0f, 0f, 0f, a);
                    if (x == 0 || x == n - 1 || y == 0 || y == n - 1) c = new Color(Gold.r, Gold.g, Gold.b, y == 0 ? 0.22f : 0.14f);
                    _inset.SetPixel(x, y, c);
                }
            _inset.Apply();
            _inset.filterMode = FilterMode.Point;
            _inset.hideFlags = HideFlags.HideAndDontSave;
            return _inset;
        }

        internal static RectOffset InsetBorder { get { return new RectOffset(5, 5, 5, 5); } }

        private static Texture2D Groove()
        {
            if (_groove != null) return _groove;
            const int n = 8;
            _groove = new Texture2D(n, n, TextureFormat.RGBA32, false);
            for (int y = 0; y < n; y++)
                for (int x = 0; x < n; x++)
                {
                    Color c = new Color(0f, 0f, 0f, 0.5f);
                    if (x == 0 || y == n - 1) c = new Color(0f, 0f, 0f, 0.8f);                  // shadow on the left and top
                    else if (x == n - 1 || y == 0) c = new Color(1f, 0.85f, 0.6f, 0.08f);       // a faint light edge
                    _groove.SetPixel(x, y, c);
                }
            _groove.Apply();
            _groove.filterMode = FilterMode.Point;
            _groove.hideFlags = HideFlags.HideAndDontSave;
            return _groove;
        }

        // a faint grain, tiled: fine speckle over soft blotches
        private static Texture2D Grain()
        {
            const int n = 128, cell = 16;
            Texture2D t = new Texture2D(n, n, TextureFormat.RGBA32, false);
            t.wrapMode = TextureWrapMode.Repeat;
            System.Random rnd = new System.Random(11);
            int g = n / cell;
            float[,] blot = new float[g, g];
            for (int i = 0; i < g; i++) for (int j = 0; j < g; j++) blot[i, j] = (float)rnd.NextDouble();
            for (int y = 0; y < n; y++)
                for (int x = 0; x < n; x++)
                {
                    float fx = x / (float)cell, fy = y / (float)cell;
                    int x0 = (int)fx, y0 = (int)fy;
                    float u = Mathf.SmoothStep(0f, 1f, fx - x0), v = Mathf.SmoothStep(0f, 1f, fy - y0);
                    float b = Mathf.Lerp(Mathf.Lerp(blot[x0 % g, y0 % g], blot[(x0 + 1) % g, y0 % g], u), Mathf.Lerp(blot[x0 % g, (y0 + 1) % g], blot[(x0 + 1) % g, (y0 + 1) % g], u), v);
                    float k = 0.55f * ((float)rnd.NextDouble() - 0.5f) + 0.45f * (b - 0.5f);   // -0.5..0.5
                    t.SetPixel(x, y, k > 0f ? new Color(1f, 0.92f, 0.8f, k * 0.07f) : new Color(0f, 0f, 0f, -k * 0.12f));
                }
            t.Apply();
            t.hideFlags = HideFlags.HideAndDontSave;
            return t;
        }

        // darker towards the edges (stretched over the window)
        private static Texture2D Shade()
        {
            const int n = 64;
            Texture2D t = new Texture2D(n, n, TextureFormat.RGBA32, false);
            t.wrapMode = TextureWrapMode.Clamp;
            for (int y = 0; y < n; y++)
                for (int x = 0; x < n; x++)
                {
                    float dx = Mathf.Abs(x - (n - 1) * 0.5f) / (n * 0.5f), dy = Mathf.Abs(y - (n - 1) * 0.5f) / (n * 0.5f);
                    float d = Mathf.Clamp01(Mathf.Max(dx * dx * dx, dy * dy * dy));
                    t.SetPixel(x, y, new Color(0f, 0f, 0f, 0.38f * d));
                }
            t.Apply();
            t.hideFlags = HideFlags.HideAndDontSave;
            return t;
        }

        // a fill with a thin edge (drawn 9-sliced: the edge stays 2 px whatever the size; the style needs border 2)
        internal static Texture2D Framed(Color fill, Color edge)
        {
            const int n = 6;
            Texture2D t = new Texture2D(n, n);
            for (int y = 0; y < n; y++)
                for (int x = 0; x < n; x++)
                    t.SetPixel(x, y, x < 2 || y < 2 || x >= n - 2 || y >= n - 2 ? edge : fill);
            t.Apply();
            t.filterMode = FilterMode.Point;
            t.hideFlags = HideFlags.HideAndDontSave;
            return t;
        }

        // ---- buttons like the game's own (COMO-FAZEMOS-MODS 7b, 2026-12-01, copied from Beastkeeper's TotemWindow):
        // a thin dark outline with a light rim inside it and a softly grained fill, nine-sliced by the style's border
        internal static Texture2D GameButton(Color fill, Color rim)
        {
            const int w = 96, h = 32;
            Texture2D t = new Texture2D(w, h, TextureFormat.RGBA32, false);
            t.wrapMode = TextureWrapMode.Clamp;
            System.Random rnd = new System.Random(7);
            Color[] px = new Color[w * h];
            for (int y = 0; y < h; y++)
                for (int x = 0; x < w; x++)
                {
                    int edge = Mathf.Min(Mathf.Min(x, w - 1 - x), Mathf.Min(y, h - 1 - y));
                    Color c;
                    if (edge == 0) c = new Color(0.05f, 0.045f, 0.04f, 1f);
                    else if (edge == 1) c = rim;
                    else
                    {
                        float dx = Mathf.Abs(x - (w - 1) * 0.5f) / (w * 0.5f), dy = Mathf.Abs(y - (h - 1) * 0.5f) / (h * 0.5f);
                        float dark = 1f - 0.32f * Mathf.Clamp01(Mathf.Max(dx * dx, dy * dy));
                        float grain = 1f + ((float)rnd.NextDouble() - 0.5f) * 0.09f;
                        float top = y > h - 6 ? 1.06f : 1f;
                        float k = dark * grain * top;
                        c = new Color(fill.r * k, fill.g * k, fill.b * k, 1f);
                    }
                    px[y * w + x] = c;
                }
            t.SetPixels(px);
            t.Apply();
            t.hideFlags = HideFlags.HideAndDontSave;
            return t;
        }

        internal static readonly Color BtnText = new Color(0.95f, 0.9f, 0.78f), BtnRim = new Color(0.6f, 0.55f, 0.45f);

        // normal, hover and pressed looks of one button kind
        internal static GUIStyle Btn(GUIStyle from, Color fill, Color rim, Color text, Color hoverText)
        {
            GUIStyle st = new GUIStyle(from) { border = new RectOffset(4, 4, 4, 4) };
            st.normal.background = GameButton(fill, rim); st.normal.textColor = text;
            st.hover.background = GameButton(fill * 1.25f, rim * 1.15f); st.hover.textColor = hoverText;
            st.active.background = GameButton(fill * 0.75f, rim); st.active.textColor = hoverText;
            st.focused.background = st.normal.background; st.focused.textColor = text;
            st.onNormal = st.normal; st.onHover = st.hover; st.onActive = st.active;
            return st;
        }

        // the kinds every window uses: a tab or filter chip, the chosen one in gold, a small button (the ✕)
        internal static GUIStyle TabOff(GUIStyle from) { return Btn(from, new Color(0.23f, 0.21f, 0.19f), new Color(0.45f, 0.42f, 0.36f), new Color(0.82f, 0.79f, 0.72f), Color.white); }
        internal static GUIStyle TabOn(GUIStyle from) { return Btn(new GUIStyle(from) { fontStyle = FontStyle.Bold }, new Color(0.52f, 0.38f, 0.14f), new Color(0.95f, 0.75f, 0.38f), new Color(1f, 0.9f, 0.62f), Color.white); }
        internal static GUIStyle Small(GUIStyle from) { return Btn(from, new Color(0.27f, 0.25f, 0.23f), BtnRim * 0.9f, new Color(0.88f, 0.86f, 0.8f), Color.white); }
    }
}
