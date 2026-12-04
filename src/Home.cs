using System.Collections.Generic;
using System.Reflection;
using HarmonyLib;
using UnityEngine;

namespace Beastkeeper
{
    // Where tamed animals live when nobody leads them.
    //  - Animals tamed with a halter (deer, neck...) have no tame behaviour of their own in the game: left
    //    alone they would act wild again and run from you. Here they stay calm and graze around their home,
    //    the spot where you last let them go.
    //  - A Beast Totem marks a home for every tamed animal around it (TotemRange): any of them that strays
    //    further than TotemRadius walks back, including the game's own tamed animals (boar, wolf, lox...)
    //    told to stay. Animals following someone, on a lasso or ridden are left alone.
    [HarmonyPatch]
    internal static class Home
    {
        internal static readonly int HomeKey = "Beastkeeper_home".GetStableHashCode();
        private static readonly FieldInfo AIView = AccessTools.Field(typeof(BaseAI), "m_nview");
        private static readonly FieldInfo AIChar = AccessTools.Field(typeof(BaseAI), "m_character");

        private class Wander
        {
            public Vector3 Target;
            public bool Moving, Homing;
            public float Until;
        }
        private static readonly Dictionary<Character, Wander> States = new Dictionary<Character, Wander>();

        internal static void Set(Character c, Vector3 at)
        {
            ZNetView nv = Leash.View(c);
            if (nv == null || !nv.IsValid()) return;
            if (!nv.IsOwner()) nv.ClaimOwnership();
            nv.GetZDO().Set(HomeKey, at);
            States.Remove(c);
        }

        [HarmonyPatch(typeof(MonsterAI), "UpdateAI"), HarmonyPrefix, HarmonyPriority(Priority.Low)]
        private static bool MonsterUpdate(MonsterAI __instance, float dt, ref bool __result) { return Run(__instance, dt, ref __result); }

        [HarmonyPatch(typeof(AnimalAI), "UpdateAI"), HarmonyPrefix, HarmonyPriority(Priority.Low)]
        private static bool AnimalUpdate(AnimalAI __instance, float dt, ref bool __result) { return Run(__instance, dt, ref __result); }

        // Some animals carry the game's "event creature" or "leaves at daybreak" mark from their spawn. The game
        // deletes those as soon as no player is within 40 m, even while the area is still loaded. Its own taming
        // makes them tamed before that matters; a halter doesn't, so a tamed animal loses those marks here.
        private static void KeepForever(MonsterAI mai, Character c)
        {
            if (mai == null || Sea.IsSeaMount(c)) return;
            if (!mai.DespawnInDay() && !mai.IsEventCreature()) return;
            mai.SetDespawnInDay(false);
            mai.SetEventCreature(false);
            Plugin.Debug("[home] " + c.name + " is tamed: it no longer leaves when players are away");
        }

        // A tied animal can't go further than its rope: if it's past the end (pushed, stuck on the way back, or
        // just loaded there) the rope pulls it back, at once when it's far.
        private static void Pull(Character c, Vector3 post, Vector3 d, float dist, float dt)
        {
            float reach = Tie.Reach(c);
            Vector3 dir = d / dist;
            Vector3 want = post + dir * reach;
            Vector3 pos = c.transform.position;
            Vector3 to = dist > reach + 6f ? want : Vector3.MoveTowards(new Vector3(pos.x, 0f, pos.z), new Vector3(want.x, 0f, want.z), 6f * dt);
            float h;
            to.y = ZoneSystem.instance != null && ZoneSystem.instance.GetSolidHeight(to, out h) ? Mathf.Max(h, pos.y - 1f) : pos.y;
            if (dist > reach + 6f && ZoneSystem.instance != null && ZoneSystem.instance.GetSolidHeight(to, out h)) to.y = h;
            Rigidbody body = Leash.Body(c);
            if (body != null)
            {
                Vector3 v = body.velocity;
                float out_ = Vector3.Dot(new Vector3(v.x, 0f, v.z), dir);
                if (out_ > 0f) body.velocity = v - dir * out_;   // no more running away from the post
                body.position = to;
            }
            c.transform.position = to;
        }

