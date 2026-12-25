using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;
using System.Web.Script.Serialization;

namespace Hd2Qd.LobbyBrowser
{
    /// <summary>The scan, as a command that runs in a process of its own.
    ///
    /// Two things start it, and both are one scan long: the manager's run_command — this
    /// plugin's "scan" command, in the manager's own program started again without a window —
    /// and the stand-alone program, restarted with --scan. That process is the one Steam knows
    /// as Helldivers 2, the one Steam's Stop ends, so the manager and its window are not.
    ///
    /// Reads the request as Json on stdin, writes Json lines on stdout: a room batch per planet
    /// as the scan goes, then a final metadata line with the per-lobby platform/host map, each
    /// line flushed at once because the manager reads the pipe while this runs. See src/Helper.cs
    /// for the other half.</summary>
    internal static class ScanCommand
    {
        static readonly JavaScriptSerializer Json = new JavaScriptSerializer { MaxJsonLength = int.MaxValue };

        /// <summary>The request as it arrived, or the reason it could not be read: no process
        /// touched. Pure, so the parser can be tried offline.</summary>
        internal static bool Read(string json, out Filters filters, out string lang, out string home, out string error)
        {
            filters = new Filters();
            lang = "en";
            home = null;
            error = null;
            Dictionary<string, object> request;
            try { request = Json.Deserialize<Dictionary<string, object>>(json ?? ""); }
            catch (Exception e)
            {
                // a fixed prefix: a request refused is told apart from one that never arrived
                error = "the request is not valid JSON: " + e.GetBaseException().Message;
                return false;
            }
            if (request == null) { error = "no request on standard input"; return false; }
            if (request.TryGetValue("lang", out var l) && l is string tag && tag != "") lang = tag;
            if (request.TryGetValue("home", out var h)) home = h as string;
            if (request.TryGetValue("filters", out var f) && f is Dictionary<string, object> d)
                filters = Filters.FromJson(d);
            return true;
        }

        /// <summary>One scan: stdin read to its end, stdout written line by line, 0 when the scan
        /// found the list and 1 when it failed.</summary>
        internal static int Run()
        {
            // the request is UTF-8 (run_command's contract; SelfScan writes those bytes): read it
            // as such, and answer in it, so the home path and any non-ASCII text survive
            try { Console.InputEncoding = Encoding.UTF8; } catch { }
            try { Console.OutputEncoding = Encoding.UTF8; } catch { }
            try
            {
                if (!Read(Console.In.ReadToEnd(), out var filters, out var lang, out var home, out var error))
                {
                    Say(new Dictionary<string, object> { ["final"] = 1, ["planets"] = 0, ["error"] = error });
                    return 1;
                }
                MissionNames.Load(home);          // the player's own mission names, before rooms are dressed
                // said at once: a process that stops here was ended from outside (Steam's Stop),
                // which is not the same as one that never started
                Say(new Dictionary<string, object> { ["ready"] = 1 });
                var result = Scanner.Scan(filters, lang,
                    stage => Say(new Dictionary<string, object> { ["stage"] = stage }),
                    (done, total) => Say("{\"progress\":[" + done + "," + total + "]}"),
                    (batch, planet, selfLobby, self) => Say(new Dictionary<string, object>
                    {
                        ["rooms"] = batch.ConvertAll(room => (object)room.ToJson()),
                        ["planet"] = planet,
                        ["selfLobby"] = selfLobby,
                        ["self"] = self,
                    }));

                // both the PlayFab ticket and Steam's own relay measurements need the session:
                // take them now, then close Steam so the seconds it counts as game time stay short
                var ticket = Steam.Ticket();
                // V28: rich presence is only readable while the Steam session is up; read it
                // before Stop along with the ticket and the relay pings.
                var selfLobby = Steam.SelfLobby();
                Say(new Dictionary<string, object> { ["stage"] = "pings" });
                var pings = Steam.RegionPings();
                Steam.Stop();
                Say(new Dictionary<string, object> { ["stage"] = "platforms" });
                Platforms.Enrich(result.Rooms, ticket, home);

                // the rooms have already gone out per planet; the last line carries the metadata
                // and the per-lobby platform/host map instead of repeating every room
                var platforms = new Dictionary<string, Dictionary<string, string>>();
                foreach (var room in result.Rooms)
                    platforms[room.Lobby.ToString(CultureInfo.InvariantCulture)] = new Dictionary<string, string>
                    {
                        ["platform"] = room.Platform ?? "",
                        ["host"] = room.Host ?? "",
                    };

                Say(new Dictionary<string, object>
                {
                    ["final"] = 1,
                    ["planets"] = result.Planets,
                    ["skipped"] = result.Skipped,
                    ["self"] = result.Self,
                    ["selfLobby"] = selfLobby,
                    ["steamPings"] = pings ?? new Dictionary<string, int>(),
                    ["platforms"] = platforms,
                    ["error"] = result.Error,
                });
                return result.Error == null ? 0 : 1;
            }
            catch (Exception e)
            {
                Say(new Dictionary<string, object>
                {
                    ["final"] = 1,
                    ["planets"] = 0,
                    ["error"] = e.GetBaseException().Message,
                });
                return 1;
            }
            finally
            {
                Steam.Stop();     // SteamAPI_Shutdown, so the Steam client sees this process go
            }
        }

        static void Say(Dictionary<string, object> message) => Say(Json.Serialize(message));

        /// <summary>One line, flushed at once: the manager reads the pipe while this runs.</summary>
        static void Say(string line)
        {
            Console.Out.WriteLine(line);
            Console.Out.Flush();
        }
    }
}
