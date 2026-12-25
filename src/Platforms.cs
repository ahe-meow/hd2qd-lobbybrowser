using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Net;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using System.Web.Script.Serialization;

namespace Hd2Qd.LobbyBrowser
{
    /// <summary>Which platform a crossplay lobby's host plays on, as HD2LobbyBrowser reads it: the
    /// lobby's key 3 is the host's PlayFab entity id, and PlayFab's public profile object
    /// `testament_backing_platform` says 0 = PlayStation, 1 = Steam, 4 = Xbox.
    ///
    /// The lookups run in the scan process while the scan is still reading planets, with a
    /// conservative rate limit (4 concurrent, 10 requests/second) and the same ticket the scan
    /// process takes while its Steam session is up. Results stream back as they arrive. Answers
    /// are cached 30 minutes in the settings folder, including definitive misses; a 429 pauses
    /// everything for the server's Retry-After and the cooldown is kept across scans.</summary>
    internal static class Platforms
    {
        const string Url = "https://974a9.playfabapi.com";
        const string Title = "974A9";
        const int TtlKnown = 1800;
        const int TtlUnknown = 1800;
        const int Workers = 4;
        const double RequestsPerSecond = 10.0;
        const double BucketCapacity = 4.0;
        const int MinPauseSeconds = 5;
        const int LoginCooldownSeconds = 60;
        const string CooldownKey = "@cooldown";
        static readonly Dictionary<int, string> Kinds = new Dictionary<int, string> { { 0, "psn" }, { 1, "steam" }, { 4, "xbox" } };
        static readonly JavaScriptSerializer Json = new JavaScriptSerializer { MaxJsonLength = int.MaxValue };
        static string _token;
        static DateTime _expires;
        static DateTime _cooldownUntil = DateTime.MinValue;

        internal sealed class Known
        {
            internal DateTime At;
            internal string Platform = "";
            internal string Name = "";
        }

        /// <summary>Compatibility path used by the offline checks: apply fresh cached answers to
        /// rooms without touching the network when no ticket is given.</summary>
        internal static void Enrich(IList<Room> rooms, string ticket, string home)
        {
            var cache = Load(home);
            var now = DateTime.UtcNow;
            foreach (var room in rooms)
            {
                if (room.HostEntity == "") continue;
                Known hit;
                if (!cache.TryGetValue(room.HostEntity, out hit)) continue;
                if (now - hit.At >= TimeSpan.FromSeconds(hit.Platform == "" ? TtlUnknown : TtlKnown)) continue;
                Apply(room, hit.Platform, hit.Name, true);
            }
        }

        internal static void Apply(Room room, string platform, string name, bool resolved)
        {
            if (room == null) return;
            if (platform != null) room.Platform = platform;
            if (room.Host == "" && !string.IsNullOrEmpty(name)) room.Host = name;
            if (resolved) room.HostResolved = true;
        }

        internal static Dictionary<string, Known> Load(string home)
        {
            var cache = new Dictionary<string, Known>(StringComparer.OrdinalIgnoreCase);
            _cooldownUntil = DateTime.MinValue;
            try
            {
                var path = Files.PathOf(home, "platforms.json");
                if (!System.IO.File.Exists(path)) return cache;
                foreach (var pair in Json.Deserialize<Dictionary<string, object>>(System.IO.File.ReadAllText(path)))
                {
                    var entry = pair.Value as Dictionary<string, object>;
                    if (entry == null) continue;
                    DateTime at;
                    long ticks;
                    if (!entry.TryGetValue("at", out var stamp) || !long.TryParse(Convert.ToString(stamp), out ticks)) continue;
                    at = new DateTime(ticks, DateTimeKind.Utc);
                    if (pair.Key == CooldownKey)
                    {
                        _cooldownUntil = at;
                        continue;
                    }
                    cache[pair.Key] = new Known
                    {
                        At = at,
                        Platform = entry.TryGetValue("p", out var platform) ? Convert.ToString(platform) ?? "" : "",
                        Name = entry.TryGetValue("n", out var name) ? Convert.ToString(name) ?? "" : "",
                    };
                }
            }
            catch
            {
                // a broken cache is no cache
            }
            return cache;
        }

