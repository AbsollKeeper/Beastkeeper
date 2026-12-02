using HarmonyLib;
using UnityEngine;

namespace Beastkeeper
{
    // Each Beast Totem has a pantry, as big as an iron chest (user, 2026-12-01: "the totems get their own inventory,
    // the slots of an iron chest, where the player puts food and the animals able to breed get it whenever they are
    // hungry; only the animals out in the world, not the stored ones").
    // Opened with the Pantry button of the totem window. Every EverySeconds, on the game that owns the totem, each
    // tamed animal of this totem (the totem nearest to it) that can breed and is hungry eats one food it accepts
    // (Food), as if fed by hand. Not one that is pregnant, nor when its kind has no room for young there.
    // It only runs while the place is loaded, so with a player near. Taking the totem down leaves the food in a crate.
    [HarmonyPatch]
    internal static class Pantry
    {
        internal const int Width = 6, Height = 4;
        internal const float EverySeconds = 30f;

        // added to the totem's model (Totem.BuildPrefab): a chest with no lid of its own, kept in the totem's data
        internal static void AddTo(GameObject root, ZNetView nv)
        {
            GameObject g = new GameObject("pantry");
            g.layer = root.layer;
            g.transform.SetParent(root.transform, false);
            Container c = g.AddComponent<Container>();
            c.m_name = "Pantry";
            c.m_width = Width;
            c.m_height = Height;
            c.m_privacy = Container.PrivacySetting.Public;
            c.m_rootObjectOverride = nv;
        }

        // the iron chest's own background and sounds (once the game's pieces exist)
        internal static void Dress(GameObject root)
        {
            Container c = root.GetComponentInChildren<Container>(true);
            GameObject chest = ZNetScene.instance != null ? ZNetScene.instance.GetPrefab("piece_chest") : null;
            Container from = chest != null ? chest.GetComponent<Container>() : null;
            if (c == null || from == null) return;
            c.m_bkg = from.m_bkg;
            c.m_openEffects = from.m_openEffects;
            c.m_closeEffects = from.m_closeEffects;
        }

        internal static Container Of(Totem t) { return t != null ? t.GetComponentInChildren<Container>(true) : null; }

        internal static int Count(Totem t)
        {
            Container c = Of(t);
            Inventory inv = c != null ? c.GetInventory() : null;
            if (inv == null) return 0;
            int n = 0;
            foreach (ItemDrop.ItemData i in inv.GetAllItems()) n += i.m_stack;
            return n;
        }

        internal static void Open(Totem t, Player p)
        {
            Container c = Of(t);
            if (c == null || c.GetInventory() == null) { p.Message(MessageHud.MessageType.Center, "This totem has no pantry yet. Build it again."); return; }
            c.Interact(p, false, false);
        }

        // an animal that breeds and could now: grown and tamed, of a kind that breeds
        private static bool Breeder(Character c)
        {
            Procreation pr = c.GetComponent<Procreation>();
            if (pr != null) return !Pairing.Pregnant(pr) && !Pairing.Full(c);
            return Breed.GrownHare(c) || Herd.Adult(c);
        }

        // on the totem's owner, every EverySeconds
        internal static void Feed(Totem t, ZNetView nv)
        {
            if (!Plugin.Enabled.Value || nv == null || !nv.IsValid() || !nv.IsOwner()) return;
            Container ct = Of(t);
            Inventory inv = ct != null ? ct.GetInventory() : null;
            if (inv == null || ct.IsInUse() || inv.NrOfItems() == 0) return;
            int fed = 0;
            foreach (Character c in Character.GetAllCharacters())
            {
                if (c == null || c.IsPlayer() || c.IsDead() || !c.IsTamed()) continue;
                if (Totem.Nearest(c.transform.position, Plugin.TotemRange.Value) != t) continue;
                if (Beastkeeper.Feed.Fed(c) || !Breeder(c)) continue;
                ItemDrop.ItemData item = inv.GetAllItems().Find(i => Food.Accepts(c, i));
                if (item == null) continue;
                ItemDrop.ItemData one = item.Clone();
                inv.RemoveOneItem(item);
                Beastkeeper.Feed.FromPantry(c, one);
                fed++;
                Plugin.Debug("[pantry] " + c.name + " eats " + one.m_shared.m_name + " from the totem's pantry");
                if (inv.NrOfItems() == 0) break;
            }
        }

        // taken down with the hammer: the food is left in a crate, like a sunken ship's cargo (user, 2026-12-01)
        [HarmonyPatch(typeof(Piece), "DropResources"), HarmonyPostfix]
        private static void DropFood(Piece __instance)
        {
            Totem t = __instance.GetComponent<Totem>();
            Container c = t != null ? Of(t) : null;
            if (c == null || c.GetInventory() == null || c.GetInventory().NrOfItems() == 0) return;
            GameObject crate = ZNetScene.instance != null ? ZNetScene.instance.GetPrefab("CargoCrate") : null;
            Inventory inv = c.GetInventory();
            Vector3 at = __instance.transform.position + Vector3.up * 0.5f;
            for (int guard = 0; guard < 10 && inv.NrOfItems() > 0; guard++)   // as the game does for a ship: crates until it is all in
            {
                Container box = crate != null ? Object.Instantiate(crate, at + Random.insideUnitSphere, Random.rotation).GetComponent<Container>() : null;
                if (box == null || box.GetInventory() == null) break;
                box.GetInventory().MoveAll(inv);
            }
            foreach (ItemDrop.ItemData i in inv.GetAllItems().ToArray())   // no crate: on the ground
                ItemDrop.DropItem(i, 0, at + Random.insideUnitSphere * 0.3f, Quaternion.Euler(0f, Random.Range(0, 360), 0f));
            inv.RemoveAll();
            Plugin.Debug("[pantry] totem taken down: its food is left in " + (crate != null ? "a crate" : "a pile"));
        }
    }
}
