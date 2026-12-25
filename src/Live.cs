using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Net;
using System.Threading;
using System.Web.Script.Serialization;

namespace Hd2Qd.LobbyBrowser
{
    /// <summary>The game's own planet table (api.helldivers2.dev): which planets are active, with
    /// how many players, so a scan can ask Steam about those rather than everything.
    ///
    /// The API allows <b>5 requests per 10 seconds</b> and hands back the counters that say so
    /// (X-RateLimit-Limit, X-RateLimit-Remaining), plus Retry-After on a 429. This keeps to it:
    /// one request per five minutes at most, whatever the player does with Refresh; the table and
    /// a cooldown are kept in a file in the settings folder, so restarts do not ask again either, and a
    /// 429 is obeyed to the second and reported instead of being retried.
    ///
    /// It runs in the manager, before the scan process starts: the scan itself now asks the API for
    /// nothing at all, and the seconds the game shows as running do not include the table.</summary>
    internal static class Live
    {
        const string Url = "https://api.helldivers2.dev/api/v1/planets";
        const string Official = "https://api.live.prod.thehelldiversgame.com/api/WarSeason/{0}/status";
        const string Client = "HD2QD.LobbyBrowser";
        const string Contact = "https://github.com/ahe-meow/hd2qd-lobbybrowser";
        const int FreshSeconds = 300;        // far under 5/10 s: the table changes over minutes
        const int FailedSeconds = 60;        // one failure is not an invitation to retry now
        const int WindowSeconds = 10;        // the API's window, said by its own headers
        const int ZeroRetrySeconds = 30;     // V30: an all-zero table is not "no planets"
        const int LocationDays = 7;          // a moved PC or new network is noticed within a week
        const int LocationFailedSeconds = 300; // a blocked lookup is not retried on every scan

        static readonly object Gate = new object();       // in-memory state only: never a request
        static readonly object FetchGate = new object();  // one request at a time
        static readonly JavaScriptSerializer Json = new JavaScriptSerializer { MaxJsonLength = int.MaxValue };
        static Dictionary<int, int> _counts = new Dictionary<int, int>();
        static Dictionary<int, string> _fronts = new Dictionary<int, string>();
        static double[] _here;                       // this PC's latitude/longitude, for per-room estimates
        static DateTime _missUntil = DateTime.MinValue; // failed location lookup: retry after this
        static DateTime _at = DateTime.MinValue;
        static DateTime _until = DateTime.MinValue;
        static bool _loaded;

        static Timer _warm;                  // upstream keeps a live table too; refresh it in the background

        /// <summary>Upstream's STATS.warm(): read the table at startup, then on the same cadence
        /// the scan uses, so the planet menu always shows recent player counts without a scan
        /// having run. Fetch failures keep their cooldown, so this never hammers the API.</summary>
        internal static void Warm(string home)
        {
            lock (Gate)
                if (_warm == null) _warm = new Timer(_ => Tick(home), null, 0, FreshSeconds * 1000);
        }

        static void Tick(string home)
        {
            lock (Gate)
            {
                Load(home);
                if (!Due(DateTime.UtcNow)) return;
            }
            Refresh(home, "en", out _);
        }

        /// <summary>True when a request is owed: no table yet, one older than five minutes, an
        /// empty or all-zero one past its retry, and never inside a cooldown. Called under Gate.</summary>
        static bool Due(DateTime now)
        {
            if (now < _until) return false;
            if (!_loaded) return true;
            var age = (now - _at).TotalSeconds;
            if (age >= FreshSeconds) return true;
            return (_counts.Count == 0 || _counts.Values.All(v => v <= 0)) && age >= ZeroRetrySeconds;
        }