        internal static void Save(string home, Dictionary<string, Known> cache)
        {
            try
            {
                var plain = new Dictionary<string, object>();
                foreach (var pair in cache)
                    plain[pair.Key] = new Dictionary<string, object>
                    {
                        ["at"] = pair.Value.At.Ticks, ["p"] = pair.Value.Platform, ["n"] = pair.Value.Name,
                    };
                if (_cooldownUntil > DateTime.UtcNow)
                    plain[CooldownKey] = new Dictionary<string, object>
                    {
                        ["at"] = _cooldownUntil.Ticks, ["p"] = "", ["n"] = "",
                    };
                Files.SaveText(Files.PathOf(home, "platforms.json"), Json.Serialize(plain));
            }
            catch
            {
                // a cache that cannot be written costs a lookup, nothing else
            }
        }

        static bool Login(string ticket, bool force = false)
        {
            if (!force && _token != null && DateTime.UtcNow < _expires) return true;
            try
            {
                var answer = Post("/Client/LoginWithSteam", new Dictionary<string, object>
                {
                    ["TitleId"] = Title,
                    ["SteamTicket"] = ticket,
                    ["CreateAccount"] = false,
                    ["InfoRequestParameters"] = new Dictionary<string, object> { ["GetUserAccountInfo"] = false },
                }, null);
                var data = answer != null && answer.TryGetValue("data", out var d) ? d as Dictionary<string, object> : null;
                var token = data != null && data.TryGetValue("EntityToken", out var t) ? t as Dictionary<string, object> : null;
                _token = token != null && token.TryGetValue("EntityToken", out var value) ? value as string : null;
                _expires = DateTime.UtcNow.AddMinutes(50);
                if (string.IsNullOrEmpty(_token)) { _token = null; return false; }
                return true;
            }
            catch
            {
                _token = null;
                return false;
            }
        }

        static KeyValuePair<string, string>? FromAnswer(int status, Dictionary<string, object> answer)
        {
            if (status == 401 || status == 403)
            {
                _token = null;                                        // a stale token: one more try
                return null;
            }
            if (status == 404) return new KeyValuePair<string, string>("", "");
            if (status != 200) return null;
            var data = answer != null && answer.TryGetValue("data", out var d) ? d as Dictionary<string, object> : null;
            var profile = data != null && data.TryGetValue("Profile", out var p) ? p as Dictionary<string, object> : null;
            var objects = profile != null && profile.TryGetValue("Objects", out var o) ? o as Dictionary<string, object> : null;
            var kind = -1;
            var name = "";
            var platform = objects != null && objects.TryGetValue("testament_backing_platform", out var backing)
                ? (backing as Dictionary<string, object>) : null;
            if (platform != null && platform.TryGetValue("DataObject", out var value) && value != null
                && int.TryParse(Convert.ToString(value, CultureInfo.InvariantCulture), NumberStyles.Integer, CultureInfo.InvariantCulture, out var parsed))
                kind = parsed;
            var who = objects != null && objects.TryGetValue("testament_platform_user_name", out var person)
                ? (person as Dictionary<string, object>) : null;
            if (who != null && who.TryGetValue("DataObject", out var text) && text is string)
                name = (string)text;
            string known;
            return new KeyValuePair<string, string>(Kinds.TryGetValue(kind, out known) ? known : "", name);
        }

