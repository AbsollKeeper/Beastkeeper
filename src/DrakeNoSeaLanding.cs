using HarmonyLib;

namespace Beastkeeper
{
    // A tamed drake that is not ridden never lands over deep water (the user, 2026-11-29: following you over the sea, when it
    // stopped it went down to the sea floor and sat there). The game's flying AI lands a resting flier on the ground under
    // it, and under the sea that is the bottom. Over deep water it keeps flying instead; one already sitting down there
    // takes off again. Ridden drakes have their own landing rules (Drake.cs).
    [HarmonyPatch]
    internal static class DrakeNoSeaLanding
    {
        private static bool Watched(Character c)
        {
            return c != null && !c.IsDead() && c.IsTamed() && Drake.Is(c) && c != Mount.RiddenCharacter();
        }

        [HarmonyPatch(typeof(Character), "Land"), HarmonyPrefix]
        private static bool NotOnTheSea(Character __instance)
        {
            if (!Plugin.Enabled.Value || !Watched(__instance) || !Drake.OverSea(__instance)) return true;
            return false;
        }

        [HarmonyPatch(typeof(BaseAI), "UpdateTakeoffLanding"), HarmonyPostfix]
        private static void UpFromTheBottom(BaseAI __instance, Character ___m_character)
        {
            if (!Plugin.Enabled.Value || !Watched(___m_character) || ___m_character.IsFlying() || !Drake.OverSea(___m_character)) return;
            ___m_character.TakeOff();
            Plugin.Debug("[drake] " + ___m_character.name + " was down over deep water: it takes off");
        }
    }
}
