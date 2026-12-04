using System.Collections.Generic;
using System.Reflection;
using HarmonyLib;
using UnityEngine;

namespace Beastkeeper
{
    // Breeding on a clock, always in pairs (user, 2026-12-01: "not random with a 33% chance: set breeding times when
    // they are fed, happy and have a partner close by, always in pairs").
    // - Two grown tamed animals of the same kind close together become a pair: each one has one partner at a time.
    // - While both are content (fed in the last 10 minutes, calm and above half health) and the place isn't full,
    //   the pair's time together adds up. After 4 minutes together one of the two is
    //   pregnant, and gives birth after the game's own pregnancy time (1 minute, 2 for lox). One baby per pair.
    // - The time only runs while the pair is loaded, so near a player. Time already counted is kept when they part
    //   for a while, and starts again from zero with a new partner.
    // For the game's own breeders (boar, wolf, lox, moose, hen, asksvin) the game's love points and chance are
    // replaced by this, and the birth is the game's own. Hares, seals and deer use it the same way (Breed, Herd).
    [HarmonyPatch]
    internal static class Pairing
    {
        internal const float PairRange = 6f;
        private static readonly int MateUserKey = "Beastkeeper_mateU".GetStableHashCode();
        private static readonly int MateIdKey = "Beastkeeper_mateI".GetStableHashCode();
        private static readonly int LoveKey = "Beastkeeper_love".GetStableHashCode();   // seconds together so far (on the pair's leader)
        private static readonly Dictionary<ZDOID, float> _last = new Dictionary<ZDOID, float>();

        internal static float TogetherSeconds(Character c)
        {
            return 4f * 60f;   // every kind, lox too (user, 2026-12-01: lox shorter); the lox's own pregnancy is 2 min
        }

        // fed, calm and not badly hurt
        internal static bool Content(Character c)
        {
            if (c == null || c.IsDead() || !Feed.Fed(c)) return false;
            BaseAI ai = c.GetComponent<BaseAI>();
            if (ai != null && ai.IsAlerted()) return false;
            return c.GetHealth() >= c.GetMaxHealth() * 0.5f;
        }

        private static ZDOID MateOf(ZDO z)
        {
            long u = z.GetLong(MateUserKey, 0L);
            int i = z.GetInt(MateIdKey, 0);
            return u == 0L && i == 0 ? ZDOID.None : new ZDOID(u, (uint)i);
        }

        private static void SetMate(ZDO z, ZDOID id)
        {
            z.Set(MateUserKey, id.UserID);
            z.Set(MateIdKey, (int)id.ID);
        }

        private static bool Leads(ZDOID a, ZDOID b)
        {
            return a.UserID != b.UserID ? a.UserID < b.UserID : a.ID < b.ID;
        }

        // seconds since this animal's last check (0 the first time; at most two checks' worth)
        private static float Step(ZDOID id, float every)
        {
            float now = Breed.Now(), last;
            bool had = _last.TryGetValue(id, out last);
            _last[id] = now;
            return had ? Mathf.Clamp(now - last, 0f, every * 2f) : 0f;
        }

        // On the animal's owner, every few seconds. sameKind: a possible partner (grown, tamed, same kind).
        // full: no room for more young around. True when this animal is now pregnant (the caller starts it).
        internal static bool Tick(Character c, ZNetView nv, float every, System.Func<Character, bool> sameKind, bool full)
        {
            ZDO z = nv.GetZDO();
            ZDOID me = z.m_uid;
            float dt = Step(me, every);
            Character mate = Find(c, z, sameKind);
            ZDOID was = MateOf(z);
            ZDOID now = mate != null ? Leash.View(mate).GetZDO().m_uid : ZDOID.None;
            if (now != was)
            {
                SetMate(z, now);
                z.Set(LoveKey, 0f);
                if (mate != null) Plugin.Debug("[pair] " + c.name + " pairs with " + mate.name);
            }
            if (mate == null || !Leads(me, now)) return false;   // the other one counts
            ZDO mz = Leash.View(mate).GetZDO();
            if (MateOf(mz) != me) return false;   // not both yet
            if (full || !Content(c) || !Content(mate)) return false;
            float love = z.GetFloat(LoveKey, 0f) + dt;
            if (love < TogetherSeconds(c)) { z.Set(LoveKey, love); return false; }
            z.Set(LoveKey, 0f);
            Breed.Effect("m_loveEffects", c.transform.position);
            Plugin.Debug("[pair] " + c.name + " and its partner: a baby on the way");
            return true;
        }

        // its partner if still good, else the nearest free one
        private static Character Find(Character c, ZDO z, System.Func<Character, bool> sameKind)
        {
            ZDOID me = z.m_uid;
            ZDOID had = MateOf(z);
            if (!had.IsNone() && ZNetScene.instance != null)
            {
                GameObject go = ZNetScene.instance.FindInstance(had);
                Character m = go != null ? go.GetComponent<Character>() : null;
                if (m != null && !m.IsDead() && sameKind(m) && Vector3.Distance(m.transform.position, c.transform.position) <= PairRange * 1.5f)
                {
                    ZNetView mv = Leash.View(m);
                    ZDOID theirs = mv != null && mv.IsValid() ? MateOf(mv.GetZDO()) : ZDOID.None;
                    if (theirs.IsNone() || theirs == me) return m;
                }
            }
            Character best = null;
            float bd = PairRange;
            foreach (Character o in Character.GetAllCharacters())
            {
                if (o == null || o == c || o.IsDead() || !sameKind(o)) continue;
                float d = Vector3.Distance(o.transform.position, c.transform.position);
                if (d > bd) continue;
                ZNetView ov = Leash.View(o);
                if (ov == null || !ov.IsValid()) continue;
                ZDOID theirs = MateOf(ov.GetZDO());
                if (!theirs.IsNone() && theirs != me && Taken(theirs, o)) continue;
                best = o;
                bd = d;
            }
            return best;
        }