        /// <summary>The profile call: (status, answer, retryAfterSeconds); null when the network
        /// failed. A 429's body or Retry-After header is read here.</summary>
        static Tuple<int, Dictionary<string, object>, int> Ask(string entity, string token)
        {
            try
            {
                var answer = Post("/Profile/GetProfile", new Dictionary<string, object>
                {
                    ["Entity"] = new Dictionary<string, object> { ["Id"] = entity, ["Type"] = "title_player_account" },
                    ["IncludeStatistics"] = false,
                    ["DataAsObject"] = true,
                }, token, out var retryAfter);
                if (answer == null) return Tuple.Create(404, (Dictionary<string, object>)null, retryAfter);
                var status = 200;
                if (answer.TryGetValue("code", out var code) && code != null
                    && int.TryParse(Convert.ToString(code, CultureInfo.InvariantCulture), out var parsed) && parsed >= 400)
                {
                    status = parsed;
                    if (parsed == 429 && retryAfter <= 0 && answer.TryGetValue("retryAfterSeconds", out var wait) && wait != null
                        && int.TryParse(Convert.ToString(wait, CultureInfo.InvariantCulture), out var seconds))
                        retryAfter = seconds;
                }
                return Tuple.Create(status, answer, retryAfter);
            }
            catch (WebException e)
            {
                var response = e.Response as HttpWebResponse;
                if (response == null) return null;
                var status = (int)response.StatusCode;
                var retryAfter = 0;
                try
                {
                    var header = response.Headers["Retry-After"];
                    if (!string.IsNullOrEmpty(header)) int.TryParse(header, NumberStyles.Integer, CultureInfo.InvariantCulture, out retryAfter);
                }
                catch { }
                Dictionary<string, object> body = null;
                try
                {
                    using (var reader = new StreamReader(response.GetResponseStream()))
                        body = Json.Deserialize<Dictionary<string, object>>(reader.ReadToEnd());
                }
                catch { }
                if (status == 429 && retryAfter <= 0 && body != null && body.TryGetValue("retryAfterSeconds", out var wait) && wait != null
                    && int.TryParse(Convert.ToString(wait, CultureInfo.InvariantCulture), out var seconds))
                    retryAfter = seconds;
                return Tuple.Create(status, body, retryAfter);
            }
            catch
            {
                return null;
            }
        }

        static Dictionary<string, object> Post(string path, Dictionary<string, object> body, string token)
        {
            return Post(path, body, token, out _);
        }

        static Dictionary<string, object> Post(string path, Dictionary<string, object> body, string token, out int retryAfter)
        {
            retryAfter = 0;
            var request = (HttpWebRequest)WebRequest.Create(Url + path);
            request.Method = "POST";
            request.ContentType = "application/json";
            request.Timeout = 8000;
            request.ReadWriteTimeout = 8000;
            request.UserAgent = "hd2qd-lobbybrowser";
            if (token != null) request.Headers["X-EntityToken"] = token;
            var payload = Encoding.UTF8.GetBytes(Json.Serialize(body));
            request.ContentLength = payload.Length;
            using (var stream = request.GetRequestStream()) stream.Write(payload, 0, payload.Length);
            using (var response = request.GetResponse())
            {
                var header = response.Headers["Retry-After"];
                if (!string.IsNullOrEmpty(header)) int.TryParse(header, NumberStyles.Integer, CultureInfo.InvariantCulture, out retryAfter);
                using (var reader = new StreamReader(response.GetResponseStream()))
                    return Json.Deserialize<Dictionary<string, object>>(reader.ReadToEnd());
            }
        }

        /// <summary>Background incremental lookup for one scan: cache application before batches,
        /// rate-limited workers during the scan, and periodic change batches for the window.</summary>
        internal sealed class Enricher
        {
            readonly string _ticket;
            readonly string _home;
            readonly object _sync = new object();
            readonly object _cacheSync = new object();
            readonly Dictionary<string, Known> _cache;
            readonly Dictionary<string, Known> _stale = new Dictionary<string, Known>(StringComparer.OrdinalIgnoreCase);
            readonly Dictionary<string, List<Room>> _tracked = new Dictionary<string, List<Room>>(StringComparer.OrdinalIgnoreCase);
            readonly Dictionary<string, Dictionary<string, string>> _pendingUpdates = new Dictionary<string, Dictionary<string, string>>();
            readonly BlockingCollection<string> _queue = new BlockingCollection<string>();
            readonly Action<Dictionary<string, Dictionary<string, string>>> _updates;
            readonly List<Thread> _threads = new List<Thread>();
            readonly object _bucketSync = new object();
            readonly Timer _flushTimer;
            double _tokens = BucketCapacity;
            DateTime _lastToken = DateTime.UtcNow;
            DateTime _pauseUntil = DateTime.MinValue;
            volatile int _activeWorkers = Workers;
            volatile bool _stopping;
            bool _loginTried;
            bool _reloginTried;

            internal Enricher(string ticket, string home, Action<Dictionary<string, Dictionary<string, string>>> updates)
            {
                _ticket = ticket;
                _home = home;
                _updates = updates;
                _cache = Load(home);
                _flushTimer = new Timer(_ => Flush(), null, 500, 500);
            }

