using HarmonyLib;
using UnityEngine;

namespace Beastkeeper
{
    // Seals and deer have young too (the user, 2026-12-01: "in our mod only the deer wouldn't breed then... make it
    // breed, a small deer that grows"; and seals, whose pups the game has but whose tamed adults never make one).
    // Like every other kind: two tamed grown ones of the same kind close together become a pair and have a baby on
    // the clock (Pairing).
    //  - Seal: the baby is the game's own Seal_Pup (its look and its sounds). After GrowMinutes it becomes a seal,
    //    tamed, with its home and level. The game's own growing up is held back for our pups so the home isn't lost.
    //  - Deer: the game has no fawn, so the baby is a deer at half size that grows to full size over GrowMinutes.
    // Babies can't be ridden until they are grown. No more babies once MaxAround of that kind live around there.
    [HarmonyPatch]
    internal static class Herd
    {
        private const float PregnantSeconds = 60f, GrowMinutes = 50f, CheckEvery = 10f, CountRange = 10f;
        private const int MaxAround = 5;
        private const float FawnSize = 0.5f;
        private static readonly int DueKey = "Beastkeeper_herdDue".GetStableHashCode();

        internal static string KindOf(Character c)
        {
            if (c == null) return null;
            string k = Mount.Kind(c.gameObject);
            if (string.Equals(k, "Seal", System.StringComparison.OrdinalIgnoreCase)) return "Seal";
            if (string.Equals(k, "Seal_Pup", System.StringComparison.OrdinalIgnoreCase)) return "Seal_Pup";
            if (string.Equals(k, "Deer", System.StringComparison.OrdinalIgnoreCase)) return "Deer";
            return null;
        }

        // seals and deer breed through this mod (the Hugin tip uses it)
        internal static bool Breeds(Character c) { string k = KindOf(c); return k == "Seal" || k == "Deer"; }

        internal static void Attach(Character c)
        {
            if (KindOf(c) != null && c.GetComponent<HerdLook>() == null) c.gameObject.AddComponent<HerdLook>();
        }

        // a baby not grown yet (can't be ridden)
        internal static bool Young(Character c)
        {
            string k = KindOf(c);
            if (k == "Seal_Pup") return true;
            if (k != "Deer") return false;
            ZNetView nv = Leash.View(c);
            return nv != null && nv.IsValid() && Breed.Grown(nv.GetZDO()) < 1f;
        }

        // for the logs: hares have their own growing time
        internal static float GrownFraction(Character c, ZDO z) { return Breed.IsHare(c) ? Breed.Grown(z) : Grown(z); }

        private static float Grown(ZDO z)
        {
            float born = z.GetFloat(Breed.BornKey, 0f);
            if (born <= 0f) return 1f;
            return Mathf.Clamp01((Breed.Now() - born) / (GrowMinutes * 60f));
        }

        internal static float Size(Character c, ZDO z)
        {
            return KindOf(c) == "Deer" ? Mathf.Lerp(FawnSize, 1f, Grown(z)) : 1f;
        }

        internal static bool Adult(Character c)
        {
            ZNetView nv = Leash.View(c);
            if (c == null || c.IsDead() || !c.IsTamed() || nv == null || !nv.IsValid()) return false;
            string k = KindOf(c);
            return (k == "Seal" || k == "Deer") && Grown(nv.GetZDO()) >= 1f;
        }

        // runs on the game that owns the animal, every 10 s
        internal static void Tick(Character c, ZNetView nv)
        {
            ZDO z = nv.GetZDO();
            string k = KindOf(c);
            if (k == "Seal_Pup") { if (z.GetFloat(Breed.BornKey, 0f) > 0f && Grown(z) >= 1f) GrowSeal(c, nv); return; }
            float due = z.GetFloat(DueKey, 0f);
            if (due > 0f)
            {
                if (Breed.Now() >= due) { z.Set(DueKey, 0f); Birth(c, k); }
                return;
            }
            if (!Adult(c)) return;
            int around = Around(c, k);
            if (Pairing.Tick(c, nv, CheckEvery, o => Adult(o) && KindOf(o) == k, around >= MaxAround))
            {
                z.Set(DueKey, Breed.Now() + PregnantSeconds);
                Plugin.Debug("[herd] " + k + " pregnant (" + around + " around)");
            }
        }

        // its kind and the young around it
        private static int Around(Character c, string k)
        {
            int around = 0;
            foreach (Character o in Character.GetAllCharacters())
            {
                if (o == null || o.IsDead()) continue;
                string ok = KindOf(o);
                if ((ok == k || (k == "Seal" && ok == "Seal_Pup")) && Vector3.Distance(o.transform.position, c.transform.position) < CountRange) around++;
            }
            return around;
        }

        internal static bool Full(Character c) { return Around(c, KindOf(c)) >= MaxAround; }

