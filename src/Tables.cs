using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Web.Script.Serialization;

namespace Hd2Qd.LobbyBrowser
{
    /// <summary>The game's names, from the tables of HD2LobbyBrowser (github.com/QLongYan/
    /// HD2LobbyBrowser, MIT), embedded as Data\&lt;name&gt;.json: planets, their Chinese names and
    /// sectors, their front, and the mission hash names (Chinese and English).</summary>
    static class Tables
    {
        internal static readonly Dictionary<int, string> PlanetName = new Dictionary<int, string>();
        internal static readonly Dictionary<int, string> PlanetZh = new Dictionary<int, string>();
        internal static readonly Dictionary<int, string> PlanetSector = new Dictionary<int, string>();
        internal static readonly Dictionary<int, string> PlanetFront = new Dictionary<int, string>();
        internal static readonly Dictionary<string, string> SectorZh = new Dictionary<string, string>();
        internal static readonly Dictionary<string, string> MissionZh = new Dictionary<string, string>();
        internal static readonly Dictionary<string, string> MissionEn = new Dictionary<string, string>();

        // V32: a mission hash the game reissued with another scene/objective combination is named
        // by the primary objective it kept, so a new batch reads as a mission, not "unknown"
        static readonly Dictionary<string, string[]> ObjNames = new Dictionary<string, string[]>();

        // HD2LobbyBrowser V27/V28: the mission's map type comes from its hash; a variant is a
        // planet-level war effect, resolved from the war-state API and named by variant_types.json
        static readonly Dictionary<int, string[]> EnvLabels = new Dictionary<int, string[]>();
        static readonly Dictionary<string, int> EnvExact = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
        static readonly Dictionary<string, List<int>> EnvOptions = new Dictionary<string, List<int>>(StringComparer.OrdinalIgnoreCase);
        static readonly Dictionary<string, string[]> VarLabels = new Dictionary<string, string[]>();
        static readonly Dictionary<string, string> EffectVariant = new Dictionary<string, string>();

        /// <summary>MissionNames merges what the player saved while the scan thread reads these:
        /// one lock for every mission-name dictionary.</summary>
        internal static readonly object NamesLock = new object();

        static Tables()
        {
            LoadAll(Read);
        }

        /// <summary>V33: one bad table costs its own table, not all of them; a row inside a group
        /// can still abort that group. The reader is a seam: the tests feed a broken
        /// Data.planets.json and the real text for every other name.</summary>
        internal static void LoadAll(Func<string, string> read)
        {
            Guard(() =>
            {
                PlanetName.Clear();
                PlanetSector.Clear();
                foreach (var p in List(read, "Data.planets.json"))
                {
                    var o = p as Dictionary<string, object>;
                    if (o == null) continue;
                    var i = Convert.ToInt32(o["i"], CultureInfo.InvariantCulture);
                    PlanetName[i] = o.TryGetValue("n", out var n) ? n as string : null;
                    PlanetSector[i] = o.TryGetValue("s", out var s) ? s as string : null;
                }
            });
            Guard(() =>
            {
                PlanetZh.Clear();
                foreach (var kv in Object(read, "Data.planets_zh.json"))
                    PlanetZh[Convert.ToInt32(kv.Key, CultureInfo.InvariantCulture)] = kv.Value as string;
            });
            Guard(() =>
            {
                PlanetFront.Clear();
                foreach (var kv in Object(read, "Data.factions.json"))
                {
                    var o = kv.Value as Dictionary<string, object>;
                    var f = o != null && o.TryGetValue("f", out var v) ? v as string : null;
                    if (!string.IsNullOrEmpty(f)) PlanetFront[Convert.ToInt32(kv.Key, CultureInfo.InvariantCulture)] = f;
                }
            });
            Guard(() =>
            {
                SectorZh.Clear();
                foreach (var kv in Object(read, "Data.sectors_zh.json")) SectorZh[kv.Key] = kv.Value as string;
            });
            Guard(() =>
            {
                MissionZh.Clear();
                foreach (var kv in Object(read, "Data.mission_names.json")) MissionZh[kv.Key] = kv.Value as string;
            });
            Guard(() =>
            {
                MissionEn.Clear();
                foreach (var kv in Object(read, "Data.mission_names_en.json")) MissionEn[kv.Key] = kv.Value as string;
            });
            Guard(() =>
            {
                ObjNames.Clear();
                foreach (var kv in Object(read, "Data.obj_names.json"))
                {
                    var pair = kv.Value as System.Collections.IList;
                    if (pair != null && pair.Count >= 2) ObjNames[kv.Key] = new[] { pair[0] as string, pair[1] as string };
                }
            });
            Guard(() =>
            {
                EnvLabels.Clear();
                EnvExact.Clear();
                EnvOptions.Clear();
                var env = Object(read, "Data.env_types.json");
                if (env.TryGetValue("labels", out var labels) && labels is Dictionary<string, object> el)
                    foreach (var kv in el)
                    {
                        var pair = kv.Value as System.Collections.IList;
                        if (pair != null && pair.Count >= 2)
                            EnvLabels[Convert.ToInt32(kv.Key, CultureInfo.InvariantCulture)] = new[] { pair[0] as string, pair[1] as string };
                    }
                if (env.TryGetValue("exact", out var exact) && exact is Dictionary<string, object> ex)
                    foreach (var kv in ex) EnvExact[kv.Key] = Convert.ToInt32(kv.Value, CultureInfo.InvariantCulture);
                if (env.TryGetValue("options", out var options) && options is Dictionary<string, object> op)
                    foreach (var kv in op)
                    {
                        var list = new List<int>();
                        if (kv.Value is System.Collections.IList values)
                            foreach (var v in values) list.Add(Convert.ToInt32(v, CultureInfo.InvariantCulture));
                        EnvOptions[kv.Key] = list;
                    }
            });
            Guard(() =>
            {
                VarLabels.Clear();
                EffectVariant.Clear();
                var variant = Object(read, "Data.variant_types.json");
                if (variant.TryGetValue("types", out var types) && types is Dictionary<string, object> vt)
                    foreach (var kv in vt)
                    {
                        var pair = kv.Value as System.Collections.IList;
                        if (pair != null && pair.Count >= 2)
                            VarLabels[kv.Key] = new[] { pair[0] as string, pair[1] as string };
                    }
                if (variant.TryGetValue("effects", out var effects) && effects is Dictionary<string, object> ef)
                    foreach (var kv in ef) EffectVariant[kv.Key] = kv.Value as string;
            });
            PlanetFront[0] = null;                      // Super Earth: no front
        }

