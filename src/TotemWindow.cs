using System.Collections.Generic;
using HarmonyLib;
using UnityEngine;

namespace Beastkeeper
{
    // The Beast Totem window (E on the totem), in the same look as the Recipe Book's: a dark window in the middle of
    // the screen, the mouse free, Esc closes. One list of your animals: your favorite first, marked in gold, then the
    // ones resting in the totems (they stay with you: take them out at any totem) and the tamed ones by this totem
    // that can go in. Up to 10 of each kind rest in the totems; the favorite doesn't count.
    // Tabs at the top show all of them or one kind; below them a name search, a sort, and filters by stars, glow, saddle,
    // wounds and a drake's element. (user, 2026-11-17, 2026-12-01)
    [HarmonyPatch]
    internal static class TotemWindow
    {
        internal static bool Open;
        private static Totem _totem;
        internal static Totem Current { get { return _totem; } }
        private static int _state;
        private static float _nextCheck;
        private static Favorite.Entry _fav;
        private static List<Favorite.Entry> _stored = new List<Favorite.Entry>(), _near = new List<Favorite.Entry>();
        private static List<string> _kinds = new List<string>();          // prefabs, in the tabs' order
        private static Dictionary<string, string> _kindName = new Dictionary<string, string>();
        private static string _tab = "";      // "" = All, else a prefab (kept between openings)
        private static int _stars = -1;       // -1 any, else exactly 0, 1 or 2 stars
        private static bool _glowOnly;
        // more filters and a sort (user, 2026-12-01): a name search, saddled only, wounded only, a drake's element
        private static string _search = "";
        private static bool _saddledOnly, _woundedOnly, _searchFocused;
        private static int _element;          // 0 any, else Drake.Frost...
        private static int _sort;             // 0 as they are, 1 name, 2 stars, 3 kind
        private static readonly string[] SortNames = { "Default", "Name", "Stars", "Kind" };
        private static List<Favorite.Entry> _storedShown = new List<Favorite.Entry>(), _nearShown = new List<Favorite.Entry>();
        private static string _renaming, _renameText = "";   // which name is being edited ("fav", "s3", "n<id>"), and the text
        private static bool _focusRename;
        private static Vector2 _scroll;
        private const float CloseDistance = 7f;
        private static int _openedFrame;
        private static float _closedByUse = -10f;
        private static bool _help;
        private static Vector2 _helpScroll;

        internal static void Show(Totem t)
        {
            if (Time.time - _closedByUse < 0.4f) return;   // the E that just closed it, reaching the totem too (user: E didn't close)
            _totem = t;
            Open = true;
            _openedFrame = Time.frameCount;
            _nextCheck = 0f;
        }

        private static void Close() { Open = false; _totem = null; _renaming = null; _help = false; _searchFocused = false; }

        // ---- while it is open: free mouse, no walking, looking, zooming or hotkeys; Esc closes it

        [HarmonyPatch(typeof(GameCamera), "UpdateMouseCapture"), HarmonyPostfix]
        private static void FreeCursor()
        {
            if (!Open) return;
            ZCursor.LockState = CursorLockMode.None;
            ZCursor.Show();
        }

        [HarmonyPatch(typeof(PlayerController), "TakeInput"), HarmonyPrefix]
        private static bool NoControl(ref bool __result)
        {
            if (!Open) return true;
            __result = false;
            return false;
        }

        [HarmonyPatch(typeof(Player), "TakeInput"), HarmonyPrefix]
        private static bool NoHotkeys(ref bool __result)
        {
            if (!Open) return true;
            __result = false;
            return false;
        }

        [HarmonyPatch(typeof(ZInput), "GetMouseScrollWheel"), HarmonyPrefix]
        private static bool NoZoom(ref float __result)
        {
            if (!Open) return true;
            __result = 0f;
            return false;
        }

        [HarmonyPatch(typeof(ZInput), "Internal_GetMouseScrollWheel"), HarmonyPrefix]
        private static bool NoZoomInner(ref float __result) { return NoZoom(ref __result); }

        // typing in the search box: M and the like don't open the map
        [HarmonyPatch(typeof(Minimap), "Update"), HarmonyPrefix]
        private static bool NoMapWhileTyping() { return !(Open && _searchFocused); }

        [HarmonyPatch(typeof(Menu), "Update"), HarmonyPrefix]
        private static bool EscCloses()
        {
            if (Open && ZInput.GetKeyDown(KeyCode.Escape)) { if (_renaming != null) _renaming = null; else if (_searchFocused) { GUI.FocusControl(null); _searchFocused = false; } else Close(); return false; }
            // the use key (E) that opened it closes it too (user, 2026-11-17); not while typing a name, nor on the press that opened it
            if (Open && _renaming == null && !_searchFocused && Time.frameCount > _openedFrame + 1 && (ZInput.GetButtonDown("Use") || ZInput.GetButtonDown("JoyUse"))) { Close(); _closedByUse = Time.time; return false; }
            return true;
        }

        // ---- drawing

