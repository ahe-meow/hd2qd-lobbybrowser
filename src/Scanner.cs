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
    /// <summary>The scan of HD2LobbyBrowser: Steam's lobby list is asked once per active planet
    /// (50 lobbies an answer at most, so a full planet is split by difficulty), the results are
    /// filtered locally, and the host names are asked for.</summary>
    internal static class Scanner
    {
        const int MaxQueries = 45;
        const int MaxRooms = 900;
        const int SplitAt = 50;           // Steam's hard limit per request

        internal static ScanResult Scan(Filters filters, string lang, Action<string> stage, Action<int, int> progress,
            Action<List<Room>, int, string, string> rooms)
        {
            var result = new ScanResult();
            // the planets are named by the caller (the manager reads the game's own table, with
            // its rate limit, before starting this): a scan makes no request but Steam's
            var targets = filters.Planets != null && filters.Planets.Count > 0
                ? filters.Planets.Distinct().Take(MaxQueries).ToList()
                : new List<int>();
            if (targets.Count == 0) targets.Add(0);      // no planet named: one worldwide answer
            result.Planets = targets.Count(p => p > 0);

            var steam = Steam.Get();
            if (steam == null || !steam.Ok)
            {
                result.Error = steam != null && steam.ErrorMissing
                    ? Words.Get(lang, "steam_missing")
                    : Words.F(lang, "steam_init", steam != null ? steam.Error : "");
                return result;
            }

            result.Self = steam.SelfId.ToString(CultureInfo.InvariantCulture);
            var selfLobby = Steam.SelfLobby();
            var seen = new HashSet<ulong>();
            var diffs = new HashSet<int>(filters.Difficulties);
            if (filters.Difficulty > 0) diffs.Add(filters.Difficulty);
            var now = (int)DateTimeOffset.UtcNow.ToUnixTimeSeconds();
            var done = 0;
            stage?.Invoke("scan");
            stage?.Invoke("rooms");
            foreach (var planet in targets)
            {
                progress?.Invoke(++done, targets.Count);
                // like upstream: let Steam return every difficulty, then filter the rows here.
                // Filtering in Steam's query drops rooms whose published difficulty is stale.
                var ids = new List<ulong>();
                bool answered;
                var batch = steam.Query(planet, 0, filters.PublicOnly, null, 0, 0, out answered);
                // A planet Steam never answered leaves its stale list in the matchmaking object:
                // its ids belong to the last request, so take none of them and say so instead.
                if (!answered)
                {
                    result.Skipped++;
                    continue;
                }
                if (batch.Count >= SplitAt)
                    foreach (var range in new[] { new[] { "17", "5", "-2" }, new[] { "17", "6", "2" } })
                    {
                        bool partAnswered;
                        var more = steam.Query(planet, 0, filters.PublicOnly, range[0],
                            int.Parse(range[1], CultureInfo.InvariantCulture), int.Parse(range[2], CultureInfo.InvariantCulture),
                            out partAnswered);
                        if (!partAnswered) continue;      // silent split range: keep the first answer
                        foreach (var id in more)
                            if (!batch.Contains(id)) batch.Add(id);
                    }
                foreach (var id in batch)
                    if (seen.Add(id)) ids.Add(id);

                // ask, read, filter and dress this planet on its own, then send it straight to the
                // manager: the list can fill while the remaining planets are still being scanned
                steam.AskData(ids);
                var read = new List<Room>(ids.Count);
                foreach (var id in ids)
                {
                    try { read.Add(steam.Read(id, now)); }
                    catch { }                             // a lobby closed between the list and the read
                }
                var matched = read.Where(r => Match(r, filters)).ToList();
                if (diffs.Count > 0) matched = matched.Where(r => diffs.Contains(r.Difficulty)).ToList();
                steam.Names(matched);
                foreach (var r in matched)
                    if (r.Host != "") r.HostResolved = true;
                foreach (var r in matched) r.Dress(lang);
                matched.Sort((a, b) => a.Members != b.Members ? b.Members.CompareTo(a.Members)
                    : a.Planet != b.Planet ? a.Planet.CompareTo(b.Planet) : b.Difficulty.CompareTo(a.Difficulty));
                foreach (var r in matched) result.Rooms.Add(r);   // cumulative, for the final summary
                rooms?.Invoke(matched, planet, selfLobby, result.Self);
                if (result.Rooms.Count >= MaxRooms) break;
            }
            // one second pass for Steam names the per-batch wait missed, before Steam stops
            var pendingNames = result.Rooms.Where(r => r.HostId != "" && r.Host == "" && !r.HostResolved).ToList();
            if (pendingNames.Count > 0)
            {
                steam.Names(pendingNames, 1500);
                foreach (var r in pendingNames) r.HostResolved = true;
            }
            // the planets actually scanned: the ones Steam answered, not the ones asked for
            result.Planets = Math.Max(0, result.Planets - result.Skipped);
            return result;
        }

        static bool Match(Room r, Filters f)
        {
            if (!r.MatchesToggles(f.PublicOnly, f.HideNoSession, f.HideFull, f.SosOnly)) return false;
            if (f.Fronts.Count > 0 && (r.Front == null || !f.Fronts.Contains(r.Front))) return false;
            return true;
        }
    }
}
