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
    /// <summary>Planet-level variants for HD2LobbyBrowser V27/V28. Variants are war effects, not
    /// lobby data: they come from WarSeason status (community proxy, then the game's own API) and
    /// are cached beside the presets for five minutes. One request per refresh at most; a failed
    /// read keeps the last table and waits a minute before trying again.</summary>
    internal static class War
    {
        const string Community = "https://api.helldivers2.dev/raw/api/WarSeason/{0}/status";
        const string Official = "https://api.live.prod.thehelldiversgame.com/api/WarSeason/{0}/status";
        const string Client = "HD2QD.LobbyBrowser";
        const string Contact = "https://github.com/ahe-meow/hd2qd-lobbybrowser";
        const int FreshSeconds = 300;
        const int FailedSeconds = 60;

        static readonly object Gate = new object();       // in-memory state only: never a request
        static readonly object FetchGate = new object();  // one request at a time
        static readonly JavaScriptSerializer Json = new JavaScriptSerializer { MaxJsonLength = int.MaxValue };
        static Timer _warm;                  // upstream's WAR.warm(): read once at startup, then every TTL
        static Dictionary<int, List<string>> _planets = new Dictionary<int, List<string>>();
        static DateTime _at = DateTime.MinValue;
        static DateTime _until = DateTime.MinValue;
        static int _war = 801;                 // a season change is found by trying four ids
        static bool _loaded;

        /// <summary>HD2LobbyBrowser starts WAR.warm() as soon as it starts: the variant table is
        /// ready before the first scan, and refreshed every five minutes. Do the same here, once
        /// per process, so opening the variant picker does not depend on a scan having run.</summary>
        internal static void Warm(string home)
        {
            lock (Gate)
                if (_warm == null) _warm = new Timer(_ => { try { Effects(home); } catch { } }, null, 0, FreshSeconds * 1000);
        }

        /// <summary>Background callers only: a quick look under Gate, then the request under
        /// FetchGate and never under Gate, so Cached() on the window's thread never waits on it.</summary>
        internal static Dictionary<int, List<string>> Effects(string home)
        {
            lock (Gate)
                if (Fresh(DateTime.UtcNow)) return _planets;
            lock (FetchGate)
            {
                int war;
                lock (Gate)
                {
                    Load(home);
                    var now = DateTime.UtcNow;
                    if (Fresh(now)) return _planets;
                    if (now < _until) return _planets;
                    war = _war;
                }
                var planets = Fetch(war, out var id);       // network and parsing, outside both locks
                Dictionary<int, List<string>> table;
                DateTime at;
                lock (Gate)
                {
                    var now = DateTime.UtcNow;
                    if (planets != null)
                    {
                        _planets = planets;
                        _war = id;
                        _at = now;
                    }
                    else
                    {
                        _until = now.AddSeconds(FailedSeconds);
                        // _at stays old so Fresh() is false and the minute cooldown is what waits
                    }
                    table = _planets;
                    at = _at;
                    war = _war;
                }
                if (planets != null) Save(home, planets, war, at);
                return table;
            }
        }

        static bool Fresh(DateTime now) => _loaded && (now - _at).TotalSeconds < FreshSeconds;

        /// <summary>The table as it stands, for callers on the window's thread: no disk read, no
        /// request — the warm timer owns both, so painting a menu never waits on the network.</summary>
        internal static Dictionary<int, List<string>> Cached()
        {
            lock (Gate) return _planets;
        }

        /// <summary>Planets carrying any of the selected variants. A variant is planet-level, so a
        /// scan that only picks the busiest planets can miss it entirely; those planets join the
        /// scan targets when a variant is ticked.</summary>
        internal static List<int> PlanetsFor(Dictionary<int, List<string>> effects, IEnumerable<string> selected)
        {
            var wanted = new HashSet<string>(selected ?? Enumerable.Empty<string>(), StringComparer.OrdinalIgnoreCase);
            if (wanted.Count == 0) return new List<int>();
            var planets = new List<int>();
            if (effects != null)
                foreach (var pair in effects)
                    if (pair.Value != null && pair.Value.Any(wanted.Contains)) planets.Add(pair.Key);
            planets.Sort();
            return planets;
        }

        static void Load(string home)
        {
            if (_loaded) return;
            _loaded = true;
            try
            {
                var path = Files.PathOf(home, "war_effects.json");
                if (!File.Exists(path)) return;
                var saved = Json.Deserialize<Dictionary<string, object>>(File.ReadAllText(path));
                if (saved == null) return;
                if (saved.TryGetValue("war", out var war))
                    _war = Convert.ToInt32(war, CultureInfo.InvariantCulture);
                if (saved.TryGetValue("at", out var at))
                    _at = new DateTime(Convert.ToInt64(at, CultureInfo.InvariantCulture), DateTimeKind.Utc);
                if (saved.TryGetValue("planets", out var planets) && planets is Dictionary<string, object> map)
                    foreach (var kv in map)
                    {
                        var list = new List<string>();
                        if (kv.Value is System.Collections.IList values)
                            foreach (var v in values) if (v != null) list.Add(Convert.ToString(v, CultureInfo.InvariantCulture));
                        _planets[Convert.ToInt32(kv.Key, CultureInfo.InvariantCulture)] = list;
                    }
            }
            catch { }
        }

        /// <summary>A request with no HTTP answer at all (timeout, connection failure, dropped
        /// packet) means the network is down: stop probing the remaining war ids instead of
        /// waiting out the whole probe. An HTTP error answer is a real reply worth the next id.</summary>
        internal static bool NoHttpAnswer(Exception e)
        {
            var web = e as WebException;
            return web != null && web.Response == null;
        }

        internal delegate Dictionary<string, object> UrlGet(string url, out bool down);

        /// <summary>The request itself: four war ids at most, the table built in locals. Null when
        /// none answered; the caller commits it under Gate.</summary>
        static Dictionary<int, List<string>> Fetch(int start, out int war) => Fetch(start, out war, Get);

        internal static Dictionary<int, List<string>> Fetch(int start, out int war, UrlGet get)
        {
            war = 0;
            for (var id = start; id < start + 4; id++)
            {
                var data = get(string.Format(CultureInfo.InvariantCulture, Community, id), out var down);
                if (data == null)
                {
                    data = get(string.Format(CultureInfo.InvariantCulture, Official, id), out var officialDown);
                    if (data == null && down && officialDown) break;
                }
                if (data == null || !data.ContainsKey("planetActiveEffects")) continue;
                var by = new Dictionary<int, List<string>>();
                var effects = data["planetActiveEffects"] as System.Collections.IList;
                if (effects != null)
                    foreach (var item in effects)
                    {
                        var effect = item as Dictionary<string, object>;
                        if (effect == null || !effect.TryGetValue("index", out var index) || !effect.TryGetValue("galacticEffectId", out var eid)) continue;
                        var key = Tables.VariantKey(Convert.ToString(eid, CultureInfo.InvariantCulture));
                        if (key == null) continue;
                        if (!int.TryParse(Convert.ToString(index, CultureInfo.InvariantCulture), NumberStyles.Integer, CultureInfo.InvariantCulture, out var planet)) continue;
                        if (!by.TryGetValue(planet, out var list)) by[planet] = list = new List<string>();
                        if (!list.Contains(key)) list.Add(key);
                    }
                war = id;
                return by;
            }
            return null;
        }

        static Dictionary<string, object> Get(string url, out bool down)
        {
            down = false;
            try
            {
                var request = (HttpWebRequest)WebRequest.Create(url);
                request.Timeout = 8000;
                request.ReadWriteTimeout = 8000;
                request.UserAgent = Client;
                // The community proxy rejects requests without these two headers; upstream sends
                // them. The game's own status wants a language instead.
                if (url.Contains("api.helldivers2.dev"))
                {
                    request.Headers["X-Super-Client"] = Client;
                    request.Headers["X-Super-Contact"] = Contact;
                }
                else request.Headers["Accept-Language"] = "en-US";
                using (var response = (HttpWebResponse)request.GetResponse())
                using (var reader = new StreamReader(response.GetResponseStream()))
                    return Json.Deserialize<Dictionary<string, object>>(reader.ReadToEnd());
            }
            catch (Exception e)
            {
                down = NoHttpAnswer(e);
                return null;
            }
        }

        static void Save(string home, Dictionary<int, List<string>> planets, int war, DateTime at)
        {
            try
            {
                var map = new Dictionary<string, object>();
                foreach (var kv in planets) map[kv.Key.ToString(CultureInfo.InvariantCulture)] = kv.Value;
                Files.SaveText(Files.PathOf(home, "war_effects.json"), Json.Serialize(new Dictionary<string, object>
                {
                    ["war"] = war,
                    ["at"] = at.Ticks,
                    ["planets"] = map,
                }));
            }
            catch { }
        }
    }
}