        private static GUIStyle _bg, _title, _section, _text, _small, _button, _buttonOff, _rowButton, _rowButtonOff, _close, _field, _tiny,
            _tabOn, _tabOff, _favBox, _rowBox, _favTag, _sectionButton;
        private static bool _storedFolded;   // kept between openings
        private const float W = 600f, H = 760f;

        private static Texture2D Tex(Color c)
        {
            Texture2D t = new Texture2D(1, 1);
            t.SetPixel(0, 0, c);
            t.Apply();
            t.hideFlags = HideFlags.HideAndDontSave;   // else the game's clean-up of unused textures deletes it after a while (the window lost its background)
            return t;
        }

        // a button like the game's own (user, 2026-12-01: "the buttons are too flat"): a thin dark outline with a light
        // rim inside it, and a softly grained fill that darkens a little towards the edges. Nine-sliced by the style's border.
        private static Texture2D GameButton(Color fill, Color rim)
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
                        float dark = 1f - 0.32f * Mathf.Clamp01(Mathf.Max(dx * dx, dy * dy));   // darker towards the edges
                        float grain = 1f + ((float)rnd.NextDouble() - 0.5f) * 0.09f;
                        float top = y > h - 6 ? 1.06f : 1f;                                       // a touch of light along the top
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

        private static readonly Color BtnText = new Color(0.95f, 0.9f, 0.78f), BtnRim = new Color(0.6f, 0.55f, 0.45f);

        // normal, hover and pressed looks of one button kind
        private static GUIStyle Btn(GUIStyle from, Color fill, Color rim, Color text, Color hoverText)
        {
            GUIStyle st = new GUIStyle(from) { border = new RectOffset(4, 4, 4, 4) };
            st.normal.background = GameButton(fill, rim); st.normal.textColor = text;
            st.hover.background = GameButton(fill * 1.25f, rim * 1.15f); st.hover.textColor = hoverText;
            st.active.background = GameButton(fill * 0.75f, rim); st.active.textColor = hoverText;
            st.focused.background = st.normal.background; st.focused.textColor = text;
            st.onNormal = st.normal; st.onHover = st.hover; st.onActive = st.active;
            return st;
        }

        private static void Styles()
        {
            if (_bg != null && _bg.normal.background != null) return;
            _bg = new GUIStyle(GUI.skin.box) { normal = { background = Tex(new Color(0.08f, 0.07f, 0.06f, 0.94f)) } };
            _title = new GUIStyle(GUI.skin.label) { fontSize = 22, fontStyle = FontStyle.Bold, normal = { textColor = new Color(1f, 0.82f, 0.45f) } };
            _text = new GUIStyle(GUI.skin.label) { fontSize = 16, wordWrap = true, normal = { textColor = new Color(0.92f, 0.9f, 0.85f) } };
            _small = new GUIStyle(GUI.skin.label) { fontSize = 13, wordWrap = true, richText = true, normal = { textColor = new Color(0.7f, 0.68f, 0.62f) } };
            Color gray = new Color(0.34f, 0.32f, 0.29f), grayOff = new Color(0.2f, 0.19f, 0.17f), dim = new Color(0.58f, 0.56f, 0.5f);
            _button = Btn(new GUIStyle(GUI.skin.button) { fontSize = 17, fontStyle = FontStyle.Bold }, gray, BtnRim, BtnText, Color.white);
            _buttonOff = Btn(_button, grayOff, new Color(0.34f, 0.32f, 0.28f), dim, dim);
            _section = new GUIStyle(_text) { fontSize = 17, fontStyle = FontStyle.Bold, normal = { textColor = new Color(1f, 0.82f, 0.45f) } };
            _sectionButton = new GUIStyle(_section) { wordWrap = false, hover = { textColor = new Color(1f, 0.92f, 0.7f) }, active = { textColor = Color.white } };
            _rowButton = new GUIStyle(_button) { fontSize = 15 };
            _rowButtonOff = new GUIStyle(_buttonOff) { fontSize = 15 };
            _field = new GUIStyle(GUI.skin.textField) { fontSize = 16, normal = { background = Tex(new Color(0f, 0f, 0f, 0.6f)), textColor = Color.white },
                focused = { background = Tex(new Color(0f, 0f, 0f, 0.75f)), textColor = Color.white } };
            _tiny = Btn(new GUIStyle(GUI.skin.button) { fontSize = 12 }, new Color(0.27f, 0.25f, 0.23f), BtnRim * 0.9f, new Color(0.88f, 0.84f, 0.74f), Color.white);
            _close = Btn(new GUIStyle(GUI.skin.button) { fontSize = 15 }, new Color(0.27f, 0.25f, 0.23f), BtnRim * 0.9f, new Color(0.88f, 0.86f, 0.8f), Color.white);
            _tabOff = Btn(new GUIStyle(GUI.skin.button) { fontSize = 14, padding = new RectOffset(10, 10, 5, 5), margin = new RectOffset(0, 4, 0, 4) },
                new Color(0.23f, 0.21f, 0.19f), new Color(0.45f, 0.42f, 0.36f), new Color(0.82f, 0.79f, 0.72f), Color.white);
            // the chosen tab or filter: the same button in gold
            _tabOn = Btn(new GUIStyle(_tabOff) { fontStyle = FontStyle.Bold }, new Color(0.52f, 0.38f, 0.14f), new Color(0.95f, 0.75f, 0.38f), new Color(1f, 0.9f, 0.62f), Color.white);
            _rowBox = new GUIStyle(GUI.skin.box) { padding = new RectOffset(8, 8, 6, 6), margin = new RectOffset(0, 6, 0, 4),
                normal = { background = Tex(new Color(1f, 1f, 1f, 0.04f)) } };
            _favBox = new GUIStyle(_rowBox) { normal = { background = Tex(new Color(0.55f, 0.4f, 0.12f, 0.35f)) } };
            _favTag = new GUIStyle(_small) { fontStyle = FontStyle.Bold, normal = { textColor = new Color(1f, 0.82f, 0.45f) } };
        }

