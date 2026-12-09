using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Web.Script.Serialization;

namespace Hd2Qd.LobbyBrowser
{
    /// <summary>The mission names the player typed in for hashes no table knows, kept in
    /// &lt;home&gt;/lobbybrowser/mission_names_custom.json the way upstream keeps them:
    /// {"zh":{"&lt;hash&gt;":"&lt;name&gt;"},"en":{...}}, merged into the tables on load.</summary>
    internal static class MissionNames
    {
        const string FileName = "mission_names_custom.json";
        static readonly JavaScriptSerializer Json = new JavaScriptSerializer { MaxJsonLength = int.MaxValue };

        internal static string PathOf(string home)
        {
            var folder = string.IsNullOrEmpty(home)
                ? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "HD2QD.LobbyBrowser")
                : Path.Combine(home, "lobbybrowser");
            return Path.Combine(folder, FileName);
        }

        /// <summary>Merge both languages into the tables; a missing or broken file is no names,
        /// not a broken window. Returns how many names were merged.</summary>
        internal static int Load(string home)
        {
            var table = Read(home);
            var merged = 0;
            foreach (var pair in table)
            {
                var target = pair.Key == "zh" ? Tables.MissionZh : pair.Key == "en" ? Tables.MissionEn : null;
                if (target == null) continue;
                foreach (var name in pair.Value)
                {
                    if (!IsHash(name.Key) || string.IsNullOrEmpty(name.Value)) continue;
                    target[name.Key] = name.Value;
                    merged++;
                }
            }
            return merged;
        }

        /// <summary>The player's name for a mission hash, in the language in hand. Returns null
        /// when it is saved, the reason otherwise.</summary>
        internal static string Save(string home, string hash, string lang, string name)
        {
            if (!IsHash(hash)) return "hash is not 8 hexadecimal digits: " + (hash ?? "");
            var chinese = Words.IsChinese(lang);
            var typed = name != null ? name.Trim() : "";
            if (typed == "") return "the name is empty";
            var cap = chinese ? 40 : 60;
            if (typed.Length > cap) return "the name is longer than " + cap.ToString(CultureInfo.InvariantCulture) + " characters";
            var path = PathOf(home);
            var table = Read(home);
            if (!table.ContainsKey(chinese ? "zh" : "en")) table[chinese ? "zh" : "en"] = new Dictionary<string, string>();
            table[chinese ? "zh" : "en"][hash] = typed;
            try
            {
                Directory.CreateDirectory(Path.GetDirectoryName(path));
                var temporary = path + ".tmp";
                File.WriteAllText(temporary, Json.Serialize(table.ToDictionary(kv => kv.Key, kv => (object)kv.Value)));
                if (File.Exists(path)) File.Delete(path);
                File.Move(temporary, path);
            }
            catch (Exception e)
            {
                return e.Message;
            }
            var target = chinese ? Tables.MissionZh : Tables.MissionEn;
            target[hash] = typed;
            return null;
        }

        /// <summary>Both language tables as the file holds them; an unknown or broken file is
        /// empty tables.</summary>
        static Dictionary<string, Dictionary<string, string>> Read(string home)
        {
            var table = new Dictionary<string, Dictionary<string, string>>();
            try
            {
                var path = PathOf(home);
                if (!File.Exists(path)) return table;
                var parsed = Json.Deserialize<Dictionary<string, object>>(File.ReadAllText(path));
                if (parsed == null) return table;
                foreach (var pair in parsed)
                    if (pair.Value is Dictionary<string, object> names)
                        table[pair.Key] = names.ToDictionary(kv => kv.Key, kv => kv.Value != null ? Convert.ToString(kv.Value, CultureInfo.InvariantCulture) : "");
            }
            catch
            {
                // a broken file is no names, not a broken window
            }
            return table;
        }

        static bool IsHash(string hash) =>
            hash != null && hash.Length == 8 && hash.All(c => (c >= '0' && c <= '9') || (c >= 'a' && c <= 'f'));
    }
}