        static void Guard(Action table)
        {
            try { table(); }
            catch
            {
                // a missing or broken table only costs names, never the scan
            }
        }

        static string Read(string name)
        {
            var asm = typeof(Tables).Assembly;
            using (var r = new StreamReader(asm.GetManifestResourceStream(name)))
                return r.ReadToEnd();
        }

        static List<object> List(Func<string, string> read, string name) =>
            new JavaScriptSerializer { MaxJsonLength = int.MaxValue }.Deserialize<List<object>>(read(name));

        static Dictionary<string, object> Object(Func<string, string> read, string name) =>
            new JavaScriptSerializer { MaxJsonLength = int.MaxValue }.Deserialize<Dictionary<string, object>>(read(name));

        internal static string Planet(int index, string lang)
        {
            if (Words.IsChinese(lang) && PlanetZh.TryGetValue(index, out var zh)) return zh;
            return PlanetName.TryGetValue(index, out var en) ? en : "";
        }

        internal static string Sector(int index, string lang)
        {
            if (!PlanetSector.TryGetValue(index, out var s)) return "";
            return Words.IsChinese(lang) && SectorZh.TryGetValue(s, out var zh) ? zh : s;
        }

        internal static string Mission(string hash, string lang)
        {
            if (string.IsNullOrEmpty(hash)) return "";
            var chinese = Words.IsChinese(lang);
            lock (NamesLock)
            {
                var table = chinese ? MissionZh : MissionEn;
                if (table.TryGetValue(hash, out var name)) return name;
                // a name the player saved in one language is the only name there is: show it in both
                var other = chinese ? MissionEn : MissionZh;
                return other.TryGetValue(hash, out name) ? name : "";
            }
        }

        /// <summary>V32: the tables' own name for the hash, else the one its primary objective
        /// names (derived, so the row can say where the name came from).</summary>
        internal static string MissionFor(string hash, string objective, string lang, out bool derived)
        {
            derived = false;
            var name = Mission(hash, lang);
            if (!string.IsNullOrEmpty(name)) return name;
            if (string.IsNullOrEmpty(objective)) return "";
            lock (NamesLock)
            {
                if (!ObjNames.TryGetValue(objective, out var pair)) return "";
                derived = true;
                return Words.IsChinese(lang) ? pair[0] : pair[1];
            }
        }

        /// <summary>Map types a mission hash can be: one when the table knows it exactly, else
        /// every possibility. Filtering is "contains any selected", so a room with A/B is kept
        /// when either is ticked.</summary>
        internal static List<int> MapTypes(string hash)
        {
            var types = new List<int>();
            if (string.IsNullOrEmpty(hash)) return types;
            if (EnvExact.TryGetValue(hash, out var one)) { types.Add(one); return types; }
            if (EnvOptions.TryGetValue(hash, out var many))
                foreach (var k in many) if (k > 0 && !types.Contains(k)) types.Add(k);
            return types;
        }

        internal static string MapTypeName(int key, string lang)
        {
            if (!EnvLabels.TryGetValue(key, out var pair)) return key.ToString(CultureInfo.InvariantCulture);
            return Words.IsChinese(lang) ? pair[0] : pair[1];
        }

        internal static IEnumerable<string> VariantKeys() => VarLabels.Keys;

        internal static string VariantKey(string effectId) =>
            effectId != null && EffectVariant.TryGetValue(effectId, out var key) ? key : null;

        internal static string VariantName(string key, string lang)
        {
            if (key == null) return "";
            if (VarLabels.TryGetValue(key, out var pair)) return Words.IsChinese(lang) ? pair[0] : pair[1];
            return key;
        }