        /// <summary>The request itself: serialized by FetchGate, made under neither lock — the
        /// table is built in locals, committed under Gate, and saved outside it. Callers run on a
        /// background task or the scan task, never on the window's thread.</summary>
        static void Refresh(string home, string lang, out string note)
        {
            note = null;
            lock (FetchGate)
            {
                bool have;
                lock (Gate)
                {
                    Load(home);
                    var now = DateTime.UtcNow;
                    if (!Due(now))
                    {
                        // a cooldown says so; a fresh table says nothing
                        if (now < _until)
                            note = Words.F(lang, _counts.Count > 0 ? "api_cooling" : "api_cooling_empty",
                                _until.ToLocalTime().ToString("HH:mm:ss", CultureInfo.CurrentCulture));
                        return;
                    }
                    have = _counts.Count > 0;
                }
                var read = Fetch(home, lang, have, out note);      // network and parsing, outside both locks
                Dictionary<int, int> counts;
                Dictionary<int, string> fronts;
                DateTime at, until;
                lock (Gate)
                {
                    if (read.Ok)
                    {
                        _counts = read.Counts;
                        _fronts = read.Fronts;
                        _at = DateTime.UtcNow;
                        _loaded = true;
                    }
                    _until = read.Until;
                    counts = _counts;
                    fronts = _fronts;
                    at = _at;
                    until = _until;
                }
                Save(home, counts, fronts, at, until);
            }
        }

        /// <summary>A copy of the cached player counts, for the planet menu. Never fetches: the
        /// background warm timer owns the network, the menu only paints what is known.</summary>
        internal static Dictionary<int, int> Counts()
        {
            lock (Gate) return new Dictionary<int, int>(_counts);
        }

        /// <summary>The planets of these fronts with the most players, and a word for the status
        /// bar when the table could not be had (null when it could): the pick falls back to the
        /// last table read, or to nothing — one worldwide request — if there is none.</summary>
        internal static List<int> Pick(List<string> fronts, string home, string lang, int total, out string note)
        {
            Refresh(home, lang, out note);
            lock (Gate) return Choose(fronts, total);
        }

        /// <summary>Where this PC is, as [latitude, longitude]. One lookup per week, cached beside
        /// the other tables; null when neither service answered. Used only to turn the host
        /// coordinates the lobby publishes into per-room latency estimates — no host IP exists in
        /// lobby data, so this is an estimate, never a measured round trip to the host.</summary>
        internal static double[] Where(string home)
        {
            lock (Gate)
            {
                if (_here != null) return _here;
                if (DateTime.UtcNow < _missUntil) return null;
            }
            lock (FetchGate)
            {
                lock (Gate)
                {
                    if (_here != null) return _here;
                    if (DateTime.UtcNow < _missUntil) return null;
                }
                var here = Locate(home);          // two lookups at most, outside both locks
                lock (Gate)
                {
                    if (here == null)
                    {
                        _missUntil = DateTime.UtcNow.AddSeconds(LocationFailedSeconds);
                        return null;
                    }
                    return _here = here;
                }
            }
        }

        static double[] Locate(string home)
        {
            var path = Path.Combine(Files.Folder(home), "location.json");
            var saved = SavedLocation(path, DateTime.UtcNow);
            if (saved != null) return saved;
            foreach (var url in new[] { "https://ipinfo.io/json", "https://ipwho.is/" })
                try
                {
                    var request = (HttpWebRequest)WebRequest.Create(url);
                    request.Timeout = 5000;
                    request.ReadWriteTimeout = 5000;
                    request.UserAgent = Client;
                    using (var response = (HttpWebResponse)request.GetResponse())
                    using (var reader = new StreamReader(response.GetResponseStream()))
                    {
                        var data = Json.Deserialize<Dictionary<string, object>>(reader.ReadToEnd());
                        double lat, lon;
                        if (data == null) continue;
                        if (data.TryGetValue("loc", out var loc))
                        {
                            var parts = Convert.ToString(loc).Split(',');
                            if (parts.Length != 2 || !double.TryParse(parts[0], NumberStyles.Float,
                                    CultureInfo.InvariantCulture, out lat) || !double.TryParse(parts[1],
                                    NumberStyles.Float, CultureInfo.InvariantCulture, out lon)) continue;
                        }
                        else if (data.TryGetValue("latitude", out var a) && data.TryGetValue("longitude", out var b))
                        {
                            lat = Convert.ToDouble(a, CultureInfo.InvariantCulture);
                            lon = Convert.ToDouble(b, CultureInfo.InvariantCulture);
                        }
                        else continue;
                        if (Math.Abs(lat) > 90 || Math.Abs(lon) > 180) continue;
                        try
                        {
                            Directory.CreateDirectory(Path.GetDirectoryName(path));
                            File.WriteAllText(path, Json.Serialize(new Dictionary<string, object>
                            {
                                ["lat"] = lat, ["lon"] = lon, ["at"] = DateTime.UtcNow.Ticks,
                            }));
                        }
                        catch { }
                        return new[] { lat, lon };
                    }
                }
                catch { }
            return null;
        }