            internal void Start()
            {
                if (_cache != null && DateTime.UtcNow < _cooldownUntil) return;
                if (string.IsNullOrEmpty(_ticket)) return;
                for (var i = 0; i < Workers; i++)
                {
                    var index = i;
                    var thread = new Thread(() => Work(index)) { IsBackground = true, Name = "HD2QD.Platforms." + i };
                    _threads.Add(thread);
                    thread.Start();
                }
            }

            readonly object _loginSync = new object();

            bool EnsureLogin()
            {
                lock (_loginSync)
                {
                    if (_loginTried) return _token != null && DateTime.UtcNow < _expires;
                    _loginTried = true;
                    if (Login(_ticket)) return true;
                    lock (_cacheSync)
                    {
                        _cooldownUntil = DateTime.UtcNow.AddSeconds(LoginCooldownSeconds);
                        Save(_home, _cache);
                    }
                    return false;
                }
            }

            /// <summary>Apply fresh cached answers to a batch before it goes to the window; rooms
            /// whose cache is stale are remembered for fallback if the re-check fails.</summary>
            internal void ApplyCached(IList<Room> rooms)
            {
                var now = DateTime.UtcNow;
                lock (_cacheSync)
                {
                    foreach (var room in rooms)
                    {
                        if (room.HostEntity == "") continue;
                        Known hit;
                        if (!_cache.TryGetValue(room.HostEntity, out hit)) continue;
                        if (now - hit.At < TimeSpan.FromSeconds(hit.Platform == "" ? TtlUnknown : TtlKnown))
                            Apply(room, hit.Platform, hit.Name, true);
                        else
                            _stale[room.HostEntity] = hit;
                    }
                }
            }

            internal void Track(IList<Room> rooms)
            {
                lock (_sync)
                {
                    foreach (var room in rooms)
                    {
                        if (room.HostEntity == "" || room.HostResolved) continue;
                        List<Room> list;
                        if (!_tracked.TryGetValue(room.HostEntity, out list))
                        {
                            list = new List<Room>();
                            _tracked[room.HostEntity] = list;
                            try { _queue.Add(room.HostEntity); } catch { }
                        }
                        if (!list.Contains(room)) list.Add(room);
                    }
                }
            }

            void Work(int index)
            {
                while (!_stopping)
                {
                    if (index >= _activeWorkers) return;
                    string entity;
                    try
                    {
                        if (!_queue.TryTake(out entity, 200)) continue;
                    }
                    catch { return; }
                    if (_stopping) return;
                    if (!EnsureLogin()) return;
                    WaitPause();
                    if (_stopping || index >= _activeWorkers) return;
                    if (!TakeToken()) return;
                    Lookup(entity);
                }
            }

            void WaitPause()
            {
                while (!_stopping)
                {
                    DateTime until;
                    lock (_sync) until = _pauseUntil;
                    var wait = until - DateTime.UtcNow;
                    if (wait <= TimeSpan.Zero) return;
                    Thread.Sleep(wait > TimeSpan.FromMilliseconds(200) ? 200 : (int)wait.TotalMilliseconds);
                }
            }

            bool TakeToken()
            {
                while (!_stopping)
                {
                    TimeSpan wait;
                    lock (_bucketSync)
                    {
                        var now = DateTime.UtcNow;
                        var elapsed = (now - _lastToken).TotalSeconds;
                        _lastToken = now;
                        _tokens = Math.Min(BucketCapacity, _tokens + elapsed * RequestsPerSecond);
                        if (_tokens >= 1.0)
                        {
                            _tokens -= 1.0;
                            return true;
                        }
                        wait = TimeSpan.FromSeconds((1.0 - _tokens) / RequestsPerSecond);
                    }
                    Thread.Sleep(wait > TimeSpan.FromMilliseconds(200) ? 200 : Math.Max(5, (int)wait.TotalMilliseconds));
                }
                return false;
            }

