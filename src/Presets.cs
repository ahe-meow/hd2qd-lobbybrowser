using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Web.Script.Serialization;

namespace Hd2Qd.LobbyBrowser
{
    /// <summary>A set of filters worth keeping: the planets, fronts, difficulty, switches, the
    /// missions (by display name), the tags (by tag id) and the sort, as HD2LobbyBrowser's preset
    /// holds them (that program keeps one; this keeps several, each with the name the player gave it).</summary>
    internal sealed class Preset
    {
        internal string Name = "";
        internal List<int> Planets = new List<int>();
        internal List<string> Fronts = new List<string>();
        internal int Difficulty;
        internal List<int> Difficulties = new List<int>();
        internal List<int> Maps = new List<int>();
        internal List<int> MapExcludes = new List<int>();
        internal List<string> Vars = new List<string>();
        internal List<string> VarExcludes = new List<string>();
        internal List<string> Regions = new List<string>();
        internal List<string> Platforms = new List<string>();
        internal bool PublicOnly = true;
        internal bool HideNoSession = true;
        internal bool HideFull;
        internal bool SosOnly;
        internal List<string> MissionNames = new List<string>();
        internal List<string> TagIncludes = new List<string>();
        internal List<string> TagExcludes = new List<string>();
        // read from older files only; resolved to names/ids once and never written back
        internal List<string> LegacyMissions = new List<string>();
        internal List<int> LegacyFollowTags = new List<int>();
        internal List<int> LegacyFollowTagExcludes = new List<int>();
        /// <summary>V35: "" (off), "only" (crossplay-enabled hosts) or "exclude".</summary>
        internal string Cross = "";
        internal int Sort;
        internal bool SortDesc;
        /// <summary>V33: the random join's age range, in minutes.</summary>
        internal int RandMin = 1;
        internal int RandMax = 15;

        internal Dictionary<string, object> ToJson() => new Dictionary<string, object>
        {
            ["name"] = Name,
            ["planets"] = Planets.ConvertAll(p => (object)p),
            ["fronts"] = new List<object>(Fronts),
            ["difficulty"] = Difficulty,
            ["difficulties"] = Difficulties.ConvertAll(d => (object)d),
            ["maps"] = Maps.ConvertAll(m => (object)m),
            ["mapExcludes"] = MapExcludes.ConvertAll(m => (object)m),
            ["vars"] = new List<object>(Vars),
            ["varExcludes"] = new List<object>(VarExcludes),
            ["regions"] = new List<object>(Regions),
            ["platforms"] = new List<object>(Platforms),
            ["publicOnly"] = PublicOnly,
            ["hideNoSession"] = HideNoSession,
            ["hideFull"] = HideFull,
            ["sosOnly"] = SosOnly,
            ["missionNames"] = new List<object>(MissionNames),
            ["tagIncludes"] = new List<object>(TagIncludes),
            ["tagExcludes"] = new List<object>(TagExcludes),
            ["cross"] = Cross,
            ["sort"] = Sort,
            ["sortDesc"] = SortDesc,
            ["randMin"] = RandMin,
            ["randMax"] = RandMax,
        };

        internal static Preset FromJson(Dictionary<string, object> d)
        {
            var preset = new Preset();
            preset.Name = Text(d, "name");
            preset.Difficulty = Number(d, "difficulty");
            foreach (var key in new[] { "difficulties", "maps", "mapExcludes" })
                if (d.TryGetValue(key, out var values) && values is System.Collections.IList entries)
                {
                    var target = key == "maps" ? preset.Maps
                        : key == "mapExcludes" ? preset.MapExcludes
                        : preset.Difficulties;
                    foreach (var v in entries) if (v != null) target.Add(Convert.ToInt32(v));
                }
            foreach (var key in new[] { "vars", "varExcludes", "regions", "platforms", "missionNames", "tagIncludes", "tagExcludes" })
                if (d.TryGetValue(key, out var values) && values is System.Collections.IList entries)
                {
                    var target = key == "vars" ? preset.Vars
                        : key == "varExcludes" ? preset.VarExcludes
                        : key == "regions" ? preset.Regions
                        : key == "platforms" ? preset.Platforms
                        : key == "missionNames" ? preset.MissionNames
                        : key == "tagIncludes" ? preset.TagIncludes
                        : preset.TagExcludes;
                    foreach (var v in entries)
                        if (v is string s && s != "" && (key != "platforms" || s == "steam" || s == "psn" || s == "xbox" || s == "unknown"))
                            target.Add(s);
                }
            // older files: follow slots and mission hashes; resolved by Presets.Resolve
            foreach (var key in new[] { "followTags", "followTagExcludes" })
                if (d.TryGetValue(key, out var values) && values is System.Collections.IList entries)
                {
                    var target = key == "followTags" ? preset.LegacyFollowTags : preset.LegacyFollowTagExcludes;
                    foreach (var v in entries) if (v != null) target.Add(Convert.ToInt32(v));
                }
            if (d.TryGetValue("missions", out var missions) && missions is System.Collections.IList hashes)
                foreach (var m in hashes)
                    if (m is string s && s != "") preset.LegacyMissions.Add(s);
            preset.PublicOnly = Flag(d, "publicOnly", true);
            preset.HideNoSession = Flag(d, "hideNoSession", true);
            preset.HideFull = Flag(d, "hideFull", false);
            preset.SosOnly = Flag(d, "sosOnly", false);
            preset.Sort = Number(d, "sort");
            preset.SortDesc = Flag(d, "sortDesc", false);
            var cross = Text(d, "cross");
            preset.Cross = cross == "only" || cross == "exclude" ? cross : "";
            // an older file has no range: 1–15 minutes, the recommended one
            preset.RandMin = Number(d, "randMin", 1);
            preset.RandMax = Number(d, "randMax", 15);
            RandomJoin.Normalize(ref preset.RandMin, ref preset.RandMax);
            if (d.TryGetValue("planets", out var planets) && planets is System.Collections.IList picked)
                foreach (var p in picked)
                    if (p != null) preset.Planets.Add(Convert.ToInt32(p));
            if (d.TryGetValue("fronts", out var fronts) && fronts is System.Collections.IList list)
                foreach (var f in list)
                    if (f is string s && s != "") preset.Fronts.Add(s);
            return preset;
        }

