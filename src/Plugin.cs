using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Windows;

namespace Hd2Qd.LobbyBrowser
{
    /// <summary>A plugin of HD2 Mod Quick Deploy: HD2LobbyBrowser's public lobby list as a window
    /// of the manager. The manager finds the one public class named Plugin in an HD2QD.*.dll and
    /// calls it by name; nothing is shared with it but strings, numbers, bools, delegates and
    /// Json shapes.</summary>
    public static class Plugin
    {
        /// <summary>The contract's version. A plugin of another one is refused.</summary>
        public const int Api = 2;

        /// <summary>"window": opened from the card (Open). It becomes a tab of the manager's
        /// window when Quick Deploy 0.25.0 passes host["tab"], a window otherwise.</summary>
        public const string Kind = "window";

        public static string Title(string lang) => Words.Get(lang, "title");

        public static string Summary(string lang) => Words.Get(lang, "summary");

        // this plugin's tab, while it is open: Open shows it again instead of making another
        static Action showTab;

        /// <summary>Kind "window": the card's Open. host["tab"](title, content, closed) shows the
        /// content as a tab of the manager's window (Quick Deploy 0.25.0 and later); a manager
        /// without it gets a window with its own frame from host["window"](title, content).</summary>
        public static void Open(Window owner, Dictionary<string, object> host)
        {
            // the scan never runs here: the manager starts it in a process of its own
            // (Quick Deploy 0.27.0 and later; src/Helper.cs)
            if (host != null && host.TryGetValue("run_command", out var run)
                && run is Func<string, string, string[], string, Process> runs)
                Helper.Launch = request => runs("HD2QD.LobbyBrowser.dll", "scan", new string[0], request);
            if (showTab != null) { showTab(); return; }
            showTab = BrowserWindow.Show(owner, host, () => showTab = null);
        }

        /// <summary>Optional: commands added to the manager's command line, as rows of [name,
        /// help]. A name the manager has itself is left out.</summary>
        public static readonly string[][] Commands =
        {
            new[] { "lobbies", "print the public Helldivers 2 lobbies" },
        };
        /// <summary>Optional, with Commands: 0 done, 1 refused, 2 a wrong command line.</summary>
        public static int Run(string command, string[] args, TextWriter output, Dictionary<string, object> host)
        {
            if (command == "scan") return ScanCommand.Run();   // run_command's own, never in Commands
            var lang = Words.Lang(host) ?? "en";
            var home = host != null && host.TryGetValue("home", out var h) ? h as string : null;
            if (host == null || !host.TryGetValue("run_command", out var run)
                || !(run is Func<string, string, string[], string, Process> runs))
            {
                output.WriteLine(Words.Get(lang, "needs_027"));
                return 1;
            }
            Helper.Launch = request => runs("HD2QD.LobbyBrowser.dll", "scan", new string[0], request);
            var filters = new Filters();
            var result = Helper.Scan(home, filters, lang, null, null, null);
            if (result.Error != null)
            {
                output.WriteLine(result.Error);
                return 1;
            }
            output.WriteLine("#\t" + string.Join("\t", new[]
            {
                Words.Get(lang, "col_planet"), Words.Get(lang, "col_front"), Words.Get(lang, "col_diff"),
                Words.Get(lang, "col_members"), Words.Get(lang, "col_mission"), Words.Get(lang, "col_region"),
                Words.Get(lang, "col_host"), Words.Get(lang, "col_age"),
            }));
            var n = 0;
            foreach (var room in result.Rooms)
                output.WriteLine(++n + "\t" + string.Join("\t", new[]
                {
                    room.PlanetText, room.FrontText, room.DifficultyText, room.MembersText,
                    room.MissionText, room.RegionText, room.HostText, room.AgeText,
                }));
            output.WriteLine(result.Planets == 0
                ? Words.F(lang, "found_world", result.Rooms.Count)
                : Words.F(lang, "found", result.Rooms.Count, result.Planets));
            return 0;
        }
    }
}
