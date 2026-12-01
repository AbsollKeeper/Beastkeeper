using HarmonyLib;
using UnityEngine;

namespace Beastkeeper
{
    // A tamed animal never goes past 2 stars (level 3), like in the vanilla game (the user, 2026-12-01: a wolf with 5 stars
    // turned up in a totem and stayed that way when taken out; where it came from is unknown, vanilla breeding only copies
    // the parent's level). Any level set on a tamed animal is capped, and one that loads above the cap is brought down.
    // Totem entries are capped when they come out and in the totem window.
    [HarmonyPatch]
    internal static class StarCap
    {
        internal const int MaxLevel = 3;   // 2 stars

        internal static int Cap(int level) { return Mathf.Min(level, MaxLevel); }

        private static bool Tamed(Character c)
        {
            if (c == null || c is Player) return false;
            ZNetView nv = Leash.View(c);
            return nv != null && nv.IsValid() && c.IsTamed();
        }

        [HarmonyPatch(typeof(Character), "SetLevel"), HarmonyPrefix]
        private static void CapSet(Character __instance, ref int level)
        {
            if (!Plugin.Enabled.Value || level <= MaxLevel || !Tamed(__instance)) return;
            Plugin.Log.LogWarning("[stars] " + __instance.name + ": something set level " + level + ", capped to " + MaxLevel + "\n" + System.Environment.StackTrace);
            level = MaxLevel;
        }

        [HarmonyPatch(typeof(Character), "Awake"), HarmonyPostfix]   // Awake reads the level from the save; Start is empty and never ran our code
        private static void CapLoaded(Character __instance)
        {
            if (!Plugin.Enabled.Value || __instance.GetLevel() <= MaxLevel || !Tamed(__instance)) return;
            ZNetView nv = Leash.View(__instance);
            if (!nv.IsOwner()) return;
            Plugin.Log.LogWarning("[stars] " + __instance.name + " loaded at level " + __instance.GetLevel() + ": brought down to " + MaxLevel);
            __instance.SetLevel(MaxLevel);
        }

        // a wild animal above the cap that gets tamed comes down right away
        [HarmonyPatch(typeof(Tameable), "Tame"), HarmonyPostfix]
        private static void CapTamed(Tameable __instance)
        {
            Character c = __instance != null ? __instance.GetComponent<Character>() : null;
            if (!Plugin.Enabled.Value || c == null || c.GetLevel() <= MaxLevel || !Tamed(c)) return;
            ZNetView nv = Leash.View(c);
            if (!nv.IsOwner()) return;
            Plugin.Log.LogWarning("[stars] " + c.name + " was tamed at level " + c.GetLevel() + ": brought down to " + MaxLevel);
            c.SetLevel(MaxLevel);
        }
    }
}
