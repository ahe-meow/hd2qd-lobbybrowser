using System;
using System.Collections.Generic;
using System.IO;
using System.Web.Script.Serialization;

namespace Hd2Qd.LobbyBrowser
{
    /// <summary>A set of filters worth keeping: the planets, fronts, difficulty, switches, the
    /// missions and the sort, as HD2LobbyBrowser's preset holds them (that program keeps one; this
    /// keeps several, each with the name the player gave it).</summary>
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
        internal bool PublicOnly = true;
        internal bool HideNoSession = true;
        internal bool HideFull;
        internal bool SosOnly;
        internal List<string> Missions = new List<string>();
        internal List<string> MissionExcludes = new List<string>();
        internal List<int> FollowTags = new List<int>();
        internal List<int> FollowTagExcludes = new List<int>();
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
            ["publicOnly"] = PublicOnly,
            ["hideNoSession"] = HideNoSession,
            ["hideFull"] = HideFull,
            ["sosOnly"] = SosOnly,
            ["missions"] = new List<object>(Missions),
            ["missionExcludes"] = new List<object>(MissionExcludes),
            ["followTags"] = FollowTags.ConvertAll(f => (object)f),
            ["followTagExcludes"] = FollowTagExcludes.ConvertAll(f => (object)f),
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
            foreach (var key in new[] { "difficulties", "maps", "mapExcludes", "followTags", "followTagExcludes" })
                if (d.TryGetValue(key, out var values) && values is System.Collections.IList entries)
                {
                    var target = key == "maps" ? preset.Maps
                        : key == "mapExcludes" ? preset.MapExcludes
                        : key == "followTags" ? preset.FollowTags
                        : key == "followTagExcludes" ? preset.FollowTagExcludes
                        : preset.Difficulties;
                    foreach (var v in entries) if (v != null) target.Add(Convert.ToInt32(v));
                }
            if (d.TryGetValue("vars", out var vars) && vars is System.Collections.IList varList)
                foreach (var v in varList) if (v != null) preset.Vars.Add(Convert.ToString(v));
            if (d.TryGetValue("varExcludes", out var varEx) && varEx is System.Collections.IList varExList)
                foreach (var v in varExList) if (v != null) preset.VarExcludes.Add(Convert.ToString(v));
            if (d.TryGetValue("regions", out var regions) && regions is System.Collections.IList regionList)
                foreach (var v in regionList) if (v != null) preset.Regions.Add(Convert.ToString(v));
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
            if (d.TryGetValue("missions", out var missions) && missions is System.Collections.IList hashes)
                foreach (var m in hashes)
                    if (m is string s) preset.Missions.Add(s);
            if (d.TryGetValue("missionExcludes", out var missionEx) && missionEx is System.Collections.IList missionExList)
                foreach (var m in missionExList)
                    if (m is string s) preset.MissionExcludes.Add(s);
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