        static string Text(Dictionary<string, object> d, string key) =>
            d.TryGetValue(key, out var v) && v != null ? Convert.ToString(v) : "";

        static int Number(Dictionary<string, object> d, string key) =>
            d.TryGetValue(key, out var v) && v != null ? Convert.ToInt32(v) : 0;

        static int Number(Dictionary<string, object> d, string key, int fallback) =>
            d.TryGetValue(key, out var v) && v != null ? Convert.ToInt32(v) : fallback;

        static bool Flag(Dictionary<string, object> d, string key, bool fallback) =>
            d.TryGetValue(key, out var v) && v is bool b ? b : fallback;
    }

    /// <summary>The presets on disk: the manager's settings folder keeps them in the plugin's own
    /// folder (a plugin's own files live there), a JSON array written whole, never a database.</summary>
    internal static class Presets
    {
        static readonly JavaScriptSerializer Json = new JavaScriptSerializer { MaxJsonLength = int.MaxValue };

        internal static string PathOf(string home) => Files.PathOf(home, "presets.json");

        /// <summary>Resolve an older preset's follow slots and mission hashes once: a slot maps
        /// through the legacy tag name to a library tag, a hash maps to its current-language name
        /// (or the name of a current room carrying it), and unmatched entries are dropped.</summary>
        internal static void Resolve(Preset preset, TagLibrary lib, string[] legacySlotNames, string lang, IEnumerable<Room> rooms)
        {
            if (preset == null) return;
            if (preset.TagIncludes.Count == 0 && preset.LegacyFollowTags.Count > 0)
                foreach (var slot in preset.LegacyFollowTags)
                {
                    var name = legacySlotNames != null && slot >= 0 && slot < legacySlotNames.Length ? legacySlotNames[slot] : null;
                    var tag = Tags.ByName(lib, name);
                    if (tag != null && !preset.TagIncludes.Contains(tag.Id)) preset.TagIncludes.Add(tag.Id);
                }
            if (preset.TagExcludes.Count == 0 && preset.LegacyFollowTagExcludes.Count > 0)
                foreach (var slot in preset.LegacyFollowTagExcludes)
                {
                    var name = legacySlotNames != null && slot >= 0 && slot < legacySlotNames.Length ? legacySlotNames[slot] : null;
                    var tag = Tags.ByName(lib, name);
                    if (tag != null && !preset.TagExcludes.Contains(tag.Id)) preset.TagExcludes.Add(tag.Id);
                }
            if (preset.MissionNames.Count == 0 && preset.LegacyMissions.Count > 0)
                foreach (var hash in preset.LegacyMissions)
                {
                    var name = Tables.Mission(hash, lang);
                    if (string.IsNullOrEmpty(name))
                    {
                        var room = rooms?.FirstOrDefault(r => r.MissionHash == hash && !string.IsNullOrEmpty(r.Mission));
                        name = room?.Mission;
                    }
                    if (!string.IsNullOrEmpty(name) && !preset.MissionNames.Contains(name)) preset.MissionNames.Add(name);
                }
            preset.LegacyFollowTags.Clear();
            preset.LegacyFollowTagExcludes.Clear();
            preset.LegacyMissions.Clear();
        }

        internal static void ResolveAll(List<Preset> presets, TagLibrary lib, string[] legacySlotNames, string lang, IEnumerable<Room> rooms)
        {
            var list = rooms != null ? rooms.ToList() : new List<Room>();
            foreach (var preset in presets) Resolve(preset, lib, legacySlotNames, lang, list);
        }

        internal static List<Preset> Load(string home)
        {
            var list = new List<Preset>();
            var path = PathOf(home);
            try
            {
                if (!File.Exists(path)) return list;
                var text = File.ReadAllText(path);
                foreach (var item in Json.Deserialize<List<object>>(text))
                    if (item is Dictionary<string, object> d) list.Add(Preset.FromJson(d));
            }
            catch
            {
                // a broken file is no presets, not a broken window
            }
            return list;
        }

        internal static string Save(string home, List<Preset> presets)
        {
            var path = PathOf(home);
            try
            {
                var items = new List<object>();
                foreach (var preset in presets) items.Add(preset.ToJson());
                Files.SaveText(path, Json.Serialize(items));
                return null;
            }
            catch (Exception e)
            {
                return e.Message;
            }
        }
    }
}