        /// <summary>The saved coordinates when the file is valid and its timestamp is under a
        /// week old; null otherwise, so the caller looks them up again.</summary>
        static double[] SavedLocation(string path, DateTime now)
        {
            try
            {
                if (!File.Exists(path)) return null;
                var saved = Json.Deserialize<Dictionary<string, object>>(File.ReadAllText(path));
                if (saved == null || !saved.TryGetValue("lat", out var a) || !saved.TryGetValue("lon", out var b)
                    || !saved.TryGetValue("at", out var at)) return null;
                var ticks = Convert.ToInt64(at, CultureInfo.InvariantCulture);
                if (now - new DateTime(ticks, DateTimeKind.Utc) >= TimeSpan.FromDays(LocationDays)) return null;
                var lat = Convert.ToDouble(a, CultureInfo.InvariantCulture);
                var lon = Convert.ToDouble(b, CultureInfo.InvariantCulture);
                return Math.Abs(lat) <= 90 && Math.Abs(lon) <= 180 ? new[] { lat, lon } : null;
            }
            catch
            {
                return null;
            }
        }

        static List<int> Choose(List<string> fronts, int total)
        {
            var priority = new[] { "Terminids", "Automatons", "Illuminate" };
            var lines = (fronts != null && fronts.Count > 0 ? fronts : new List<string>(priority))
                .OrderBy(f => { var i = Array.IndexOf(priority, f); return i < 0 ? priority.Length : i; })
                .ToList();
            var share = total / Math.Max(1, lines.Count);
            var remainder = total % Math.Max(1, lines.Count);
            var picks = new List<int>();
            for (var i = 0; i < lines.Count; i++)
            {
                var quota = share + (i < remainder ? 1 : 0);
                picks.AddRange(_counts
                    .Where(kv => kv.Key > 0 && kv.Value > 0 && Front(kv.Key) == lines[i])
                    .OrderByDescending(kv => kv.Value)
                    .Select(kv => kv.Key)
                    .Take(quota));
            }
            return picks.Take(45).ToList();
        }

        /// <summary>The live table wins; the game's own static faction table fills in a planet
        /// the API did not label. Without this, one missing owner drops a whole front's planets
        /// and the scan falls back to a single worldwide query.</summary>
        static string Front(int planet) =>
            _fronts.TryGetValue(planet, out var live) && !string.IsNullOrEmpty(live) ? live
            : Tables.PlanetFront.TryGetValue(planet, out var known) ? known : null;

        /// <summary>One request's outcome, built outside Gate and committed by Refresh: the table,
        /// the cooldown it leaves, and whether a table was actually read.</summary>
        sealed class Read
        {
            internal Dictionary<int, int> Counts = new Dictionary<int, int>();
            internal Dictionary<int, string> Fronts = new Dictionary<int, string>();
            internal DateTime Until = DateTime.MinValue;
            internal bool Ok;
        }