        private static void Refresh(Player p)
        {
            _fav = Favorite.FavoriteEntry(p, _totem, out _state);
            _stored = Favorite.StableEntries(p);
            _near = Favorite.NearEntries(p, _totem);
            _kinds.Clear();
            _kindName.Clear();
            List<Favorite.Entry> all = new List<Favorite.Entry>(_stored);
            all.AddRange(_near);
            if (_fav != null) all.Add(_fav);
            foreach (Favorite.Entry e in all)
                if (!_kindName.ContainsKey(e.Prefab)) { _kindName[e.Prefab] = e.Kind; _kinds.Add(e.Prefab); }
            _kinds.Sort((a, b) => string.Compare(_kindName[a], _kindName[b], System.StringComparison.OrdinalIgnoreCase));
            if (_tab.Length > 0 && !_kindName.ContainsKey(_tab)) _tab = "";
        }

        private static int StoredOf(string prefab)
        {
            int n = 0;
            foreach (Favorite.Entry e in _stored) if (e.Prefab == prefab) n++;
            return n;
        }

        private static bool Shown(Favorite.Entry e)
        {
            if (e == null) return false;
            if (_tab.Length > 0 && e.Prefab != _tab) return false;
            if (_stars >= 0 && (_stars == 2 ? e.Stars < 2 : e.Stars != _stars)) return false;   // "2" also lists more (other mods)
            if (_glowOnly && !e.Glows) return false;
            if (_saddledOnly && !e.Saddled) return false;
            if (_woundedOnly && e.Health >= 0.999f) return false;
            if (_element != 0 && e.Element != _element) return false;
            if (_search.Length > 0 && (e.Name ?? "").IndexOf(_search, System.StringComparison.OrdinalIgnoreCase) < 0
                && (e.Kind ?? "").IndexOf(_search, System.StringComparison.OrdinalIgnoreCase) < 0) return false;
            return true;
        }

        private static bool AnyFilter() { return _tab.Length > 0 || _stars >= 0 || _glowOnly || _saddledOnly || _woundedOnly || _element != 0 || _search.Length > 0; }

        private static int ByName(Favorite.Entry a, Favorite.Entry b) { return string.Compare(a.Name, b.Name, System.StringComparison.OrdinalIgnoreCase); }

        // the rows to draw, filtered and sorted; the favorite always stays first
        private static void Sorted(List<Favorite.Entry> from, List<Favorite.Entry> into)
        {
            into.Clear();
            foreach (Favorite.Entry e in from) if (Shown(e)) into.Add(e);
            if (_sort == 1) into.Sort(ByName);
            else if (_sort == 2) into.Sort((a, b) => b.Stars != a.Stars ? b.Stars.CompareTo(a.Stars) : ByName(a, b));
            else if (_sort == 3) into.Sort((a, b) => { int k = string.Compare(a.Kind, b.Kind, System.StringComparison.OrdinalIgnoreCase); return k != 0 ? k : ByName(a, b); });
        }

        // the drakes' elements among the animals of this tab (for the element chips)
        private static List<int> Elements()
        {
            List<int> r = new List<int>();
            List<Favorite.Entry> all = new List<Favorite.Entry>(_stored);
            all.AddRange(_near);
            if (_fav != null) all.Add(_fav);
            foreach (Favorite.Entry e in all)
                if (e.Element != 0 && (_tab.Length == 0 || e.Prefab == _tab) && !r.Contains(e.Element)) r.Add(e.Element);
            r.Sort();
            return r;
        }