        // Eating. The game's tamed animals (boar, wolf, lox...) eat food lying near them (a trough) as part of the
        // game's own behaviour; while this mod keeps them tied or near a totem it used to skip that, so they stayed
        // hungry and didn't breed. A hungry one now walks to food within FoodSearch (and within its rope's reach
        // when tied) and the game takes over once it's close enough to eat.
        private const float FoodSearch = 15f;
        private const int EatNone = 0, EatWalk = 1, EatGame = 2;
        private static readonly MethodInfo FindFood = AccessTools.Method(typeof(MonsterAI), "FindClosestConsumableItem");
        private class Meal { public ItemDrop Item; public float Until; }
        private static readonly Dictionary<Character, Meal> Meals = new Dictionary<Character, Meal>();

        private static float Flat(Vector3 a, Vector3 b) { a.y = 0f; b.y = 0f; return Vector3.Distance(a, b); }

        private const float FollowGap = 3f;

        // your favorite mount follows you while you are further than FollowAwayFromTotem from every totem
        internal static bool FollowsYou(Character c, out Player me)
        {
            me = Player.m_localPlayer;
            float away = Plugin.FavoriteFollow.Value;
            if (me == null || me.IsDead() || c == null) return false;
            int order = Orders.Of(c);
            if (!Favorite.IsFavorite(c) && order != Orders.Follow && order != Orders.Attack) return false;   // another animal: only when ordered
            if (Mount.IsRidden(c) || Tie.IsTied(c)) return false;
            if (order == Orders.Stay) return false;
            if (order == Orders.None && (away <= 0f || Totem.Nearest(me.transform.position, away) != null)) return false;   // ordered to follow: near a totem too
            return Flat(c.transform.position, me.transform.position) < 150f;   // left far behind: it stays where it is
        }

        private static int GoEat(MonsterAI mai, Character c, bool tied, Vector3 post, float dt)
        {
            Tameable t = c.GetComponent<Tameable>();
            if (mai == null || t == null || FindFood == null || mai.m_consumeItems == null || mai.m_consumeItems.Count == 0 || !t.IsHungry())
            {
                Meals.Remove(c);
                return EatNone;
            }
            Meal m;
            if (!Meals.TryGetValue(c, out m) || Time.time > m.Until || m.Item == null)
            {
                m = new Meal { Item = FindFood.Invoke(mai, new object[] { FoodSearch }) as ItemDrop, Until = Time.time + 2f };
                Meals[c] = m;
                if (Meals.Count > 200) Meals.Clear();
            }
            if (m.Item == null) return EatNone;
            Vector3 food = m.Item.transform.position;
            if (tied && Flat(food, post) > Tie.Reach(c) + 1f) return EatNone;   // out of the rope's reach
            if (Flat(food, c.transform.position) > mai.m_consumeSearchRange - 1f)
            {
                Leash.MoveTo(mai, dt, food, false);
                return EatWalk;
            }
            return EatGame;
        }

        // ------------------------------------------------------------ movement log (DetailedLog; user 2026-12-02:
        // "the animals' behaviour inside the totem area needs to be better, make a log to see how they move")
        private class Seen { public string Mode; public float At; public Vector3 Pos; }
        private static readonly Dictionary<Character, Seen> Watched = new Dictionary<Character, Seen>();

        // one line when what it does changes (at most one a second) and one every 5 s
        private static void MoveLog(Character c, string mode, Vector3 home, float edge)
        {
            if (!Plugin.DetailedLog.Value) return;
            Seen s;
            if (!Watched.TryGetValue(c, out s)) { s = new Seen { At = -99f, Pos = c.transform.position }; if (Watched.Count > 200) Watched.Clear(); Watched[c] = s; }
            float since = Time.time - s.At;
            if (since < (mode == s.Mode ? 5f : 1f)) return;
            Vector3 pos = c.transform.position;
            ZNetView nv = Leash.View(c);
            float grown = Herd.KindOf(c) != null || Breed.IsHare(c) ? Herd.GrownFraction(c, nv.GetZDO()) : 1f;
            Plugin.Debug("[move] t " + Time.time.ToString("0.0") + " " + Mount.Kind(c.gameObject) + "#" + nv.GetZDO().m_uid.ID + ": " + mode
                + (mode != s.Mode && s.Mode != null ? " (was " + s.Mode + ")" : "")
                + ", " + Flat(pos, home).ToString("0.0") + "/" + edge.ToString("0.0") + " m from home"
                + ", moved " + (since < 30f ? Flat(pos, s.Pos).ToString("0.0") + " m in " + since.ToString("0.0") + " s" : "-")
                + ", scale " + c.transform.localScale.x.ToString("0.00") + (grown < 1f ? ", grown " + Mathf.RoundToInt(grown * 100f) + "%" : ""));
            s.Mode = mode;
            s.At = Time.time;
            s.Pos = pos;
        }

