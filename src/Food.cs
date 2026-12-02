using System;
using System.Collections.Generic;
using UnityEngine;

namespace Beastkeeper
{
    // What each animal eats (user, 2026-12-01: "restrict the foods by type, raw meats too; a dish made with one of
    // the right ingredients counts too").
    // The game has no food types, so these are ours: berries, vegetables, grains (and seeds), raw meat, raw fish and
    // honey. A dish has the types of everything it is made from (its recipe, the cooking station, the oven, the
    // fermenter), all the way down: a wolf eats cooked meat and a meat stew, a hen eats bread. Ingredients that aren't
    // food themselves (flour, dough) don't count; the base items always do (barley, raw meat...).
    // The animal's own wild food list (what it eats from the ground) is always accepted too.
    // Animals not in the table eat any food, as before.
    internal static class Food
    {
        [Flags]
        internal enum Type { None = 0, Berries = 1, Veg = 2, Grain = 4, Meat = 8, Fish = 16, Honey = 32 }

        private static readonly Dictionary<string, Type> Base = new Dictionary<string, Type>(StringComparer.OrdinalIgnoreCase);

        private static void Add(Type t, string names) { foreach (string n in names.Split(',')) Base[n.Trim()] = t; }

        static Food()
        {
            Add(Type.Berries, "Raspberry,Blueberries,Cloudberry,Vineberry");
            Add(Type.Veg, "Carrot,Turnip,Onion,Mushroom,MushroomYellow,MushroomBlue,MushroomJotunPuffs,MushroomMagecap,MushroomSmokePuff,Fiddleheadfern,Dandelion,Thistle");
            Add(Type.Grain, "Barley,Flax,CarrotSeeds,TurnipSeeds,OnionSeeds,Acorn,BeechSeeds,BirchSeeds,FirCone,PineCone");
            Add(Type.Meat, "RawMeat,DeerMeat,WolfMeat,LoxMeat,SerpentMeat,HareMeat,ChickenMeat,BugMeat,AsksvinMeat,VoltureMeat,BoneMawSerpentMeat,NeckTail,Entrails,BjornMeat");
            Add(Type.Fish, "FishRaw,FishAnglerRaw");
            Add(Type.Honey, "Honey");
        }

        // by the animal's prefab name
        private static readonly Dictionary<string, Type> Eats = new Dictionary<string, Type>(StringComparer.OrdinalIgnoreCase)
        {
            { "Boar", Type.Berries | Type.Veg },
            { "Deer", Type.Berries | Type.Veg | Type.Grain },
            { "Hare", Type.Veg | Type.Berries },
            { "Lox", Type.Grain | Type.Berries },
            { "Moose", Type.Veg | Type.Grain },
            { "Hen", Type.Grain },
            { "Asksvin", Type.Meat | Type.Fish },
            { "Wolf", Type.Meat | Type.Fish },
            { "Bjorn", Type.Berries | Type.Meat | Type.Fish | Type.Honey },
            { "Unbjorn", Type.Berries | Type.Meat | Type.Fish | Type.Honey },
            { "Seal", Type.Fish },
        };

        private static Type EatsOf(Character c)
        {
            if (c == null) return Type.None;
            if (Drake.Is(c)) return Type.Meat | Type.Fish;
            Type t;
            return Eats.TryGetValue(Mount.Kind(c.gameObject) ?? "", out t) ? t : Type.None;
        }

        internal static string Names(Type t)
        {
            List<string> s = new List<string>();
            if ((t & Type.Berries) != 0) s.Add("berries");
            if ((t & Type.Veg) != 0) s.Add("vegetables");
            if ((t & Type.Grain) != 0) s.Add("grain and seeds");
            if ((t & Type.Meat) != 0) s.Add("meat");
            if ((t & Type.Fish) != 0) s.Add("fish");
            if ((t & Type.Honey) != 0) s.Add("honey");
            return string.Join(", ", s.ToArray());
        }

        internal static string EatsLine(Character c)
        {
            Type t = EatsOf(c);
            return t == Type.None ? "any food" : Names(t) + ", and dishes made with them";
        }

        // something to eat at all: a food, or on this animal's wild list
        internal static bool IsFood(Character c, ItemDrop.ItemData item)
        {
            if (item == null) return false;
            ItemDrop.ItemData.SharedData sh = item.m_shared;
            if (sh.m_itemType == ItemDrop.ItemData.ItemType.Consumable && (sh.m_food > 0f || sh.m_foodStamina > 0f || sh.m_foodEitr > 0f)) return true;
            if (sh.m_itemType == ItemDrop.ItemData.ItemType.Fish) return true;
            return Wild(c, item) || Base.ContainsKey(PrefabOf(item) ?? "");   // barley, raw meat... (not flour)
        }