        internal static void OnGUI()
        {
            if (!Open) return;
            Player p = Player.m_localPlayer;
            if (p == null || p.IsDead() || _totem == null || Vector3.Distance(p.transform.position, _totem.transform.position) > CloseDistance) { Close(); return; }
            if (Event.current.type == EventType.Layout && Time.time >= _nextCheck)   // same rows in Layout and Repaint
            {
                _nextCheck = Time.time + 0.4f;
                Refresh(p);
            }
            Styles();
            Skin.Push();   // our scrollbar and text field while this window draws (7b)
            float s = Screen.height / 1080f;
            Matrix4x4 old = GUI.matrix;
            GUI.matrix = Matrix4x4.TRS(Vector3.zero, Quaternion.identity, new Vector3(s, s, 1f));
            float sw = Screen.width / s, sh = Screen.height / s;
            Rect win = new Rect((sw - W) / 2f, (sh - H) / 2f, W, H);
            Skin.Back(win);   // textured back (7b step 3)

            GUILayout.BeginArea(new Rect(win.x + 20, win.y + 14, W - 40, H - 28));
            GUILayout.BeginHorizontal();
            GUILayout.Label(Loc.Text("$beastkeeper_totem"), _title);
            GUILayout.FlexibleSpace();
            // a page of short tips instead of the list (user, 2026-11-17); "?" again or Back returns
            // the totem's pantry: food the animals that breed eat when hungry (user, 2026-12-01)
            if (GUILayout.Button("Pantry (" + Pantry.Count(_totem) + ")", _close, GUILayout.Width(120))) { Totem t = _totem; Close(); Pantry.Open(t, p); GUILayout.EndHorizontal(); GUILayout.EndArea(); Skin.Pop(); GUI.matrix = old; return; }
            GUILayout.Space(4);
            if (GUILayout.Button("?", _help ? _tabOn : _close, GUILayout.Width(32))) { _help = !_help; _scroll = Vector2.zero; }
            GUILayout.Space(4);
            if (GUILayout.Button("X", _close, GUILayout.Width(32))) Close();
            GUILayout.EndHorizontal();
            GUILayout.Space(6);

            if (_help) { Help(); GUILayout.EndArea(); Skin.Pop(); GUI.matrix = old; return; }

            Tabs(W - 40);
            Filters();
            GUILayout.Space(6);

            _scroll = GUILayout.BeginScrollView(_scroll, false, true);
            int shown = 0;
            if (Shown(_fav)) { FavoriteRow(p); shown++; }

            Sorted(_stored, _storedShown);
            Sorted(_near, _nearShown);
            // "In the totems" folds up with a click on its heading (user, 2026-12-01)
            if (_storedShown.Count > 0)
            {
                GUILayout.Space(4);
                if (GUILayout.Button((_storedFolded ? "► " : "▼ ") + "In the totems (" + _storedShown.Count + ")", _sectionButton)) _storedFolded = !_storedFolded;
            }
            if (_storedFolded) shown += _storedShown.Count;
            else foreach (Favorite.Entry e in _storedShown)
            {
                GUILayout.BeginHorizontal(_rowBox);
                string nn = Row("s" + e.Index, e);
                if (nn != null) Favorite.RenameStored(p, e.Index, nn);
                if (GUILayout.Button("Take out", _rowButton, GUILayout.Width(110), GUILayout.Height(30))) { Favorite.TakeOutOfStable(p, _totem, e.Index); _nextCheck = 0f; }
                GUILayout.EndHorizontal();
                shown++;
            }

            bool header = false;
            foreach (Favorite.Entry e in _nearShown)
            {
                if (e.Animal == null) continue;
                if (!header) { GUILayout.Space(4); GUILayout.Label("By the totem", _section); header = true; }
                GUILayout.BeginHorizontal(_rowBox);
                string nn = Row("n" + e.Animal.GetZDOID(), e);
                if (nn != null) Favorite.RenameAnimal(p, e.Animal, nn);
                if (StoredOf(e.Prefab) >= Favorite.StableMax) GUILayout.Button("Full", _rowButtonOff, GUILayout.Width(110), GUILayout.Height(30));
                else if (GUILayout.Button("Store", _rowButton, GUILayout.Width(110), GUILayout.Height(30))) { Favorite.StoreInStable(p, _totem, e.Animal); _nextCheck = 0f; }
                GUILayout.EndHorizontal();
                shown++;
            }

            if (shown == 0)
                GUILayout.Label(!AnyFilter() ? "No animal here yet: bring a tamed animal close to the totem to store it." : "No animal matches these filters.", _small);
            GUILayout.EndScrollView();

            GUILayout.Space(4);
            Area();
            string key = Plugin.CallKey.Value.MainKey == KeyCode.None ? "the favorite key" : Plugin.CallKey.Value.ToString();
            if (_state == 0) GUILayout.Label("No favorite mount yet: look at a saddled animal and press " + key + " to choose it.", _small);
            GUILayout.Label("Tamed animals within " + (int)Favorite.StoreRangeShown + " m of the totem can rest inside it, up to " + Favorite.StableMax
                + " of each kind (your favorite doesn't count). They stay with you: take them out at any totem. Saddle bags are emptied on the ground first.", _small);
            GUILayout.EndArea();
            Skin.Pop();
            GUI.matrix = old;
        }