        private static bool Run(BaseAI ai, float dt, ref bool result)
        {
            if (!Plugin.Enabled.Value) return true;
            Character c = Fast.AIChar(ai);
            ZNetView nv = Fast.AIView(ai);
            if (c == null || nv == null || !nv.IsValid() || !nv.IsOwner() || c.IsDead() || !c.IsTamed() || c.IsPlayer()) return true;
            KeepForever(ai as MonsterAI, c);
            if (Mount.IsRidden(c) || Leash.Holder(nv) != 0L || Trap.IsHeld(c)) return true;   // someone else drives it
            bool tied = Tie.IsTied(c);
            if (tied)
            {
                Tie.CheckPiece(c);
                tied = Tie.IsTied(c);
                if (tied && Tie.Loose(c)) return true;   // hit: it does what it would do, and comes back after
            }
            MonsterAI mai = ai as MonsterAI;
            if (!tied && Orders.Fight(ai, c)) return true;   // Attack order: the game fights the enemy it was given
            if (Defend.Active(ai, c, tied ? (Vector3?)Tie.Anchor(c) : null))
            {
                // an enemy near: the game's own fighting takes over (a tied one still can't go past its rope)
                if (tied)
                {
                    Vector3 post = Tie.Anchor(c), td = c.transform.position - post;
                    td.y = 0f;
                    if (td.magnitude > Tie.Reach(c) + 0.5f) Pull(c, post, td, td.magnitude, dt);
                }
                return true;
            }
            Vector3 back;
            if (!tied && Defend.Returning(c, out back))
            {
                Leash.Calm(ai);
                result = true;
                if (Flat(c.transform.position, back) > 3f) Leash.MoveTo(ai, dt, back, true); else ai.StopMoving();
                return false;
            }
            Vector3 stay;
            if (!tied && Orders.StayAt(c, out stay))
            {
                // Stay order: it stands where you told it to
                Leash.Calm(ai);
                result = true;
                if (mai != null && mai.GetFollowTarget() != null) mai.SetFollowTarget(null);
                Orders.Hold(ai, c, stay, dt);
                return false;
            }
            Player me;
            if (!tied && FollowsYou(c, out me))
            {
                // your favorite mount, while you are away from every totem: it keeps about FollowGap behind you
                Leash.Calm(ai);
                result = true;
                float gap = Flat(c.transform.position, me.transform.position) - c.GetRadius();
                if (gap > FollowGap) Leash.MoveTo(ai, dt, me.transform.position, gap > 6f);
                else ai.StopMoving();
                return false;
            }
            if (!tied && mai != null && mai.GetFollowTarget() != null)                          // following its master
            {
                GameObject ft = mai.GetFollowTarget();
                if (ft.GetComponent<Player>() != null) Squeeze.Check(ai, c, ft.transform, 4.5f, false);   // a door in the way
                return true;
            }
            if (tied && mai != null && mai.GetFollowTarget() != null) mai.SetFollowTarget(null);

            // a sea mount doesn't graze or walk home: it waits where you left it (user, 2026-12-02: the serpent was
            // stuck "coming back" to a totem)
            if (!tied && Sea.IsSeaMount(c)) { Leash.Calm(ai); ai.StopMoving(); result = true; MoveLog(c, "sea mount: waiting", c.transform.position, 0f); return false; }

            bool gameTame = c.GetComponent<Tameable>() != null && !tied;
            Totem totem = tied ? null : Totem.Nearest(c.transform.position, Plugin.TotemRange.Value);
            Vector3 home;
            float radius;
            Totem area = null;   // a totem's pen: its own size and shape
            if (tied) { home = Tie.Anchor(c); radius = Tie.Reach(c) - 1.5f; }   // the rope is Reach: graze inside it
            else if (totem != null) { home = totem.transform.position; radius = totem.Radius; area = totem; }
            else
            {
                if (gameTame) return true;   // the game's own tamed animals: the game's own behaviour
                ZDO z = nv.GetZDO();
                home = z.GetVec3(HomeKey, Vector3.zero);
                if (home == Vector3.zero) { home = c.transform.position; z.Set(HomeKey, home); }
                radius = Plugin.WanderRadius.Value;
            }

            int eat = GoEat(mai, c, tied, home, dt);
            if (eat == EatGame) { MoveLog(c, "eating", home, radius); return true; }                                    // at the food: the game eats it
            if (eat == EatWalk) { MoveLog(c, "walking to food", home, radius); Leash.Calm(ai); result = true; return false; }   // walking to the food

            Vector3 d = c.transform.position - home;
            d.y = 0f;
            float dist = d.magnitude;
            if (tied && dist > Tie.Reach(c) + 0.5f) { Pull(c, home, d, dist, dt); d = c.transform.position - home; d.y = 0f; dist = d.magnitude; }
            Wander w;
            if (!States.TryGetValue(c, out w)) { w = new Wander { Until = Time.time + Random.Range(1f, 4f) }; States[c] = w; }
            if (States.Count > 200) States.Clear();
            float edge = area != null ? area.EdgeAt(c.transform.position) : radius;   // the pen's edge in its direction
            if (dist > edge + 1.5f) w.Homing = true;
            else if (dist < edge * 0.7f) w.Homing = false;
            if (gameTame && !w.Homing && dist <= edge) { MoveLog(c, "game's own AI", home, edge); return true; }   // inside: back to the game's behaviour
            MoveLog(c, w.Homing ? "coming back" : w.Moving ? "grazing: walking" : "grazing: standing", home, edge);

            Leash.Calm(ai);
            result = true;
            if (w.Homing)
            {
                // strayed: walk back well inside the circle (run when far), to a spot on its own side, not to the pole
                // itself, so a farm's animals spread around the totem instead of crowding it
                Vector3 to = dist > 0.1f ? home + d / dist * edge * 0.45f : home;
                Leash.MoveTo(ai, dt, to, dist > 25f);
                w.Moving = false;
                return false;
            }
            // graze: stand a while, walk a few steps to a nearby spot, stand again
            if (w.Moving)
            {
                Vector3 t = w.Target - c.transform.position;
                t.y = 0f;
                if (t.magnitude < 1f || Time.time > w.Until) { w.Moving = false; w.Until = Time.time + Random.Range(4f, 11f); ai.StopMoving(); }
                else Leash.MoveTo(ai, dt, w.Target, false);
            }
            else
            {
                ai.StopMoving();
                if (Time.time > w.Until)
                {
                    float ang = Random.value * Mathf.PI * 2f;
                    float far = Mathf.Sqrt(Random.value) * 0.8f * (area != null ? area.EdgeDir(ang) : radius);
                    w.Target = home + new Vector3(Mathf.Cos(ang), 0f, Mathf.Sin(ang)) * far;
                    w.Moving = true;
                    w.Until = Time.time + 8f;
                }
            }
            return false;
        }
    }