            void Lookup(string entity)
            {
                string platform = null, name = null;
                bool resolved = false;
                for (var attempt = 0; attempt < 2 && !_stopping; attempt++)
                {
                    var token = _token;
                    var ask = Ask(entity, token);
                    if (ask == null)
                    {
                        if (attempt == 0) { Thread.Sleep(300); continue; }
                        break;
                    }
                    var status = ask.Item1;
                    if (status == 429)
                    {
                        var seconds = Math.Max(MinPauseSeconds, ask.Item3 > 0 ? ask.Item3 : MinPauseSeconds);
                        lock (_sync)
                        {
                            var until = DateTime.UtcNow.AddSeconds(seconds);
                            if (until > _pauseUntil) _pauseUntil = until;
                        }
                        lock (_cacheSync)
                        {
                            var until = DateTime.UtcNow.AddSeconds(seconds);
                            if (until > _cooldownUntil) _cooldownUntil = until;
                            Save(_home, _cache);
                        }
                        _activeWorkers = Math.Max(1, _activeWorkers / 2);
                        break;
                    }
                    if (status == 401 || status == 403)
                    {
                        _token = null;
                        if (attempt == 0 && !_reloginTried)
                        {
                            _reloginTried = true;
                            if (Login(_ticket, true)) continue;
                        }
                        break;
                    }
                    if (status == 404)
                    {
                        platform = "";
                        name = "";
                        resolved = true;
                        break;
                    }
                    if (status == 200)
                    {
                        var parsed = FromAnswer(status, ask.Item2);
                        if (parsed.HasValue)
                        {
                            platform = parsed.Value.Key;
                            name = parsed.Value.Value;
                            resolved = true;
                        }
                        break;
                    }
                    if (status >= 500 || status == 0)
                    {
                        if (attempt == 0) { Thread.Sleep(300); continue; }
                        break;
                    }
                    break;
                }

                List<Room> rooms;
                lock (_sync)
                {
                    if (!_tracked.TryGetValue(entity, out rooms)) return;
                    _tracked.Remove(entity);
                }
                Known stale = null;
                bool hasStale;
                lock (_cacheSync) hasStale = _stale.TryGetValue(entity, out stale);
                if (resolved)
                {
                    lock (_cacheSync)
                    {
                        _cache[entity] = new Known { At = DateTime.UtcNow, Platform = platform ?? "", Name = name ?? "" };
                    }
                    foreach (var room in rooms) Apply(room, platform ?? "", name ?? "", true);
                }
                else if (hasStale)
                {
                    foreach (var room in rooms) Apply(room, stale.Platform, stale.Name, true);
                }
                if (resolved || hasStale)
                    foreach (var room in rooms) QueueUpdate(room);
            }

            void QueueUpdate(Room room)
            {
                lock (_sync)
                {
                    _pendingUpdates[room.Lobby.ToString(CultureInfo.InvariantCulture)] = new Dictionary<string, string>
                    {
                        ["platform"] = room.Platform ?? "",
                        ["host"] = room.Host ?? "",
                        ["resolved"] = room.HostResolved ? "1" : "0",
                    };
                }
            }

            internal void QueueUpdateFor(Room room)
            {
                QueueUpdate(room);
            }

            internal void Flush()
            {
                Dictionary<string, Dictionary<string, string>> batch = null;
                lock (_sync)
                {
                    if (_pendingUpdates.Count == 0) return;
                    batch = new Dictionary<string, Dictionary<string, string>>(_pendingUpdates);
                    _pendingUpdates.Clear();
                }
                try { _updates?.Invoke(batch); } catch { }
            }

            /// <summary>Wait up to tailSeconds for queued lookups, then stop workers, flush
            /// changes and save the cache.</summary>
            internal void Finish(int tailSeconds)
            {
                var deadline = DateTime.UtcNow.AddSeconds(tailSeconds);
                if (_threads.Count > 0)
                    while (DateTime.UtcNow < deadline && !_stopping)
                    {
                        lock (_sync)
                        {
                            if (_tracked.Count == 0) break;
                        }
                        if (_threads.All(t => !t.IsAlive)) break;
                        Thread.Sleep(100);
                    }
                _stopping = true;
                try { _queue.CompleteAdding(); } catch { }
                foreach (var thread in _threads) { try { thread.Join(500); } catch { } }
                try { _flushTimer.Dispose(); } catch { }
                Flush();
                lock (_cacheSync) Save(_home, _cache);
            }
        }
    }
}