        // ---- this totem's area: its size and shape (user, 2026-12-01); the line on the ground shows it while the window is open
        private static void Area()
        {
            if (_totem == null) return;
            float r = Mathf.Round(_totem.Radius);
            int shape = _totem.Shape;
            GUILayout.BeginHorizontal(_rowBox);
            GUILayout.Label("Area:", _section, GUILayout.ExpandWidth(false));
            GUILayout.Space(6);
            // a click steps once; held down, it keeps stepping (plain buttons: the repeat button stopped answering, user 2026-12-02)
            if (GUILayout.Button("-", _tabOff, GUILayout.Width(30))) Resize(r - 1f, shape);
            Held(GUILayoutUtility.GetLastRect(), -1, r, shape);
            GUILayout.Label(Mathf.RoundToInt(r) + " m", _text, GUILayout.Width(52));
            if (GUILayout.Button("+", _tabOff, GUILayout.Width(30))) Resize(r + 1f, shape);
            Held(GUILayoutUtility.GetLastRect(), 1, r, shape);
            GUILayout.Space(12);
            for (int i = 0; i < Totem.ShapeNames.Length; i++)
                if (GUILayout.Button(Totem.ShapeNames[i], shape == i ? _tabOn : _tabOff, GUILayout.ExpandWidth(false))) _totem.SetArea(r, i);
            GUILayout.FlexibleSpace();
            GUILayout.EndHorizontal();
        }

        // its health on the right of the name line: a bar like the game's and "320/400" (or "80%" when the full health
        // isn't known) (user, 2026-12-01)
        private static GUIStyle _hpText;
        private static void HealthBar(Favorite.Entry ent)
        {
            float f = Mathf.Clamp01(ent.Health);
            if (_hpText == null) _hpText = new GUIStyle(_small) { wordWrap = false, alignment = TextAnchor.MiddleRight, fontSize = 12 };
            string txt = ent.MaxHealth > 0f ? Mathf.CeilToInt(f * ent.MaxHealth) + "/" + Mathf.RoundToInt(ent.MaxHealth) : Mathf.RoundToInt(f * 100f) + "%";
            GUILayout.Label(txt, _hpText, GUILayout.Width(66), GUILayout.Height(20));
            Rect r = GUILayoutUtility.GetRect(84, 20, GUILayout.Width(84), GUILayout.Height(20));
            if (Event.current.type != EventType.Repaint) return;
            Rect bar = new Rect(r.x + 2, r.y + 9, r.width - 4, 8);   // 3 px lower than at first, in line with the "320/400" text (user, 2026-12-01, twice)
            Color was = GUI.color;
            GUI.color = new Color(0.05f, 0.045f, 0.04f, 0.95f);
            GUI.DrawTexture(new Rect(bar.x - 1, bar.y - 1, bar.width + 2, bar.height + 2), Texture2D.whiteTexture);
            GUI.color = new Color(0.16f, 0.15f, 0.13f, 1f);
            GUI.DrawTexture(bar, Texture2D.whiteTexture);
            GUI.color = f > 0.5f ? new Color(0.35f, 0.78f, 0.25f) : f > 0.25f ? new Color(0.92f, 0.75f, 0.2f) : new Color(0.88f, 0.25f, 0.18f);
            GUI.DrawTexture(new Rect(bar.x, bar.y, bar.width * f, bar.height), Texture2D.whiteTexture);
            GUI.color = new Color(1f, 1f, 1f, 0.18f);
            GUI.DrawTexture(new Rect(bar.x, bar.y, bar.width * f, 2), Texture2D.whiteTexture);
            GUI.color = was;
        }

        // a gold five-pointed star with a dark edge, drawn once (smoothed by sampling each pixel 4x4)
        private static Texture2D StarIcon()
        {
            const int n = 36;
            Texture2D t = new Texture2D(n, n, TextureFormat.RGBA32, false);
            Vector2[] pts = new Vector2[10];
            for (int i = 0; i < 10; i++)
            {
                float a = Mathf.PI / 2f + i * Mathf.PI / 5f;
                float r = (i % 2 == 0 ? 0.48f : 0.2f) * n;
                pts[i] = new Vector2(n / 2f + Mathf.Cos(a) * r, n / 2f + Mathf.Sin(a) * r - 1f);
            }
            Color gold = new Color(1f, 0.8f, 0.3f), deep = new Color(0.85f, 0.55f, 0.12f), edge = new Color(0.15f, 0.09f, 0.02f);
            Color[] px = new Color[n * n];
            for (int y = 0; y < n; y++)
                for (int x = 0; x < n; x++)
                {
                    int inner = 0, outer = 0;
                    for (int sy = 0; sy < 4; sy++)
                        for (int sx = 0; sx < 4; sx++)
                        {
                            Vector2 q = new Vector2(x + (sx + 0.5f) / 4f, y + (sy + 0.5f) / 4f);
                            if (InPoly(q, pts, 0.82f, n)) inner++;
                            if (InPoly(q, pts, 1f, n)) outer++;
                        }
                    float fill = inner / 16f, all = outer / 16f;
                    Color body = Color.Lerp(deep, gold, y / (float)n);
                    Color c = Color.Lerp(edge, body, all > 0f ? fill / all : 0f);
                    c.a = all;
                    px[y * n + x] = c;
                }
            t.SetPixels(px);
            t.Apply();
            t.hideFlags = HideFlags.HideAndDontSave;
            return t;
        }