        private static void Birth(Character mother, string kind)
        {
            GameObject prefab = ZNetScene.instance != null ? ZNetScene.instance.GetPrefab(kind == "Seal" ? "Seal_Pup" : "Deer") : null;
            if (prefab == null) { Plugin.Log.LogWarning("[herd] no baby prefab for " + kind); return; }
            Vector2 r = Random.insideUnitCircle.normalized * 1.2f;
            Vector3 at = mother.transform.position + new Vector3(r.x, 0.2f, r.y);
            ZNetView mv = Leash.View(mother);
            Vector3 home = mv != null && mv.IsValid() ? mv.GetZDO().GetVec3(Home.HomeKey, Vector3.zero) : Vector3.zero;
            Character baby = Spawn(prefab, at, Quaternion.Euler(0f, Random.Range(0f, 360f), 0f), home != Vector3.zero ? home : at, 1);
            if (baby == null) return;
            Leash.View(baby).GetZDO().Set(Breed.BornKey, Breed.Now());
            Breed.Effect("m_birthEffects", at);
            Plugin.Debug("[herd] a baby " + kind + " is born, scale " + baby.transform.localScale.x.ToString("0.00") + ", grown " + Mathf.RoundToInt(Grown(Leash.View(baby).GetZDO()) * 100f) + "%, look " + (baby.GetComponent<HerdLook>() != null ? "yes" : "NO"));
        }

        // the pup is grown: a tamed seal takes its place, with its home and level
        private static void GrowSeal(Character pup, ZNetView nv)
        {
            GameObject prefab = ZNetScene.instance != null ? ZNetScene.instance.GetPrefab("Seal") : null;
            if (prefab == null) return;
            ZDO z = nv.GetZDO();
            Vector3 home = z.GetVec3(Home.HomeKey, Vector3.zero);
            Character seal = Spawn(prefab, pup.transform.position, pup.transform.rotation, home != Vector3.zero ? home : pup.transform.position, pup.GetLevel());
            if (seal == null) return;
            nv.Destroy();
            Plugin.Debug("[herd] a seal pup grew up");
        }

        private static Character Spawn(GameObject prefab, Vector3 at, Quaternion rot, Vector3 home, int level)
        {
            GameObject go = Object.Instantiate(prefab, at, rot);
            Character c = go.GetComponent<Character>();
            ZNetView v = go.GetComponent<ZNetView>();
            if (c == null || v == null || !v.IsValid()) return null;
            v.GetZDO().Set(Halter.Key, 1);
            c.SetTamed(true);
            if (level > 1) c.SetLevel(level);
            Home.Set(c, home);
            return c;
        }

        // for testing: babies near you grow up now, and tamed seals and deer near you are fed and ready to breed
        [HarmonyPatch(typeof(Terminal), "InitTerminal"), HarmonyPostfix]
        private static void Command()
        {
            new Terminal.ConsoleCommand("bk_herd", "[grow|due] - seals and deer near you (Beastkeeper, for testing): grow = babies grow up in a few seconds, due = pregnant ones give birth now", new Terminal.ConsoleEvent(args =>
            {
                Player p = Player.m_localPlayer;
                if (p == null) return;
                string what = args.Length > 1 ? args[1].ToLowerInvariant() : "grow";
                int n = 0;
                foreach (Character c in Character.GetAllCharacters())
                {
                    if (KindOf(c) == null || Vector3.Distance(c.transform.position, p.transform.position) > 20f) continue;
                    ZNetView nv = Leash.View(c);
                    if (nv == null || !nv.IsValid()) continue;
                    if (!nv.IsOwner()) nv.ClaimOwnership();
                    ZDO z = nv.GetZDO();
                    if (what == "due" && z.GetFloat(DueKey, 0f) > 0f) { z.Set(DueKey, Breed.Now()); n++; }
                    else if (what == "grow" && z.GetFloat(Breed.BornKey, 0f) > 0f && Grown(z) < 1f) { z.Set(Breed.BornKey, Breed.Now() - GrowMinutes * 60f + 5f); n++; }
                }
                args.Context.AddString(n + (what == "due" ? " births in the next 10 s." : " babies grow up in the next 15 s."));
            }), true);
        }

        // the game's own growing up waits for our pups (ours keeps the home)
        [HarmonyPatch(typeof(Growup), "GrowUpdate"), HarmonyPrefix]
        private static bool OurPup(Growup __instance)
        {
            ZNetView nv = __instance.GetComponent<ZNetView>();
            return nv == null || !nv.IsValid() || nv.GetZDO().GetFloat(Breed.BornKey, 0f) <= 0f;
        }
    }

    // On every seal, seal pup and deer: the fawn's size while it grows, and (on the owner's game) the breeding check.
    internal class HerdLook : MonoBehaviour
    {
        private Character _c;
        private ZNetView _nv;
        private Vector3 _baseScale;
        private float _next, _nextBreed;

        private void Awake()
        {
            _c = GetComponent<Character>();
            _nv = GetComponent<ZNetView>();
            _baseScale = transform.localScale;
            _nextBreed = Time.time + Random.Range(2f, 10f);
        }

        private void Update()
        {
            if (Time.time < _next || _nv == null || !_nv.IsValid() || !Plugin.Enabled.Value) return;
            _next = Time.time + 1f;
            transform.localScale = _baseScale * Herd.Size(_c, _nv.GetZDO());
            if (_nv.IsOwner() && Time.time >= _nextBreed)
            {
                _nextBreed = Time.time + 10f;
                Herd.Tick(_c, _nv);
            }
        }
    }
}
