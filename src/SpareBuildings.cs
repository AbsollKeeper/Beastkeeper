using System.Collections.Generic;
using HarmonyLib;
using UnityEngine;

namespace Beastkeeper
{
    // Tamed animals don't damage player-built pieces (the user, 2026-11-30: a drake's or any tamed animal's attacks
    // hit the base). Checked where the hit is sent (Damage, on the attacker's game) and where it lands (RPC_Damage,
    // on the piece's owner), so it holds whichever side has the mod. Wild animals still break things as usual.
    // Some harm comes with no attacker at all: the fire a fire attack leaves burning on wood, or an area left behind.
    // So for a while after a tamed animal's hit was spared, hits with no attacker near that spot are spared too.
    [HarmonyPatch]
    internal static class SpareBuildings
    {
        private const float Linger = 30f, Reach = 10f;
        private static readonly List<Vector4> Recent = new List<Vector4>();   // xyz spot, w time

        [HarmonyPatch(typeof(WearNTear), "Damage"), HarmonyPrefix]
        private static bool Sent(WearNTear __instance, HitData hit) { return !Spare(__instance, hit); }

        [HarmonyPatch(typeof(WearNTear), "RPC_Damage"), HarmonyPrefix]
        private static bool Landed(WearNTear __instance, HitData hit) { return !Spare(__instance, hit); }

        private static bool Spare(WearNTear wnt, HitData hit)
        {
            if (!Plugin.Enabled.Value || !Plugin.SpareBuildings.Value || wnt == null || hit == null) return false;
            Piece piece = wnt.GetComponent<Piece>();
            if (piece == null || !piece.IsPlacedByPlayer()) return false;
            Vector3 at = wnt.transform.position;
            Character a = hit.GetAttacker();
            if (a == null)
            {
                if (!hit.m_attacker.IsNone() || !NearRecent(at)) return false;
                Plugin.Debug("[spare] " + wnt.name + " hit with no attacker (fire " + hit.m_damage.m_fire.ToString("0.#") + ", lightning " + hit.m_damage.m_lightning.ToString("0.#")
                    + ", total " + hit.GetTotalDamage().ToString("0.#") + ") right after a tamed animal's attack there: no damage");
                return true;
            }
            if (a.IsPlayer() || !a.IsTamed()) return false;
            Remember(at);
            Plugin.Debug("[spare] " + a.name + " hit " + wnt.name + ": no damage (tamed)");
            return true;
        }

        private static void Remember(Vector3 p)
        {
            float now = Time.time;
            Recent.RemoveAll(v => now - v.w > Linger);
            if (Recent.Count >= 32) Recent.RemoveAt(0);
            Recent.Add(new Vector4(p.x, p.y, p.z, now));
        }

        private static bool NearRecent(Vector3 p)
        {
            float now = Time.time;
            foreach (Vector4 v in Recent)
                if (now - v.w <= Linger && (new Vector3(v.x, v.y, v.z) - p).sqrMagnitude < Reach * Reach) return true;
            return false;
        }
    }
}
