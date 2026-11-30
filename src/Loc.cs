using System.Collections.Generic;
using System.IO;
using System.Text;
using HarmonyLib;

namespace Beastkeeper
{
    // Translation keys for the mod's item, piece and status names and descriptions (GitHub issue #2, 2026-11-29: a German
    // player's translation mod matched our English sentences, which change between versions, so the descriptions stayed in
    // English). Each text now has a fixed key, "$beastkeeper_...", with the English text as its default, added to the
    // game's own word list. So:
    //   - any localization mod that works with the game's keys can translate them;
    //   - or a plain file BepInEx/config/Beastkeeper_translations/<Language>.json ({"key": "text", ...}, Language as the
    //     game names it: German, French, Portuguese_Brazilian ...) replaces the English for that language;
    //   - English.json in that folder is rewritten at every start with every key and its English text, to copy from.
    //   - the mod ships German in plugins/Beastkeeper/translations/ (used by itself when the game is in German, or by
    //     config 1 - General / Language); a file in the config folder wins over the shipped one.
    // Missing keys stay English.
    [HarmonyPatch]
    internal static class Loc
    {
        private static readonly Dictionary<string, string> English = new Dictionary<string, string>();
        private static Dictionary<string, string> _file;
        private static string _fileLang;
        private static bool _templateDue = true;
        private static readonly System.Reflection.MethodInfo AddWord = AccessTools.Method(typeof(Localization), "AddWord");   // private in the game

        internal static string Folder { get { return Path.Combine(BepInEx.Paths.ConfigPath, "Beastkeeper_translations"); } }

        // the key to put in m_name / m_description; the English text is its default
        internal static string Key(string key, string english)
        {
            key = "beastkeeper_" + key;
            English[key] = english;
            Add(key);
            _templateDue = true;
            return "$" + key;
        }

        private static void Add(string key) { Add(key, Localization.instance); }

        // loc is passed in from the game's own SetupLanguage: asking Localization.instance from inside it while the game is
        // still making its first one makes another, which sets up its language again, forever (BepInEx load hung 2026-11-29)
        private static void Add(string key, Localization loc)
        {
            if (loc == null) return;
            string lang = Lang(loc);
            if (_fileLang != lang) { _fileLang = lang; _file = Read(lang); }
            string text;
            if (_file == null || !_file.TryGetValue(key, out text) || string.IsNullOrEmpty(text)) text = English[key];
            if (AddWord != null) AddWord.Invoke(loc, new object[] { key, text });
        }

        private static string Lang(Localization loc)
        {
            string pick = Plugin.Language != null ? Plugin.Language.Value : "Auto";
            if (!string.IsNullOrEmpty(pick) && pick != "Auto") return pick;
            return loc != null ? loc.GetSelectedLanguage() : "English";
        }

        // the config Language changed: put the words in again
        internal static void Refresh() { Again(Localization.instance); }

        // the game rebuilds its word list when the language is set: put ours back
        [HarmonyPatch(typeof(Localization), "SetupLanguage"), HarmonyPostfix]
        private static void Again(Localization __instance)
        {
            if (__instance == null) return;
            _fileLang = null;
            foreach (string k in new List<string>(English.Keys)) Add(k, __instance);
            ClearCache(__instance);
            WriteTemplate();
        }

        // the game keeps the last 100 translated texts; after a change they would still show the old language
        private static readonly System.Reflection.FieldInfo CacheField = AccessTools.Field(typeof(Localization), "m_cache");

        private static void ClearCache(Localization loc)
        {
            if (loc == null || CacheField == null) return;
            try { CacheField.SetValue(loc, System.Activator.CreateInstance(CacheField.FieldType, 100)); }
            catch (System.Exception e) { Plugin.Log.LogWarning("[loc] could not clear the game's text cache: " + e.Message); }
        }

        internal static void WriteTemplate()
        {
            if (!_templateDue || English.Count == 0) return;
            _templateDue = false;
            try
            {
                Directory.CreateDirectory(Folder);
                StringBuilder sb = new StringBuilder("{\n");
                List<string> keys = new List<string>(English.Keys);
                keys.Sort(System.StringComparer.Ordinal);
                for (int i = 0; i < keys.Count; i++)
                    sb.Append("  \"").Append(Esc(keys[i])).Append("\": \"").Append(Esc(English[keys[i]])).Append(i < keys.Count - 1 ? "\",\n" : "\"\n");
                sb.Append("}\n");
                File.WriteAllText(Path.Combine(Folder, "English.json"), sb.ToString(), new UTF8Encoding(false));
            }
            catch (System.Exception e) { Plugin.Log.LogWarning("[loc] could not write English.json: " + e.Message); }
        }

        private static Dictionary<string, string> Read(string lang)
        {
            if (string.IsNullOrEmpty(lang) || lang == "English") return null;
            string path = Path.Combine(Folder, lang + ".json");
            if (!File.Exists(path)) path = Path.Combine(Path.Combine(Path.GetDirectoryName(typeof(Loc).Assembly.Location), "translations"), lang + ".json");
            if (!File.Exists(path)) return null;
            try
            {
                Dictionary<string, string> d = Parse(File.ReadAllText(path, Encoding.UTF8));
                Plugin.Log.LogInfo("[loc] " + d.Count + " Beastkeeper texts from " + path);
                return d;
            }
            catch (System.Exception e) { Plugin.Log.LogWarning("[loc] could not read " + path + ": " + e.Message); return null; }
        }

        // a flat JSON object of strings: {"key": "text", ...}
        private static Dictionary<string, string> Parse(string s)
        {
            Dictionary<string, string> d = new Dictionary<string, string>();
            int i = 0;
            while (true)
            {
                string k = Str(s, ref i);
                if (k == null) break;
                while (i < s.Length && s[i] != ':') i++;
                i++;
                string v = Str(s, ref i);
                if (v == null) break;
                d[k] = v;
            }
            return d;
        }

        private static string Str(string s, ref int i)
        {
            while (i < s.Length && s[i] != '"') i++;
            if (i >= s.Length) return null;
            i++;
            StringBuilder sb = new StringBuilder();
            while (i < s.Length && s[i] != '"')
            {
                char c = s[i++];
                if (c == '\\' && i < s.Length)
                {
                    char e = s[i++];
                    if (e == 'n') sb.Append('\n');
                    else if (e == 't') sb.Append('\t');
                    else if (e == 'u' && i + 4 <= s.Length) { sb.Append((char)System.Convert.ToInt32(s.Substring(i, 4), 16)); i += 4; }
                    else sb.Append(e);
                }
                else sb.Append(c);
            }
            i++;
            return sb.ToString();
        }

        private static string Esc(string s)
        {
            return s.Replace("\\", "\\\\").Replace("\"", "\\\"").Replace("\n", "\\n").Replace("\t", "\\t");
        }

        // a key's text in the current language (for our own messages that name an item)
        internal static string Text(string token)
        {
            return Localization.instance != null ? Localization.instance.Localize(token) : token;
        }
    }
}