        private static bool Wild(Character c, ItemDrop.ItemData item)
        {
            MonsterAI ai = c != null ? c.GetComponent<MonsterAI>() : null;
            string n = item.m_shared.m_name;
            return ai != null && ai.m_consumeItems != null && ai.m_consumeItems.Exists(f => f != null && f.m_itemData.m_shared.m_name == n);
        }

        // this animal eats this
        internal static bool Accepts(Character c, ItemDrop.ItemData item)
        {
            if (!IsFood(c, item)) return false;
            if (Wild(c, item)) return true;
            Type eats = EatsOf(c);
            if (eats == Type.None) return true;   // not in the table: any food, as before
            return (TypesOf(item) & eats) != 0;
        }

        // ------------------------------------------------------------ the types of an item

        private static ObjectDB _db;
        private static int _dbItems;
        private static readonly Dictionary<string, List<string>> _madeFrom = new Dictionary<string, List<string>>();   // item prefab -> ingredient prefabs
        private static readonly Dictionary<string, Type> _types = new Dictionary<string, Type>();
        private static readonly HashSet<string> _foods = new HashSet<string>();

        internal static Type TypesOf(ItemDrop.ItemData item)
        {
            if (item == null) return Type.None;
            if (item.m_shared.m_itemType == ItemDrop.ItemData.ItemType.Fish) return Type.Fish;
            string prefab = PrefabOf(item);
            return prefab != null ? TypesOf(prefab) : Type.None;
        }

        private static string PrefabOf(ItemDrop.ItemData item)
        {
            if (item.m_dropPrefab != null) return item.m_dropPrefab.name;
            if (ObjectDB.instance == null) return null;
            foreach (GameObject g in ObjectDB.instance.m_items)
            {
                ItemDrop d = g != null ? g.GetComponent<ItemDrop>() : null;
                if (d != null && d.m_itemData.m_shared.m_name == item.m_shared.m_name) return g.name;
            }
            return null;
        }

        private static Type TypesOf(string prefab)
        {
            Build();
            Type t;
            if (_types.TryGetValue(prefab, out t)) return t;
            _types[prefab] = Type.None;   // a recipe that goes round in a circle stops here
            t = Find(prefab, 0);
            _types[prefab] = t;
            return t;
        }

        private static Type Find(string prefab, int depth)
        {
            Type t;
            if (Base.TryGetValue(prefab, out t)) return t;
            if (depth > 6) return Type.None;
            List<string> from;
            if (!_madeFrom.TryGetValue(prefab, out from)) return Type.None;
            Type all = Type.None;
            foreach (string f in from)
            {
                // an ingredient counts if it is a base item, or a food (cooked meat in a stew); flour and dough pass
                // their own ingredients on
                Type ft;
                if (Base.TryGetValue(f, out ft)) all |= ft;
                else if (_types.TryGetValue(f, out ft)) all |= ft;
                else all |= Find(f, depth + 1);
            }
            return all;
        }

        private static void Build()
        {
            ObjectDB db = ObjectDB.instance;
            if (db == null || (db == _db && db.m_items.Count == _dbItems)) return;
            _db = db;
            _dbItems = db.m_items.Count;
            _madeFrom.Clear();
            _types.Clear();
            foreach (Recipe r in db.m_recipes)
            {
                if (r == null || r.m_item == null || r.m_resources == null) continue;
                foreach (Piece.Requirement req in r.m_resources)
                    if (req != null && req.m_resItem != null) Ingredient(r.m_item.gameObject.name, req.m_resItem.gameObject.name);
            }
            if (ZNetScene.instance != null)
            {
                foreach (GameObject g in ZNetScene.instance.m_prefabs)
                {
                    if (g == null) continue;
                    CookingStation cs = g.GetComponent<CookingStation>();
                    if (cs != null && cs.m_conversion != null)
                        foreach (CookingStation.ItemConversion ic in cs.m_conversion)
                            if (ic != null && ic.m_from != null && ic.m_to != null) Ingredient(ic.m_to.gameObject.name, ic.m_from.gameObject.name);
                    Fermenter fe = g.GetComponent<Fermenter>();
                    if (fe != null && fe.m_conversion != null)
                        foreach (Fermenter.ItemConversion ic in fe.m_conversion)
                            if (ic != null && ic.m_from != null && ic.m_to != null) Ingredient(ic.m_to.gameObject.name, ic.m_from.gameObject.name);
                }
            }
            Plugin.Debug("[food] " + _madeFrom.Count + " things made from others");
        }

        private static void Ingredient(string item, string from)
        {
            List<string> l;
            if (!_madeFrom.TryGetValue(item, out l)) _madeFrom[item] = l = new List<string>();
            if (!l.Contains(from)) l.Add(from);
        }
    }
}