    // The Beast Totem: a pole crowned with a deer trophy, built with the hammer (Misc tab) near a workbench.
    // The hammer's remove button takes it down and gives the materials back, like any other piece.
    [HarmonyPatch]
    internal class Totem : MonoBehaviour, Hoverable, Interactable
    {
        internal const string PrefabName = "Beastkeeper_TotemPiece";
        private const float PoleTop = 1.8f;
        private static GameObject _prefab;
        private static bool _dressed;
        private static readonly List<Totem> All = new List<Totem>();

        private ZNetView _nv;

        internal static void Init() { }

        internal static Totem Nearest(Vector3 at, float range)
        {
            Totem best = null;
            float bd = range;
            foreach (Totem t in All)
            {
                if (t == null || t._nv == null || !t._nv.IsValid()) continue;
                float d = Vector3.Distance(at, t.transform.position);
                if (d <= bd) { bd = d; best = t; }
            }
            return best;
        }

        private static GameObject Prefab()
        {
            if (_prefab == null) _prefab = BuildPrefab();
            return _prefab;
        }

        // ------------------------------------------------------------ registering

        [HarmonyPatch(typeof(ZNetScene), "Awake"), HarmonyPostfix]
        private static void RegisterPrefab(ZNetScene __instance)
        {
            GameObject p = Prefab();
            Pantry.Dress(p);
            if (!__instance.m_prefabs.Contains(p)) __instance.m_prefabs.Add(p);
            var named = AccessTools.Field(typeof(ZNetScene), "m_namedPrefabs").GetValue(__instance) as Dictionary<int, GameObject>;
            if (named != null) named[PrefabName.GetStableHashCode()] = p;
            if (ObjectDB.instance != null) AddToHammer(ObjectDB.instance);
        }

