using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.Text;
using System.Threading;
using System.Web.Script.Serialization;

namespace Hd2Qd.LobbyBrowser
{
    /// <summary>The scan's transport, and only that: a request out to a process of its own, the
    /// Json lines it writes parsed back as they arrive.
    ///
    /// Steam treats every process that initialises Steamworks for an App ID as part of that game:
    /// its processes are listed for the app, and Steam's Stop (the button in the library, or the
    /// close in the game's own window) ends them. Initialising it in the manager would make the
    /// manager — and with it this window, and whatever deploy it is in the middle of — part of
    /// Helldivers 2, to be closed with the game. The process that takes that identity lives for
    /// one scan, answers, and exits, so the worst a Stop can take is one scan; src/ScanCommand.cs
    /// says what it runs.
    ///
    /// Who starts it is injected as Launch: the manager's run_command (Quick Deploy 0.27.0 and
    /// later) in the plugin, the stand-alone program restarted with --scan otherwise. Nothing
    /// here writes a program to disk.</summary>
    internal static class Helper
    {
        /// <summary>When the scan last said anything: the reader writes it, the watchdog reads
        /// it, on two threads.</summary>
        sealed class Beat { internal volatile int At = Environment.TickCount; }

        /// <summary>Given the request, a process that has already received it: the manager
        /// writes run_command's standard input and closes it, the stand-alone program does the
        /// same for its own copy. Null when the manager has no run_command.</summary>
        internal static Func<string, Process> Launch;

        const int TimeoutSeconds = 180;
        static readonly JavaScriptSerializer Json = new JavaScriptSerializer { MaxJsonLength = int.MaxValue };

        internal static ScanResult Scan(string home, Filters filters, string lang,
            Action<string> stage, Action<int, int> progress, Action<List<Room>, int, string, string> rooms,
            Action<Process> started = null,
            Action<Dictionary<string, Dictionary<string, string>>> updates = null)
        {
            var result = new ScanResult();
            if (Launch == null)
            {
                result.Error = Words.Get(lang, "needs_027");
                return result;
            }

            var request = Json.Serialize(new Dictionary<string, object>
            {
                ["lang"] = lang,
                ["home"] = home ?? "",
                ["filters"] = filters.ToJson(),
            });
            var errors = new StringBuilder();
            var errorLock = new object();       // the reader thread appends, this thread reads
            Process process = null;
            try
            {
                process = Launch(request);
                if (process == null)
                {
                    result.Error = Words.F(lang, "helper_failed", "the process did not start");
                    return result;
                }
                started?.Invoke(process);         // the caller may keep it, to end the scan with the tab
                try
                {
                    process.ErrorDataReceived += (s, e) => { if (e.Data != null) lock (errorLock) errors.AppendLine(e.Data); };
                    process.BeginErrorReadLine();
                }
                catch { }         // stderr not redirected by this manager: no diagnostics, same scan

                // a scan that hangs, or one Steam ended, must not hold the window: it is killed
                // after TimeoutSeconds of silence, not of total run time — a long scan talks the
                // whole way, so a cap on the whole scan ended honest scans mid-way.
                var beat = new Beat();
                var watchdog = new Thread(() =>
                {
                    try
                    {
                        while (!process.HasExited)
                        {
                            Thread.Sleep(1000);
                            if (unchecked(Environment.TickCount - beat.At) > TimeoutSeconds * 1000)
                            {
                                process.Kill();
                                return;
                            }
                        }
                    }
                    catch { }
                }) { IsBackground = true };
                watchdog.Start();

                string line;
                var answered = false;         // the scan process said final (or failed): stop waiting
                var progressed = false;       // it had begun: Steam was up and planets were asked
                while ((line = process.StandardOutput.ReadLine()) != null)
                {
                    beat.At = Environment.TickCount;      // anything it says counts as activity
                    var message = Parse(line);
                    if (message == null) continue;
                    // a Json array comes back as an ArrayList, not a List<object>
                    if (message.ContainsKey("ready"))
                    {
                        progressed = true;                  // it is up; what follows is the scan
                    }
                    else if (message.TryGetValue("stage", out var where) && where != null && stage != null)
                    {
                        progressed = true;
                        stage(Convert.ToString(where));
                    }
                    else if (message.TryGetValue("progress", out var p) && p is System.Collections.IList pair && pair.Count == 2)
                    {
                        progressed = true;
                        if (progress != null) progress(Convert.ToInt32(pair[0]), Convert.ToInt32(pair[1]));
                    }
                    else if (message.TryGetValue("rooms", out var batch) && batch is System.Collections.IList list)
                    {
                        // one planet's rooms, not the answer: hand them on and keep reading
                        progressed = true;
                        var parsed = new List<Room>();
                        foreach (var item in list)
                            if (item is Dictionary<string, object> d)
                            {
                                var room = Room.FromJson(d);
                                room.Dress(lang);                    // the words the list shows, in this language
                                parsed.Add(room);
                                result.Rooms.Add(room);              // the full set, for callers that wait for final
                            }
                        var planet = message.TryGetValue("planet", out var id) && id != null ? Convert.ToInt32(id) : 0;
                        var selfLobby = message.TryGetValue("selfLobby", out var mine) && mine != null ? Convert.ToString(mine) : "";
                        var self = message.TryGetValue("self", out var me) && me != null ? Convert.ToString(me) : "";
                        rooms?.Invoke(parsed, planet, selfLobby, self);
                    }
                    else if (message.TryGetValue("updates", out var upd) && upd is Dictionary<string, object> updateMap)
                    {
                        progressed = true;
                        if (updates != null) updates(ParseMap(updateMap));
                    }
                    else if (message.ContainsKey("final"))
                    {
                        answered = true;
                        Read(result, message, new List<object>(), lang);
                        // rooms came in batches before PlayFab named their hosts; the final line
                        // carries that map, so fold it back for every caller of Scan (the CLI
                        // prints result.Rooms; the window merges its own rows in Finish).
                        ApplyPlatforms(result, lang);
                        if (message.TryGetValue("error", out var why) && !string.IsNullOrEmpty(Convert.ToString(why)))
                            result.Error = Convert.ToString(why);
                    }
                    else if (message.TryGetValue("error", out var error) && !string.IsNullOrEmpty(Convert.ToString(error)))
                    {
                        // an error does not throw away the planets already received
                        answered = true;
                        result.Error = Convert.ToString(error);
                    }
                }
                process.WaitForExit(5000);

                // No answer at all: Steam ended the process (its Stop ends what it counts as the
                // game, and a scan is such a thing), or the program failed before it could speak.
                // Steam's own banner on stderr is not an error to show a player.
                if (result.Error == null && !answered)
                    result.Error = progressed
                        ? Words.Get(lang, "helper_stopped")
                        : Words.F(lang, "helper_nothing", Exit(process, errors, errorLock));
            }
            catch (Exception e)
            {
                result.Error = Words.F(lang, "helper_failed", e.Message);
            }
            finally
            {
                try { process?.Dispose(); } catch { }
            }
            return result;
        }