        static Read Fetch(string home, string lang, bool have, out string note)
        {
            note = null;
            var read = new Read();
            try
            {
                var request = (HttpWebRequest)WebRequest.Create(Url);
                request.Timeout = 8000;
                request.ReadWriteTimeout = 8000;
                request.UserAgent = Client;
                request.Headers["X-Super-Client"] = Client;      // what the API asks for, by name
                request.Headers["X-Super-Contact"] = Contact;
                using (var response = (HttpWebResponse)request.GetResponse())
                {
                    using (var reader = new StreamReader(response.GetResponseStream()))
                        read = Parse(reader.ReadToEnd());
                    read.Ok = true;
                    // the window is spent: wait it out rather than bump into a 429
                    if (response.Headers["X-RateLimit-Remaining"] == "0")
                        read.Until = DateTime.UtcNow.AddSeconds(WindowSeconds);
                    return read;
                }
            }
            catch (WebException e)
            {
                var official = FetchOfficial(home, lang, out var officialNote);
                if (official != null) { note = officialNote; return official; }
                var response = e.Response as HttpWebResponse;
                var status = response != null ? (int)response.StatusCode : 0;
                if (status == 429)
                {
                    var wait = 60;
                    int said;
                    if (response != null && int.TryParse(response.Headers["Retry-After"], NumberStyles.Integer,
                            CultureInfo.InvariantCulture, out said) && said > 0) wait = said;
                    read.Until = DateTime.UtcNow.AddSeconds(wait);
                    note = Words.F(lang, have ? "api_cooling" : "api_cooling_empty",
                        read.Until.ToLocalTime().ToString("HH:mm:ss", CultureInfo.CurrentCulture));
                }
                else
                {
                    read.Until = DateTime.UtcNow.AddSeconds(FailedSeconds);
                    note = Words.F(lang, have ? "api_failed" : "api_failed_empty", e.GetBaseException().Message);
                }
                return read;
            }
            catch (Exception e)
            {
                var official = FetchOfficial(home, lang, out var officialNote);
                if (official != null) { note = officialNote; return official; }
                read.Until = DateTime.UtcNow.AddSeconds(FailedSeconds);
                note = Words.F(lang, have ? "api_failed" : "api_failed_empty", e.GetBaseException().Message);
                return read;
            }
        }

        /// <summary>V30: the community table has a tight rate limit. When it fails — including a
        /// 429 — use the game's own WarSeason status, which carries planetStatus[].players and a
        /// numeric owner. The war id is the same one War.cs probes and writes, so a season change
        /// is picked up by both. Null when no id answered.</summary>
        static Read FetchOfficial(string home, string lang, out string note)
        {
            note = null;
            var start = 801;
            try
            {
                var path = Files.PathOf(home, "war_effects.json");
                if (File.Exists(path))
                {
                    var saved = Json.Deserialize<Dictionary<string, object>>(File.ReadAllText(path));
                    if (saved != null && saved.TryGetValue("war", out var war))
                        start = Convert.ToInt32(war, CultureInfo.InvariantCulture);
                }
            }
            catch { }
            for (var id = start; id < start + 4; id++)
            {
                try
                {
                    var request = (HttpWebRequest)WebRequest.Create(string.Format(CultureInfo.InvariantCulture, Official, id));
                    request.Timeout = 8000;
                    request.ReadWriteTimeout = 8000;
                    request.UserAgent = Client;
                    request.Headers["Accept-Language"] = "en-US";
                    using (var response = (HttpWebResponse)request.GetResponse())
                    using (var reader = new StreamReader(response.GetResponseStream()))
                    {
                        var data = Json.Deserialize<Dictionary<string, object>>(reader.ReadToEnd());
                        if (data == null || !data.TryGetValue("planetStatus", out var raw) || !(raw is System.Collections.IList rows)) continue;
                        var read = new Read();
                        foreach (var item in rows)
                        {
                            var planet = item as Dictionary<string, object>;
                            if (planet == null || !planet.TryGetValue("index", out var index)) continue;
                            var key = Convert.ToInt32(index, CultureInfo.InvariantCulture);
                            read.Counts[key] = planet.TryGetValue("players", out var players) && players != null
                                ? (int)Math.Min(int.MaxValue, Convert.ToInt64(players, CultureInfo.InvariantCulture)) : 0;
                            if (!planet.TryGetValue("owner", out var owner)) continue;
                            var f = Convert.ToString(owner, CultureInfo.InvariantCulture);
                            if (f == "2" || f == "Terminids" || f == "Terminid") read.Fronts[key] = "Terminids";
                            else if (f == "3" || f == "Automatons" || f == "Automaton") read.Fronts[key] = "Automatons";
                            else if (f == "4" || f == "Illuminate") read.Fronts[key] = "Illuminate";
                        }
                        read.Ok = true;
                        note = Words.Get(lang, "api_official");
                        return read;
                    }
                }
                catch (Exception e)
                {
                    if (War.NoHttpAnswer(e)) break;
                }
            }
            note = Words.Get(lang, "api_official_failed");
            return null;
        }