        [HarmonyPatch(typeof(ObjectDB), "Awake"), HarmonyPostfix]
        private static void DBAwake(ObjectDB __instance) { AddToHammer(__instance); }

        [HarmonyPatch(typeof(ObjectDB), "CopyOtherDB"), HarmonyPostfix]
        private static void DBCopy(ObjectDB __instance) { AddToHammer(__instance); }

        private static void AddToHammer(ObjectDB db)
        {
            if (db == null || db.m_items == null || db.m_items.Count == 0) return;
            GameObject hammer = db.GetItemPrefab("Hammer");
            PieceTable table = hammer != null ? hammer.GetComponent<ItemDrop>().m_itemData.m_shared.m_buildPieces : null;
            if (table == null) return;
            GameObject p = Prefab();
            Dress(db);
            Piece piece = p.GetComponent<Piece>();
            List<Piece.Requirement> reqs = new List<Piece.Requirement>();
            foreach (string part in Recipes.Totem.Split(','))
            {
                string[] kv = part.Split(':');
                if (kv.Length != 2) continue;
                GameObject ip = db.GetItemPrefab(kv[0].Trim());
                int amount;
                if (ip == null || !int.TryParse(kv[1].Trim(), out amount)) { Plugin.Log.LogWarning("Beast Totem cost: unknown item '" + part + "'."); continue; }
                reqs.Add(new Piece.Requirement { m_resItem = ip.GetComponent<ItemDrop>(), m_amount = amount, m_recover = true });
            }
            piece.m_resources = reqs.ToArray();
            GameObject sp = ZNetScene.instance != null ? ZNetScene.instance.GetPrefab("piece_workbench") : null;
            piece.m_craftingStation = sp != null ? sp.GetComponent<CraftingStation>() : null;
            GameObject trophy = Crown(db);
            if (trophy != null && piece.m_icon == null)
            {
                Sprite[] icons = trophy.GetComponent<ItemDrop>().m_itemData.m_shared.m_icons;
                if (icons != null && icons.Length > 0) piece.m_icon = icons[0];
            }
            if (!table.m_pieces.Contains(p)) table.m_pieces.Add(p);
            Plugin.Debug("[totem] in the hammer: " + reqs.Count + " materials, station " + (piece.m_craftingStation != null ? piece.m_craftingStation.name : "none"));
        }

        // ------------------------------------------------------------ the model

        private static GameObject BuildPrefab()
        {
            GameObject holder = new GameObject("Beastkeeper_TotemHolder");
            holder.SetActive(false);
            DontDestroyOnLoad(holder);
            GameObject root = new GameObject(PrefabName);
            root.transform.SetParent(holder.transform, false);
            int layer = LayerMask.NameToLayer("piece");
            if (layer < 0) layer = 0;
            root.layer = layer;
            ZNetView nv = root.AddComponent<ZNetView>();
            nv.m_persistent = true;
            Part(root.transform, "pole", PrimitiveType.Cylinder, new Vector3(0f, PoleTop / 2f, 0f), new Vector3(0.14f, PoleTop / 2f, 0.14f), layer, true);
            Part(root.transform, "bar", PrimitiveType.Cube, new Vector3(0f, 1.35f, 0f), new Vector3(0.7f, 0.07f, 0.07f), layer, false);
            Part(root.transform, "base", PrimitiveType.Cylinder, new Vector3(0f, 0.05f, 0f), new Vector3(0.45f, 0.05f, 0.45f), layer, true);
            GameObject top = new GameObject("skull");
            top.layer = layer;
            top.transform.SetParent(root.transform, false);
            top.transform.localPosition = new Vector3(0f, PoleTop, 0f);
            Piece piece = root.AddComponent<Piece>();
            piece.m_name = Loc.Key("totem", "Beast Totem");
            piece.m_description = Loc.Key("totem_desc", "A pole crowned with a wreath of flowers. Tamed animals around it that stray too far walk back to it, unless they follow someone or are tied up.");
            piece.m_category = Piece.PieceCategory.Misc;
            piece.m_groundOnly = false;
            root.AddComponent<Totem>();
            Pantry.AddTo(root, nv);   // its pantry (user, 2026-12-01)
            return root;
        }