        private static bool InPoly(Vector2 q, Vector2[] pts, float scale, int n)
        {
            Vector2 c = new Vector2(n / 2f, n / 2f - 1f);
            bool inside = false;
            for (int i = 0, j = pts.Length - 1; i < pts.Length; j = i++)
            {
                Vector2 a = c + (pts[i] - c) * scale, b = c + (pts[j] - c) * scale;
                if ((a.y > q.y) != (b.y > q.y) && q.x < (b.x - a.x) * (q.y - a.y) / (b.y - a.y) + a.x) inside = !inside;
            }
            return inside;
        }

        // a held + or - keeps stepping after a short wait, a few times a second
        private static float _heldSince = -1f, _nextStep;
        private static int _heldDir;

        private static void Held(Rect rect, int dir, float r, int shape)
        {
            if (Event.current.type != EventType.Repaint) return;
            bool down = Input.GetMouseButton(0) && rect.Contains(Event.current.mousePosition);
            if (!down) { if (_heldDir == dir) { _heldDir = 0; _heldSince = -1f; } return; }
            float now = Time.unscaledTime;
            if (_heldDir != dir) { _heldDir = dir; _heldSince = now; _nextStep = now + 0.4f; return; }
            if (now < _nextStep) return;
            _nextStep = now + 0.15f;
            Resize(r + dir, shape);
        }

        private static void Resize(float radius, int shape)
        {
            if (_totem == null) return;
            _totem.SetArea(radius, shape);
            Plugin.Debug("[totem] area set to " + Mathf.Clamp(Mathf.Round(radius), Totem.AreaMin, Totem.AreaMax) + " m, now reads " + _totem.Radius + " m");
        }

        // ---- tips: how the mod works, in a few lines each
        private static void Help()
        {
            string fav = Plugin.CallKey.Value.MainKey == KeyCode.None ? "the favorite key" : Plugin.CallKey.Value.ToString();
            string orders = Plugin.OrderKey.Value.MainKey == KeyCode.None ? "the orders key" : "hold " + Plugin.OrderKey.Value;
            _helpScroll = GUILayout.BeginScrollView(_helpScroll, false, true);
            HelpPart("Catching", "Equip a lasso, hold right-click to swing the loop and left-click to throw it at a calm animal. Then keep pressing S to pull it in. Each lasso holds animals of its own tier and below. A trap holds even a wary animal for a few seconds.");
            HelpPart("Taming", "Food alone tames nothing. Look at an animal on your lasso and press a halter's hotbar key: it is tamed at once. With the lasso, E on a tree or a wall ties it there.");
            HelpPart("Riding", "Look at a tamed animal and press a saddle's hotbar key. E gets on and off, Shift + E renames it, Alt + E takes the saddle off. Deer and lox carry bags: hold E. While riding, " + orders + " opens the orders wheel.");
            HelpPart("Your favorite mount", "Look at a saddled animal and press " + fav + ". Then " + fav + " anywhere calls it to your side. If it dies, it comes back at a Beast Totem for a few trophies of its kind.");
            HelpPart("The Beast Totem", "Tamed animals graze in its circle and come back when they stray. Store up to 10 of each kind inside and take them out at any totem. Tamed animals heal only near a totem: on their own (fully in 5 minutes), or faster when you feed one by hand.");
            HelpPart("Food", "Each kind eats its own food: boars berries and vegetables, deer also grain, hares vegetables and berries, lox grain and berries, moose vegetables and grain, hens grain and seeds, wolves and asksvin meat and fish, bears berries, meat, fish and honey, drakes meat and fish, seals fish. Dishes made with those count too, and so does what the animal eats in the wild.");
            HelpPart("Breeding", "Two grown tamed animals of a kind, close together, become a pair. While both are fed, calm and above half health, a baby comes after about 5 minutes (lox 6). One baby per pair at a time. The young grow up in 50 minutes (lox calves 100). Look at an animal to see how its pair is doing.");
            HelpPart("The pantry", "Each totem has a pantry as big as an iron chest: the Pantry button at the top. Hungry animals of that totem that can breed eat from it on their own, one food they like at a time, while you are around. Stored animals don't eat.");
            HelpPart("Drakes", "After Moder dies, her eggs can hatch. Lay one on the ground and make it an offering of something that carries an element: the cold of frost, the heat of fire, the foulness of a swamp, the weight of stone or the roar of a storm. What you offer, it becomes. Then keep it warm by a fire. A grown drake takes the Drake Saddle and flies.");
            HelpPart("Drake nests", "Two grown drakes near a straw rug lay an egg on it every few days. Look at the rug to see how the nest is doing. Laid eggs can't summon Moder.");
            GUILayout.EndScrollView();
            GUILayout.Space(6);
            if (GUILayout.Button("Back", _rowButton, GUILayout.Width(110), GUILayout.Height(30))) _help = false;
        }

        private static void HelpPart(string title, string text)
        {
            GUILayout.BeginVertical(_rowBox);
            GUILayout.Label(title, _section);
            GUILayout.Label(text, _text);
            GUILayout.EndVertical();
        }

