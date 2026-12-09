using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Text;
using System.Threading;
using System.Web.Script.Serialization;

namespace Hd2Qd.LobbyBrowser
{
    /// <summary>Runs the scan in a small helper program, never in this process.
    ///
    /// Steam treats every process that initialises Steamworks for an App ID as part of that game:
    /// its processes are listed for the app, and Steam's Stop (the button in the library, or the
    /// close in the game's own window) ends them. Initialising it here would make the manager —
    /// and with it this window, and whatever deploy it is in the middle of — part of Helldivers 2,
    /// to be closed with the game. The helper takes that identity instead: it lives for one scan,
    /// answers, and exits, so the worst a Stop can take is one scan.
    ///
    /// The helper is this plugin's own file, embedded in the DLL (HD2QD.LobbyBrowser.Helper.exe,
    /// a 64-bit .NET Framework program, as steam_api64.dll is 64-bit) and written to the
    /// manager's settings folder on first use.</summary>
    internal static class Helper
    {
        /// <summary>When the helper last said anything: the reader writes it, the watchdog reads
        /// it, on two threads.</summary>
        sealed class Beat { internal volatile int At = Environment.TickCount; }

        const string Resource = "HD2QD.LobbyBrowser.Helper.exe";
        const int TimeoutSeconds = 180;
        static readonly JavaScriptSerializer Json = new JavaScriptSerializer { MaxJsonLength = int.MaxValue };

        internal static ScanResult Scan(string home, Filters filters, string lang,
            Action<string> stage, Action<int, int> progress, Action<List<Room>, int, string> rooms,
            Action<Process> started = null)
        {
            var result = new ScanResult();
            string exe;
            try
            {
                exe = Ensure(home);
            }
            catch (Exception e)
            {
                result.Error = Words.F(lang, "helper_failed", e.Message);
                return result;
            }

            var request = Json.Serialize(new Dictionary<string, object>
            {
                ["lang"] = lang,
                ["home"] = home ?? "",
                ["filters"] = filters.ToJson(),
            });
            var errors = new StringBuilder();
            Process process = null;
            try
            {
                process = Process.Start(new ProcessStartInfo
                {
                    FileName = exe,
                    WorkingDirectory = Path.GetDirectoryName(exe),
                    UseShellExecute = false,
                    CreateNoWindow = true,
                    RedirectStandardInput = true,
                    RedirectStandardOutput = true,
                    RedirectStandardError = true,
                    StandardOutputEncoding = Encoding.UTF8,
                    StandardErrorEncoding = Encoding.UTF8,
                });
                if (process == null)
                {
                    result.Error = Words.F(lang, "helper_failed", "the process did not start");
                    return result;
                }
                started?.Invoke(process);         // the caller may keep it, to end the scan with the tab
                process.ErrorDataReceived += (s, e) => { if (e.Data != null) errors.AppendLine(e.Data); };
                process.BeginErrorReadLine();
                process.StandardInput.Write(request);
                process.StandardInput.Close();

                // a helper that hangs, or one Steam ended, must not hold the window: it is killed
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
                var answered = false;         // the helper said final (or failed): stop waiting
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
                        rooms?.Invoke(parsed, planet, selfLobby);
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
                        : Words.F(lang, "helper_nothing", Exit(process, errors));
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

        /// <summary>Why the helper said nothing: its exit code, and whatever it wrote to stderr
        /// that is not Steam's own banner.</summary>
        static string Exit(Process process, StringBuilder errors)
        {
            var said = new List<string>();
            foreach (var line in errors.ToString().Split('\n'))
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
                foreach (var pair in byLobby)
                    if (pair.Value is Dictionary<string, object> fields)
                    {
                        var values = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
                        foreach (var field in fields)
                            values[field.Key] = field.Value != null ? Convert.ToString(field.Value) : "";
                        result.Platforms[pair.Key] = values;
                    }
            foreach (var item in rooms)
                if (item is Dictionary<string, object> d)
                {
                    var room = Room.FromJson(d);
                    room.Dress(lang);                       // the words the list shows, in this language
                    result.Rooms.Add(room);
                }
        }

        /// <summary>Apply the final per-lobby platform/host map to the rooms that arrived in
        /// earlier batches. Kept as its own step so every consumer of Scan sees enriched data —
        /// the CLI reads result.Rooms directly, while the window merges its separately built
        /// rows in Finish.</summary>
        internal static void ApplyPlatforms(ScanResult result, string lang)
        {
            foreach (var room in result.Rooms)
                if (result.Platforms.TryGetValue(room.Lobby.ToString(CultureInfo.InvariantCulture), out var fields))
                {
                    if (fields.TryGetValue("platform", out var platform)) room.Platform = platform ?? "";
                    if (fields.TryGetValue("host", out var host) && string.IsNullOrEmpty(room.Host)) room.Host = host ?? "";
                    room.Dress(lang);
                }
        }

        /// <summary>The helper of this version, written beside the manager's settings when it is
        /// not there yet (or is another version's). Old helpers are removed.</summary>
        static string Ensure(string home)
        {
            var directory = Files.Folder(home);
            Directory.CreateDirectory(directory);
            var version = typeof(Helper).Assembly.GetName().Version.ToString(3);
            var exe = Path.Combine(directory, "HD2QD.LobbyBrowser.Helper." + version + ".exe");

            var assembly = typeof(Helper).Assembly;
            using (var resource = assembly.GetManifestResourceStream(Resource))
            {
                if (resource == null) throw new InvalidOperationException(Resource + " is not in this plugin");
                var length = (int)resource.Length;
                if (File.Exists(exe) && new FileInfo(exe).Length == length) return exe;
                var temporary = exe + ".tmp";
                using (var file = File.Create(temporary)) resource.CopyTo(file);
                if (File.Exists(exe)) File.Delete(exe);
                File.Move(temporary, exe);
            }

            foreach (var old in Directory.GetFiles(directory, "HD2QD.LobbyBrowser.Helper.*.exe"))
                if (!string.Equals(old, exe, StringComparison.OrdinalIgnoreCase))
                {
                    try { File.Delete(old); } catch { }
                }
            return exe;
        }
    }
}