        // that animal's partner is still around (else it is free again)
        private static bool Taken(ZDOID partner, Character of)
        {
            GameObject go = ZNetScene.instance != null ? ZNetScene.instance.FindInstance(partner) : null;
            Character m = go != null ? go.GetComponent<Character>() : null;
            return m != null && !m.IsDead() && Vector3.Distance(m.transform.position, of.transform.position) <= PairRange * 1.5f;
        }

        // for the hover text: how far along this pair is (-1: no partner)
        internal static float Progress(Character c)
        {
            ZNetView nv = Leash.View(c);
            if (nv == null || !nv.IsValid()) return -1f;
            ZDO z = nv.GetZDO();
            ZDOID mate = MateOf(z);
            if (mate.IsNone()) return -1f;
            GameObject go = ZNetScene.instance != null ? ZNetScene.instance.FindInstance(mate) : null;
            ZNetView mv = go != null ? go.GetComponent<ZNetView>() : null;
            if (mv == null || !mv.IsValid() || MateOf(mv.GetZDO()) != z.m_uid) return -1f;
            float love = Mathf.Max(z.GetFloat(LoveKey, 0f), mv.GetZDO().GetFloat(LoveKey, 0f));
            return Mathf.Clamp01(love / TogetherSeconds(c));
        }

        internal static string HoverLine(Character c)
        {
            if (!Plugin.Enabled.Value || c == null || !c.IsTamed()) return "";
            float f = Progress(c);
            if (f < 0f) return "";
            string why = Waiting(c);
            return "\n<color=#e8a0b0>With a partner: " + Mathf.RoundToInt(f * 100f) + "%</color>" + (why != null ? "\n<color=#b8b0a0>Waiting: " + why + "</color>" : "");
        }

        // why the pair's time isn't adding up (user, 2026-12-02: stuck at 0% with food in the pantry, the herd was full)
        private static string Waiting(Character c)
        {
            if (Breed.IsHare(c) ? Breed.Full(c) : Herd.Breeds(c) ? Herd.Full(c) : Full(c)) return "too many of its kind around";
            ZDO z = Leash.View(c).GetZDO();
            GameObject go = ZNetScene.instance != null ? ZNetScene.instance.FindInstance(MateOf(z)) : null;
            Character mate = go != null ? go.GetComponent<Character>() : null;
            string own = Unfit(c);
            if (own != null) return own;
            string theirs = mate != null ? Unfit(mate) : null;
            return theirs != null ? "its partner: " + theirs : null;
        }

        private static string Unfit(Character c)
        {
            if (!Feed.Fed(c)) return "hungry";
            BaseAI ai = c.GetComponent<BaseAI>();
            if (ai != null && ai.IsAlerted()) return "frightened";
            return c.GetHealth() < c.GetMaxHealth() * 0.5f ? "hurt" : null;
        }

        // ------------------------------------------------------------ the game's own breeders

        private static readonly MethodInfo MakePregnant = AccessTools.Method(typeof(Procreation), "MakePregnant");
        private static readonly MethodInfo IsPregnant = AccessTools.Method(typeof(Procreation), "IsPregnant");

        internal static bool Pregnant(Procreation pr)
        {
            return pr != null && IsPregnant != null && (bool)IsPregnant.Invoke(pr, null);
        }

        [HarmonyPatch(typeof(Procreation), "Procreate"), HarmonyPrefix]
        private static bool Procreate(Procreation __instance, ZNetView ___m_nview, Character ___m_character, Tameable ___m_tameable, GameObject ___m_myPrefab)
        {
            if (!Plugin.Enabled.Value || ___m_nview == null || !___m_nview.IsValid() || !___m_nview.IsOwner()) return true;
            if (___m_tameable == null || !___m_tameable.IsTamed() || ___m_character == null) return true;
            if (Pregnant(__instance)) return true;   // the game's own birth when it is due
            string kind = Mount.Kind(___m_character.gameObject);
            bool full = Full(__instance, ___m_myPrefab);
            if (Tick(___m_character, ___m_nview, __instance.m_updateInterval, o => o.IsTamed() && Mount.Kind(o.gameObject) == kind && o.GetComponent<Procreation>() != null, full)
                && MakePregnant != null)
                MakePregnant.Invoke(__instance, null);
            return false;
        }

        // the game's own limit: this kind and its young around
        private static bool Full(Procreation pr, GameObject myPrefab)
        {
            Vector3 at = pr.transform.position;
            int n = 0;
            if (myPrefab != null) n += SpawnSystem.GetNrOfInstances(myPrefab, at, pr.m_totalCheckRange, false, false);
            if (pr.m_offspring != null) n += SpawnSystem.GetNrOfInstances(pr.m_offspring, at, pr.m_totalCheckRange, false, false);
            return n >= pr.m_maxCreatures;
        }

        internal static bool Full(Character c)
        {
            Procreation pr = c.GetComponent<Procreation>();
            if (pr == null) return false;
            GameObject my = ZNetScene.instance != null ? ZNetScene.instance.GetPrefab(Utils.GetPrefabName(c.gameObject)) : null;
            return Full(pr, my);
        }
    }
}