        internal static string FrontName(string front, string lang)
        {
            switch (front)
            {
                case "Terminids": return Words.Get(lang, "front_term");
                case "Automatons": return Words.Get(lang, "front_auto");
                case "Illuminate": return Words.Get(lang, "front_illu");
                default: return "";
            }
        }

        /// <summary>The front alone, for the table's narrow column: the chips may say "East ·
        /// Terminids", a row has only room for "Terminids".</summary>
        internal static string FrontShort(string front, string lang)
        {
            switch (front)
            {
                case "Terminids": return Words.Get(lang, "front_term_short");
                case "Automatons": return Words.Get(lang, "front_auto_short");
                case "Illuminate": return Words.Get(lang, "front_illu_short");
                default: return "";
            }
        }

        internal static string RegionName(string region, string lang)
        {
            switch ((region ?? "").Trim().ToLowerInvariant())
            {
                case "as": return Words.Get(lang, "r_as");
                case "na": return Words.Get(lang, "r_na");
                case "eu": return Words.Get(lang, "r_eu");
                case "oc": return Words.Get(lang, "r_oc");
                case "sa": return Words.Get(lang, "r_sa");
                case "me": return Words.Get(lang, "r_me");
                case "af": return Words.Get(lang, "r_af");
                default: return region ?? "";
            }
        }

        /// <summary>Every planet the game has, for the planet picker: named as the manager's
        /// language names it, with its sector and front, biggest names last within a sector.</summary>
        internal static List<PlanetRow> Planets(string lang)
        {
            var rows = new List<PlanetRow>();
            foreach (var pair in PlanetName)
            {
                var name = Planet(pair.Key, lang);
                if (pair.Key <= 0 || string.IsNullOrEmpty(name)) continue;
                rows.Add(new PlanetRow
                {
                    Index = pair.Key,
                    Name = name,
                    Sector = Sector(pair.Key, lang),
                    Front = PlanetFront.TryGetValue(pair.Key, out var front) ? front : null,
                });
            }
            var order = new Dictionary<string, int> { ["Terminids"] = 0, ["Automatons"] = 1, ["Illuminate"] = 2 };
            rows.Sort((a, b) =>
            {
                var front = (a.Front == null ? 9 : order.TryGetValue(a.Front, out var x) ? x : 8)
                    .CompareTo(b.Front == null ? 9 : order.TryGetValue(b.Front, out var y) ? y : 8);
                if (front != 0) return front;
                var sector = string.Compare(a.Sector, b.Sector, StringComparison.CurrentCulture);
                return sector != 0 ? sector : string.Compare(a.Name, b.Name, StringComparison.CurrentCulture);
            });
            return rows;
        }
    }

    internal sealed class PlanetRow
    {
        internal int Index;
        internal string Name;
        internal string Sector;
        internal string Front;
    }

    /// <summary>A lobby's mission packet (lobby key 10), as HD2LobbyBrowser reads it: the front's
    /// number, the difficulty, the mission hash, and the primary objective, at fixed places in
    /// the hexadecimal text.</summary>
    static class Packet
    {
        internal static void Parse(string packet, out int front, out int difficulty, out string hash, out string objective)
        {
            front = 0;
            difficulty = 0;
            hash = "";
            objective = "";
            if (string.IsNullOrEmpty(packet) || packet.Length < 64 ||
                !packet.StartsWith("f3", StringComparison.Ordinal)) return;
            int f, d;
            if (!int.TryParse(packet.Substring(20, 2), NumberStyles.HexNumber, CultureInfo.InvariantCulture, out f)) return;
            if (!int.TryParse(packet.Substring(22, 2), NumberStyles.HexNumber, CultureInfo.InvariantCulture, out d)) return;
            if (f < 2 || f > 4) f = 0;
            if (d < 1 || d > 10) d = 0;
            var h = packet.Substring(52, 8).ToLowerInvariant();
            foreach (var c in h)
                if (!((c >= '0' && c <= '9') || (c >= 'a' && c <= 'f'))) return;
            front = f;
            difficulty = d;
            hash = h;
            objective = Objective(packet);
        }

        /// <summary>Upstream primary_objective(): byte 62 counts the targets, each 8 hex digits
        /// from byte 64. The first is the mission's main objective, the same across rooms.</summary>
        static string Objective(string packet)
        {
            if (packet.Length < 72) return "";
            int count;
            if (!int.TryParse(packet.Substring(62, 2), NumberStyles.HexNumber, CultureInfo.InvariantCulture, out count)) return "";
            if (count < 1 || count > 24 || packet.Length < 64 + count * 8) return "";
            var objective = packet.Substring(64, 8).ToLowerInvariant();
            foreach (var c in objective)
                if (!((c >= '0' && c <= '9') || (c >= 'a' && c <= 'f'))) return "";
            return objective;
        }

        internal static string Front(int number) =>
            number == 2 ? "Terminids" : number == 3 ? "Automatons" : number == 4 ? "Illuminate" : null;
    }
}