        static Read Parse(string text)
        {
            var read = new Read();
            foreach (var item in Json.Deserialize<List<object>>(text))
            {
                var planet = item as Dictionary<string, object>;
                if (planet == null || !planet.ContainsKey("index")) continue;
                var index = Convert.ToInt32(planet["index"], CultureInfo.InvariantCulture);
                var stats = planet.TryGetValue("statistics", out var s) ? s as Dictionary<string, object> : null;
                read.Counts[index] = stats != null && stats.TryGetValue("playerCount", out var c) && c != null
                    ? (int)Math.Min(int.MaxValue, Convert.ToInt64(c, CultureInfo.InvariantCulture)) : 0;
                var owner = planet.TryGetValue("currentOwner", out var o) ? o as string : null;
                if (owner == "Terminid" || owner == "Terminids") read.Fronts[index] = "Terminids";
                else if (owner == "Automaton" || owner == "Automatons") read.Fronts[index] = "Automatons";
                else if (owner == "Illuminate") read.Fronts[index] = "Illuminate";
                else if (stats != null)
                {
                    var kills = new Dictionary<string, long>
                    {
                        ["Terminids"] = Value(stats, "terminidKills"),
                        ["Automatons"] = Value(stats, "automatonKills"),
                        ["Illuminate"] = Value(stats, "illuminateKills"),
                    };
                    var best = kills.OrderByDescending(kv => kv.Value).First();
                    if (best.Value > 0) read.Fronts[index] = best.Key;
                }
            }
            return read;
        }

        static long Value(Dictionary<string, object> stats, string key) =>
            stats.TryGetValue(key, out var v) && v != null ? Convert.ToInt64(v, CultureInfo.InvariantCulture) : 0;

        static void Load(string home)
        {
            if (_loaded) return;
            _loaded = true;
            try
            {
                var path = Files.PathOf(home, "planets.json");
                if (!File.Exists(path)) return;
                var state = Json.Deserialize<Dictionary<string, object>>(File.ReadAllText(path));
                if (state == null) return;
                long ticks;
                if (state.TryGetValue("until", out var until) && long.TryParse(Convert.ToString(until), out ticks))
                    _until = new DateTime(ticks, DateTimeKind.Utc);
                if (state.TryGetValue("at", out var at) && long.TryParse(Convert.ToString(at), out ticks))
                    _at = new DateTime(ticks, DateTimeKind.Utc);
                if (state.TryGetValue("counts", out var counts) && counts is Dictionary<string, object> table)
                    foreach (var pair in table) _counts[Convert.ToInt32(pair.Key, CultureInfo.InvariantCulture)] = Convert.ToInt32(pair.Value, CultureInfo.InvariantCulture);
                if (state.TryGetValue("fronts", out var fronts) && fronts is Dictionary<string, object> names)
                    foreach (var pair in names) _fronts[Convert.ToInt32(pair.Key, CultureInfo.InvariantCulture)] = Convert.ToString(pair.Value);
            }
            catch
            {
                // a broken file is an empty table
            }
        }

        static void Save(string home, Dictionary<int, int> counts, Dictionary<int, string> fronts,
            DateTime at, DateTime until)
        {
            try
            {
                var table = new Dictionary<string, object>();
                foreach (var pair in counts) table[pair.Key.ToString(CultureInfo.InvariantCulture)] = pair.Value;
                var names = new Dictionary<string, object>();
                foreach (var pair in fronts) names[pair.Key.ToString(CultureInfo.InvariantCulture)] = pair.Value;
                var state = new Dictionary<string, object>
                {
                    ["until"] = until.Ticks,
                    ["at"] = at.Ticks,
                    ["counts"] = table,
                    ["fronts"] = names,
                };
                Files.SaveText(Files.PathOf(home, "planets.json"), Json.Serialize(state));
            }
            catch
            {
                // the table lives in memory for this run, nothing else is lost
            }
        }
    }
}