        // All, then one tab per kind ("Drake 3/10": how many rest in the totems), wrapped over as many lines as needed
        private static void Tabs(float width)
        {
            List<string> labels = new List<string>();
            List<string> keys = new List<string>();
            labels.Add("All");
            keys.Add("");
            foreach (string k in _kinds)
            {
                int n = StoredOf(k);
                labels.Add(_kindName[k] + (n > 0 ? " " + n + "/" + Favorite.StableMax : ""));
                keys.Add(k);
            }
            float used = 0f;
            GUILayout.BeginHorizontal();
            for (int i = 0; i < labels.Count; i++)
            {
                GUIStyle st = _tab == keys[i] ? _tabOn : _tabOff;
                float w = st.CalcSize(new GUIContent(labels[i])).x + st.margin.right;
                if (used > 0f && used + w > width) { GUILayout.FlexibleSpace(); GUILayout.EndHorizontal(); GUILayout.BeginHorizontal(); used = 0f; }
                if (GUILayout.Button(labels[i], st, GUILayout.ExpandWidth(false))) { _tab = keys[i]; _scroll = Vector2.zero; }
                used += w;
            }
            GUILayout.FlexibleSpace();
            GUILayout.EndHorizontal();
        }

        private static void Filters()
        {
            // a name search with a clear button, and the sort
            GUILayout.BeginHorizontal();
            GUILayout.Label("Search:", _small, GUILayout.Width(54));
            GUI.SetNextControlName("bk_search");
            string was = _search;
            _search = GUILayout.TextField(_search ?? "", 24, _field, GUILayout.Width(200), GUILayout.Height(26));
            if (_search != was) _scroll = Vector2.zero;
            if (GUILayout.Button("X", _tiny, GUILayout.Width(28), GUILayout.Height(26))) { _search = ""; GUI.FocusControl(null); _scroll = Vector2.zero; }
            GUILayout.FlexibleSpace();
            GUILayout.EndHorizontal();
            // the sort on a line of its own: next to the search it ran past the window (user, 2026-12-01)
            GUILayout.BeginHorizontal();
            GUILayout.Label("Sort:", _small, GUILayout.Width(54));
            for (int i = 0; i < SortNames.Length; i++)
                if (GUILayout.Button(SortNames[i], _sort == i ? _tabOn : _tabOff, GUILayout.ExpandWidth(false))) { _sort = i; _scroll = Vector2.zero; }
            GUILayout.FlexibleSpace();
            GUILayout.EndHorizontal();
            if (Event.current.type == EventType.Repaint) _searchFocused = GUI.GetNameOfFocusedControl() == "bk_search";

            GUILayout.BeginHorizontal();
            GUILayout.Label("Stars:", _small, GUILayout.ExpandWidth(false));
            string[] names = { "Any", "0", "1", "2" };
            for (int i = 0; i < names.Length; i++)
                if (GUILayout.Button(names[i], _stars == i - 1 ? _tabOn : _tabOff, GUILayout.ExpandWidth(false))) { _stars = i - 1; _scroll = Vector2.zero; }
            GUILayout.Space(12);
            if (GUILayout.Button("Glowing", _glowOnly ? _tabOn : _tabOff, GUILayout.ExpandWidth(false))) { _glowOnly = !_glowOnly; _scroll = Vector2.zero; }
            if (GUILayout.Button("Saddled", _saddledOnly ? _tabOn : _tabOff, GUILayout.ExpandWidth(false))) { _saddledOnly = !_saddledOnly; _scroll = Vector2.zero; }
            if (GUILayout.Button("Wounded", _woundedOnly ? _tabOn : _tabOff, GUILayout.ExpandWidth(false))) { _woundedOnly = !_woundedOnly; _scroll = Vector2.zero; }
            GUILayout.FlexibleSpace();
            GUILayout.EndHorizontal();

            // a drake's element: only when this tab has drakes of more than one element
            List<int> els = Elements();
            if (_element != 0 && !els.Contains(_element)) _element = 0;
            if (els.Count > 1)
            {
                GUILayout.BeginHorizontal();
                GUILayout.Label("Element:", _small, GUILayout.ExpandWidth(false));
                if (GUILayout.Button("Any", _element == 0 ? _tabOn : _tabOff, GUILayout.ExpandWidth(false))) { _element = 0; _scroll = Vector2.zero; }
                foreach (int el in els)
                    if (GUILayout.Button(Drake.ElementName(el), _element == el ? _tabOn : _tabOff, GUILayout.ExpandWidth(false))) { _element = el; _scroll = Vector2.zero; }
                GUILayout.FlexibleSpace();
                GUILayout.EndHorizontal();
            }
        }