        private static void Part(Transform parent, string name, PrimitiveType shape, Vector3 at, Vector3 size, int layer, bool keepCollider)
        {
            GameObject g = GameObject.CreatePrimitive(shape);
            g.name = name;
            g.layer = layer;
            g.transform.SetParent(parent, false);
            g.transform.localPosition = at;
            g.transform.localScale = size;
            Collider col = g.GetComponent<Collider>();
            if (col != null && !keepCollider) DestroyImmediate(col);
        }

        // the game's midsummer flower crown (the deer trophy if this game has no crown)
        private static GameObject Crown(ObjectDB db)
        {
            return db.GetItemPrefab("HelmetMidsummerCrown") ?? db.GetItemPrefab("TrophyDeer");
        }

        // wood for the pole; on top, the flower crown
        private static void Dress(ObjectDB db)
        {
            if (_dressed) return;
            GameObject wood = db.GetItemPrefab("Wood");
            Renderer wr = wood != null ? wood.GetComponentInChildren<MeshRenderer>(true) : null;
            GameObject trophy = Crown(db);
            if (wr == null || trophy == null) return;
            _dressed = true;
            GameObject root = Prefab();
            foreach (MeshRenderer r in root.GetComponentsInChildren<MeshRenderer>(true)) r.sharedMaterial = wr.sharedMaterial;
            Transform top = root.transform.Find("skull");
            Transform attach = trophy.transform.Find("attach");
            GameObject m;
            if (attach != null)
            {
                m = Instantiate(attach.gameObject, top, false);
                m.transform.localPosition = Vector3.zero;
                m.transform.localRotation = Quaternion.identity;
            }
            else
            {
                MeshFilter tf = trophy.GetComponentInChildren<MeshFilter>(true);
                if (tf == null) return;
                m = Instantiate(tf.gameObject, top, false);
                m.transform.localPosition = Vector3.zero;
            }
            m.name = "model";
            foreach (Collider c in m.GetComponentsInChildren<Collider>(true)) DestroyImmediate(c);
            foreach (MonoBehaviour b in m.GetComponentsInChildren<MonoBehaviour>(true)) DestroyImmediate(b);
            SetLayer(m.transform, root.layer);
            // the prefab is inactive, so renderer bounds are empty: work them out from the meshes
            Bounds b2 = new Bounds();
            bool any = false;
            foreach (MeshFilter f in m.GetComponentsInChildren<MeshFilter>(true))
            {
                if (f.sharedMesh == null) continue;
                Bounds mb = f.sharedMesh.bounds;
                Matrix4x4 w = root.transform.worldToLocalMatrix * f.transform.localToWorldMatrix;
                for (int i = 0; i < 8; i++)
                {
                    Vector3 corner = mb.center + Vector3.Scale(mb.extents, new Vector3((i & 1) == 0 ? -1 : 1, (i & 2) == 0 ? -1 : 1, (i & 4) == 0 ? -1 : 1));
                    Vector3 pt = w.MultiplyPoint3x4(corner);
                    if (!any) { b2 = new Bounds(pt, Vector3.zero); any = true; } else b2.Encapsulate(pt);
                }
            }
            if (any)
            {
                // centred over the pole, the pole going a little way up into the neck
                Vector3 shift = new Vector3(-b2.center.x, PoleTop - 0.15f - b2.min.y, -b2.center.z);
                m.transform.localPosition += Quaternion.Inverse(top.localRotation) * shift;
                Plugin.Debug("[totem] top from " + trophy.name + " " + (attach != null ? "attach" : "mesh") + ", size " + b2.size.ToString("0.00"));
            }
        }

        private static void SetLayer(Transform t, int layer)
        {
            t.gameObject.layer = layer;
            foreach (Transform c in t) SetLayer(c, layer);
        }

        // ------------------------------------------------------------ in the world

        private void Awake()
        {
            _nv = GetComponent<ZNetView>();
            if (_nv != null && _nv.GetZDO() != null)
            {
                All.Add(this);
                InvokeRepeating("FeedFromPantry", Random.Range(5f, 15f), Pantry.EverySeconds);
            }
        }