        /// <summary>Why the scan said nothing: its exit code, and whatever it wrote to stderr
        /// that is not Steam's own banner. The async reader may still be appending, so the text
        /// is copied under the same lock.</summary>
        static string Exit(Process process, StringBuilder errors, object errorLock)
        {
            var said = new List<string>();
            string raw;
            lock (errorLock) raw = errors.ToString();
            foreach (var line in raw.Split('\n'))
            {
                var text = line.Trim();
                if (text == "" || text.StartsWith("Setting breakpad minidump") || text.StartsWith("SteamInternal_SetMinidumpSteamID")) continue;
                said.Add(text);
            }
            var code = "";
            try { if (process.HasExited) code = "exit " + process.ExitCode; } catch { }
            var detail = string.Join(" ", said.ToArray());
            return detail != "" ? detail : code != "" ? code : "no answer";
        }

        static Dictionary<string, object> Parse(string line)
        {
            if (string.IsNullOrWhiteSpace(line) || line[0] != '{') return null;
            try { return Json.Deserialize<Dictionary<string, object>>(line); }
            catch { return null; }
        }

        static void Read(ScanResult result, Dictionary<string, object> message, System.Collections.IList rooms, string lang)
        {
            if (message.TryGetValue("planets", out var planets) && planets != null)
                result.Planets = Convert.ToInt32(planets);
            if (message.TryGetValue("skipped", out var skipped) && skipped != null)
                result.Skipped = Convert.ToInt32(skipped);
            if (message.TryGetValue("self", out var self) && self != null)
                result.Self = Convert.ToString(self);
            if (message.TryGetValue("selfLobby", out var mine) && mine != null)
                result.SelfLobby = Convert.ToString(mine);
            if (message.TryGetValue("steamPings", out var pings) && pings is Dictionary<string, object> table)
                foreach (var pair in table)
                    if (pair.Value != null && int.TryParse(Convert.ToString(pair.Value), out var ms) && ms > 0)
                        result.SteamPings[pair.Key] = ms;
            if (message.TryGetValue("platforms", out var plats) && plats is Dictionary<string, object> byLobby)
                foreach (var pair in ParseMap(byLobby))
                    result.Platforms[pair.Key] = pair.Value;
            foreach (var item in rooms)
                if (item is Dictionary<string, object> d)
                {
                    var room = Room.FromJson(d);
                    room.Dress(lang);                       // the words the list shows, in this language
                    result.Rooms.Add(room);
                }
        }

        static Dictionary<string, Dictionary<string, string>> ParseMap(Dictionary<string, object> byLobby)
        {
            var map = new Dictionary<string, Dictionary<string, string>>(StringComparer.OrdinalIgnoreCase);
            foreach (var pair in byLobby)
                if (pair.Value is Dictionary<string, object> fields)
                {
                    var values = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
                    foreach (var field in fields)
                        values[field.Key] = field.Value != null ? Convert.ToString(field.Value) : "";
                    map[pair.Key] = values;
                }
            return map;
        }

        /// <summary>Apply a per-lobby platform/host map (final or incremental) to the rooms that
        /// arrived in earlier batches.</summary>
        internal static void ApplyMap(IEnumerable<Room> rooms, Dictionary<string, Dictionary<string, string>> map, string lang)
        {
            if (map == null) return;
            foreach (var room in rooms)
                if (map.TryGetValue(room.Lobby.ToString(CultureInfo.InvariantCulture), out var fields))
                {
                    if (fields.TryGetValue("platform", out var platform)) room.Platform = platform ?? "";
                    if (fields.TryGetValue("host", out var host) && string.IsNullOrEmpty(room.Host)) room.Host = host ?? "";
                    if (fields.TryGetValue("resolved", out var resolved) && (resolved == "1" || resolved == "true")) room.HostResolved = true;
                    room.Dress(lang);
                }
        }

        /// <summary>Apply the final per-lobby platform/host map to the rooms that arrived in
        /// earlier batches. Kept as its own step so every consumer of Scan sees enriched data —
        /// the CLI reads result.Rooms directly, while the window merges its separately built
        /// rows in Finish.</summary>
        internal static void ApplyPlatforms(ScanResult result, string lang)
        {
            ApplyMap(result.Rooms, result.Platforms, lang);
            foreach (var room in result.Rooms) room.HostResolved = true;
        }

    }
}