        // your favorite, first in the list and marked in gold, with what can be done with it where it is
        private static void FavoriteRow(Player p)
        {
            string key = Plugin.CallKey.Value.MainKey == KeyCode.None ? "the favorite key" : Plugin.CallKey.Value.ToString();
            GUILayout.BeginHorizontal(_favBox);
            GUILayout.BeginVertical();
            GUILayout.Label("Your favorite mount", _favTag);
            string nn = NameLine("fav", _fav, _section);
            if (nn != null) Favorite.RenameFavorite(p, nn);
            if (_fav.Detail.Length > 0) GUILayout.Label(_fav.Detail, _small);
            string where = _state == 1 ? "Rests in the totems, out of the world. Any totem gives it back."
                : _state == 2 ? "Here by the totem. Its saddle bags are emptied on the ground if you store it."
                : _state == 3 ? "Somewhere else: bring it close to the totem to store it (" + key + " calls it to you)."
                : "It is gone. It comes back tamed, with its stars and name, but without a saddle; trophies of its kind in your bag or in chests nearby pay.";
            GUILayout.Label(where, _small);
            GUILayout.EndVertical();
            GUILayout.FlexibleSpace();
            switch (_state)
            {
                case 1:
                    if (GUILayout.Button("Take out", _rowButton, GUILayout.Width(110), GUILayout.Height(30))) { Favorite.TakeOutAt(p, _totem); _nextCheck = 0f; }
                    break;
                case 2:
                    if (GUILayout.Button("Store", _rowButton, GUILayout.Width(110), GUILayout.Height(30))) { Favorite.StoreAt(p, _totem); _nextCheck = 0f; }
                    break;
                case 3:
                    GUILayout.Button("Store", _rowButtonOff, GUILayout.Width(110), GUILayout.Height(30));
                    break;
                default:
                    if (GUILayout.Button("Bring back\n(" + Favorite.FavoritePrice(p) + ")", _rowButton, GUILayout.Width(150), GUILayout.Height(44))) { Favorite.Revive(p, _totem); _nextCheck = 0f; }
                    break;
            }
            GUILayout.EndHorizontal();
        }

        // a row: the name (with Rename) and a short line; returns the new name once one is confirmed
        private static string Row(string id, Favorite.Entry e)
        {
            GUILayout.BeginVertical();
            string renamed = NameLine(id, e, _text);
            if (e.Detail.Length > 0) GUILayout.Label(e.Detail, _small);
            GUILayout.EndVertical();
            GUILayout.FlexibleSpace();
            return renamed;
        }

        // A name with a small Rename button; once pressed, a text box with OK and Cancel (Enter confirms, Esc cancels).
        // Returns the new name when confirmed, else null. (user, 2026-11-17)
        private static GUIStyle _nameColored, _starStyle;
        private static Texture2D _star;

        private static string NameLine(string id, Favorite.Entry ent, GUIStyle style)
        {
            string name = ent.Name;
            GUILayout.BeginHorizontal();
            if (_renaming != id)
            {
                // a farm hare's name in its fur colour (user, 2026-12-01)
                GUIStyle st = style;
                if (ent.HasColor)
                {
                    if (_nameColored == null) _nameColored = new GUIStyle(style);
                    _nameColored.fontSize = style.fontSize;
                    _nameColored.fontStyle = style.fontStyle;
                    _nameColored.normal.textColor = ent.NameColor;
                    st = _nameColored;
                }
                GUILayout.Label(name, st, GUILayout.ExpandWidth(false));
                GUILayout.Space(6);
                if (GUILayout.Button("Rename", _tiny, GUILayout.Width(64), GUILayout.Height(22))) { _renaming = id; _renameText = name; _focusRename = true; }
                // its stars as icons, right of Rename (user, 2026-12-01)
                if (ent.Stars > 0)
                {
                    GUILayout.Space(6);
                    if (_star == null) _star = StarIcon();
                    if (_starStyle == null) _starStyle = new GUIStyle(GUI.skin.label) { padding = new RectOffset(0, 0, 0, 0), margin = new RectOffset(1, 1, 3, 0) };
                    for (int i = 0; i < ent.Stars; i++) GUILayout.Label(_star, _starStyle, GUILayout.Width(18), GUILayout.Height(18));
                }
                GUILayout.FlexibleSpace();
                HealthBar(ent);
                GUILayout.EndHorizontal();
                return null;
            }
            Event e = Event.current;
            bool enter = e.type == EventType.KeyDown && (e.keyCode == KeyCode.Return || e.keyCode == KeyCode.KeypadEnter);
            if (enter) e.Use();
            GUI.SetNextControlName("bk_rename");
            _renameText = GUILayout.TextField(_renameText ?? "", 20, _field, GUILayout.Width(190), GUILayout.Height(26));
            if (_focusRename && e.type == EventType.Repaint) { GUI.FocusControl("bk_rename"); _focusRename = false; }
            bool ok = GUILayout.Button("OK", _tiny, GUILayout.Width(44), GUILayout.Height(26)) || enter;
            bool cancel = GUILayout.Button("Cancel", _tiny, GUILayout.Width(60), GUILayout.Height(26));
            GUILayout.FlexibleSpace();
            GUILayout.EndHorizontal();
            if (cancel) { _renaming = null; return null; }
            if (!ok) return null;
            _renaming = null;
            _nextCheck = 0f;
            GUI.FocusControl(null);
            return (_renameText ?? "").Trim();
        }
    }
}