        private void FeedFromPantry() { Pantry.Feed(this, _nv); }

        private void OnDestroy() { All.Remove(this); }

        // ------------------------------------------------------------ its area (user, 2026-12-01)
        // Each totem keeps its own area size and shape, chosen in its window: a circle, a square, a pentagon or a
        // hexagon. The size is the distance from the pole to the middle of a side (a circle's radius), and the shape
        // turns with the totem, so rotating the totem while placing it turns the pen. 0 = the config's Radius.
        internal static readonly int AreaKey = "Beastkeeper_totemArea".GetStableHashCode();
        internal static readonly int ShapeKey = "Beastkeeper_totemShape".GetStableHashCode();
        internal static readonly string[] ShapeNames = { "Circle", "Square", "Pentagon", "Hexagon" };
        private static readonly int[] Sides = { 0, 4, 5, 6 };
        internal const float AreaMin = 3f;
        internal static float AreaMax { get { return Mathf.Max(AreaMin + 1f, Mathf.Floor(Plugin.TotemRange.Value * 0.8f)); } }

        internal float Radius
        {
            get
            {
                float r = _nv != null && _nv.IsValid() ? _nv.GetZDO().GetFloat(AreaKey, 0f) : 0f;
                return r > 0f ? Mathf.Clamp(r, AreaMin, AreaMax) : Plugin.TotemRadius.Value;
            }
        }

        internal int Shape { get { return _nv != null && _nv.IsValid() ? Mathf.Clamp(_nv.GetZDO().GetInt(ShapeKey, 0), 0, ShapeNames.Length - 1) : 0; } }

        internal static float YawOf(Transform t) { return -t.eulerAngles.y * Mathf.Deg2Rad; }

        // how far the edge is from the centre in this direction (angle on the ground, from +x towards +z)
        internal static float Edge(int shape, float radius, float yaw, float angle)
        {
            int n = Sides[Mathf.Clamp(shape, 0, Sides.Length - 1)];
            if (n == 0) return radius;
            float seg = Mathf.PI * 2f / n;
            float a = Mathf.Repeat(angle - yaw, seg) - seg * 0.5f;
            return radius / Mathf.Cos(a);
        }

        internal float EdgeDir(float angle) { return Edge(Shape, Radius, YawOf(transform), angle); }

        internal float EdgeAt(Vector3 at)
        {
            Vector3 d = at - transform.position;
            return EdgeDir(Mathf.Atan2(d.z, d.x));
        }

        internal void SetArea(float radius, int shape)
        {
            if (_nv == null || !_nv.IsValid()) return;
            if (!_nv.IsOwner()) _nv.ClaimOwnership();
            _nv.GetZDO().Set(AreaKey, Mathf.Clamp(Mathf.Round(radius), AreaMin, AreaMax));
            _nv.GetZDO().Set(ShapeKey, Mathf.Clamp(shape, 0, ShapeNames.Length - 1));
        }

        public string GetHoverName() { return Loc.Text("$beastkeeper_totem"); }
        public float GetHoverOffset() { return 2f; }

        public string GetHoverText()
        {
            if (_nv == null || !_nv.IsValid()) return "";
            int n = 0;
            foreach (Character c in Character.GetAllCharacters())
                if (c != null && !c.IsPlayer() && c.IsTamed() && Vector3.Distance(c.transform.position, transform.position) <= Plugin.TotemRange.Value) n++;
            return "Beast Totem\n<color=#d8b080>" + n + " tamed animal" + (n == 1 ? "" : "s") + " around</color>\n<color=#b8b0a0>" + ShapeNames[Shape] + ", " + Mathf.RoundToInt(Radius) + " m</color>\n<color=#b8b0a0>Pantry: " + Pantry.Count(this) + " food</color>\n[<color=yellow><b>E</b></color>] Open" + Favorite.TotemLine();
        }

        // E opens the totem window (store your favorite, take it out)
        public bool Interact(Humanoid user, bool hold, bool alt)
        {
            if (hold || user != Player.m_localPlayer || !Plugin.Enabled.Value) return false;
            TotemWindow.Show(this);
            return true;
        }

        public bool UseItem(Humanoid user, ItemDrop.ItemData item) { return false; }
    }
}
