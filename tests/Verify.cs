using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Runtime.Versioning;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;

namespace Hd2Qd.Verify
{
    /// <summary>Checks a built plugin against the contract in docs/plugin-authors.md of
    /// hd2qd-plugins, then runs one live scan through its own Run command. Usage:
    /// Verify.exe &lt;HD2QD.*.dll&gt; [--offline|--scan|--run-scan]; --offline skips the live scan
    /// (the scan command is still started once with a request it must refuse, which needs no
    /// Steam), --scan runs the scan command here and prints the lines it wrote, nothing else,
    /// --run-scan calls the plugin's public Run("scan") entry point and exits with its code.</summary>
    static class Verify
    {
        static int _failed;
        static int _skipped;
        // ScanCommand.Read's two failures, told apart by these words: a request refused, and
        // one that never arrived
        const string NotJson = "the request is not valid JSON";
        const string NoRequest = "no request on standard input";
        static readonly string[] Framework =
        {
            "mscorlib", "System", "System.Core", "System.Runtime", "System.Web.Extensions",
            "PresentationCore", "PresentationFramework", "WindowsBase", "System.Xaml", "System.Xml",
            "System.Drawing", "System.Data", "System.Configuration", "System.Net.Http", "System.Web",
        };

        static void Check(string what, bool ok, string detail = "")
        {
            Console.WriteLine((ok ? "PASS  " : "FAIL  ") + what + (detail != "" ? "  [" + detail + "]" : ""));
            if (!ok) _failed++;
        }

        /// <summary>Runs the scan command where a manager's run_command runs it: in a process of
        /// its own, with the request on standard input and the answer printed line by line.
        /// Run() sets Console.InputEncoding, and net48 reopens Console.In on the process's own
        /// standard input when it does — so the request must arrive there, which is also the
        /// contract's own shape. --scan therefore hands it to one more copy of this program
        /// (--scan-stdin, the process run_command would have started). Usage: Verify.exe
        /// &lt;dll&gt; --scan</summary>
        static int ProbeScan(string dll)
        {
            // a request piped in is the one to ask (how run_command starts it); none at all is
            // fine too, this mode must be runnable from a bare command line
            var request = Console.IsInputRedirected ? Console.In.ReadToEnd().Trim() : "";
            if (request == "") request = "{\"lang\":\"zh-CN\",\"home\":\"" + Home().Replace("\\", "/")
                + "\",\"filters\":{\"planets\":[],\"difficulties\":[],\"publicOnly\":true}}";
            var process = StartScan(Assembly.GetEntryAssembly().Location, "--scan-stdin", dll, request);
            if (process == null) { Check("scan command runs", false, "the scan process did not start"); return 1; }
            process.ErrorDataReceived += (s, e) => { if (e.Data != null) Console.WriteLine("      err: " + e.Data); };
            process.BeginErrorReadLine();
            var text = Finish(process, process.StandardOutput.ReadToEndAsync(), 150000);
            foreach (var line in text.Split('\n'))
                if (line.Trim() != "") Console.WriteLine(line.TrimEnd());
            Console.WriteLine("      exit=" + process.ExitCode);
            Check("scan command answers ready and final",
                text.Contains("\"ready\"") && text.Contains("\"final\""));
            return _failed == 0 ? 0 : 1;
        }

        /// <summary>The scan command in this process, reading the request the --scan process wrote
        /// to its standard input — the request still on the pipe, because Run reopens it. Its
        /// lines go out one by one, as the manager reads them.</summary>
        static int ScanHere(string dll)
        {
            var asm = Assembly.LoadFrom(dll);
            var type = asm.GetType("Hd2Qd.LobbyBrowser.ScanCommand");
            var run = type != null ? type.GetMethod("Run", BindingFlags.NonPublic | BindingFlags.Static) : null;
            if (run == null) { Console.WriteLine("FAIL  ScanCommand.Run missing"); return 1; }
            var answer = new StringWriter();
            var shown = Console.Out;
            var code = 1;
            try
            {
                Console.SetOut(answer);
                code = (int)run.Invoke(null, null);
            }
            finally { Console.SetOut(shown); }
            foreach (var line in answer.ToString().Split('\n'))
                if (line.Length > 0) Console.WriteLine(line);
            return code;
        }

        /// <summary>The scan through the plugin's real entry point: Plugin.Run("scan", …) in this
        /// process, with the request on standard input — the call run_command makes in the
        /// manager's child, not a stand-in for it. Exits with the command's own return code.</summary>
        static int RunScanHere(string dll)
        {
            var asm = Assembly.LoadFrom(dll);
            var plugin = asm.GetType("Hd2Qd.LobbyBrowser.Plugin");
            var run = plugin != null ? plugin.GetMethod("Run", BindingFlags.Public | BindingFlags.Static) : null;
            if (run == null) { Console.WriteLine("FAIL  Plugin.Run missing"); return 2; }
            return (int)run.Invoke(null, new object[] { "scan", new string[0], Console.Out, null });
        }

        /// <summary>A preset written and read back: the file the window keeps its filters in.
        /// Two of them, one with planets, a mission hash and a sort, so the Json round trip is
        /// what is checked — not just that the type exists.</summary>
        static void CheckPresets(Assembly asm)
        {
            try
            {
                var type = asm.GetType("Hd2Qd.LobbyBrowser.Preset");
                var store = asm.GetType("Hd2Qd.LobbyBrowser.Presets");
                if (type == null || store == null) { Check("presets round trip", false, "Preset/Presets missing"); return; }
                var listType = typeof(List<>).MakeGenericType(type);
                var list = (System.Collections.IList)Activator.CreateInstance(listType);

                var one = Activator.CreateInstance(type, true);
                type.GetField("Name", BindingFlags.NonPublic | BindingFlags.Instance).SetValue(one, "深夜刷样本");
                ((System.Collections.IList)type.GetField("Planets", BindingFlags.NonPublic | BindingFlags.Instance).GetValue(one)).Add(92);
                ((System.Collections.IList)type.GetField("MissionNames", BindingFlags.NonPublic | BindingFlags.Instance).GetValue(one)).Add("传播民主");
                ((System.Collections.IList)type.GetField("Regions", BindingFlags.NonPublic | BindingFlags.Instance).GetValue(one)).Add("AS");
                ((System.Collections.IList)type.GetField("Regions", BindingFlags.NonPublic | BindingFlags.Instance).GetValue(one)).Add("EU");
                type.GetField("Difficulty", BindingFlags.NonPublic | BindingFlags.Instance).SetValue(one, 7);
                type.GetField("SortDesc", BindingFlags.NonPublic | BindingFlags.Instance).SetValue(one, true);
                var mapExField = type.GetField("MapExcludes", BindingFlags.NonPublic | BindingFlags.Instance);
                var varExField = type.GetField("VarExcludes", BindingFlags.NonPublic | BindingFlags.Instance);
                var tagIncField = type.GetField("TagIncludes", BindingFlags.NonPublic | BindingFlags.Instance);
                var tagExField = type.GetField("TagExcludes", BindingFlags.NonPublic | BindingFlags.Instance);
                var missionNamesField = type.GetField("MissionNames", BindingFlags.NonPublic | BindingFlags.Instance);
                var crossField = type.GetField("Cross", BindingFlags.NonPublic | BindingFlags.Instance);
                var platformsField = type.GetField("Platforms", BindingFlags.NonPublic | BindingFlags.Instance);
                var randMinField = type.GetField("RandMin", BindingFlags.NonPublic | BindingFlags.Instance);
                var randMaxField = type.GetField("RandMax", BindingFlags.NonPublic | BindingFlags.Instance);
                if (mapExField != null) ((System.Collections.IList)mapExField.GetValue(one)).Add(3);
                if (varExField != null) ((System.Collections.IList)varExField.GetValue(one)).Add("jet");
                if (tagIncField != null) ((System.Collections.IList)tagIncField.GetValue(one)).Add("a1b2c3d4");
                if (tagExField != null) ((System.Collections.IList)tagExField.GetValue(one)).Add("e5f6a7b8");
                if (platformsField != null) { ((System.Collections.IList)platformsField.GetValue(one)).Add("steam"); ((System.Collections.IList)platformsField.GetValue(one)).Add("unknown"); }
                crossField?.SetValue(one, "only");
                randMinField?.SetValue(one, 5);
                randMaxField?.SetValue(one, 30);
                list.Add(one);

                var two = Activator.CreateInstance(type, true);
                type.GetField("Name", BindingFlags.NonPublic | BindingFlags.Instance).SetValue(two, "East only");
                type.GetField("SosOnly", BindingFlags.NonPublic | BindingFlags.Instance).SetValue(two, true);
                list.Add(two);

                var home = Path.Combine(Home(), "presets-" + Guid.NewGuid().ToString("N"));
                var flags = BindingFlags.NonPublic | BindingFlags.Static;
                var saved = store.GetMethod("Save", flags).Invoke(null, new object[] { home, list }) as string;
                var back = store.GetMethod("Load", flags).Invoke(null, new object[] { home }) as System.Collections.IList;
                var first = back != null && back.Count == 2 ? back[0] : null;
                var name = first != null ? (string)type.GetField("Name", BindingFlags.NonPublic | BindingFlags.Instance).GetValue(first) : null;
                var difficulty = first != null ? (int)type.GetField("Difficulty", BindingFlags.NonPublic | BindingFlags.Instance).GetValue(first) : -1;
                var planets = first != null ? ((System.Collections.IList)type.GetField("Planets", BindingFlags.NonPublic | BindingFlags.Instance).GetValue(first)).Count : -1;
                var regionCount = first != null ? ((System.Collections.IList)type.GetField("Regions", BindingFlags.NonPublic | BindingFlags.Instance).GetValue(first)).Count : -1;
                var sos = back != null && back.Count == 2 ? (bool)type.GetField("SosOnly", BindingFlags.NonPublic | BindingFlags.Instance).GetValue(back[1]) : false;
                var savedMapEx = first != null && mapExField != null
                    ? ((System.Collections.IList)mapExField.GetValue(first)).Cast<object>().ToArray() : new object[0];
                var savedVarEx = first != null && varExField != null
                    ? ((System.Collections.IList)varExField.GetValue(first)).Cast<object>().ToArray() : new object[0];
                var triPreset = savedMapEx.SequenceEqual(new object[] { 3 })
                    && savedVarEx.SequenceEqual(new object[] { "jet" });
                // V33: the random join's age range is part of a preset; an older file gets 1/15
                var randMin = first != null && randMinField != null ? (int)randMinField.GetValue(first) : -1;
                var randMax = first != null && randMaxField != null ? (int)randMaxField.GetValue(first) : -1;
                var savedMissionNames = first != null && missionNamesField != null
                    ? ((System.Collections.IList)missionNamesField.GetValue(first)).Cast<object>().ToArray() : new object[0];
                var savedTagInc = first != null && tagIncField != null
                    ? ((System.Collections.IList)tagIncField.GetValue(first)).Cast<object>().ToArray() : new object[0];
                var savedTagEx = first != null && tagExField != null
                    ? ((System.Collections.IList)tagExField.GetValue(first)).Cast<object>().ToArray() : new object[0];
                var savedCross = first != null && crossField != null ? (string)crossField.GetValue(first) : null;
                var savedPlatforms = first != null && platformsField != null
                    ? ((System.Collections.IList)platformsField.GetValue(first)).Cast<object>().ToArray() : new object[0];
                var v35Preset = savedMissionNames.SequenceEqual(new object[] { "传播民主" })
                    && savedTagInc.SequenceEqual(new object[] { "a1b2c3d4" })
                    && savedTagEx.SequenceEqual(new object[] { "e5f6a7b8" })
                    && savedPlatforms.SequenceEqual(new object[] { "steam", "unknown" })
                    && savedCross == "only";
                var fromJson = type.GetMethod("FromJson", BindingFlags.NonPublic | BindingFlags.Static);
                var legacy = fromJson?.Invoke(null, new object[] { new Dictionary<string, object> { ["name"] = "old" } });
                var legacyPlatforms = legacy != null && platformsField != null
                    ? ((System.Collections.IList)platformsField.GetValue(legacy)).Count : -1;
                var legacyMin = legacy != null && randMinField != null ? (int)randMinField.GetValue(legacy) : -1;
                var legacyMax = legacy != null && randMaxField != null ? (int)randMaxField.GetValue(legacy) : -1;
                var legacyCross = legacy != null && crossField != null ? (string)crossField.GetValue(legacy) : null;
                Check("presets round trip", saved == null && back != null && back.Count == 2 && name == "深夜刷样本"
                    && difficulty == 7 && planets == 1 && regionCount == 2 && sos && triPreset
                    && randMin == 5 && randMax == 30 && legacyMin == 1 && legacyMax == 15
                    && v35Preset && legacyCross == "" && legacyPlatforms == 0,
                    "saved=" + (saved ?? "ok") + " count=" + (back == null ? -1 : back.Count) + " tri=" + triPreset
                    + " rand=" + randMin + "/" + randMax + " legacy=" + legacyMin + "/" + legacyMax
                    + " v35=" + v35Preset + " legacyCross=" + (legacyCross ?? "null"));
            }
            catch (Exception e)
            {
                Check("presets round trip", false, (e.InnerException ?? e).Message);
            }
        }

        /// <summary>V33: the random join's pool — the age range in minutes over rooms whose Age is
        /// in seconds, this player's own lobby left out — and its pick: the freshest batch, then
        /// the lower ping (250 for one Steam did not answer), then the fewer players.</summary>
        static void CheckRandomJoin(Assembly asm)
        {
            try
            {
                var type = asm.GetType("Hd2Qd.LobbyBrowser.RandomJoin", false);
                var roomType = asm.GetType("Hd2Qd.LobbyBrowser.Room", false);
                var flags = BindingFlags.NonPublic | BindingFlags.Static;
                var pick = type?.GetMethod("Pick", flags);
                var pool = type?.GetMethod("Pool", flags);
                var normalize = type?.GetMethod("Normalize", flags);
                if (pick == null || pool == null || normalize == null || roomType == null)
                { Check("random join pools and picks", false, "RandomJoin missing"); return; }
                var instance = BindingFlags.NonPublic | BindingFlags.Instance;
                var loadoutProp = roomType.GetProperty("Loadout", BindingFlags.Public | BindingFlags.Instance);
                object Room(ulong lobby, long age, int members, int? ping, bool loadout = false)
                {
                    var room = Activator.CreateInstance(roomType, true);
                    roomType.GetField("Lobby", instance).SetValue(room, lobby);
                    roomType.GetField("Age", instance).SetValue(room, age);
                    roomType.GetField("Members", instance).SetValue(room, members);
                    roomType.GetField("Ping", instance).SetValue(room, ping);
                    loadoutProp?.SetValue(room, loadout);
                    return room;
                }
                var listType = typeof(List<>).MakeGenericType(roomType);
                System.Collections.IList Rooms(params object[] rooms)
                {
                    var list = (System.Collections.IList)Activator.CreateInstance(listType);
                    foreach (var room in rooms) list.Add(room);
                    return list;
                }
                ulong Picked(System.Collections.IList rooms, int min, int max, string self)
                {
                    var room = pick.Invoke(null, new object[] { rooms, min, max, self });
                    return room == null ? 0 : (ulong)roomType.GetField("Lobby", instance).GetValue(room);
                }
                int Pooled(System.Collections.IList rooms, int min, int max, string self) =>
                    ((System.Collections.ICollection)pool.Invoke(null, new object[] { rooms, min, max, self })).Count;

                var a = Room(1, 60, 1, 100);
                var b = Room(2, 70, 2, 50);
                var c = Room(3, 90, 1, null);
                var d = Room(4, 300, 1, 10);
                var self = Room(5, 65, 1, 1);
                var all = Rooms(a, b, c, d, self);
                var withSelf = Picked(all, 1, 15, "5");
                var swapped = Picked(all, 15, 1, "5");
                var poolOut = Pooled(all, 1, 15, "5");
                var poolIn = Pooled(all, 1, 15, "");
                var none = Picked(Rooms(d), 0, 1, "5");
                var x = Room(6, 100, 3, 50);
                var y = Room(7, 100, 1, 50);
                var fewer = Picked(Rooms(x, y), 1, 15, "");
                // V36: min = -1 selects loadout rooms only; their age is ignored (none in
                // 0-60 min), the pick skips the 30 s age batch and goes straight to ping/members.
                var ldOld = Room(10, 500, 1, 20, true);
                var ldFresh = Room(11, 10, 1, 80, true);
                var ldSelf = Room(12, -1, 1, 1, true);
                var ldPlain = Room(13, 300, 1, 5, false);
                var ldRooms = Rooms(ldOld, ldFresh, ldSelf, ldPlain);
                var ldPool = Pooled(ldRooms, -1, 15, "12");
                var ldPoolClamped = Pooled(ldRooms, -5, 15, "12");
                var ldPick = Picked(ldRooms, -1, 15, "12");
                var ldInAge = Pooled(ldRooms, 0, 60, "12");
                var normArgs = new object[] { -5, 99 };
                normalize.Invoke(null, normArgs);
                var normSwap = new object[] { 15, -5 };
                normalize.Invoke(null, normSwap);
                var ldOk = ldPool == 2 && ldPoolClamped == 2 && ldPick == 10 && ldInAge == 1
                    && (int)normArgs[0] == -1 && (int)normArgs[1] == 60
                    && (int)normSwap[0] == 0 && (int)normSwap[1] == 15;
                Check("random join pools and picks",
                    withSelf == 2 && swapped == 2 && poolOut == 4 && poolIn == 5 && none == 0 && fewer == 7 && ldOk,
                    "self=" + withSelf + " swapped=" + swapped + " pool=" + poolOut + "/" + poolIn +
                    " none=" + none + " fewer=" + fewer + " loadout=" + ldPool + "/" + ldPoolClamped + "/" + ldPick + "/" + ldInAge
                    + " norm=" + normArgs[0] + "/" + normArgs[1] + " swap=" + normSwap[0] + "/" + normSwap[1]);
            }
            catch (Exception e)
            {
                Check("random join pools and picks", false, (e.InnerException ?? e).Message);
            }
        }

        /// <summary>The mission names V32 added and the map type the 7.2.0 patch renamed,
        /// asked through the tables the filters read.</summary>
        static void CheckData(Assembly asm)
        {
            var names = new Dictionary<string, string[]>
            {
                ["0001c101"] = new[] { "击沉舰队航母", "Sink the Fleet Carrier" },
                ["026fbf14"] = new[] { "取回宝贵数据", "Retrieve Valuable Data" },
                ["28dc0896"] = new[] { "摧毁指挥所", "Destroy Command Post" },
                ["a3e68742"] = new[] { "发射洲际弹道导弹", "Launch ICBM" },
                ["c17a6e70"] = new[] { "传播民主", "Spread Democracy" },
                ["c62342f1"] = new[] { "紧急撤离", "Emergency Evacuation" },
                ["cf059878"] = new[] { "击沉舰队航母", "Sink the Fleet Carrier" },
            };
            var flags = BindingFlags.NonPublic | BindingFlags.Static;
            try
            {
                var tables = asm.GetType("Hd2Qd.LobbyBrowser.Tables");
                if (tables == null) { Check("v32 mission names answer", false, "Tables missing"); return; }
                var mission = tables.GetMethod("Mission", flags);
                var mapType = tables.GetMethod("MapTypeName", flags);
                if (mission == null) { Check("v32 mission names answer", false, "Tables.Mission missing"); return; }
                var wrong = new List<string>();
                foreach (var kv in names)
                {
                    var zh = (string)mission.Invoke(null, new object[] { kv.Key, "zh-CN" });
                    var en = (string)mission.Invoke(null, new object[] { kv.Key, "en" });
                    if (zh != kv.Value[0] || en != kv.Value[1]) wrong.Add(kv.Key + "=" + zh + "/" + en);
                }
                Check("v32 mission names answer", wrong.Count == 0, string.Join(",", wrong));
                // V33: a broken planets.json costs its own table only. LoadAll is the seam: the
                // real text for every other name, "{" for the planet table.
                var loadAll = tables.GetMethod("LoadAll", flags);
                var read = tables.GetMethod("Read", flags);
                var planet = tables.GetMethod("Planet", flags);
                var sector = tables.GetMethod("Sector", flags);
                string Map3() => mapType == null ? "Tables.MapTypeName missing"
                    : (string)mapType.Invoke(null, new object[] { 3, "zh-CN" }) + "/" + (string)mapType.Invoke(null, new object[] { 3, "en" });
                if (loadAll == null || read == null || planet == null || sector == null)
                    Check("tables survive a broken planet table", false, "Tables.LoadAll missing");
                else
                {
                    var real = (Func<string, string>)(name => (string)read.Invoke(null, new object[] { name }));
                    try
                    {
                        loadAll.Invoke(null, new object[] { (Func<string, string>)(name => name == "Data.planets.json" ? "{" : real(name)) });
                        var planet1 = (string)planet.Invoke(null, new object[] { 1, "en" });
                        var sector1 = (string)sector.Invoke(null, new object[] { 1, "en" });
                        var named = (string)mission.Invoke(null, new object[] { "c17a6e70", "en" });
                        var map = Map3();
                        Check("tables survive a broken planet table",
                            planet1 == "" && sector1 == "" && named == "Spread Democracy" && map == "特大城市/Megacity",
                            "planet=" + planet1 + " sector=" + sector1 + " mission=" + named + " map=" + map);
                    }
                    finally
                    {
                        loadAll.Invoke(null, new object[] { real });   // every later check reads the real tables
                    }
                    var restored = (string)planet.Invoke(null, new object[] { 1, "en" });
                    Check("the real planet table answers again", !string.IsNullOrEmpty(restored), restored);
                }
                var map3 = Map3();
                Check("map type 3 is a megacity", map3 == "特大城市/Megacity", map3);
            }
            catch (Exception e)
            {
                Check("v32 mission names answer", false, (e.InnerException ?? e).Message);
            }
        }

        /// <summary>Files.SaveText writes whole: the file appears, an old one is replaced, and
        /// the temporary never stays behind — not even when the replace itself fails.</summary>
        static void CheckFiles(Assembly asm)
        {
            try
            {
                var files = asm.GetType("Hd2Qd.LobbyBrowser.Files");
                var save = files?.GetMethod("SaveText", BindingFlags.NonPublic | BindingFlags.Static);
                if (save == null) { Check("files are saved whole", false, "Files.SaveText missing"); return; }
                var home = Path.Combine(Home(), "files-" + Guid.NewGuid().ToString("N"));
                var path = Path.Combine(home, "lobbybrowser", "note.txt");
                Directory.CreateDirectory(Path.GetDirectoryName(path));
                File.WriteAllText(path, "old");
                save.Invoke(null, new object[] { path, "new" });
                var replaced = File.ReadAllText(path) == "new" && !File.Exists(path + ".tmp");
                var fresh = Path.Combine(home, "lobbybrowser", "fresh.txt");
                save.Invoke(null, new object[] { fresh, "made" });
                var created = File.Exists(fresh) && File.ReadAllText(fresh) == "made";
                // a failed write (the target is a directory) must take its temporary with it
                var blocked = Path.Combine(home, "lobbybrowser", "blocked");
                Directory.CreateDirectory(blocked);
                var threw = false;
                try { save.Invoke(null, new object[] { blocked, "x" }); }
                catch (TargetInvocationException) { threw = true; }
                var clean = threw && !File.Exists(blocked + ".tmp");
                Check("files are saved whole", replaced && created && clean,
                    "replaced=" + replaced + " created=" + created + " threw=" + threw + " clean=" + clean);
            }
            catch (Exception e)
            {
                Check("files are saved whole", false, (e.InnerException ?? e).Message);
            }
        }

        /// <summary>V31/V32: the packet's primary objective, the names inferred from it, and the
        /// name the player saves for a mission the tables do not know.</summary>
        static void CheckMissionFeature(Assembly asm)
        {
            var flags = BindingFlags.NonPublic | BindingFlags.Static;
            try
            {
                // an 80-character packet: front 03, difficulty 07, hash 01c642ad, one objective
                var chars = new char[80];
                for (var i = 0; i < chars.Length; i++) chars[i] = '0';
                var fields = new Dictionary<int, string>
                {
                    [0] = "f3", [20] = "03", [22] = "07", [52] = "01c642ad", [62] = "01", [64] = "0291dd0a",
                };
                foreach (var kv in fields)
                    for (var i = 0; i < kv.Value.Length; i++) chars[kv.Key + i] = kv.Value[i];
                var packet = asm.GetType("Hd2Qd.LobbyBrowser.Packet");
                var parse = packet?.GetMethod("Parse", flags);
                if (parse == null || parse.GetParameters().Length != 5)
                    Check("packet carries the primary objective", false, "Packet.Parse(packet, front, difficulty, hash, objective) missing");
                else
                {
                    var args = new[] { (object)new string(chars), 0, 0, "", "" };
                    parse.Invoke(null, args);
                    Check("packet carries the primary objective",
                        (int)args[1] == 3 && (int)args[2] == 7 && (string)args[3] == "01c642ad" && (string)args[4] == "0291dd0a",
                        "front=" + args[1] + " diff=" + args[2] + " hash=" + args[3] + " objective=" + args[4]);
                }

                var tables = asm.GetType("Hd2Qd.LobbyBrowser.Tables");
                var mission = tables?.GetMethod("Mission", flags);
                var missionFor = tables?.GetMethod("MissionFor", flags);
                if (missionFor == null || mission == null)
                    Check("objective infers the mission name", false, "Tables.MissionFor missing");
                else
                {
                    var zh = new[] { (object)"deadbeef", "0291dd0a", "zh-CN", false };
                    var en = new[] { (object)"deadbeef", "0291dd0a", "en", false };
                    var known = new[] { (object)"01c642ad", "0291dd0a", "zh-CN", true };
                    var zhName = (string)missionFor.Invoke(null, zh);
                    var enName = (string)missionFor.Invoke(null, en);
                    var knownName = (string)missionFor.Invoke(null, known);
                    Check("objective infers the mission name",
                        zhName == "启用石油开采" && (bool)zh[3] && enName == "Enable Oil Extraction" && (bool)en[3]
                        && knownName == "破坏补给基地" && !(bool)known[3],
                        zhName + "/" + zh[3] + " " + enName + "/" + en[3] + " " + knownName + "/" + known[3]);
                }

                var store = asm.GetType("Hd2Qd.LobbyBrowser.MissionNames");
                var save = store?.GetMethod("Save", flags);
                var load = store?.GetMethod("Load", flags);
                if (save == null || load == null || mission == null)
                    Check("custom mission name round trip", false, "MissionNames.Save/Load missing");
                else
                {
                    var home = Path.Combine(Home(), "missions-" + Guid.NewGuid().ToString("N"));
                    var error = save.Invoke(null, new object[] { home, "deadbeef", "zh-CN", "测试任务" }) as string;
                    var path = Path.Combine(home, "lobbybrowser", "mission_names_custom.json");
                    var text = File.Exists(path) ? File.ReadAllText(path) : "";
                    var count = (int)load.Invoke(null, new object[] { home });
                    var zhName = (string)mission.Invoke(null, new object[] { "deadbeef", "zh-CN" });
                    // a name saved in one language still shows in the other
                    var enName = (string)mission.Invoke(null, new object[] { "deadbeef", "en" });
                    var badHash = save.Invoke(null, new object[] { home, "deadbee", "zh-CN", "x" }) as string;
                    var badName = save.Invoke(null, new object[] { home, "deadbeef", "zh-CN", "   " }) as string;
                    Check("custom mission name round trip",
                        error == null && text.Contains("deadbeef") && text.Contains("测试任务") && count > 0
                        && zhName == "测试任务" && enName == "测试任务",
                        "saved=" + (error ?? "ok") + " file=" + File.Exists(path) + " merged=" + count
                        + " zh=" + zhName + " en=" + enName);
                    Check("custom mission name rejects a bad hash or an empty name", badHash != null && badName != null,
                        "hash=" + (badHash ?? "accepted") + " name=" + (badName ?? "accepted"));
                    var longZh = save.Invoke(null, new object[] { home, "deadbeef", "zh-CN", new string('测', 41) }) as string;
                    var longEn = save.Invoke(null, new object[] { home, "deadbeef", "en", new string('x', 61) }) as string;
                    Check("custom mission name rejects an over-cap name", longZh != null && longEn != null,
                        "zh=" + (longZh ?? "accepted") + " en=" + (longEn ?? "accepted"));
                    try { Directory.Delete(home, true); } catch { }
                }
            }
            catch (Exception e)
            {
                Check("mission names", false, (e.InnerException ?? e).Message);
            }
        }

        /// <summary>Select all and invert touch only the rows the search shows — inverting a
        /// search for one item must not flip the rest. Both languages name the two buttons.</summary>
        static void CheckPicker(Assembly asm)
        {
            try
            {
                var type = asm.GetType("Hd2Qd.LobbyBrowser.Picker");
                var itemType = asm.GetType("Hd2Qd.LobbyBrowser.Picker+Item");
                var words = asm.GetType("Hd2Qd.LobbyBrowser.Words");
                if (type == null || itemType == null || words == null)
                { Check("picker all and invert", false, "Picker/Item/Words missing"); return; }
                var choose = type.GetMethod("Choose", BindingFlags.NonPublic | BindingFlags.Static);
                var list = (System.Collections.IList)Activator.CreateInstance(
                    typeof(List<>).MakeGenericType(itemType));
                var on = itemType.GetField("On", BindingFlags.NonPublic | BindingFlags.Instance);
                var text = itemType.GetField("Text", BindingFlags.NonPublic | BindingFlags.Instance);
                foreach (var name in new[] { "West", "East", "North" })
                {
                    var item = Activator.CreateInstance(itemType, true);
                    text.SetValue(item, name);
                    list.Add(item);
                }
                choose.Invoke(null, new object[] { list, "", true });
                var allOn = list.Cast<object>().All(i => (bool)on.GetValue(i));
                choose.Invoke(null, new object[] { list, "east", false });
                var values = list.Cast<object>().Select(i => (bool)on.GetValue(i)).ToArray();
                var invert = values.SequenceEqual(new[] { true, false, true });
                var get = words.GetMethod("Get", BindingFlags.Public | BindingFlags.Static);
                var zh = (string)get.Invoke(null, new object[] { "zh-CN", "filter_all" });
                var en = (string)get.Invoke(null, new object[] { "en", "filter_invert" });
                var flags = BindingFlags.NonPublic | BindingFlags.Static;
                var exclusive = type.GetMethod("ApplyExclusive", flags);
                var key = itemType.GetField("Key", BindingFlags.NonPublic | BindingFlags.Instance);
                var four = (System.Collections.IList)Activator.CreateInstance(
                    typeof(List<>).MakeGenericType(itemType));
                for (var i = 0; i < 4; i++)
                {
                    var item = Activator.CreateInstance(itemType, true);
                    key.SetValue(item, i.ToString(System.Globalization.CultureInfo.InvariantCulture));
                    on.SetValue(item, true);
                    four.Add(item);
                }
                bool[] State() => four.Cast<object>().Select(i => (bool)on.GetValue(i)).ToArray();
                exclusive?.Invoke(null, new object[] { four, "0", four[0] });
                var onlyAll = State().SequenceEqual(new[] { true, false, false, false });
                on.SetValue(four[0], true);
                on.SetValue(four[2], true);
                exclusive?.Invoke(null, new object[] { four, "0", four[2] });
                var onlySpecific = State().SequenceEqual(new[] { false, false, true, false });
                var chooseAll = type.GetMethod("ChooseAll", flags);
                var bulk = (System.Collections.IList)Activator.CreateInstance(
                    typeof(List<>).MakeGenericType(itemType));
                for (var i = 0; i < 4; i++)
                {
                    var item = Activator.CreateInstance(itemType, true);
                    key.SetValue(item, i.ToString(System.Globalization.CultureInfo.InvariantCulture));
                    bulk.Add(item);
                }
                on.SetValue(bulk[2], true);
                chooseAll?.Invoke(null, new object[] { bulk, "", true, "0" });
                var bulkAll = bulk.Cast<object>().Select(i => (bool)on.GetValue(i)).SequenceEqual(new[] { true, false, false, false });
                chooseAll?.Invoke(null, new object[] { bulk, "", false, "0" });
                var bulkInvert = bulk.Cast<object>().Select(i => (bool)on.GetValue(i)).SequenceEqual(new[] { false, true, true, true });
                var root = Path.GetFullPath(Path.Combine(Path.GetDirectoryName(asm.Location), "..", "src"));
                var page = File.ReadAllText(Path.Combine(root, "BrowserWindow.cs"));
                var allAny = (string)get.Invoke(null, new object[] { "zh-CN", "diff_any" }) == "所有难度"
                    && (string)get.Invoke(null, new object[] { "en", "diff_any" }) == "All difficulties";
                var cycle = type.GetMethod("Cycle", flags);
                var chooseTri = type.GetMethod("ChooseTri", flags);
                var stateField = itemType.GetField("State", BindingFlags.NonPublic | BindingFlags.Instance);
                var tri = (System.Collections.IList)Activator.CreateInstance(
                    typeof(List<>).MakeGenericType(itemType));
                foreach (var name in new[] { "a", "b", "c", "d" })
                {
                    var item = Activator.CreateInstance(itemType, true);
                    text.SetValue(item, name);
                    tri.Add(item);
                }
                chooseTri?.Invoke(null, new object[] { tri, "a", 2 });
                var triStates = stateField == null ? new int[0]
                    : tri.Cast<object>().Select(i => (int)stateField.GetValue(i)).ToArray();
                var triScoped = triStates.SequenceEqual(new[] { 2, 0, 0, 0 });
                var cycles = cycle != null && (int)cycle.Invoke(null, new object[] { 0 }) == 1
                    && (int)cycle.Invoke(null, new object[] { 1 }) == 2
                    && (int)cycle.Invoke(null, new object[] { 2 }) == 0;
                var ui = File.ReadAllText(Path.Combine(root, "Ui.xaml"));
                var pickerSrc = File.ReadAllText(Path.Combine(root, "Picker.cs"));
                var chromeSrc = File.ReadAllText(Path.Combine(root, "Chrome.cs"));
                var pageSrc2 = File.ReadAllText(Path.Combine(root, "BrowserWindow.cs"));
                var presetSrc = File.ReadAllText(Path.Combine(root, "PresetView.cs"));
                var themeSrc = File.ReadAllText(Path.Combine(root, "Theme.cs"));
                var nightOps = !pickerSrc.Contains("FontSize = 11")
                    && chromeSrc.Contains("internal static void Name(")
                    && chromeSrc.Contains("AutomationProperties.SetName")
                    && chromeSrc.Contains("AutomationProperties.SetAutomationId")
                    && pageSrc2.Contains("Chrome.Name(") && presetSrc.Contains("Chrome.Name(")
                    && !themeSrc.Contains("\"#FF000000\"");
                var enText = File.ReadAllText(Path.Combine(root, "Lang", "en.json"));
                var zhText = File.ReadAllText(Path.Combine(root, "Lang", "zh-CN.json"));
                var triContracts = ui.Contains("x:Key=\"TriTick\"") && ui.Contains("Value=\"{x:Null}\"")
                    && pickerSrc.Contains("IsThreeState = triState")
                    && enText.Contains("\"filter_exclude\"") && zhText.Contains("\"filter_exclude\"");
                Check("picker all and invert", allOn && invert && zh == "全选" && en == "Invert"
                    && onlyAll && onlySpecific && allAny && page.Contains("exclusiveKey: \"0\"")
                    && cycles && triScoped && triContracts && bulkAll && bulkInvert && nightOps,
                    "all=" + allOn + " invert=" + invert + " zh=" + zh + " en=" + en +
                    " exclusive=" + onlyAll + "/" + onlySpecific + " found=" + (exclusive != null) +
                    " state=" + string.Join(",", State().Select(v => v ? "1" : "0")) + " allAny=" + allAny +
                    " cycle=" + cycles + " scoped=" + triScoped + " triUI=" + triContracts +
                    " bulk=" + bulkAll + "/" + bulkInvert + " nightOps=" + nightOps);
            }
            catch (Exception e)
            {
                Check("picker all and invert", false, (e.InnerException ?? e).Message);
            }
        }

        /// <summary>Crossplay flag on a room, fallback mission name, the tag column shape and
        /// new tag UI wiring (the old follow interface is gone).</summary>
        static void CheckV35Features(Assembly asm)
        {
            try
            {
                var flags = BindingFlags.NonPublic | BindingFlags.Static;
                var inst = BindingFlags.NonPublic | BindingFlags.Instance;
                var roomType = asm.GetType("Hd2Qd.LobbyBrowser.Room");
                var tables = asm.GetType("Hd2Qd.LobbyBrowser.Tables");
                var pageType = asm.GetType("Hd2Qd.LobbyBrowser.LobbyPage");
                if (roomType == null || tables == null || pageType == null)
                { Check("v34/v35 follows and filters", false, "Room/Tables/LobbyPage missing"); return; }
                var room = Activator.CreateInstance(roomType, true);
                roomType.GetField("Crossplay", inst).SetValue(room, "0");
                var json = (Dictionary<string, object>)roomType.GetMethod("ToJson", inst).Invoke(room, null);
                var parsedRoom = roomType.GetMethod("FromJson", flags).Invoke(null, new object[] { json });
                var crossOk = Equals(json["crossplay"], "0")
                    && Equals(roomType.GetField("Crossplay", inst).GetValue(parsedRoom), "0");
                var mission = tables.GetMethod("Mission", flags);
                var zh5b = (string)mission.Invoke(null, new object[] { "5b633ea7", "zh-CN" });
                var en5b = (string)mission.Invoke(null, new object[] { "5b633ea7", "en" });
                var nameOk = zh5b == "中和异常遗物" && en5b == "NEUTRALIZE ANOMALOUS ARTIFACTS";
                var cols = (double[])pageType.GetField("Columns", flags).GetValue(null);
                var heads = (string[])pageType.GetField("Heads", flags).GetValue(null);
                var aligned = (bool[])pageType.GetField("AlignRight", flags).GetValue(null);
                var numeric = (bool[])pageType.GetField("Numeric", flags).GetValue(null);
                var sorts = pageType.GetField("SortOf", flags).GetValue(null) as Array;
                var shapeOk = cols.Length == 13 && heads.Length == 13 && aligned.Length == 13
                    && numeric.Length == 13 && sorts != null && sorts.Length == 13 && heads[11] == "col_tag"
                    && Math.Abs(cols[11] - 1.0) < 0.0001 && Math.Abs(cols[8] - 0.32) < 0.0001;
                var rowXaml = pageType.GetProperty("Row", flags)?.GetValue(null) as string ?? "";
                var root = Path.GetFullPath(Path.Combine(Path.GetDirectoryName(asm.Location), "..", "src"));
                var page = File.ReadAllText(Path.Combine(root, "BrowserWindow.cs"));
                var pickerText = File.ReadAllText(Path.Combine(root, "Picker.cs"));
                var enText = File.ReadAllText(Path.Combine(root, "Lang", "en.json"));
                var zhText = File.ReadAllText(Path.Combine(root, "Lang", "zh-CN.json"));
                var keys = new[]
                {
                    "col_tag", "filter_tag_all", "filter_tag_tri_n", "tip_tags", "tag_pick", "tag_count",
                    "tag_empty_library", "tag_no_id", "tag_add_tip", "tag_add_search", "tag_add_create", "tag_add_full",
                    "tag_edit_title", "tag_edit_duplicate", "tag_delete", "tag_delete_confirm", "tag_delete_yes",
                    "tag_export", "tag_import", "tag_export_title", "tag_import_title", "tag_exported", "tag_export_failed",
                    "tag_import_summary", "tag_import_merge", "tag_import_replace", "tag_import_merged", "tag_import_replaced",
                    "tag_import_failed", "tag_import_too_many", "tag_import_truncated", "tag_import_skipped",
                    "tag_import_upstream_note", "tag_import_preset_failed", "tag_import_delete_failed",
                    "filter_cross_all", "cross_off", "cross_tip_now",
                    "cross_tip", "cross_only", "cross_exclude", "filter_mission_n",
                };
                var wordsOk = keys.All(k => enText.Contains("\"" + k + "\"") && zhText.Contains("\"" + k + "\""));
                var goneKeys = new[]
                {
                    "col_follow", "follows_open", "tip_follows", "filter_follow_all", "filter_follow_tri_n",
                    "filter_mission_tri_n", "filter_cross_only", "filter_cross_exclude", "cross_pick", "tag_unfollow",
                };
                var goneOk = goneKeys.All(k => !enText.Contains("\"" + k + "\"") && !zhText.Contains("\"" + k + "\""));
                var captureAt = page.IndexOf("chip.CaptureMouse();", StringComparison.Ordinal);
                var lineAt = page.IndexOf("line = new Border", StringComparison.Ordinal);
                var wired = page.Contains("void PickTags()") && page.Contains("void OpenTagCard(")
                    && !page.Contains("void ShowMigrationPrompt()") && page.Contains("void SyncCrossButton()")
                    && page.Contains("string FinishUpstreamImport(") && page.Contains("Tags.ReadImport(")
                    && page.Contains("Tags.Matches(_tags, room, _tagSel, _tagEx)")
                    && page.Contains("room.Crossplay == \"0\"")
                    && !page.Contains("void PickFollows()") && !page.Contains("void PickFollowTag(")
                    && !page.Contains("void PickCross()") && !page.Contains("Follows.")
                    && rowXaml.Contains("{Binding TagText}") && rowXaml.Contains("{Binding TagShow}")
                    && rowXaml.Contains("{Binding TagAdd}") && rowXaml.Contains("Tag='tag'")
                    && rowXaml.Contains("Tag='tagadd'") && rowXaml.Contains("{Binding TagMoreText}")
                    && page.Contains("allowInvert: false") && pickerText.Contains("allowInvert && !string.IsNullOrEmpty(invert)")
                    && page.Contains("LastChildFill = false")
                    && page.Contains("rowBorder.MouseEnter += (s, e) => edit.Visibility = Visibility.Visible;")
                    && page.Contains("rowBorder.MouseLeave += (s, e) => edit.Visibility = Visibility.Hidden;")
                    && page.Contains("Background = Brushes.Transparent, Child = row")
                    && page.Contains("OnRowTagAddClick") && page.Contains("Mouse.MouseUpEvent")
                    && rowXaml.Contains("Tag='tagadd' Text='{Binding TagAddText}'")
                    && !rowXaml.Contains("<Button Tag='tagadd'") && rowXaml.Contains("TextDecorations")
                    && lineAt > 0 && captureAt > lineAt
                    && page.Contains("Foreground = Theme.B(\"TapeInk\"), Opacity = 0.55")
                    && !page.Contains("remove.Foreground = Theme.B(\"Red\")")
                    && page.Contains("remove.FontSize = 14")
                    && page.Contains("remove.FontWeight = FontWeights.Bold")
                    && page.Contains("var deleteArmed = false;") && page.Contains("delete.Style = Theme.S(\"Danger\")")
                    && !page.Contains("void ShowDelete(")
                    && rowXaml.Contains("Height='20' HorizontalAlignment='Left'")
                    && rowXaml.Contains("DataTrigger Binding='{Binding TagMoreText}' Value=''")
                    && page.Contains("var swatches = new WrapPanel");
                Check("v34/v35 follows and filters",
                    crossOk && nameOk && shapeOk && wordsOk && goneOk && wired,
                    "cross=" + crossOk + " name=" + zh5b + "/" + en5b + " shape=" + shapeOk
                    + " words=" + wordsOk + " gone=" + goneOk + " wired=" + wired);
            }
            catch (Exception e)
            {
                Check("v34/v35 follows and filters", false, (e.InnerException ?? e).Message);
            }
        }

        /// <summary>PlayFab platform answers: a cached entry carries the host name back to a
        /// repeat scan, and only a real DataObject maps to a platform, while transient failures
        /// are left uncached.</summary>
        static void CheckPlatforms(Assembly asm)
        {
            var flags = BindingFlags.NonPublic | BindingFlags.Static;
            var inst = BindingFlags.NonPublic | BindingFlags.Instance;
            try
            {
                var platforms = asm.GetType("Hd2Qd.LobbyBrowser.Platforms");
                var roomType = asm.GetType("Hd2Qd.LobbyBrowser.Room");
                var enrich = platforms?.GetMethod("Enrich", flags);
                var save = platforms?.GetMethod("Save", flags);
                var load = platforms?.GetMethod("Load", flags);
                var fromAnswer = platforms?.GetMethod("FromAnswer", flags);
                if (platforms == null || roomType == null || enrich == null || save == null || load == null)
                { Check("platform cache keeps the host name", false, "Platforms missing"); return; }

                object RoomWith(string entity, string host, string platform)
                {
                    var room = Activator.CreateInstance(roomType, true);
                    roomType.GetField("HostEntity", inst).SetValue(room, entity);
                    roomType.GetField("Host", inst).SetValue(room, host);
                    roomType.GetField("Platform", inst).SetValue(room, platform);
                    return room;
                }
                var listType = typeof(List<>).MakeGenericType(roomType);
                Func<object, System.Collections.IList> ListOf = one =>
                {
                    var list = (System.Collections.IList)Activator.CreateInstance(listType);
                    list.Add(one);
                    return list;
                };

                // a cache written by an earlier scan: the repeat scan must get platform and host back
                var home = Path.Combine(Home(), "platforms-" + Guid.NewGuid().ToString("N"));
                var dir = Path.Combine(home, "lobbybrowser");
                Directory.CreateDirectory(dir);
                var cachePath = Path.Combine(dir, "platforms.json");
                File.WriteAllText(cachePath, "{\"ABCDEF1234567890\":{\"at\":" + DateTime.UtcNow.Ticks
                    + ",\"p\":\"psn\",\"n\":\"ahe-meow\"}}");
                var hit = RoomWith("ABCDEF1234567890", "", "");
                var kept = RoomWith("ABCDEF1234567890", "existing", "");
                enrich.Invoke(null, new object[] { ListOf(hit), "", home });
                enrich.Invoke(null, new object[] { ListOf(kept), "", home });
                var hitPlatform = (string)roomType.GetField("Platform", inst).GetValue(hit);
                var hitHost = (string)roomType.GetField("Host", inst).GetValue(hit);
                var keptHost = (string)roomType.GetField("Host", inst).GetValue(kept);
                Check("platform cache keeps the host name",
                    hitPlatform == "psn" && hitHost == "ahe-meow" && keptHost == "existing",
                    "platform=" + hitPlatform + " host=" + hitHost + " kept=" + keptHost);

                // Load -> Save must carry the name forward for the next write
                var reloaded = load.Invoke(null, new object[] { home });
                save.Invoke(null, new object[] { home, reloaded });
                var saved = File.ReadAllText(cachePath);
                Check("platform cache writes the host name back", saved.Contains("\"n\":\"ahe-meow\""), saved);

                if (fromAnswer == null)
                { Check("unknown or failed PlayFab profile is not PlayStation", false, "Platforms.FromAnswer missing"); return; }
                Dictionary<string, object> Answer(string kind, string name)
                {
                    var objects = new Dictionary<string, object>();
                    if (kind != null)
                        objects["testament_backing_platform"] = new Dictionary<string, object> { ["DataObject"] = kind };
                    if (name != null)
                        objects["testament_platform_user_name"] = new Dictionary<string, object> { ["DataObject"] = name };
                    return new Dictionary<string, object>
                    {
                        ["data"] = new Dictionary<string, object>
                        {
                            ["Profile"] = new Dictionary<string, object> { ["Objects"] = objects },
                        },
                    };
                }
                Func<int, object, KeyValuePair<string, string>?> Ask = (status, answer) =>
                {
                    var raw = fromAnswer.Invoke(null, new object[] { status, answer });
                    return raw == null ? (KeyValuePair<string, string>?)null : (KeyValuePair<string, string>)raw;
                };
                Func<KeyValuePair<string, string>?, string> Show = p =>
                    p.HasValue ? p.Value.Key + "/" + p.Value.Value : "null";
                var known = Ask(200, Answer("1", "ahe-meow"));
                var psn = Ask(200, Answer("0", null));
                var noPlatform = Ask(200, Answer(null, "ahe-meow"));
                var noName = Ask(200, Answer("4", null));
                var notFound = Ask(404, null);
                var bad = Ask(400, null);
                var limited = Ask(429, null);
                var broken = Ask(500, null);
                var failed = Ask(0, null);
                var tokenField = platforms.GetField("_token", flags);
                tokenField.SetValue(null, "tok");
                var unauth = Ask(401, null);
                var tokenCleared = !unauth.HasValue && tokenField.GetValue(null) == null;
                var ok = known.HasValue && known.Value.Key == "steam" && known.Value.Value == "ahe-meow"
                    && psn.HasValue && psn.Value.Key == "psn" && psn.Value.Value == ""
                    && noPlatform.HasValue && noPlatform.Value.Key == "" && noPlatform.Value.Value == "ahe-meow"
                    && noName.HasValue && noName.Value.Key == "xbox" && noName.Value.Value == ""
                    && notFound.HasValue && notFound.Value.Key == "" && notFound.Value.Value == ""
                    && !bad.HasValue && !limited.HasValue && !broken.HasValue && !failed.HasValue
                    && tokenCleared;
                Check("unknown or failed PlayFab profile is not PlayStation", ok,
                    "known=" + Show(known) + " psn=" + Show(psn) + " noPlatform=" + Show(noPlatform)
                    + " noName=" + Show(noName) + " 404=" + Show(notFound) + " 400=" + Show(bad)
                    + " 429=" + Show(limited) + " 500=" + Show(broken) + " 0=" + Show(failed)
                    + " tokenCleared=" + tokenCleared);
            }
            catch (Exception e)
            {
                Check("platform cache keeps the host name", false, (e.InnerException ?? e).Message);
            }
        }

        /// <summary>The cached PC location is used only while its timestamp is under a week old;
        /// an older, undated or invalid file is not trusted, and a fresh one is read without any
        /// network call.</summary>
        static void CheckLiveLocation(Assembly asm)
        {
            var flags = BindingFlags.NonPublic | BindingFlags.Static;
            try
            {
                var live = asm.GetType("Hd2Qd.LobbyBrowser.Live", false);
                var saved = live?.GetMethod("SavedLocation", flags);
                var locate = live?.GetMethod("Locate", flags);
                if (live == null || saved == null || locate == null)
                {
                    Check("cached location expires after a week", false, "Live.SavedLocation missing");
                    return;
                }
                var home = Path.Combine(Home(), "location-" + Guid.NewGuid().ToString("N"));
                var dir = Path.Combine(home, "lobbybrowser");
                Directory.CreateDirectory(dir);
                var path = Path.Combine(dir, "location.json");
                var now = DateTime.UtcNow;
                Func<double, double, long?, string> json = (lat, lon, at) =>
                    "{\"lat\":" + lat.ToString(System.Globalization.CultureInfo.InvariantCulture)
                    + ",\"lon\":" + lon.ToString(System.Globalization.CultureInfo.InvariantCulture)
                    + (at.HasValue ? ",\"at\":" + at.Value : "") + "}";

                File.WriteAllText(path, json(12.5, 34.5, (now - TimeSpan.FromHours(1)).Ticks));
                var fresh = (double[])saved.Invoke(null, new object[] { path, now });
                File.WriteAllText(path, json(12.5, 34.5, (now - TimeSpan.FromDays(8)).Ticks));
                var stale = (double[])saved.Invoke(null, new object[] { path, now });
                File.WriteAllText(path, json(12.5, 34.5, null));
                var undated = (double[])saved.Invoke(null, new object[] { path, now });
                File.WriteAllText(path, json(95, 34.5, now.Ticks));
                var outOfRange = (double[])saved.Invoke(null, new object[] { path, now });
                File.WriteAllText(path, json(12.5, 34.5, now.Ticks));
                var located = (double[])locate.Invoke(null, new object[] { home });
                Check("cached location expires after a week",
                    fresh != null && fresh.Length == 2 && Math.Abs(fresh[0] - 12.5) < 1e-9
                    && Math.Abs(fresh[1] - 34.5) < 1e-9
                    && stale == null && undated == null && outOfRange == null
                    && located != null && located.Length == 2 && Math.Abs(located[0] - 12.5) < 1e-9,
                    "fresh=" + (fresh == null ? "null" : string.Join(",", fresh))
                    + " stale=" + (stale != null) + " undated=" + (undated != null)
                    + " range=" + (outOfRange != null) + " located=" + (located != null));
            }
            catch (Exception e)
            {
                Check("cached location expires after a week", false, (e.InnerException ?? e).Message);
            }
        }

        /// <summary>A failed location lookup is remembered for a few minutes: a scan inside that
        /// window gets null at once instead of waiting on both services again.</summary>
        static void CheckLiveLocationBackoff(Assembly asm)
        {
            var flags = BindingFlags.NonPublic | BindingFlags.Static;
            try
            {
                var live = asm.GetType("Hd2Qd.LobbyBrowser.Live", false);
                var where = live?.GetMethod("Where", flags);
                var missUntil = live?.GetField("_missUntil", flags);
                var here = live?.GetField("_here", flags);
                if (live == null || where == null || missUntil == null || here == null)
                {
                    Check("failed location lookup is remembered", false, "Live._missUntil missing");
                    return;
                }
                var savedHere = here.GetValue(null);
                var savedMiss = missUntil.GetValue(null);
                try
                {
                    here.SetValue(null, null);
                    missUntil.SetValue(null, DateTime.UtcNow.AddMinutes(5));
                    var home = Path.Combine(Home(), "location-empty-" + Guid.NewGuid().ToString("N"));
                    Directory.CreateDirectory(home);
                    var started = DateTime.UtcNow;
                    var missed = (double[])where.Invoke(null, new object[] { home });
                    var elapsed = (DateTime.UtcNow - started).TotalSeconds;
                    Check("failed location lookup is remembered", missed == null && elapsed < 1.0,
                        "missed=" + (missed != null) + " elapsed="
                        + elapsed.ToString("0.00", System.Globalization.CultureInfo.InvariantCulture));
                }
                finally
                {
                    here.SetValue(null, savedHere);
                    missUntil.SetValue(null, savedMiss);
                }
            }
            catch (Exception e)
            {
                Check("failed location lookup is remembered", false, (e.InnerException ?? e).Message);
            }
        }

        /// <summary>A failed war-status fetch backs off for a minute, not the five-minute fresh
        /// window: Fresh stays false after the failure so the next call past the cooldown retries.
        /// The war id is seeded past int.MaxValue so Fetch loops zero times — no network.</summary>
        static void CheckWarBackoff(Assembly asm)
        {
            var flags = BindingFlags.NonPublic | BindingFlags.Static;
            try
            {
                var war = asm.GetType("Hd2Qd.LobbyBrowser.War", false);
                var effects = war?.GetMethod("Effects", flags);
                var fresh = war?.GetMethod("Fresh", flags);
                var fLoaded = war?.GetField("_loaded", flags);
                var fAt = war?.GetField("_at", flags);
                var fUntil = war?.GetField("_until", flags);
                var fWar = war?.GetField("_war", flags);
                var fPlanets = war?.GetField("_planets", flags);
                if (war == null || effects == null || fresh == null || fLoaded == null || fAt == null
                    || fUntil == null || fWar == null || fPlanets == null)
                {
                    Check("war failure backs off a minute, not five", false, "War internals missing");
                    return;
                }
                var savedLoaded = fLoaded.GetValue(null);
                var savedAt = fAt.GetValue(null);
                var savedUntil = fUntil.GetValue(null);
                var savedWar = fWar.GetValue(null);
                var savedPlanets = fPlanets.GetValue(null);
                try
                {
                    var home = Path.Combine(Home(), "war-fail-" + Guid.NewGuid().ToString("N"));
                    Directory.CreateDirectory(home);
                    fLoaded.SetValue(null, false);
                    fAt.SetValue(null, DateTime.MinValue);
                    fUntil.SetValue(null, DateTime.MinValue);
                    fWar.SetValue(null, int.MaxValue);
                    fPlanets.SetValue(null, new Dictionary<int, List<string>>());
                    var before = DateTime.UtcNow;
                    effects.Invoke(null, new object[] { home });
                    var after = DateTime.UtcNow;
                    var at = (DateTime)fAt.GetValue(null);
                    var until = (DateTime)fUntil.GetValue(null);
                    var freshAfterFailure = (bool)fresh.Invoke(null, new object[] { after });
                    var waited = (until - after).TotalSeconds;
                    // once the minute is up, the next call retries instead of serving a 5-minute Fresh
                    fUntil.SetValue(null, DateTime.UtcNow.AddSeconds(-1));
                    effects.Invoke(null, new object[] { home });
                    var retriedUntil = (DateTime)fUntil.GetValue(null);
                    var retried = retriedUntil > after;
                    Check("war failure backs off a minute, not five",
                        !freshAfterFailure && at < before && waited > 50 && waited <= 65 && retried,
                        "fresh=" + freshAfterFailure + " wait="
                        + waited.ToString("0", System.Globalization.CultureInfo.InvariantCulture)
                        + " retried=" + retried);
                }
                finally
                {
                    fLoaded.SetValue(null, savedLoaded);
                    fAt.SetValue(null, savedAt);
                    fUntil.SetValue(null, savedUntil);
                    fWar.SetValue(null, savedWar);
                    fPlanets.SetValue(null, savedPlanets);
                }
            }
            catch (Exception e)
            {
                Check("war failure backs off a minute, not five", false, (e.InnerException ?? e).Message);
            }
        }

        /// <summary>A request with no HTTP answer (timeout, refused, dropped) means the network
        /// is down and stops the war-id probe; a real HTTP error answer is a reply and keeps the
        /// probe going. Checked through the pure classifier, so no network call is made.</summary>
        static void CheckApiStall(Assembly asm)
        {
            var flags = BindingFlags.NonPublic | BindingFlags.Static;
            try
            {
                var war = asm.GetType("Hd2Qd.LobbyBrowser.War", false);
                var classify = war?.GetMethod("NoHttpAnswer", flags);
                if (classify == null)
                {
                    Check("no HTTP answer stops the war-id probe", false, "War.NoHttpAnswer missing");
                    return;
                }
                Func<Exception, bool> ask = e => (bool)classify.Invoke(null, new object[] { e });
                var timeout = ask(new System.Net.WebException("timed out", System.Net.WebExceptionStatus.Timeout));
                var refused = ask(new System.Net.WebException("refused", System.Net.WebExceptionStatus.ConnectFailure));
                var protocol = ask(new System.Net.WebException("not found", null,
                    System.Net.WebExceptionStatus.ProtocolError, new FakeResponse()));
                var parse = ask(new FormatException("bad json"));
                Check("no HTTP answer stops the war-id probe",
                    timeout && refused && !protocol && !parse,
                    "timeout=" + timeout + " refused=" + refused + " protocol=" + protocol + " parse=" + parse);
            }
            catch (Exception e)
            {
                Check("no HTTP answer stops the war-id probe", false, (e.InnerException ?? e).Message);
            }
        }

        sealed class FakeResponse : System.Net.WebResponse
        {
            public override long ContentLength => 0;
            public override string ContentType => "application/json";
            public override Uri ResponseUri => new Uri("http://localhost/");
            public override System.Net.WebHeaderCollection Headers => new System.Net.WebHeaderCollection();
            public override Stream GetResponseStream() => new MemoryStream();
        }

        static List<string> _warProbeCalls = new List<string>();
        static Func<string, KeyValuePair<Dictionary<string, object>, bool>> _warProbe;

        static Dictionary<string, object> WarProbeAnswer(string url, out bool down)
        {
            _warProbeCalls.Add(url);
            var answer = _warProbe(url);
            down = answer.Value;
            return answer.Key;
        }

        /// <summary>A PlayFab backing-platform DataObject that is not an int (text, out of
        /// range, or an unexpected object) leaves the platform unknown instead of throwing
        /// out of the parallel profile loop; the host name is still read.</summary>
        static void CheckPlatformsMalformedKind(Assembly asm)
        {
            var flags = BindingFlags.NonPublic | BindingFlags.Static;
            try
            {
                var platforms = asm.GetType("Hd2Qd.LobbyBrowser.Platforms", false);
                var fromAnswer = platforms?.GetMethod("FromAnswer", flags);
                if (fromAnswer == null)
                {
                    Check("malformed PlayFab platform kind is ignored", false, "Platforms.FromAnswer missing");
                    return;
                }
                Func<object, string> show = value =>
                {
                    var objects = new Dictionary<string, object>
                    {
                        ["testament_backing_platform"] = new Dictionary<string, object> { ["DataObject"] = value },
                        ["testament_platform_user_name"] = new Dictionary<string, object> { ["DataObject"] = "ahe-meow" },
                    };
                    var answer = new Dictionary<string, object>
                    {
                        ["data"] = new Dictionary<string, object>
                        {
                            ["Profile"] = new Dictionary<string, object> { ["Objects"] = objects },
                        },
                    };
                    var raw = fromAnswer.Invoke(null, new object[] { 200, answer });
                    if (raw == null) return "null";
                    var pair = (KeyValuePair<string, string>)raw;
                    return pair.Key + "/" + pair.Value;
                };
                var text = show("not-a-number");
                var range = show("99999999999999999999");
                var obj = show(new Dictionary<string, object>());
                var ok = text == "/ahe-meow" && range == "/ahe-meow" && obj == "/ahe-meow";
                Check("malformed PlayFab platform kind is ignored", ok,
                    "text=" + text + " range=" + range + " obj=" + obj);
            }
            catch (Exception e)
            {
                Check("malformed PlayFab platform kind is ignored", false, (e.InnerException ?? e).Message);
            }
        }

        /// <summary>A war-status effect whose planet index is not an int (non-numeric, out of
        /// range, or an unexpected object) is skipped rather than thrown out of the timer
        /// callback; the valid effects in the same answer still land in the table.</summary>
        static void CheckWarMalformedEffect(Assembly asm)
        {
            var flags = BindingFlags.NonPublic | BindingFlags.Static;
            try
            {
                var war = asm.GetType("Hd2Qd.LobbyBrowser.War", false);
                var tables = asm.GetType("Hd2Qd.LobbyBrowser.Tables", false);
                var fetch = war?.GetMethods(flags).FirstOrDefault(m => m.Name == "Fetch" && m.GetParameters().Length == 3);
                var delType = war?.GetNestedType("UrlGet", BindingFlags.NonPublic);
                var fake = typeof(Verify).GetMethod("WarProbeAnswer", BindingFlags.NonPublic | BindingFlags.Static);
                var effectVariant = tables?.GetField("EffectVariant", flags);
                var effects = effectVariant?.GetValue(null) as Dictionary<string, string>;
                var eid = effects != null && effects.Count > 0 ? effects.Keys.First() : null;
                if (fetch == null || delType == null || fake == null || eid == null)
                {
                    Check("malformed war effect index is skipped", false, "War.Fetch/UrlGet seam or effect table missing");
                    return;
                }
                var get = Delegate.CreateDelegate(delType, fake);
                var list = new List<object>
                {
                    new Dictionary<string, object> { ["index"] = 42, ["galacticEffectId"] = eid },
                    new Dictionary<string, object> { ["index"] = "not-a-number", ["galacticEffectId"] = eid },
                    new Dictionary<string, object> { ["index"] = "99999999999999999999", ["galacticEffectId"] = eid },
                    new Dictionary<string, object> { ["index"] = new Dictionary<string, object>(), ["galacticEffectId"] = eid },
                };
                var table = new Dictionary<string, object> { ["planetActiveEffects"] = list };
                _warProbe = url => new KeyValuePair<Dictionary<string, object>, bool>(table, false);
                _warProbeCalls.Clear();
                var args = new object[] { 801, 0, get };
                var result = (Dictionary<int, List<string>>)fetch.Invoke(null, args);
                var ok = result != null && (int)args[1] == 801 && result.Count == 1
                    && result.ContainsKey(42) && result[42].Contains(effects[eid]);
                Check("malformed war effect index is skipped", ok,
                    "result=" + (result == null ? "null" : string.Join(",", result.Keys)) + " war=" + args[1]);
            }
            catch (Exception e)
            {
                Check("malformed war effect index is skipped", false, (e.InnerException ?? e).Message);
            }
            finally
            {
                _warProbe = null;
                _warProbeCalls.Clear();
            }
        }

        /// <summary>The war-id probe stops only when neither endpoint gave any HTTP answer:
        /// a 404 from one host and a timeout from the other still tries the next war id.</summary>
        static void CheckWarProbePartialDown(Assembly asm)
        {
            var flags = BindingFlags.NonPublic | BindingFlags.Static;
            try
            {
                var war = asm.GetType("Hd2Qd.LobbyBrowser.War", false);
                var fetch = war?.GetMethods(flags).FirstOrDefault(m => m.Name == "Fetch" && m.GetParameters().Length == 3);
                var delType = war?.GetNestedType("UrlGet", BindingFlags.NonPublic);
                var fake = typeof(Verify).GetMethod("WarProbeAnswer", BindingFlags.NonPublic | BindingFlags.Static);
                if (fetch == null || delType == null || fake == null)
                {
                    Check("war probe stops only when both endpoints are down", false, "War.Fetch/UrlGet seam missing");
                    return;
                }
                var get = Delegate.CreateDelegate(delType, fake);
                var table = new Dictionary<string, object> { ["planetActiveEffects"] = new List<object>() };
                Func<Dictionary<string, object>, bool, KeyValuePair<Dictionary<string, object>, bool>> ans =
                    (data, down) => new KeyValuePair<Dictionary<string, object>, bool>(data, down);
                Func<Func<string, KeyValuePair<Dictionary<string, object>, bool>>, object[]> run = answer =>
                {
                    _warProbe = answer;
                    _warProbeCalls.Clear();
                    var args = new object[] { 801, 0, get };
                    var result = (Dictionary<int, List<string>>)fetch.Invoke(null, args);
                    return new object[] { result, args[1], _warProbeCalls.Count };
                };
                Func<string, bool> community = url => url.Contains("helldivers2.dev");

                var partial = run(url =>
                    url.Contains("/801/status")
                        ? (community(url) ? ans(null, false) : ans(null, true))
                        : (community(url) ? ans(table, false) : ans(null, false)));
                var partialOk = partial[0] != null && (int)partial[1] == 802 && (int)partial[2] == 3;

                var reverse = run(url =>
                    url.Contains("/801/status")
                        ? (community(url) ? ans(null, true) : ans(null, false))
                        : (community(url) ? ans(null, false) : ans(table, false)));
                var reverseOk = reverse[0] != null && (int)reverse[1] == 802;

                var down = run(url => ans(null, true));
                var downOk = down[0] == null && (int)down[1] == 0 && (int)down[2] == 2;

                var httpError = run(url =>
                    url.Contains("/801/status") ? ans(null, false)
                    : (community(url) ? ans(table, false) : ans(null, false)));
                var errorOk = httpError[0] != null && (int)httpError[1] == 802 && (int)httpError[2] == 3;

                Check("war probe stops only when both endpoints are down",
                    partialOk && reverseOk && downOk && errorOk,
                    "partial=" + partialOk + " reverse=" + reverseOk + " down=" + downOk + " httpError=" + errorOk);
            }
            catch (Exception e)
            {
                Check("war probe stops only when both endpoints are down", false, (e.InnerException ?? e).Message);
            }
            finally
            {
                _warProbe = null;
                _warProbeCalls.Clear();
            }
        }

        /// <summary>An empty planet table is retried after 30 seconds like an all-zero one,
        /// not treated as fresh for the full five minutes.</summary>
        static void CheckLiveEmptyRetry(Assembly asm)
        {
            var flags = BindingFlags.NonPublic | BindingFlags.Static;
            try
            {
                var live = asm.GetType("Hd2Qd.LobbyBrowser.Live", false);
                var due = live?.GetMethod("Due", flags);
                var fLoaded = live?.GetField("_loaded", flags);
                var fAt = live?.GetField("_at", flags);
                var fUntil = live?.GetField("_until", flags);
                var fCounts = live?.GetField("_counts", flags);
                if (due == null || fLoaded == null || fAt == null || fUntil == null || fCounts == null)
                {
                    Check("empty planet table retries after 30 seconds", false, "Live.Due internals missing");
                    return;
                }
                var savedLoaded = fLoaded.GetValue(null);
                var savedAt = fAt.GetValue(null);
                var savedUntil = fUntil.GetValue(null);
                var savedCounts = fCounts.GetValue(null);
                try
                {
                    var now = DateTime.UtcNow;
                    Func<Dictionary<int, int>, double, bool> ask = (counts, age) =>
                    {
                        fLoaded.SetValue(null, true);
                        fUntil.SetValue(null, DateTime.MinValue);
                        fAt.SetValue(null, now.AddSeconds(-age));
                        fCounts.SetValue(null, counts);
                        return (bool)due.Invoke(null, new object[] { now });
                    };
                    var emptyEarly = ask(new Dictionary<int, int>(), 10);
                    var emptyLate = ask(new Dictionary<int, int>(), 40);
                    var zeroLate = ask(new Dictionary<int, int> { [2] = 0 }, 40);
                    var positiveLate = ask(new Dictionary<int, int> { [2] = 5 }, 40);
                    var positiveOld = ask(new Dictionary<int, int> { [2] = 5 }, 301);
                    var emptyOld = ask(new Dictionary<int, int>(), 301);
                    Check("empty planet table retries after 30 seconds",
                        !emptyEarly && emptyLate && zeroLate && !positiveLate && positiveOld && emptyOld,
                        "empty10=" + emptyEarly + " empty40=" + emptyLate + " zero40=" + zeroLate
                        + " positive40=" + positiveLate + " positive301=" + positiveOld + " empty301=" + emptyOld);
                }
                finally
                {
                    fLoaded.SetValue(null, savedLoaded);
                    fAt.SetValue(null, savedAt);
                    fUntil.SetValue(null, savedUntil);
                    fCounts.SetValue(null, savedCounts);
                }
            }
            catch (Exception e)
            {
                Check("empty planet table retries after 30 seconds", false, (e.InnerException ?? e).Message);
            }
        }

        /// <summary>The accelerator adapter is found by its name: the vendor's own (奇游) or a
        /// generic TUN/TAP name, never an ordinary Ethernet/Wi-Fi adapter.</summary>
        static void CheckPingRoute(Assembly asm)
        {
            var ping = asm.GetType("Hd2Qd.LobbyBrowser.Ping");
            var match = ping != null ? ping.GetMethod("Accelerator", BindingFlags.NonPublic | BindingFlags.Static) : null;
            if (match == null) { Check("accelerator adapter rule", false, "Ping.Accelerator missing"); return; }
            var qiyou = (bool)match.Invoke(null, new object[] { "奇游加速器虚拟网卡" });
            var tap = (bool)match.Invoke(null, new object[] { "TAP-Windows Adapter V9" });
            var lan = (bool)match.Invoke(null, new object[] { "以太网" });
            Check("accelerator adapter rule", qiyou && tap && !lan,
                "qiyou=" + qiyou + " tap=" + tap + " lan=" + lan);
        }

        /// <summary>The scan's process, started the way a manager's run_command starts one: a
        /// program again in <paramref name="mode"/>, the request on its standard input, written and
        /// closed here (the manager does that for the plugin). The argument is built in one place,
        /// so a child that would start without its mode is visible here. Null when it did not
        /// start.</summary>
        static System.Diagnostics.Process StartScan(string exe, string mode, string dll, string request)
        {
            var process = System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo
            {
                FileName = exe,
                Arguments = dll == null ? mode : mode + " \"" + dll + "\"",
                WorkingDirectory = Path.GetDirectoryName(exe),
                UseShellExecute = false,
                CreateNoWindow = true,
                RedirectStandardInput = true,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                StandardOutputEncoding = System.Text.Encoding.UTF8,
                StandardErrorEncoding = System.Text.Encoding.UTF8,
            });
            if (process == null) return null;
            var bytes = System.Text.Encoding.UTF8.GetBytes(request);
            process.StandardInput.BaseStream.Write(bytes, 0, bytes.Length);
            process.StandardInput.BaseStream.Flush();
            process.StandardInput.Close();
            return process;
        }

        /// <summary>A started scan's stdout, waited for bounded: ReadToEnd alone returns only when
        /// the child closes the pipe, i.e. when it has exited, so a timeout after it could never
        /// fire. A child still running at the timeout is killed, as the manager's own watchdog
        /// ends a silent scan.</summary>
        static string Finish(System.Diagnostics.Process process, System.Threading.Tasks.Task<string> pending, int timeout)
        {
            if (!process.WaitForExit(timeout))
            {
                try { process.Kill(); } catch { }
                process.WaitForExit(5000);
            }
            // the pipe closes with the process, so this bound only matters if the pipe is lost
            try { return pending.Wait(5000) ? pending.Result : ""; }
            catch { return ""; }
        }

        /// <summary>The live check's run_command: this program again with --scan, no window. The
        /// request is its standard input, written and closed here (the manager does that for the
        /// plugin); Helper.Scan reads the Json lines it writes. Throws when it cannot start, which
        /// Helper.Scan reports as the scan's error.</summary>
        static System.Diagnostics.Process RunScan(string dll, string request)
        {
            var process = StartScan(Assembly.GetEntryAssembly().Location, "--scan", dll, request);
            if (process == null) throw new InvalidOperationException("the scan did not start");
            return process;
        }

        /// <summary>The scan's request parser, tried offline: a good request names the language,
        /// the player's folder and the filters, bad Json says why — no process is started for
        /// either. Every line the scan writes is flushed at once, because the manager reads the
        /// pipe while the scan runs.</summary>
        static void CheckScanCommand(Assembly asm)
        {
            var flags = BindingFlags.NonPublic | BindingFlags.Static;
            try
            {
                var type = asm.GetType("Hd2Qd.LobbyBrowser.ScanCommand");
                var read = type != null ? type.GetMethod("Read", flags) : null;
                if (read == null || read.GetParameters().Length != 5)
                { Check("scan command reads its request", false, "ScanCommand.Read missing"); return; }
                var good = new object[]
                {
                    "{\"lang\":\"zh-CN\",\"home\":\"C:/tmp\",\"filters\":{\"planets\":[],\"difficulties\":[],\"publicOnly\":true}}",
                    null, null, null, null,
                };
                var ok = (bool)read.Invoke(null, good);
                var lang = good[2] as string;
                var home = good[3] as string;
                var filters = good[1];
                var publicOnly = filters != null && (bool)filters.GetType()
                    .GetField("PublicOnly", BindingFlags.NonPublic | BindingFlags.Instance).GetValue(filters);
                var bad = new object[] { "{", null, null, null, null };
                var refused = !(bool)read.Invoke(null, bad);
                var error = bad[4] as string;
                Check("scan command reads its request",
                    ok && lang == "zh-CN" && home == "C:/tmp" && publicOnly && refused && !string.IsNullOrEmpty(error),
                    "ok=" + ok + " lang=" + lang + " home=" + home + " public=" + publicOnly
                    + " refused=" + refused + " error=" + error);

                var root = Path.GetFullPath(Path.Combine(Path.GetDirectoryName(asm.Location), "..", "src"));
                var file = Path.Combine(root, "ScanCommand.cs");
                if (!File.Exists(file)) { Check("scan command flushes each line", false, "source not found: " + file); return; }
                var source = File.ReadAllText(file);
                Check("scan command flushes each line", source.Contains("Flush()"));
            }
            catch (Exception e)
            {
                Check("scan command reads its request", false, (e.InnerException ?? e).Message);
            }
        }

        /// <summary>The entry point the migration hangs on: Plugin.Run("scan", …) in a process of
        /// its own, the request piped in as run_command writes it. No manager is faked — the child
        /// calls the plugin's public Run itself. Offline the request is one the scan must refuse,
        /// and then none at all — both decided before Steam is asked, so a refusal and a request
        /// that never arrived stay two different answers with no Steam session; live the request
        /// is real, so the scan may fail without Steam, but it must still say ready and final.</summary>
        static void CheckScanEntryPoint(string dll, bool offline)
        {
            var request = offline
                ? "{"
                : "{\"lang\":\"zh-CN\",\"home\":\"" + Home().Replace("\\", "/")
                    + "\",\"filters\":{\"planets\":[],\"difficulties\":[],\"publicOnly\":true}}";
            var what = offline
                ? "Plugin.Run(\"scan\") refuses a broken request in a process of its own"
                : "Plugin.Run(\"scan\") answers in a process of its own";
            var process = StartScan(Assembly.GetEntryAssembly().Location, "--run-scan", dll, request);
            if (process == null) { Check(what, false, "the scan process did not start"); return; }
            process.ErrorDataReceived += (s, e) => { if (e.Data != null) Console.WriteLine("      err: " + e.Data); };
            process.BeginErrorReadLine();
            var text = Finish(process, process.StandardOutput.ReadToEndAsync(), 150000);
            // a scan line can carry hundreds of rooms: echo the framing, not the whole list
            var lines = text.Split('\n').Where(l => l.Trim() != "").Select(l => l.TrimEnd()).ToArray();
            for (var i = 0; i < lines.Length; i++)
                if (i < 6 || i >= lines.Length - 2)
                    Console.WriteLine("      " + (lines[i].Length > 200 ? lines[i].Substring(0, 200) + " …" : lines[i]));
            var ready = text.Contains("\"ready\"");
            var final = text.Contains("\"final\"");
            var error = text.Contains("\"error\"");
            // offline the error must be the refusal, not the no-request answer an empty stdin gets
            Check(what, offline
                    ? final && error && !ready && process.ExitCode == 1 && text.Contains(NotJson)
                    : ready && final,
                "ready=" + ready + " final=" + final + " error=" + error + " exit=" + process.ExitCode
                    + (offline ? " json=" + text.Contains(NotJson) : ""));

            // the same entry point with nothing on standard input: that answer is the other one,
            // so the gate above cannot pass on a request that never reached the child
            if (!offline) return;
            const string blankWhat = "Plugin.Run(\"scan\") answers an empty standard input with no request";
            var blank = StartScan(Assembly.GetEntryAssembly().Location, "--run-scan", dll, "");
            if (blank == null) { Check(blankWhat, false, "the scan process did not start"); return; }
            var blankText = Finish(blank, blank.StandardOutput.ReadToEndAsync(), 150000);
            Console.WriteLine("      " + blankText.Trim());
            Check(blankWhat, blankText.Contains(NoRequest) && !blankText.Contains(NotJson) && blank.ExitCode == 1,
                "no-request=" + blankText.Contains(NoRequest) + " json=" + blankText.Contains(NotJson) + " exit=" + blank.ExitCode);
        }

        /// <summary>The stand-alone build's own scan: the exe restarts itself with --scan, so its
        /// ProcessStartInfo must say so — without the argument the child skips the scan branch,
        /// opens a second window and never answers. The source line is checked wherever the build
        /// ran; the sibling exe, when the build left one beside the DLL, is asked to refuse a
        /// broken request, which proves the argument reaches the scan branch and needs no Steam.</summary>
        static void CheckStandalone(string dll)
        {
            const string sourceCheck = "stand-alone restarts itself with --scan";
            var source = Path.GetFullPath(Path.Combine(Path.GetDirectoryName(dll), "..", "standalone", "Program.cs"));
            if (!File.Exists(source)) { Check(sourceCheck, false, "source not found: " + source); return; }
            var program = File.ReadAllText(source);
            Check(sourceCheck, program.Contains("Arguments = \"--scan\""),
                program.Contains("Arguments = \"--scan\"") ? "" : "SelfScan's ProcessStartInfo has no Arguments = \"--scan\"");

            const string homeCheck = "stand-alone leaves home to the plugin fallback";
            var homeLine = program.Split('\n').FirstOrDefault(l => l.Contains("\"home\""));
            var ownFolder = program.Contains("Environment.GetFolderPath");
            Check(homeCheck, !ownFolder && (homeLine == null || homeLine.Trim().EndsWith("null,")),
                "home line=" + (homeLine == null ? "(none)" : homeLine.Trim()) + " ownFolder=" + ownFolder);

            const string behaviorCheck = "stand-alone scan refuses a broken request";
            var exe = Path.Combine(Path.GetDirectoryName(dll), "HD2QD.LobbyBrowser.exe");
            if (!File.Exists(exe))
            {
                Console.WriteLine("SKIP  " + behaviorCheck + ": " + Path.GetFileName(exe) + " is not beside the DLL");
                _skipped++;
                return;
            }
            var process = StartScan(exe, "--scan", null, "{");
            if (process == null) { Check(behaviorCheck, false, "the scan process did not start"); return; }
            var text = Finish(process, process.StandardOutput.ReadToEndAsync(), 30000);
            var final = text.Contains("\"final\"");
            var error = text.Contains("\"error\"");
            Check(behaviorCheck, final && error && process.ExitCode == 1 && text.Contains(NotJson),
                "final=" + final + " error=" + error + " exit=" + process.ExitCode + " json=" + text.Contains(NotJson));
        }

        /// <summary>Steam's relay latency path: the scan packs four-character POP ids the way
        /// Steam does, groups them by region, sends the measured map to the manager, and ICMP is
        /// only consulted for regions Steam did not measure. The game-named Winsock probe must be
        /// gone — nothing in this plugin writes or runs a Helldivers2.exe copy any more.</summary>
        static void CheckSteamPings(Assembly asm)
        {
            var flags = BindingFlags.NonPublic | BindingFlags.Static;
            try
            {
                // Steam is compiled into the plugin now: ask its own POP code, in its own image
                var steam = asm.GetType("Hd2Qd.LobbyBrowser.Steam");
                var popId = steam != null ? steam.GetMethod("PopId", flags) : null;
                var popRegions = steam != null ? steam.GetMethod("PopRegions", flags) : null;
                if (popId == null || popRegions == null)
                { Check("steam pop ids and regions", false, "Steam.PopId/PopRegions missing"); return; }
                var bom2 = (uint)popId.Invoke(null, new object[] { "bom2" });
                var hkg = (uint)popId.Invoke(null, new object[] { "hkg" });
                var packed = ((uint)'b' << 16) | ((uint)'o' << 8) | (uint)'m' | ((uint)'2' << 24);
                var table = popRegions.Invoke(null, null) as System.Collections.IDictionary;
                var asia = table != null && table.Contains("AS")
                    ? ((System.Collections.IEnumerable)table["AS"]).Cast<uint>().ToList() : new List<uint>();
                Check("steam pop ids and regions", bom2 == packed && hkg == (((uint)'h' << 16) | ((uint)'k' << 8) | (uint)'g')
                    && asia.Contains(packed) && asia.Contains(hkg),
                    "bom2=" + bom2.ToString("X8") + " hkg=" + hkg.ToString("X8") + " AS=" + asia.Count);

                // the game's SDK names the getter differently from older ones; binding only
                // v003 once made every Steam ping silently unavailable
                // .NET stores string literals as UTF-16 in the assembly's user-string heap;
                // the heap's start can land on an odd byte offset, so read both alignments
                var bytes = File.ReadAllBytes(asm.Location);
                var symbols = System.Text.Encoding.Unicode.GetString(bytes)
                    + System.Text.Encoding.Unicode.GetString(bytes, 1, bytes.Length - 1);
                Check("steam networking utils getters", symbols.Contains("SteamAPI_SteamNetworkingUtils_v003")
                    && symbols.Contains("SteamAPI_SteamNetworkingUtils_SteamAPI_v004"));

                // the map the scan process sends lands in ScanResult; the old probe is not in the DLL
                var helper = asm.GetType("Hd2Qd.LobbyBrowser.Helper");
                var resultType = asm.GetType("Hd2Qd.LobbyBrowser.ScanResult");
                var read = helper != null ? helper.GetMethod("Read", flags) : null;
                var field = resultType != null ? resultType.GetField("SteamPings", BindingFlags.NonPublic | BindingFlags.Instance) : null;
                if (read == null || field == null)
                { Check("steam pings travel to the manager", false, "Helper.Read/ScanResult.SteamPings missing"); return; }
                var result = Activator.CreateInstance(resultType, true);
                var message = new Dictionary<string, object>
                {
                    ["steamPings"] = new Dictionary<string, object> { ["AS"] = 42L },
                    ["rooms"] = new List<object>(),
                };
                read.Invoke(null, new object[] { result, message, new List<object>(), "en" });
                var parsed = field.GetValue(result) as System.Collections.IDictionary;
                var noWinsock = helper.GetMethod("Winsock", flags) == null && helper.GetMethod("Disguised", flags) == null;
                Check("steam pings travel to the manager", noWinsock && parsed != null && parsed.Contains("AS")
                    && Convert.ToInt32(parsed["AS"]) == 42,
                    "winsock gone=" + noWinsock + " AS=" + (parsed == null || !parsed.Contains("AS") ? "missing" : Convert.ToString(parsed["AS"])));

                // an old ICMP cache entry must not win over a fresh Steam measurement
                var ping = asm.GetType("Hd2Qd.LobbyBrowser.Ping");
                var regions = ping != null ? ping.GetMethod("Regions", flags) : null;
                if (regions == null) { Check("steam ping beats icmp cache", false, "Ping.Regions missing"); return; }
                var cache = ping.GetField("Cache", flags).GetValue(null) as System.Collections.IDictionary;
                cache["AS"] = new KeyValuePair<DateTime, int?>(DateTime.UtcNow, 999);
                var answered = regions.Invoke(null, new object[]
                {
                    new[] { "AS" }, new Dictionary<string, int> { ["AS"] = 7 },
                }) as System.Collections.IDictionary;
                Check("steam ping beats icmp cache", answered != null && answered.Contains("AS")
                    && Convert.ToInt32(answered["AS"]) == 7,
                    "AS=" + (answered == null || !answered.Contains("AS") ? "missing" : Convert.ToString(answered["AS"])));
            }
            catch (Exception e)
            {
                Check("steam pop ids and regions", false, (e.InnerException ?? e).Message);
            }
        }

        /// <summary>Rooms in one region must not all show the same latency when the lobby
        /// publishes different host coordinates. The estimate is anchored on Steam's measured
        /// regional value and grows with distance from this PC; it is marked with "≈" because no
        /// lobby publishes a host IP, so it is not a measured round trip.</summary>
        static void CheckRoomEstimates(Assembly asm)
        {
            var flags = BindingFlags.NonPublic | BindingFlags.Static;
            try
            {
                var roomType = asm.GetType("Hd2Qd.LobbyBrowser.Room");
                var pingType = asm.GetType("Hd2Qd.LobbyBrowser.Ping");
                var fromJson = roomType != null ? roomType.GetMethod("FromJson", flags) : null;
                var estimate = pingType != null ? pingType.GetMethod("Estimate", flags) : null;
                if (fromJson == null || estimate == null)
                { Check("room ping estimates follow host coordinates", false, "Room.FromJson/Ping.Estimate missing"); return; }
                var lat = roomType.GetField("Lat", BindingFlags.NonPublic | BindingFlags.Instance);
                var lon = roomType.GetField("Lon", BindingFlags.NonPublic | BindingFlags.Instance);
                Func<double, double, object> make = (a, b) => fromJson.Invoke(null, new object[]
                {
                    new Dictionary<string, object> { ["region"] = "AS", ["lat"] = a, ["lon"] = b },
                });
                var shenzhen = make(22.24, 114.15);
                var guangzhou = make(23.12, 113.23);
                var beijing = make(39.90, 116.40);
                var parsed = Math.Abs((double)lat.GetValue(shenzhen) - 22.24) < 0.01
                    && Math.Abs((double)lon.GetValue(shenzhen) - 114.15) < 0.01;
                var pings = new Dictionary<string, int> { ["AS"] = 27 };
                var here = new double[] { 28.20, 112.97 };      // Changsha
                var s = (int)estimate.Invoke(null, new object[] { shenzhen, pings, here });
                var g = (int)estimate.Invoke(null, new object[] { guangzhou, pings, here });
                var b = (int)estimate.Invoke(null, new object[] { beijing, pings, here });
                Check("room ping estimates follow host coordinates", parsed && s != g && g < s && s < b,
                    "parsed=" + parsed + " GZ=" + g + " SZ=" + s + " BJ=" + b);

                var field = roomType.GetField("Ping", BindingFlags.NonPublic | BindingFlags.Instance);
                var marker = roomType.GetField("PingEstimated", BindingFlags.NonPublic | BindingFlags.Instance);
                var show = roomType.GetMethod("ShowPing", BindingFlags.NonPublic | BindingFlags.Instance);
                var text = roomType.GetProperty("PingText", BindingFlags.Public | BindingFlags.Instance);
                field.SetValue(shenzhen, (int?)s);
                marker.SetValue(shenzhen, true);
                show.Invoke(shenzhen, null);
                var label = (string)text.GetValue(shenzhen, null);
                Check("estimated ping is marked", label != null && label.StartsWith("≈"), label ?? "null");
            }
            catch (Exception e)
            {
                Check("room ping estimates follow host coordinates", false, (e.InnerException ?? e).Message);
            }
        }

        /// <summary>The scan command emits a room batch per planet and one explicit final line
        /// carrying metadata (not rooms). The manager's batch callback is the exact
        /// Action&lt;List&lt;Room&gt;, int, string&gt; signature the incremental UI will merge.</summary>
        static void CheckIncrementalScanProtocol(Assembly asm)
        {
            var flags = BindingFlags.NonPublic | BindingFlags.Static;
            try
            {
                var helper = asm.GetType("Hd2Qd.LobbyBrowser.Helper");
                var resultType = asm.GetType("Hd2Qd.LobbyBrowser.ScanResult");
                var hscan = helper != null ? helper.GetMethod("Scan", flags) : null;
                var platforms = resultType != null
                    ? resultType.GetField("Platforms", BindingFlags.NonPublic | BindingFlags.Instance) : null;

                Func<ParameterInfo[], int, bool> isBatch = (ps, i) =>
                {
                    if (ps.Length <= i || !ps[i].ParameterType.IsGenericType
                        || ps[i].ParameterType.GetGenericTypeDefinition() != typeof(Action<,,,>)) return false;
                    var args = ps[i].ParameterType.GetGenericArguments();
                    return args.Length == 4 && args[0].IsGenericType
                        && args[0].GetGenericTypeDefinition() == typeof(List<>)
                        && args[0].GetGenericArguments()[0].Name == "Room"
                        && args[1] == typeof(int) && args[2] == typeof(string) && args[3] == typeof(string);
                };
                var hp = hscan == null ? new ParameterInfo[0] : hscan.GetParameters();

                // Scanner is compiled into the plugin DLL: the same code the scan process runs
                var scanner = asm.GetType("Hd2Qd.LobbyBrowser.Scanner");
                var scan = scanner != null ? scanner.GetMethod("Scan", flags) : null;
                var sp = scan == null ? new ParameterInfo[0] : scan.GetParameters();

                var root = Path.GetFullPath(Path.Combine(Path.GetDirectoryName(asm.Location), ".."));
                var programSrc = File.Exists(Path.Combine(root, "src", "ScanCommand.cs"))
                    ? File.ReadAllText(Path.Combine(root, "src", "ScanCommand.cs")) : "";
                var helperSrc = File.Exists(Path.Combine(root, "src", "Helper.cs"))
                    ? File.ReadAllText(Path.Combine(root, "src", "Helper.cs")) : "";
                var scannerSrc = File.Exists(Path.Combine(root, "src", "Scanner.cs"))
                    ? File.ReadAllText(Path.Combine(root, "src", "Scanner.cs")) : "";

                // one Say() sends rooms, planet, selfLobby and the player's own id together as a batch
                var roomsAt = programSrc.IndexOf("[\"rooms\"]", StringComparison.Ordinal);
                var window = roomsAt >= 0 && programSrc.Length - roomsAt > 300
                    ? programSrc.Substring(roomsAt, 300) : "";
                var batchOk = window.Contains("[\"planet\"]") && window.Contains("[\"selfLobby\"]")
                    && window.Contains("[\"self\"]");

                // a final branch marks the answer; rooms alone do not
                var roomsAt2 = helperSrc.IndexOf("TryGetValue(\"rooms\"", StringComparison.Ordinal);
                var nextAt = roomsAt2 >= 0 ? helperSrc.IndexOf("else if", roomsAt2 + 10, StringComparison.Ordinal) : -1;
                var roomsBlock = roomsAt2 >= 0 && nextAt > roomsAt2
                    ? helperSrc.Substring(roomsAt2, nextAt - roomsAt2) : "";
                var finalOk = helperSrc.Contains("ContainsKey(\"final\")") && !roomsBlock.Contains("answered = true");

                // AskData is inside the per-planet loop, brace-matched from its opening
                Func<string, int, string> body = (src, start) =>
                {
                    var open = src.IndexOf('{', start);
                    if (open < 0) return "";
                    var depth = 0;
                    for (var i = open; i < src.Length; i++)
                    {
                        if (src[i] == '{') depth++;
                        else if (src[i] == '}' && --depth == 0) return src.Substring(open, i - open + 1);
                    }
                    return "";
                };
                var loopAt = scannerSrc.IndexOf("foreach (var planet in targets)", StringComparison.Ordinal);
                var loopBody = loopAt >= 0 ? body(scannerSrc, loopAt) : "";
                var askInLoop = loopBody.Contains("steam.AskData(");

                // the final line's platforms map must actually land in ScanResult
                var read = helper != null ? helper.GetMethod("Read", flags) : null;
                var parsedPlatforms = false;
                if (read != null && platforms != null && resultType != null)
                {
                    var scanResult = Activator.CreateInstance(resultType, true);
                    var finalMessage = new Dictionary<string, object>
                    {
                        ["final"] = 1L,
                        ["planets"] = 2L,
                        ["self"] = "76561198055677224",
                        ["selfLobby"] = "109775241936126970",
                        ["platforms"] = new Dictionary<string, object>
                        {
                            ["109775241936126970"] = new Dictionary<string, object>
                            {
                                ["platform"] = "psn", ["host"] = "ahe-meow",
                            },
                        },
                    };
                    read.Invoke(null, new object[] { scanResult, finalMessage, new List<object>(), "en" });
                    var map = platforms.GetValue(scanResult) as System.Collections.IDictionary;
                    var entry = map != null && map.Contains("109775241936126970")
                        ? map["109775241936126970"] as System.Collections.IDictionary : null;
                    parsedPlatforms = entry != null && Convert.ToString(entry["platform"]) == "psn"
                        && Convert.ToString(entry["host"]) == "ahe-meow";
                }

                var ok = hp.Length == 8 && isBatch(hp, 5)
                    && sp.Length == 5 && isBatch(sp, 4)
                    && platforms != null && platforms.FieldType == typeof(Dictionary<string, Dictionary<string, string>>)
                    && programSrc.Contains("[\"final\"]") && programSrc.Contains("[\"platforms\"]") && batchOk
                    && finalOk && askInLoop && parsedPlatforms;
                Check("incremental scan protocol", ok,
                    "scanner=" + sp.Length + "/" + isBatch(sp, 4) + " helper=" + hp.Length + "/" + isBatch(hp, 5)
                    + " platforms=" + (platforms != null)
                    + " final=" + programSrc.Contains("[\"final\"]") + " platformsLine=" + programSrc.Contains("[\"platforms\"]")
                    + " batch=" + batchOk + " finalBranch=" + finalOk + " askInLoop=" + askInLoop
                    + " parsedPlatforms=" + parsedPlatforms);
            }
            catch (Exception e)
            {
                Check("incremental scan protocol", false, (e.InnerException ?? e).Message);
            }
        }

        /// <summary>Batches arrive while the scan is still running: the window must fold them into
        /// its rows without dropping a repeated lobby, and the final line must add metadata rather
        /// than swap in a whole new list. An error after a few batches must leave those rows alone.</summary>
        static void CheckIncrementalUiState(Assembly asm)
        {
            var flags = BindingFlags.NonPublic | BindingFlags.Static;
            try
            {
                var page = asm.GetType("Hd2Qd.LobbyBrowser.LobbyPage", false);
                var room = asm.GetType("Hd2Qd.LobbyBrowser.Room", false);
                var merge = page?.GetMethod("MergeRooms", flags);
                var lobby = room?.GetField("Lobby", BindingFlags.NonPublic | BindingFlags.Instance);

                // MergeRooms is called with a List<Room> and an IEnumerable<Room>; build both
                // through reflection because Room is internal to the plugin.
                var merged = false;
                if (merge != null && merge.IsStatic && room != null && lobby != null)
                {
                    var listType = typeof(List<>).MakeGenericType(room);
                    Func<ulong, object> make = id =>
                    {
                        var instance = Activator.CreateInstance(room, true);
                        lobby.SetValue(instance, id);
                        return instance;
                    };
                    var target = (System.Collections.IList)Activator.CreateInstance(listType);
                    target.Add(make(1));
                    var incoming = (System.Collections.IList)Activator.CreateInstance(listType);
                    incoming.Add(make(1));
                    incoming.Add(make(2));
                    merge.Invoke(null, new object[] { target, incoming });
                    var ids = target.Cast<object>().Select(r => (ulong)lobby.GetValue(r)).ToList();
                    merged = ids.Count == 2 && ids.Count(id => id == 1) == 1 && ids.Contains(2UL);
                }

                var root = Path.GetFullPath(Path.Combine(Path.GetDirectoryName(asm.Location), ".."));
                var pageSrc = File.Exists(Path.Combine(root, "src", "BrowserWindow.cs"))
                    ? File.ReadAllText(Path.Combine(root, "src", "BrowserWindow.cs")) : "";
                var en = File.ReadAllText(Path.Combine(root, "src", "Lang", "en.json"));
                var zh = File.ReadAllText(Path.Combine(root, "src", "Lang", "zh-CN.json"));

                // brace-matched method bodies; Refresh appears twice but only the page's has braces
                Func<string, string, string> body = (src, signature) =>
                {
                    var at = src.LastIndexOf(signature, StringComparison.Ordinal);
                    if (at < 0) return "";
                    var open = src.IndexOf('{', at);
                    if (open < 0) return "";
                    var depth = 0;
                    for (var i = open; i < src.Length; i++)
                    {
                        if (src[i] == '{') depth++;
                        else if (src[i] == '}' && --depth == 0) return src.Substring(at, i - at + 1);
                    }
                    return "";
                };
                var refresh = body(pageSrc, "internal void Refresh()");
                var finish = body(pageSrc, "void Finish(");

                // the third Scan callback is the per-planet batch, merged inside Refresh
                var roomsCallback = refresh.Contains("Helper.Scan(") &&
                    System.Text.RegularExpressions.Regex.IsMatch(refresh, @"\(batch,\s*planet,\s*selfLobby,\s*self\)\s*=>");
                var selfFromBatch = refresh.Contains("_self = self;");
                var mergedInRefresh = refresh.Contains("MergeRooms(");
                var showRowsFlag = pageSrc.Contains("ShowRows(bool incremental");
                var foundSoFar = en.Contains("\"found_so_far\"") && zh.Contains("\"found_so_far\"");

                // final: enrich what is already on screen, never replace it with result.Rooms
                var noFinalReplace = !finish.Contains("_rooms = result.Rooms");
                var mergesPlatforms = finish.Contains("result.Platforms");
                var errorAt = finish.IndexOf("if (result.Error != null)", StringComparison.Ordinal);
                var errorBranch = errorAt >= 0 ? finish.Substring(errorAt) : finish;
                var keepsOnError = !errorBranch.Contains("_rooms = new List<Room>()") &&
                    !errorBranch.Contains("_list.ItemsSource = null");

                var ok = merged && roomsCallback && selfFromBatch && mergedInRefresh && showRowsFlag && foundSoFar
                    && noFinalReplace && mergesPlatforms && keepsOnError;
                Check("incremental UI state", ok,
                    "merge=" + merged + " roomsCallback=" + roomsCallback + " selfFromBatch=" + selfFromBatch
                    + " mergedInRefresh=" + mergedInRefresh + " showRowsFlag=" + showRowsFlag
                    + " foundSoFar=" + foundSoFar + " noFinalReplace=" + noFinalReplace
                    + " platforms=" + mergesPlatforms + " keepsOnError=" + keepsOnError);
            }
            catch (Exception e)
            {
                Check("incremental UI state", false, (e.InnerException ?? e).Message);
            }
        }

        /// <summary>Final-fix checks. The CLI reads result.Rooms directly, so the final platform
        /// map must be folded back into those rooms (not only into the UI's separately built
        /// rows). And the per-planet progress step must leave the running "found so far" status
        /// alone: its callback and the batch callback are drained together on one dispatcher.</summary>
        static void CheckFinalMergeAndProgress(Assembly asm)
        {
            var flags = BindingFlags.NonPublic | BindingFlags.Static;
            try
            {
                var helper = asm.GetType("Hd2Qd.LobbyBrowser.Helper");
                var resultType = asm.GetType("Hd2Qd.LobbyBrowser.ScanResult");
                var roomType = asm.GetType("Hd2Qd.LobbyBrowser.Room");
                var apply = helper != null ? helper.GetMethod("ApplyPlatforms", flags) : null;
                var rooms = resultType?.GetField("Rooms", BindingFlags.NonPublic | BindingFlags.Instance);
                var platforms = resultType?.GetField("Platforms", BindingFlags.NonPublic | BindingFlags.Instance);
                var lobbyField = roomType?.GetField("Lobby", BindingFlags.NonPublic | BindingFlags.Instance);
                var hostField = roomType?.GetField("Host", BindingFlags.NonPublic | BindingFlags.Instance);
                var platformField = roomType?.GetField("Platform", BindingFlags.NonPublic | BindingFlags.Instance);
                var hostText = roomType?.GetProperty("HostText");

                var merged = false;
                string host = null, platform = null, shown = null;
                if (apply != null && rooms != null && platforms != null && roomType != null
                    && lobbyField != null && hostField != null && platformField != null)
                {
                    var result = Activator.CreateInstance(resultType, true);
                    var room = Activator.CreateInstance(roomType, true);
                    lobbyField.SetValue(room, 109775241936126970UL);
                    hostField.SetValue(room, "");
                    platformField.SetValue(room, "");
                    ((System.Collections.IList)rooms.GetValue(result)).Add(room);
                    ((System.Collections.IDictionary)platforms.GetValue(result))["109775241936126970"] =
                        new Dictionary<string, string> { ["platform"] = "psn", ["host"] = "ahe-meow" };
                    apply.Invoke(null, new object[] { result, "en" });
                    host = Convert.ToString(hostField.GetValue(room));
                    platform = Convert.ToString(platformField.GetValue(room));
                    shown = hostText == null ? "" : Convert.ToString(hostText.GetValue(room, null));
                    merged = platform == "psn" && host == "ahe-meow" && shown == "ahe-meow";
                }
                Check("final platform merge updates result.Rooms", merged,
                    "apply=" + (apply != null) + " platform=" + platform + " host=" + host + " shown=" + shown);

                var root = Path.GetFullPath(Path.Combine(Path.GetDirectoryName(asm.Location), ".."));
                var pageSrc = File.Exists(Path.Combine(root, "src", "BrowserWindow.cs"))
                    ? File.ReadAllText(Path.Combine(root, "src", "BrowserWindow.cs")) : "";
                Func<string, string, string> body = (src, signature) =>
                {
                    var at = src.LastIndexOf(signature, StringComparison.Ordinal);
                    if (at < 0) return "";
                    var open = src.IndexOf('{', at);
                    if (open < 0) return "";
                    var depth = 0;
                    for (var i = open; i < src.Length; i++)
                    {
                        if (src[i] == '{') depth++;
                        else if (src[i] == '}' && --depth == 0) return src.Substring(at, i - at + 1);
                    }
                    return "";
                };
                var refresh = body(pageSrc, "internal void Refresh()");
                var advance = body(pageSrc, "void AdvanceProgress(");
                var sparesStatus = advance.Length > 0 && !advance.Contains("_status.Text =");
                var usedInRefresh = refresh.Contains("AdvanceProgress(") && !refresh.Contains("SetProgress(\"scan\"");
                var foundStatusKept = pageSrc.Contains("_status.Text = running");
                Check("incremental progress keeps found-so-far status", sparesStatus && usedInRefresh && foundStatusKept,
                    "sparesStatus=" + sparesStatus + " usedInRefresh=" + usedInRefresh + " foundStatus=" + foundStatusKept);
            }
            catch (Exception e)
            {
                Check("final platform merge updates result.Rooms", false, (e.InnerException ?? e).Message);
            }
        }

        /// <summary>The progress bar must never invent a number: only the planet stage carries a
        /// counter. Both languages name every stage, and the helper carries the stage messages.</summary>
        static void CheckProgress(Assembly asm)
        {
            var flags = BindingFlags.NonPublic | BindingFlags.Static;
            try
            {
                var words = asm.GetType("Hd2Qd.LobbyBrowser.Words");
                var get = words != null ? words.GetMethod("Get", BindingFlags.Public | BindingFlags.Static) : null;
                var keys = new[]
                {
                    "stage_planets", "stage_steam", "stage_scan", "stage_rooms", "stage_platforms",
                    "stage_pings", "detail_planets", "detail_steam",
                    "detail_scan", "detail_scan_more", "detail_rooms", "detail_platforms", "detail_pings",
                };
                if (get == null) { Check("progress stages are translated", false, "Words.Get missing"); return; }
                var missing = keys.Where(k => (string)get.Invoke(null, new object[] { "zh-CN", k }) == k
                    || (string)get.Invoke(null, new object[] { "en", k }) == k).ToArray();
                Check("progress stages are translated", missing.Length == 0, string.Join(",", missing));

                var helper = asm.GetType("Hd2Qd.LobbyBrowser.Helper");
                var scan = helper != null ? helper.GetMethod("Scan", flags) : null;
                // literals sit at any byte offset in the user-string heap: read both alignments
                var bytes = File.ReadAllBytes(Path.Combine(Path.GetDirectoryName(asm.Location), "HD2QD.LobbyBrowser.dll"));
                var symbols = System.Text.Encoding.Unicode.GetString(bytes)
                    + System.Text.Encoding.Unicode.GetString(bytes, 1, bytes.Length - 1);
                Check("helper carries stage events", scan != null && scan.GetParameters().Length == 8
                    && symbols.Contains("stage"),
                    "params=" + (scan == null ? -1 : scan.GetParameters().Length));
            }
            catch (Exception e)
            {
                Check("progress stages are translated", false, (e.InnerException ?? e).Message);
            }
        }

        /// <summary>The age column keeps a Unix creation timestamp and recomputes against the
        /// current clock; only the one bound cell changes, so no table refresh is involved.</summary>
        static void CheckAge(Assembly asm)
        {
            var type = asm.GetType("Hd2Qd.LobbyBrowser.Room");
            var flags = BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public;
            var created = type != null ? type.GetField("Created", flags) : null;
            var refresh = type != null ? type.GetMethod("RefreshAge", flags) : null;
            var dress = type != null ? type.GetMethod("Dress", flags) : null;
            var prop = type != null ? type.GetProperty("AgeText") : null;
            var notifies = type != null && type.GetInterfaces().Any(i => i.Name == "INotifyPropertyChanged");
            if (created == null || refresh == null || dress == null || prop == null || !notifies)
            {
                Check("age follows the current clock", false, "Room lacks a notifying age");
                return;
            }
            var room = Activator.CreateInstance(type, true);
            dress.Invoke(room, new object[] { "zh-CN" });
            var now = DateTimeOffset.UtcNow.ToUnixTimeSeconds();
            created.SetValue(room, now - 30);
            refresh.Invoke(room, null);
            var lt1 = (string)prop.GetValue(room, null);
            created.SetValue(room, now - 720);
            refresh.Invoke(room, null);
            var min = (string)prop.GetValue(room, null);
            created.SetValue(room, now - 1200);
            refresh.Invoke(room, null);
            var gt = (string)prop.GetValue(room, null);
            created.SetValue(room, -1L);
            refresh.Invoke(room, null);
            var unknown = (string)prop.GetValue(room, null);
            Check("age follows the current clock",
                lt1 == "<1分钟" && min == "12分钟前" && gt == ">15分钟" && unknown == "未知",
                lt1 + " / " + min + " / " + gt + " / " + unknown);
        }

        /// <summary>V36: the loadout state — keys 17 (difficulty) and 18 (mission start time),
        /// the column badge and tooltip, the preset's -1 slot and the UI wiring.</summary>
        static void CheckLoadout(Assembly asm)
        {
            try
            {
                var roomType = asm.GetType("Hd2Qd.LobbyBrowser.Room", false);
                var wordsType = asm.GetType("Hd2Qd.LobbyBrowser.Words", false);
                var pageType = asm.GetType("Hd2Qd.LobbyBrowser.LobbyPage", false);
                var presetType = asm.GetType("Hd2Qd.LobbyBrowser.Preset", false);
                var presetsType = asm.GetType("Hd2Qd.LobbyBrowser.Presets", false);
                var flags = BindingFlags.NonPublic | BindingFlags.Static;
                var inst = BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance;
                if (roomType == null || wordsType == null || pageType == null || presetType == null || presetsType == null)
                { Check("v36 loadout state and random-join slot", false, "Room/LobbyPage/Preset missing"); return; }
                var getWord = wordsType.GetMethod("Get", BindingFlags.Public | BindingFlags.Static);
                string Word(string lang, string key) => getWord == null ? "" : (string)getWord.Invoke(null, new object[] { lang, key });

                var isLoadout = roomType.GetMethod("IsLoadout", flags);
                var predicateOk = isLoadout != null
                    && (bool)isLoadout.Invoke(null, new object[] { "", 5 })
                    && (bool)isLoadout.Invoke(null, new object[] { "0", 1 })
                    && !(bool)isLoadout.Invoke(null, new object[] { "1700000000", 5 })
                    && !(bool)isLoadout.Invoke(null, new object[] { "", 0 })
                    && !(bool)isLoadout.Invoke(null, new object[] { "0", 0 })
                    && !(bool)isLoadout.Invoke(null, new object[] { "junk", 5 })
                    && !(bool)isLoadout.Invoke(null, new object[] { "", -1 });

                var loadoutProp = roomType.GetProperty("Loadout", BindingFlags.Public | BindingFlags.Instance);
                var tipProp = roomType.GetProperty("LoadoutTip", BindingFlags.Public | BindingFlags.Instance);
                var ageTextProp = roomType.GetProperty("AgeText", BindingFlags.Public | BindingFlags.Instance);
                var ageField = roomType.GetField("Age", inst);
                var dress = roomType.GetMethod("Dress", inst);
                var toJson = roomType.GetMethod("ToJson", inst);
                var fromJson = roomType.GetMethod("FromJson", flags);
                var roomStateOk = false;
                if (loadoutProp != null && tipProp != null && ageTextProp != null && ageField != null && dress != null
                    && toJson != null && fromJson != null)
                {
                    var room = Activator.CreateInstance(roomType, true);
                    loadoutProp.SetValue(room, true);
                    dress.Invoke(room, new object[] { "zh-CN" });
                    var zhAgeText = (string)ageTextProp.GetValue(room, null);
                    var zhAge = (long)ageField.GetValue(room);
                    var zhTip = (string)tipProp.GetValue(room, null);
                    dress.Invoke(room, new object[] { "en" });
                    var enAgeText = (string)ageTextProp.GetValue(room, null);
                    var enTip = (string)tipProp.GetValue(room, null);
                    var json = (Dictionary<string, object>)toJson.Invoke(room, null);
                    var back = fromJson.Invoke(null, new object[] { json });
                    roomStateOk = zhAgeText == "正在配装" && enAgeText == "Loadout" && zhAge == -1
                        && zhTip == Word("zh-CN", "loadout_tip") && enTip == Word("en", "loadout_tip")
                        && Equals(json["loadout"], true) && Equals(loadoutProp.GetValue(back, null), true);
                }

                var presetOk = false;
                var randMinField = presetType.GetField("RandMin", inst);
                var randMaxField = presetType.GetField("RandMax", inst);
                if (randMinField != null && randMaxField != null)
                {
                    var home = Path.Combine(Home(), "loadout-preset-" + Guid.NewGuid().ToString("N"));
                    Directory.CreateDirectory(home);
                    var listType = typeof(List<>).MakeGenericType(presetType);
                    var list = (System.Collections.IList)Activator.CreateInstance(listType);
                    var one = Activator.CreateInstance(presetType, true);
                    presetType.GetField("Name", inst).SetValue(one, "loadout");
                    randMinField.SetValue(one, -1);
                    randMaxField.SetValue(one, 15);
                    list.Add(one);
                    var save = presetsType.GetMethod("Save", flags);
                    var load = presetsType.GetMethod("Load", flags);
                    var saveErr = save != null && load != null ? save.Invoke(null, new object[] { home, list }) as string : "missing";
                    var back = load != null ? load.Invoke(null, new object[] { home }) as System.Collections.IList : null;
                    var first = back != null && back.Count == 1 ? back[0] : null;
                    presetOk = saveErr == null && first != null
                        && (int)randMinField.GetValue(first) == -1 && (int)randMaxField.GetValue(first) == 15;
                }

                var cols = (double[])pageType.GetField("Columns", flags).GetValue(null);
                var rowXaml = pageType.GetProperty("Row", flags)?.GetValue(null) as string ?? "";
                var root = Path.GetFullPath(Path.Combine(Path.GetDirectoryName(asm.Location), ".."));
                var srcDir = Path.Combine(root, "src");
                var pageSrc = File.Exists(Path.Combine(srcDir, "BrowserWindow.cs")) ? File.ReadAllText(Path.Combine(srcDir, "BrowserWindow.cs")) : "";
                var steamSrc = File.Exists(Path.Combine(srcDir, "Steam.cs")) ? File.ReadAllText(Path.Combine(srcDir, "Steam.cs")) : "";
                var enText = File.ReadAllText(Path.Combine(srcDir, "Lang", "en.json"));
                var zhText = File.ReadAllText(Path.Combine(srcDir, "Lang", "zh-CN.json"));
                var keys = new[] { "loadout", "loadout_tip", "rand_loadout", "rand_tip_loadout", "rand_desc" };
                var wordsOk = keys.All(k => enText.Contains("\"" + k + "\"") && zhText.Contains("\"" + k + "\""))
                    && Word("zh-CN", "loadout") == "正在配装" && Word("en", "loadout") == "Loadout"
                    && !enText.Contains("\"rand_min_short\"") && !zhText.Contains("\"rand_min_short\"");
                var uiOk = cols.Length == 13 && cols[12] >= 0.65
                    && rowXaml.Contains("{Binding Loadout}") && rowXaml.Contains("{Binding LoadoutTip}")
                    && rowXaml.Contains("{Binding AgeText}") && rowXaml.Contains("$Green$")
                    && steamSrc.Contains("Room.IsLoadout(created, diff17)")
                    && pageSrc.Contains("Minimum = -1") && !pageSrc.Contains("rand_min_short")
                    && !pageSrc.Contains("minLabel.Text =")
                    && pageSrc.Contains("rand_tip_loadout") && pageSrc.Contains("rand_loadout");
                Check("v36 loadout state and random-join slot",
                    predicateOk && roomStateOk && presetOk && wordsOk && uiOk,
                    "pred=" + predicateOk + " room=" + roomStateOk + " preset=" + presetOk + " words=" + wordsOk + " ui=" + uiOk
                    + " col=" + (cols != null && cols.Length == 13 ? cols[12].ToString("0.00") : "?"));
            }
            catch (Exception e)
            {
                Check("v36 loadout state and random-join slot", false, (e.InnerException ?? e).Message);
            }
        }

        /// <summary>The language rule: a manager tag maps onto the two this plugin has, and the
        /// manager's own gui.json wins over the tag it handed over. No per-window option remains.</summary>
        static void CheckLanguage(Assembly asm)
        {
            try
            {
                var type = asm.GetType("Hd2Qd.LobbyBrowser.Language");
                if (type == null) { Check("language follows HD2QD", false, "Language missing"); return; }
                var flags = BindingFlags.NonPublic | BindingFlags.Static;
                var tagOf = type.GetMethod("Tag", flags);
                var manager = type.GetMethod("Manager", flags);

                var zhTw = (string)tagOf.Invoke(null, new object[] { "zh-TW" });
                var fr = (string)tagOf.Invoke(null, new object[] { "fr-FR" });

                var home = Path.Combine(Home(), "lang-" + Guid.NewGuid().ToString("N"));
                Directory.CreateDirectory(home);
                File.WriteAllText(Path.Combine(home, "gui.json"), "{\"lang\":\"en\"}");
                var fromFile = (string)manager.Invoke(null, new object[] { home, "zh-CN" });

                var src = Path.GetFullPath(Path.Combine(Path.GetDirectoryName(asm.Location), "..", "src"));
                var languageSrc = File.ReadAllText(Path.Combine(src, "Language.cs"));
                var pageText = File.ReadAllText(Path.Combine(src, "BrowserWindow.cs"));
                var noChoice = !languageSrc.Contains("Choose(") && !languageSrc.Contains("Chosen(") &&
                    !pageText.Contains("PickLanguage") && !pageText.Contains("DockPanel.SetDock(language") &&
                    !pageText.Contains("if (state == null) _page.Refresh();");

                Check("language follows HD2QD",
                    zhTw == "zh-CN" && fr == "en" && fromFile == "en" && noChoice,
                    "zh-TW=" + zhTw + " fr=" + fr + " gui=" + fromFile + " noChoice=" + noChoice);
            }
            catch (Exception e)
            {
                Check("language follows HD2QD", false, (e.InnerException ?? e).Message);
            }
        }

        /// <summary>The per-front scan count: persisted, clamped to 5-15, and turned into a
        /// rough time estimate that the slider shows while it moves.</summary>
        static void CheckScanSettings(Assembly asm)
        {
            try
            {
                var flags = BindingFlags.NonPublic | BindingFlags.Static;
                var type = asm.GetType("Hd2Qd.LobbyBrowser.ScanSettings", false);
                if (type == null) { Check("scan settings and scan range", false, "ScanSettings missing"); return; }
                var pathOf = type.GetMethod("PathOf", flags);
                var load = type.GetMethod("Load", flags);
                var save = type.GetMethod("Save", flags);
                var estimate = type.GetMethod("EstimateSeconds", flags);
                var home = Path.Combine(Home(), "scan-" + Guid.NewGuid().ToString("N"));
                Directory.CreateDirectory(home);
                var path = (string)pathOf.Invoke(null, new object[] { home });
                var none = (int)load.Invoke(null, new object[] { home, 3 });
                save.Invoke(null, new object[] { home, 30, 3 });
                var saved = (int)load.Invoke(null, new object[] { home, 3 });
                File.WriteAllText(path, "{\"scanTotal\":999}");
                var high = (int)load.Invoke(null, new object[] { home, 3 });
                File.WriteAllText(path, "{\"scanTotal\":2}");
                var low = (int)load.Invoke(null, new object[] { home, 3 });
                File.WriteAllText(path, "{\"scanPerFront\":5}");
                var legacy = (int)load.Invoke(null, new object[] { home, 3 });
                File.WriteAllText(path, "{");
                var broken = (int)load.Invoke(null, new object[] { home, 3 });
                var e5 = (int)estimate.Invoke(null, new object[] { 5 });
                var e15 = (int)estimate.Invoke(null, new object[] { 15 });
                var e45 = (int)estimate.Invoke(null, new object[] { 45 });
                var live = asm.GetType("Hd2Qd.LobbyBrowser.Live", false);
                var choose = live?.GetMethod("Choose", flags);
                var chooseOk = choose != null && choose.GetParameters().Length == 2;
                var root = Path.GetFullPath(Path.Combine(Path.GetDirectoryName(asm.Location), "..", "src"));
                var scanner = File.ReadAllText(Path.Combine(root, "Scanner.cs"));
                var page = File.ReadAllText(Path.Combine(root, "BrowserWindow.cs"));
                var ok = none == 15 && saved == 30 && high == 45 && low == 15
                    && legacy == 15 && broken == 15 && e5 == 11 && e15 == 23 && e45 == 59 && chooseOk &&
                    scanner.Contains("const int MaxQueries = 45;") &&
                    page.Contains("filters.Planets.AddRange(_planets)") && page.Contains("Live.Pick(") &&
                    page.Contains("SetFoundText(");
                Check("scan settings and scan range", ok,
                    "none=" + none + " saved=" + saved + " high=" + high + " low=" + low +
                    " legacy=" + legacy + " broken=" + broken +
                    " estimate=" + e5 + "/" + e15 + "/" + e45 + " choose=" + chooseOk);
            }
            catch (Exception e)
            {
                Check("scan settings and scan range", false, (e.InnerException ?? e).Message);
            }
        }

        /// <summary>The total is split across the selected fronts and capped at 45 planets;
        /// an uneven total gives the spare planets to Terminids first, then Automatons.</summary>
        static void CheckScanChooseCount(Assembly asm)
        {
            try
            {
                var flags = BindingFlags.NonPublic | BindingFlags.Static;
                var live = asm.GetType("Hd2Qd.LobbyBrowser.Live", false);
                var counts = live?.GetField("_counts", flags);
                var fronts = live?.GetField("_fronts", flags);
                var choose = live?.GetMethod("Choose", flags);
                if (counts == null || fronts == null || choose == null)
                {
                    Check("scan choose honors per-front count", false, "Live.Choose missing"); return;
                }
                var savedCounts = counts.GetValue(null);
                var savedFronts = fronts.GetValue(null);
                try
                {
                    var seededCounts = new Dictionary<int, int>();
                    var seededFronts = new Dictionary<int, string>();
                    var key = 1;
                    foreach (var front in new[] { "Terminids", "Automatons", "Illuminate" })
                        for (var i = 0; i < 15; i++)
                        {
                            seededCounts[key] = 100 - i;
                            seededFronts[key] = front;
                            key++;
                        }
                    counts.SetValue(null, seededCounts);
                    fronts.SetValue(null, seededFronts);
                    var all = new List<string> { "Terminids", "Automatons", "Illuminate" };
                    var seven = (System.Collections.IEnumerable)choose.Invoke(null, new object[] { all, 7 });
                    var split = seven.Cast<int>().SequenceEqual(new[] { 1, 2, 3, 16, 17, 31, 32 });
                    var five = (System.Collections.IEnumerable)choose.Invoke(null,
                        new object[] { new List<string> { "Terminids", "Automatons" }, 5 });
                    var twoLines = five.Cast<int>().SequenceEqual(new[] { 1, 2, 3, 16, 17 });
                    var one = (System.Collections.IEnumerable)choose.Invoke(null,
                        new object[] { new List<string> { "Illuminate" }, 15 });
                    var oneLine = one.Cast<int>().Count() == 15 && one.Cast<int>().All(p => p >= 31);
                    var fortyFive = (System.Collections.IEnumerable)choose.Invoke(null, new object[] { all, 45 });
                    var sixty = (System.Collections.IEnumerable)choose.Invoke(null, new object[] { all, 60 });
                    Check("scan choose honors per-front count", split && twoLines && oneLine
                        && fortyFive.Cast<int>().Count() == 45 && sixty.Cast<int>().Count() == 45,
                        "split=" + split + " twoLines=" + twoLines + " oneLine=" + oneLine +
                        " high=" + fortyFive.Cast<int>().Count() + " capped=" + sixty.Cast<int>().Count());
                }
                finally
                {
                    counts.SetValue(null, savedCounts);
                    fronts.SetValue(null, savedFronts);
                }
            }
            catch (Exception e)
            {
                Check("scan choose honors per-front count", false, (e.InnerException ?? e).Message);
            }
        }

        /// <summary>A closed game must be started with +connect_lobby; Steam's joinlobby URL only
        /// reaches a game that is already running and listening for the callback.</summary>
        static void CheckJoinLaunch(Assembly asm)
        {
            try
            {
                var flags = BindingFlags.NonPublic | BindingFlags.Static;
                var type = asm.GetType("Hd2Qd.LobbyBrowser.JoinLink", false);
                var urlMethod = type?.GetMethod("Url", flags);
                if (urlMethod == null) { Check("join uses Steam joinlobby URI", false, "Url missing"); return; }
                var url = (string)urlMethod.Invoke(null, new object[] { 109775241936126970UL, "", "76561198055677224" });
                var root = Path.GetFullPath(Path.Combine(Path.GetDirectoryName(asm.Location), "..", "src"));
                var page = File.ReadAllText(Path.Combine(root, "BrowserWindow.cs"));
                var original = page.Contains("var url = JoinLink.Url(room.Lobby, room.HostId, _self);") &&
                    page.Contains("var running = GameRunning();");
                Check("join uses Steam joinlobby URI",
                    url == "steam://joinlobby/553850/109775241936126970/76561198055677224" && original,
                    "url=" + url + " original=" + original);
            }
            catch (Exception e)
            {
                Check("join uses Steam joinlobby URI", false, (e.InnerException ?? e).Message);
            }
        }

        /// <summary>The credit must name the original author and keep the upstream license and the
        /// MIT notice for this plugin's own additions.</summary>
        static void CheckUpstreamCredit(Assembly asm)
        {
            try
            {
                var repo = Path.GetFullPath(Path.Combine(Path.GetDirectoryName(asm.Location), ".."));
                var readme = File.ReadAllText(Path.Combine(repo, "README.md"));
                var license = File.ReadAllText(Path.Combine(repo, "LICENSE"));
                var mit = File.Exists(Path.Combine(repo, "LICENSE-MIT.txt"))
                    ? File.ReadAllText(Path.Combine(repo, "LICENSE-MIT.txt")) : "";
                var split = readme.IndexOf("# HD2QD 大厅搜索器", StringComparison.Ordinal);
                var en = split > 0 ? readme.Substring(0, split) : readme;
                var zh = split > 0 ? readme.Substring(split) : "";
                var zhLang = File.ReadAllText(Path.Combine(repo, "src", "Lang", "zh-CN.json"));
                var enLang = File.ReadAllText(Path.Combine(repo, "src", "Lang", "en.json"));
                var page = File.ReadAllText(Path.Combine(repo, "src", "BrowserWindow.cs"));
                var annexZh = new[]
                {
                    "本软件基于 QLongYan 的《大厅搜索器》（HD2LobbyBrowser）修改而成，并非原作者发布。",
                    "原作者：QLongYan",
                    "B 站：https://space.bilibili.com/38739761",
                    "A 网：https://ayakamods.com/mods/hd2lobbybrowser.6133/",
                    "GitHub：https://github.com/QLongYan/HD2LobbyBrowser",
                    "修改内容及由此产生的任何问题、风险与损失，均由修改者自行负责，与原作者无关。",
                };
                var annexEn = new[]
                {
                    "This software is modified from QLongYan's HD2LobbyBrowser and is not released by the original author.",
                    "Original author: QLongYan",
                    "QLongYan on Bilibili",
                    "HD2LobbyBrowser on Ayakamods",
                    "Upstream GitHub repository",
                    "Changes and any problems, risks or losses caused by them are the modifier's sole responsibility, unrelated to the original author.",
                };
                var annexOk = annexZh.All(s => zhLang.Contains(s)) && annexEn.All(s => enLang.Contains(s))
                    && !annexZh.Any(s => enLang.Contains(s))
                    && !zhLang.Contains("about_annex_en") && !enLang.Contains("about_annex_en");
                var aboutCardOk = page.Contains("const string AWeb = \"https://ayakamods.com/mods/hd2lobbybrowser.6133/\"")
                    && page.Contains("Lead(\"about_annex_bili\"")
                    && page.Contains("Lead(\"about_annex_a\"")
                    && page.Contains("Lead(\"about_annex_github\"")
                    && page.Contains("about_annex_author") && page.Contains("about_annex_disclaimer")
                    && page.Contains("new Hyperlink(new Run(Words.Get(_lang, label)))");
                var ok = en.Contains("基于 QLongYan 的大厅搜索器（HD2LobbyBrowser）修改")
                    && !en.Contains("https://github.com/ahe-meow/HD2LobbyBrowser")
                    && zh.Contains("基于 QLongYan 的大厅搜索器（HD2LobbyBrowser）修改")
                    && zh.Contains("QLongYan/HD2LobbyBrowser")
                    && license.Contains("HD2LobbyBrowser 二创与分发许可 v1")
                    && license.Contains("Copyright (c) 2026 QLongYan")
                    && license.Contains("附件 A") && license.Contains("https://ayakamods.com/mods/hd2lobbybrowser.6133/")
                    && mit.Contains("Copyright (c) 2026 QLongYan") && mit.Contains("MIT License")
                    && annexOk && aboutCardOk;
                Check("upstream credit names original author", ok,
                    "en=" + en.Contains("QLongYan") + " zh=" + zh.Contains("QLongYan")
                    + " license=" + license.Contains("二创与分发许可 v1") + " mit=" + mit.Contains("MIT License")
                    + " annex=" + annexOk + " aboutCard=" + aboutCardOk);
            }
            catch (Exception e)
            {
                Check("upstream credit names original author", false, (e.InnerException ?? e).Message);
            }
        }

        /// <summary>The four row switches must filter the rows already on screen, not only the
        /// next Steam scan, and the helper must apply the same rules before sending a batch.</summary>
        static void CheckToggleRefilter(Assembly asm)
        {
            try
            {
                var flags = BindingFlags.NonPublic | BindingFlags.Static;
                var roomType = asm.GetType("Hd2Qd.LobbyBrowser.Room", false);
                var fromJson = roomType?.GetMethod("FromJson", flags);
                var matches = roomType?.GetMethod("MatchesToggles", BindingFlags.NonPublic | BindingFlags.Instance);
                if (fromJson == null || matches == null)
                { Check("toggles re-filter current rows", false, "Room.MatchesToggles missing"); return; }
                object Room(int privacy, bool session, int members, int limit, bool sos) => fromJson.Invoke(null,
                    new object[] { new Dictionary<string, object>
                    {
                        ["privacy"] = privacy, ["session"] = session, ["members"] = members,
                        ["limit"] = limit, ["sos"] = sos,
                    } });
                bool Yes(object room, bool publicOnly, bool hideNoSession, bool hideFull, bool sosOnly) =>
                    (bool)matches.Invoke(room, new object[] { publicOnly, hideNoSession, hideFull, sosOnly });
                var open = Room(0, true, 2, 4, true);
                var friend = Room(1, true, 2, 4, true);
                var noSession = Room(0, false, 2, 4, true);
                var full = Room(0, true, 4, 4, true);
                var noSos = Room(0, true, 2, 4, false);
                var ok = Yes(open, true, true, true, true) && Yes(open, false, false, false, false)
                    && !Yes(friend, true, false, false, false) && Yes(friend, false, false, false, false)
                    && !Yes(noSession, false, true, false, false) && !Yes(full, false, false, true, false)
                    && !Yes(noSos, false, false, false, true)
                    && !Yes(Room(-1, true, 2, 4, true), true, false, false, false);
                var root = Path.GetFullPath(Path.Combine(Path.GetDirectoryName(asm.Location), "..", "src"));
                var page = File.ReadAllText(Path.Combine(root, "BrowserWindow.cs"));
                var scanner = File.ReadAllText(Path.Combine(root, "Scanner.cs"));
                var wired = page.Contains("MatchesToggles(")
                    && page.Contains("toggle.Click += (s, e) => ShowRows();")
                    && scanner.Contains("MatchesToggles(");
                Check("toggles re-filter current rows", ok && wired, "match=" + ok + " wired=" + wired);
            }
            catch (Exception e)
            {
                Check("toggles re-filter current rows", false, (e.InnerException ?? e).Message);
            }
        }

        /// <summary>The front filter is a pure set check: empty or all three means no filter, and
        /// a room with no front survives only when no subset is selected.</summary>
        static void CheckFrontFilterBehavior(Assembly asm)
        {
            try
            {
                var flags = BindingFlags.NonPublic | BindingFlags.Static;
                var page = asm.GetType("Hd2Qd.LobbyBrowser.LobbyPage", false);
                var roomType = asm.GetType("Hd2Qd.LobbyBrowser.Room", false);
                var all = page?.GetMethod("AllFronts", flags);
                var match = page?.GetMethod("MatchesFront", flags);
                var frontField = roomType?.GetField("Front", BindingFlags.NonPublic | BindingFlags.Instance);
                if (all == null || match == null || frontField == null)
                {
                    Check("front filter edge cases behave", false, "helpers missing"); return;
                }
                HashSet<string> Set(params string[] fronts) => new HashSet<string>(fronts);
                object RoomWith(string front)
                {
                    var room = Activator.CreateInstance(roomType, true);
                    frontField.SetValue(room, front);
                    return room;
                }
                bool All(HashSet<string> fronts) => (bool)all.Invoke(null, new object[] { fronts });
                bool Match(HashSet<string> fronts, string front) =>
                    (bool)match.Invoke(null, new object[] { fronts, RoomWith(front) });
                var three = new[] { "Terminids", "Automatons", "Illuminate" };
                var ok = All(Set()) && All(Set(three)) && !All(Set("Terminids")) && !All(Set("Terminids", "Automatons")) &&
                    Match(Set(), null) && Match(Set(three), null) && !Match(Set("Terminids"), null) &&
                    Match(Set("Terminids"), "Terminids") && !Match(Set("Terminids"), "Automatons");
                var words = asm.GetType("Hd2Qd.LobbyBrowser.Words", false);
                var format = words?.GetMethod("F", BindingFlags.Public | BindingFlags.Static);
                var zero = format == null ? "" : (string)format.Invoke(null, new object[] { "zh-CN", "front_count", new object[] { 0 } });
                Check("front filter edge cases behave", ok && zero == "0 个房间", "all=" + ok + " zero=" + zero);
            }
            catch (Exception e)
            {
                Check("front filter edge cases behave", false, (e.InnerException ?? e).Message);
            }
        }

        /// <summary>A settings folder of the test's own: the manager's own is not written to.</summary>
        /// <summary>Quick Deploy 0.25.0 opens window plugins as tabs. The plugin asks for one when
        /// host["tab"] is there and keeps its handle so a second Open shows the same tab; older
        /// managers and the standalone build still get host["window"]. Also checks that the
        /// V26–V30 fields survive the helper's JSON round trip.</summary>
        static void CheckTabAndUpstream(Assembly asm, string dll)
        {
            var src = Path.GetFullPath(Path.Combine(Path.GetDirectoryName(dll), "..", "src", "Plugin.cs"));
            if (File.Exists(src))
            {
                var text = File.ReadAllText(src);
                Check("plugin opens as a tab when offered",
                    text.Contains("host[\"tab\"]") && text.Contains("showTab") && text.Contains("host[\"window\"]"));
            }
            var names = asm.GetManifestResourceNames();
            foreach (var r in new[] { "Data.env_types.json", "Data.variant_types.json" })
                Check("resource " + r, names.Contains(r));
            var needs027 = true;
            foreach (var lang in new[] { "en", "zh-CN" })
            {
                var stream = names.Contains("Lang." + lang + ".json") ? asm.GetManifestResourceStream("Lang." + lang + ".json") : null;
                var words = stream == null ? "" : new StreamReader(stream).ReadToEnd();
                needs027 &= words.Contains("\"needs_027\"");
                Check(lang + " has the V26–V30 words", words.Contains("filter_map_all") && words.Contains("filter_variant_all")
                    && words.Contains("filter_difficulty_n") && words.Contains("you_here") && words.Contains("api_official")
                    && words.Contains("start_hint") && words.Contains("steam_not_running"));
                Check(lang + " names the region filter", words.Contains("filter_region_all") &&
                    words.Contains("filter_region_n") && words.Contains("region_pick") && words.Contains("region_count"));
                // the ping column is a Steam-relay measurement, never a host P2P RTT: say so
                Check(lang + " labels the relay, not host P2P", words.Contains("\"ping_tip\"") &&
                    (lang == "en" ? words.Contains("not to the host") && words.Contains("\"col_ping\": \"Relay\"")
                        : words.Contains("不是到房主") && words.Contains("\"col_ping\": \"中继\"")));
            }
            // a manager without run_command is told the version it needs, in its own language
            Check("both languages name the 0.27.0 requirement", needs027);
            var room = asm.GetType("Hd2Qd.LobbyBrowser.Room", false);
            Check("room carries map, variant and joined state", room != null
                && room.GetField("MapTypes", BindingFlags.NonPublic | BindingFlags.Instance) != null
                && room.GetField("Variants", BindingFlags.NonPublic | BindingFlags.Instance) != null
                && room.GetProperty("IsMine") != null);
            var scan = asm.GetType("Hd2Qd.LobbyBrowser.ScanResult", false);
            Check("joined lobby travels from the helper", scan != null
                && scan.GetField("SelfLobby", BindingFlags.NonPublic | BindingFlags.Instance) != null);
            var preset = asm.GetType("Hd2Qd.LobbyBrowser.Preset", false);
            Check("presets carry the new filters", preset != null
                && preset.GetField("Maps", BindingFlags.NonPublic | BindingFlags.Instance) != null
                && preset.GetField("Vars", BindingFlags.NonPublic | BindingFlags.Instance) != null
                && preset.GetField("Difficulties", BindingFlags.NonPublic | BindingFlags.Instance) != null
                && preset.GetField("Regions", BindingFlags.NonPublic | BindingFlags.Instance) != null);
            var filtersType = asm.GetType("Hd2Qd.LobbyBrowser.Filters", false);
            Check("filters carry regions to the helper", filtersType != null
                && filtersType.GetField("Regions", BindingFlags.NonPublic | BindingFlags.Instance) != null);
            if (filtersType != null)
            {
                try
                {
                    var filters = Activator.CreateInstance(filtersType, true);
                    ((System.Collections.IList)filtersType.GetField("Regions", BindingFlags.NonPublic | BindingFlags.Instance)
                        .GetValue(filters)).Add("NA");
                    var json = (Dictionary<string, object>)filtersType.GetMethod("ToJson", BindingFlags.NonPublic | BindingFlags.Instance)
                        .Invoke(filters, null);
                    var back = filtersType.GetMethod("FromJson", BindingFlags.NonPublic | BindingFlags.Static)
                        .Invoke(null, new object[] { json });
                    var regions = (System.Collections.IList)filtersType.GetField("Regions", BindingFlags.NonPublic | BindingFlags.Instance)
                        .GetValue(back);
                    Check("region filter survives the helper JSON", json.ContainsKey("regions") &&
                        regions.Count == 1 && Equals(regions[0], "NA"));
                }
                catch (Exception e)
                {
                    Check("region filter survives the helper JSON", false, (e.InnerException ?? e).Message);
                }
            }
            // The two-line planet cell is built as XAML text; parse it without opening a window.
            var page = asm.GetType("Hd2Qd.LobbyBrowser.LobbyPage", false);
            var theme = asm.GetType("Hd2Qd.LobbyBrowser.Theme", false);
            var rowXaml = page?.GetProperty("Row", BindingFlags.NonPublic | BindingFlags.Static)?.GetValue(null) as string;
            var parse = theme?.GetMethod("Parse", BindingFlags.NonPublic | BindingFlags.Static);
            try
            {
                var template = rowXaml != null && parse != null
                    ? parse.MakeGenericMethod(typeof(DataTemplate)).Invoke(null, new object[] { rowXaml }) : null;
                var containerXaml = page?.GetProperty("Container", BindingFlags.NonPublic | BindingFlags.Static)?.GetValue(null) as string;
                var mineWash = containerXaml != null && containerXaml.Contains("{Binding IsMine}")
                    && containerXaml.Contains("$YellowWash$") && !containerXaml.Contains("#33C8A13A");
                Check("lobby row binds planet and front detail lines", template is DataTemplate &&
                    rowXaml.Contains("{Binding SubText}") && rowXaml.Contains("{Binding VariantText}") &&
                    room.GetProperty("VariantText") != null && mineWash,
                    "wash=" + mineWash);
            }
            catch (Exception e)
            {
                Check("lobby row binds planet and front detail lines", false, (e.InnerException ?? e).Message);
            }
            // A variant is planet-level: ticking it must add its planets to the scan targets.
            var war = asm.GetType("Hd2Qd.LobbyBrowser.War", false);
            var forVariants = war?.GetMethod("PlanetsFor", BindingFlags.NonPublic | BindingFlags.Static);
            if (forVariants == null)
                Check("variant tick adds its planets to the scan", false, "War.PlanetsFor missing");
            else
            {
                var effects = new Dictionary<int, List<string>>
                {
                    [7] = new List<string> { "votesnatch", "invasion" },
                    [8] = new List<string> { "jet" },
                };
                var targets = (System.Collections.IEnumerable)forVariants.Invoke(null,
                    new object[] { effects, new List<string> { "VOTESNATCH" } });
                var triOpen = asm.GetType("Hd2Qd.LobbyBrowser.LobbyPage", false)?
                    .GetMethod("TriMatch", BindingFlags.NonPublic | BindingFlags.Static);
                bool Tri<T>(IEnumerable<T> values, HashSet<T> include, HashSet<T> exclude) =>
                    triOpen != null && (bool)triOpen.MakeGenericMethod(typeof(T))
                        .Invoke(null, new object[] { values, include, exclude });
                var cases = new[]
                {
                    Tri(new[] { 1, 2 }, new HashSet<int> { 1 }, new HashSet<int> { 2 }),
                    Tri(new[] { 1 }, new HashSet<int>(), new HashSet<int> { 1 }),
                    Tri(new[] { 1 }, new HashSet<int> { 3 }, new HashSet<int>()),
                    Tri(new[] { 1 }, new HashSet<int>(), new HashSet<int>()),
                    Tri(new[] { "a" }, new HashSet<string>(), new HashSet<string> { "b" }),
                    Tri(new[] { "b" }, new HashSet<string>(), new HashSet<string> { "b" }),
                };
                var tri = cases.SequenceEqual(new[] { false, false, false, true, true, false });
                Check("variant tick adds its planets to the scan", targets.Cast<int>().SequenceEqual(new[] { 7 }) && tri,
                    "planets=" + string.Join(",", targets.Cast<int>()) + " found=" + (triOpen != null) +
                    " triMatch=" + string.Join(",", cases.Select(v => v ? "1" : "0")));
            }
            // The planet picker is a sector → planet tick menu, not a wall of sector chips.
            var root = Path.GetFullPath(Path.Combine(Path.GetDirectoryName(dll), "..", "src"));
            var pickerSrc = Path.Combine(root, "Picker.cs");
            var pageSrc = Path.Combine(root, "BrowserWindow.cs");
            if (File.Exists(pickerSrc) && File.Exists(pageSrc))
            {
                var pickerText = File.ReadAllText(pickerSrc);
                var pageText = File.ReadAllText(pageSrc);
                Check("planet picker is a grouped tick menu", pickerText.Contains("IsThreeState") &&
                    pageText.Contains("grouped: true") && pageText.Contains("War.PlanetsFor"));
                // upstream's planet menu shows live players: sectors carry their total, planets
                // their own count, both warm yellow when non-zero, busiest first
                Check("planet menu carries live counts", pickerText.Contains("internal long Count;") &&
                    pickerText.Contains("total > 0 ? Theme.B(\"Yellow\") : Theme.B(\"Muted\")") &&
                    pickerText.Contains("item.Hot ? Theme.B(\"Yellow\") : Theme.B(\"Muted\")") &&
                    pageText.Contains("Live.Counts()") && pageText.Contains("OrderByDescending(g => g.Total)") &&
                    pageText.Contains("OrderByDescending(Count)"));
                // Region is upstream's local filter: the seven codes are ticked in their own
                // menu and applied to the rows shown, not passed to the Steam lobby query.
                Check("region filter is a local row filter",
                    pageText.Contains("void PickRegions()") && pageText.Contains("MatchesRegion(r)") &&
                    pageText.Contains("_regions.Contains(room.Region.Trim().ToUpperInvariant())") &&
                    pageText.Contains("var items = new[] { \"AS\", \"NA\", \"EU\", \"OC\", \"SA\", \"ME\", \"AF\" }"));
                Check("front menu filters current rows locally",
                    pageText.Contains("void PickFronts()") && pageText.Contains("front_count") &&
                    pageText.Contains("MatchesFront(_fronts, r)") &&
                    pageText.Contains("internal static bool AllFronts(HashSet<string> fronts)") &&
                    !pageText.Contains("filters.Fronts.Add") &&
                    pageText.Contains("List<string> SelectedFronts()") &&
                    pageText.Contains("Live.Pick(fronts,"));
                Check("tri-state map and variant rows",
                    pageText.Contains("void PickMaps()") && pageText.Contains("void PickVariants()") &&
                    pageText.Contains("triState: true") &&
                    pageText.Contains("MatchesMap(r)") && pageText.Contains("MatchesVariant(r)") &&
                    pageText.Contains("TriMatch(room.MapTypes, _mapSel, _mapEx)") &&
                    pageText.Contains("TriMatch(room.Variants, _varSel, _varEx)") &&
                    pageText.Contains("var variants = _varSel.ToList();"));
                var enText = File.ReadAllText(Path.Combine(root, "Lang", "en.json"));
                var zhText = File.ReadAllText(Path.Combine(root, "Lang", "zh-CN.json"));
                var uiText = File.ReadAllText(Path.Combine(root, "Ui.xaml"));
                Check("front menu is translated",
                    new[] { "filter_front_all", "filter_front_n", "front_pick", "front_count" }
                        .All(k => enText.Contains("\"" + k + "\"") && zhText.Contains("\"" + k + "\"")));
                var wordsType = asm.GetType("Hd2Qd.LobbyBrowser.Words", false);
                var get = wordsType?.GetMethod("Get", BindingFlags.Public | BindingFlags.Static);
                string Label(string lang, string key) => get == null ? "" : (string)get.Invoke(null, new object[] { lang, key });
                var labels = new[] { "filter_planet_all", "filter_front_all", "diff_any", "filter_mission_all", "filter_map_all", "filter_variant_all", "filter_region_all" };
                Check("default filter labels are short",
                    labels.All(k => Label("zh-CN", k).Length <= 4 && Label("en", k).Length <= 16) &&
                    pageText.Contains("Padding = new Thickness(8, 0, 8, 0)"));
                Check("scan range slider menu",
                    pageText.Contains("readonly Button _scanRangeButton") &&
                    pageText.Contains("void PickScanRange()") &&
                    pageText.Contains("new Slider") && pageText.Contains("Minimum = 5 *") &&
                    pageText.Contains("Maximum = 15 *") && pageText.Contains("IsSnapToTickEnabled = true") &&
                    pageText.Contains("ValueChanged +=") && pageText.Contains("ScanSettings.Save(_home, _scanTotal") &&
                    pageText.Contains("_scanTotal = ScanSettings.Load(_home") &&
                    pageText.Contains("List<string> SelectedFronts()") &&
                    pageText.Contains("SelectedFronts()") &&
                    !pageText.Contains("Minimum = 3") && !pageText.Contains("Maximum = 10") &&
                    !pageText.Contains("Live.Pick(new List<string> { \"Terminids\", \"Automatons\", \"Illuminate\" }") &&
                    pageText.Contains("ScanSettings.EstimateSeconds") &&
                    System.Text.RegularExpressions.Regex.IsMatch(pageText, @"BuildHeader\(\);\s*UpdateFilterLabels\(\);\s*_showHint = true;") &&
                    uiText.Contains("x:Key=\"Range\" TargetType=\"Slider\"") &&
                    Label("zh-CN", "scan_range") == "总计扫描" && Label("en", "scan_range") == "Total scan" &&
                    new[] { "scan_range", "scan_per_front", "scan_estimate", "scan_tip" }
                        .All(k => enText.Contains("\"" + k + "\"") && zhText.Contains("\"" + k + "\"")));
                Check("variant planets are shown explicitly",
                    Label("zh-CN", "scan_variant_n") == "（+{0} 变种）" &&
                    Label("en", "scan_variant_n") == " (+{0} variants)" &&
                    Label("zh-CN", "found_variant") == "{1} 个星球上共 {0} 个房间（含 {2} 颗变种星球）。" &&
                    Label("en", "found_variant") == "{0} lobbies on {1} planets ({2} from the variant filter)." &&
                    pageText.Contains("_variantExtra") && pageText.Contains("scan_variant_n") &&
                    pageText.Contains("found_variant"),
                    "zh=" + Label("zh-CN", "scan_variant_n") + " en=" + Label("en", "found_variant"));
                Check("switches are toggle buttons",
                    pageText.Contains("new ToggleButton") && pageText.Contains("Theme.S(\"ToggleChip\")") &&
                    uiText.Contains("x:Key=\"ToggleChip\" TargetType=\"ToggleButton\"") &&
                    uiText.Contains("Property=\"IsChecked\" Value=\"True\"") &&
                    !pageText.Contains("CheckBox Tick("));
                Check("refresh is primary and docked right",
                    pageText.Contains("Farm(Words.Get(lang, \"refresh\"), \"Primary\")") &&
                    pageText.Contains("DockPanel.SetDock(_refresh, Dock.Right)") &&
                    !pageText.Contains("bar.Children.Add(_refresh)"));
                var aboutDock = pageText.IndexOf("DockPanel.SetDock(_aboutButton, Dock.Right)", StringComparison.Ordinal);
                var infoLine = pageText.IndexOf("line.Children.Add(info)", StringComparison.Ordinal);
                Check("about card credits upstream",
                    pageText.Contains("readonly Button _aboutButton") && pageText.Contains("void PickAbout()") &&
                    pageText.Contains("Placement = PlacementMode.Top") &&
                    pageText.Contains("const string Upstream = \"https://github.com/QLongYan/HD2LobbyBrowser\";") &&
                    pageText.Contains("const string Hd2Runtime = \"https://github.com/SkyeShade/HD2Runtime\";") &&
                    pageText.Contains("const string Filediver = \"https://github.com/xypwn/filediver\";") &&
                    pageText.Contains("const string PluginRepo = \"https://github.com/ahe-meow/hd2qd-lobbybrowser\";") &&
                    pageText.Contains("const string AuthorQq = \"https://qm.qq.com/q/n3kmlnv2so\";") &&
                    pageText.Contains("https://space.bilibili.com/38739761") &&
                    pageText.Contains("FileName = url, UseShellExecute = true") &&
                    pageText.Contains("new Hyperlink(new Run(Words.Get(_lang, label)))") &&
                    !pageText.Contains("new Run(url)") &&
                    pageText.Contains("_aboutShown") && pageText.Contains("Root.Loaded") &&
                    pageText.Contains("DockPanel.SetDock(_joinSplit, Dock.Right)") &&
                    aboutDock > 0 && infoLine > aboutDock &&
                    new[] { "about_title", "about_credits_title", "about_credit", "about_bili_label", "about_bili_open",
                            "about_upstream_detail", "about_repo_label", "about_repo_open",
                            "about_data_before", "about_data_mid", "about_data_after",
                            "about_runtime_label", "about_runtime_open", "about_filediver_label", "about_filediver_open",
                            "about_author_title", "about_author_label", "about_author_open", "about_author_note",
                            "about_author_repo_label", "about_author_repo_open" }
                        .All(k => enText.Contains("\"" + k + "\"") && zhText.Contains("\"" + k + "\"")),
                    "dock=" + aboutDock + " info=" + infoLine);
                Check("join split opens random join below",
                    // the old bottom-row random button is gone for good
                    !pageText.Contains("DockPanel.SetDock(_randomButton") &&
                    !pageText.Contains("Farm(Words.Get(lang, \"rand_btn\"), \"Ghost\")") &&
                    // Join and its arrow are two segments of one split container
                    pageText.Contains("readonly Grid _joinSplit") &&
                    pageText.Contains("readonly Button _joinArrow") &&
                    pageText.Contains("_joinSplit.Children.Add(_join)") &&
                    pageText.Contains("_joinSplit.Children.Add(_joinArrow)") &&
                    // the dropdown hangs below the split; hover or a click on the arrow opens it
                    pageText.Contains("PlacementTarget = _joinSplit, Placement = PlacementMode.Bottom") &&
                    pageText.Contains("_joinArrow.MouseEnter +=") &&
                    pageText.Contains("_joinArrow.Click +=") &&
                    pageText.Contains("Chrome.Name(_joinArrow, Words.Get(_lang, \"rand_title\"), \"join_options\")") &&
                    // its single Ghost item still runs the untouched random-join panel
                    pageText.Contains("Farm(Words.Get(_lang, \"rand_btn\"), \"Ghost\")") &&
                    pageText.Contains("Chrome.Name(rand, Words.Get(_lang, \"rand_btn\"), \"rand_join\")") &&
                    pageText.Contains("void PickRandom()") &&
                    pageText.Contains("RandomJoin.Pick(") && pageText.Contains("RandomJoin.Pool(") &&
                    pageText.Contains("PlacementTarget = _joinSplit, Placement = PlacementMode.Top"),
                    "Join must be a split with a bottom dropdown, not a second bottom-row button");
                string MethodBody(string name)
                {
                    var at = pageText.IndexOf("void " + name + "(", StringComparison.Ordinal);
                    if (at < 0) return "";
                    var end = pageText.IndexOf("\n        void ", at + 10, StringComparison.Ordinal);
                    return end < 0 ? pageText.Substring(at) : pageText.Substring(at, end - at);
                }
                var aboutBody = MethodBody("PickAbout");
                var randomBody = MethodBody("PickRandom");
                Check("about and random settings cards are opaque",
                    aboutBody.Contains("Theme.SolidCard(") && !aboutBody.Contains("Theme.Card(") &&
                    randomBody.Contains("Theme.SolidCard(") && !randomBody.Contains("Theme.Card("),
                    "about=" + aboutBody.Contains("Theme.SolidCard(") +
                    " random=" + randomBody.Contains("Theme.SolidCard("));
                // Join is 116 + 1 + 32 = 149 wide and 40 high; the dropdown card's 1px
                // border leaves a 147 x 38 Ghost item, so it reads as the same control.
                var dropAt = pageText.IndexOf("var rand = Farm(", StringComparison.Ordinal);
                var dropEnd = dropAt < 0 ? -1 : pageText.IndexOf("_joinSplit.MouseEnter +=", dropAt, StringComparison.Ordinal);
                var dropBody = dropAt < 0 || dropEnd < 0 ? "" : pageText.Substring(dropAt, dropEnd - dropAt);
                bool Dim(string prop, int value)
                {
                    if (dropBody.Contains(prop + " = " + value)) return true;
                    var decl = System.Text.RegularExpressions.Regex.Match(dropBody,
                        @"\b(?:const|static\s+readonly)\s+(?:int|double)\s+(\w+)\s*=\s*" + value + @"\s*;");
                    return decl.Success && System.Text.RegularExpressions.Regex.IsMatch(dropBody,
                        prop + @"\s*=\s*" + System.Text.RegularExpressions.Regex.Escape(decl.Groups[1].Value) + @"\b");
                }
                Check("random-join item is sized like the Join split",
                    dropBody.Contains("_joinOptions.Child = Theme.SolidCard(rand, 0)") &&
                    dropBody.Contains("var rand = Farm(Words.Get(_lang, \"rand_btn\"), \"Ghost\")") &&
                    dropBody.Contains("rand.ToolTip = Words.Get(_lang, \"rand_tip\")") &&
                    dropBody.Contains("Chrome.Name(rand, Words.Get(_lang, \"rand_btn\"), \"rand_join\")") &&
                    dropBody.Contains("rand.Click += (s, e) => { _joinOptions.IsOpen = false; PickRandom(); }") &&
                    // Farm's 6px right margin would widen the card past the split
                    dropBody.Contains("rand.Margin = new Thickness(0)") &&
                    Dim("Width", 147) && Dim("Height", 38),
                    "item=" + (dropBody.Length == 0 ? "not found" :
                        dropBody.Replace("\n", " ").Substring(0, Math.Min(300, dropBody.Length))));
                Check("random join footer separates the two buttons",
                    randomBody.Contains("DockPanel.SetDock(go, Dock.Right)") &&
                    randomBody.Contains("DockPanel.SetDock(cancel, Dock.Right)") &&
                    (randomBody.Contains("go.Margin = new Thickness(8, 0, 0, 0)") ||
                     randomBody.Contains("cancel.Margin = new Thickness(0, 0, 8, 0)")),
                    "Cancel and Random join must have one 8px gap");
                var missionsBody = MethodBody("PickMissions");
                Check("unknown mission naming lives in the Mission card",
                    missionsBody.Contains("UnknownMissions()") &&
                    missionsBody.Contains("Picker.Show(") &&
                    missionsBody.Contains("mission_name_btn") &&
                    !pageText.Contains("readonly Button _nameUnknown") &&
                    !pageText.Contains("bar.Children.Add(_nameUnknown)") &&
                    !pageText.Contains("void UpdateNameButton()") &&
                    pageText.Contains("void NameMissions(FrameworkElement anchor)"),
                    "naming must be a footer action of the Mission picker, not a filter-bar button");
                var nameBody = MethodBody("NameMission");
                Check("mission naming has its own text input",
                    nameBody.Contains("Theme.S(\"Input\")") &&
                    nameBody.Contains("new TextBox") &&
                    nameBody.Contains("mission_name_save") &&
                    nameBody.Contains("mission_name_empty") &&
                    !nameBody.Contains("_askText") &&
                    !nameBody.Contains("mission_name_no_dialog") &&
                    nameBody.Contains("StaysOpen = false"),
                    "naming must not depend on a non-contract host callback, and must close on focus loss");
                Check("mission naming strings are translated",
                    new[] { "mission_name_title", "mission_name_prompt", "mission_name_save",
                            "mission_name_empty", "mission_named", "mission_save_failed" }
                        .All(k => Label("zh-CN", k) != k && Label("en", k) != k &&
                            !string.IsNullOrEmpty(Label("zh-CN", k)) && !string.IsNullOrEmpty(Label("en", k))));
                var syncJoin = pageText.IndexOf("void SyncJoin(Room room)", StringComparison.Ordinal);
                var syncEnd = syncJoin < 0 ? -1 : pageText.IndexOf("\n        void ", syncJoin + 10, StringComparison.Ordinal);
                var syncBody = syncJoin < 0 || syncEnd < 0 ? "" : pageText.Substring(syncJoin, syncEnd - syncJoin);
                Check("join arrow stays enabled without a selected row",
                    pageText.Contains("readonly Button _joinArrow") &&
                    syncBody.Contains("_join.IsEnabled =") && !syncBody.Contains("_joinArrow"),
                    "SyncJoin must only drive the primary Join segment");
                Check("random join and author keys are translated",
                    new[] { "rand_btn", "rand_title", "rand_desc", "rand_tip", "rand_none", "rand_count",
                            "rand_min", "rand_max", "rand_go", "rand_cancel", "about_bili_label", "about_bili_open" }
                        .All(k => Label("zh-CN", k) != k && Label("en", k) != k &&
                            !string.IsNullOrEmpty(Label("zh-CN", k)) && !string.IsNullOrEmpty(Label("en", k))));
                Check("worldwide scan reports a worldwide scan",
                    pageText.Contains("SetProgress(\"steam\", 0, 0, null, lang)") &&
                    pageText.Contains("found_world_ok") &&
                    enText.Contains("\"found_world_ok\"") && zhText.Contains("\"found_world_ok\""));
                // The Join row must keep its bottom frame when no progress is showing: the
                // status/detail pair is one stack, and the hairline lives outside that flow.
                Check("bottom frame survives an idle scan",
                    pageText.Contains("new Thickness(20, 18, 20, 18)") &&
                    pageText.Contains("var info = new StackPanel") &&
                    pageText.Contains("info.Children.Add(_progressDetail)") &&
                    pageText.Contains("Grid.SetRow(_progressTrack, 3)") &&
                    !pageText.Contains("bottom.RowDefinitions.Add"));
                // Indeterminate motion is a packet that fades in at the left and out at the
                // right, never a bar that bounces off the margins; determinate motion eases.
                Check("progress sweeps across instead of bouncing",
                    pageText.Contains("new DoubleAnimation(-dash, _progressWidth, duration)") &&
                    pageText.Contains("LinearDoubleKeyFrame(0, KeyTime.FromPercent(0))") &&
                    pageText.Contains("LinearDoubleKeyFrame(0, KeyTime.FromPercent(1))") &&
                    !pageText.Contains("_progressTimer"));
                Check("determinate progress eases to its target",
                    pageText.Contains("new DoubleAnimation(_progressScale.ScaleX, target, TimeSpan.FromMilliseconds(280))") &&
                    pageText.Contains("EasingMode.EaseOut") && pageText.Contains("FillBehavior.HoldEnd"));
                Check("open refreshes at once, like upstream", pageText.Contains("_page.Refresh();") &&
                    pageText.Contains("SteamRunning()") && pageText.Contains("steam_not_running") &&
                    pageText.Contains("Live.Warm(_home)"));
                // 0.25's acrylic paints Ground900 translucent behind a tab. A second, opaque
                // Ground900 on the content root hides that texture and looks black beside the
                // margin, so the root must stay transparent and let the host's ground show.
                Check("content root reuses the manager's ground",
                    !pageText.Contains("MinHeight = 560, Background = Theme.B(\"Ground900\")") &&
                    pageText.Contains("var root = new Grid {") && pageText.Contains("Background = Brushes.Transparent"));
                var warSrc = Path.Combine(root, "War.cs");
                var warText = File.Exists(warSrc) ? File.ReadAllText(warSrc) : "";
                Check("variant table warms before the first scan", warText.Contains("new Timer") &&
                    warText.Contains("X-Super-Client") && warText.Contains("Accept-Language") &&
                    pageText.Contains("War.Warm(_home)") && pageText.Contains("Tables.VariantKeys()"));
            }
            // A planet the live API did not label must still be picked from the static front
            // table. Without it a front can disappear from the scan entirely.
            var live = asm.GetType("Hd2Qd.LobbyBrowser.Live", false);
            var flags = BindingFlags.NonPublic | BindingFlags.Static;
            var counts = live?.GetField("_counts", flags);
            var fronts = live?.GetField("_fronts", flags);
            var choose = live?.GetMethod("Choose", flags);
            if (counts == null || fronts == null || choose == null)
                Check("planet pick falls back to the static front table", false, "Live.Choose missing");
            else
            {
                var savedCounts = counts.GetValue(null);
                var savedFronts = fronts.GetValue(null);
                try
                {
                    counts.SetValue(null, new Dictionary<int, int> { [2] = 11 });
                    fronts.SetValue(null, new Dictionary<int, string>());
                    var picked = (System.Collections.IEnumerable)choose.Invoke(null,
                        new object[] { new List<string> { "Terminids" }, 4 });
                    Check("planet pick falls back to the static front table", picked.Cast<int>().Contains(2));
                }
                finally
                {
                    counts.SetValue(null, savedCounts);
                    fronts.SetValue(null, savedFronts);
                }
            }
        }

        /// <summary>Popup panels must be opaque: the manager's Ground700 can be an acrylic
        /// brush, so a Card used inside a Popup lets the lobby rows bleed through its text.
        /// Ask the real Theme for a brush and a card and measure the colours it returns.</summary>
        static void CheckOpaquePopups(Assembly asm)
        {
            var theme = asm.GetType("Hd2Qd.LobbyBrowser.Theme", false);
            var flags = BindingFlags.NonPublic | BindingFlags.Static;
            var opaque = theme?.GetMethod("Opaque", flags);
            var solidCard = theme?.GetMethod("SolidCard", flags);
            var hex = theme?.GetMethod("Hex", flags);
            var shape = opaque != null && opaque.ReturnType != typeof(void) &&
                typeof(Brush).IsAssignableFrom(opaque.ReturnType) &&
                opaque.GetParameters().Length == 1 && opaque.GetParameters()[0].ParameterType == typeof(string) &&
                solidCard != null && solidCard.ReturnType == typeof(System.Windows.Controls.Border) &&
                solidCard.GetParameters().Length == 2 &&
                solidCard.GetParameters()[0].ParameterType == typeof(UIElement) &&
                solidCard.GetParameters()[1].ParameterType == typeof(double) && hex != null;
            Check("Theme.Opaque and Theme.SolidCard have the card shape", shape,
                "opaque=" + (opaque != null) + " solidCard=" + (solidCard != null) + " hex=" + (hex != null));
            if (!shape)
            {
                Check("opaque popup brush keeps the theme colour", false, "Theme.Opaque missing");
                Check("solid card paints an opaque panel", false, "Theme.SolidCard missing");
                return;
            }
            try
            {
                var brush = (SolidColorBrush)opaque.Invoke(null, new object[] { "Ground700" });
                var themed = (Color)ColorConverter.ConvertFromString((string)hex.Invoke(null, new object[] { "Ground700" }));
                Check("opaque popup brush keeps the theme colour",
                    brush != null && brush.Color.A == 255 && brush.Color.R == themed.R &&
                    brush.Color.G == themed.G && brush.Color.B == themed.B,
                    (brush == null ? "null" : brush.Color.ToString()) + " vs themed " + themed.ToString());
                var card = (System.Windows.Controls.Border)solidCard.Invoke(null, new object[] { new System.Windows.Controls.TextBlock(), 0.0 });
                var background = card?.Background as SolidColorBrush;
                var edge = card?.BorderBrush as SolidColorBrush;
                Check("solid card paints an opaque panel",
                    card != null && background != null && background.Color.A == 255 &&
                    edge != null && edge.Color.A == 255 &&
                    card.BorderThickness.Equals(new Thickness(1)) && card.Padding.Equals(new Thickness(0)) &&
                    card.Child is System.Windows.Controls.TextBlock,
                    card == null ? "null" : "bg=" + (background == null ? "none" : background.Color.ToString()) +
                        " edge=" + (edge == null ? "none" : edge.Color.ToString()) +
                        " border=" + card.BorderThickness + " padding=" + card.Padding);
            }
            catch (Exception e)
            {
                Check("opaque popup brush keeps the theme colour", false, (e.InnerException ?? e).Message);
                Check("solid card paints an opaque panel", false, (e.InnerException ?? e).Message);
            }
        }

        /// <summary>The card in the manager's plugin list must name the upstream project and both
        /// authors, in both languages, keep links in the About card, and stay under 400 characters.</summary>
        static void CheckSummary(Assembly asm)
        {
            var words = asm.GetType("Hd2Qd.LobbyBrowser.Words");
            var get = words != null ? words.GetMethod("Get", BindingFlags.Public | BindingFlags.Static) : null;
            if (get == null) { Check("summary names both authors without links", false, "Words.Get missing"); return; }
            var en = (string)get.Invoke(null, new object[] { "en", "summary" });
            var zh = (string)get.Invoke(null, new object[] { "zh-CN", "summary" });
            var ok = en != null && zh != null
                && en.Contains("QLongYan") && en.Contains("HD2LobbyBrowser")
                && en.Contains("mmmzq") && !en.Contains("https://") && en.Length <= 400
                && zh.Contains("QLongYan") && zh.Contains("HD2LobbyBrowser")
                && zh.Contains("mmmzq") && !zh.Contains("https://") && zh.Length <= 400;
            Check("summary names both authors without links", ok,
                "en=" + (en == null ? -1 : en.Length) + " zh=" + (zh == null ? -1 : zh.Length));
        }

        /// <summary>The tag system: shared library (30 tags, 6 palette colours, unique names),
        /// ordered per-host lists (10 max), tri-state filter, export/import merge and overwrite,
        /// legacy follows.json migration, preset migration and name-based mission filter.</summary>
        static void CheckTagsSystem(Assembly asm)
        {
            var flags = BindingFlags.NonPublic | BindingFlags.Static;
            var inst = BindingFlags.NonPublic | BindingFlags.Instance;
            try
            {
                var tagsType = asm.GetType("Hd2Qd.LobbyBrowser.Tags");
                var libType = asm.GetType("Hd2Qd.LobbyBrowser.TagLibrary");
                var tagType = asm.GetType("Hd2Qd.LobbyBrowser.Tag");
                var roomType = asm.GetType("Hd2Qd.LobbyBrowser.Room");
                var pageType = asm.GetType("Hd2Qd.LobbyBrowser.LobbyPage");
                if (tagsType == null || libType == null || tagType == null || roomType == null || pageType == null)
                { Check("tag library core", false, "Tags/TagLibrary/Tag/Room/LobbyPage missing"); return; }

                var palette = (string[])tagsType.GetField("Palette", flags).GetValue(null);
                var defaultColor = tagsType.GetMethod("DefaultColor", flags);
                var newTag = tagsType.GetMethod("NewTag", flags);
                var rename = tagsType.GetMethod("Rename", flags);
                var attach = tagsType.GetMethod("Attach", flags);
                var detach = tagsType.GetMethod("Detach", flags);
                var deleteTag = tagsType.GetMethod("DeleteTag", flags);
                var hostTags = tagsType.GetMethod("HostTags", flags);
                var matches = tagsType.GetMethod("Matches", flags);
                var save = tagsType.GetMethod("Save", flags);
                var load = tagsType.GetMethod("Load", flags);
                var export = tagsType.GetMethod("ExportJson", flags);
                var readExport = tagsType.GetMethod("ReadExport", flags);
                var merge = tagsType.GetMethod("Merge", flags);
                var readImport = tagsType.GetMethod("ReadImport", flags);
                if (palette == null || defaultColor == null || newTag == null || rename == null || attach == null
                    || detach == null || deleteTag == null || hostTags == null || matches == null || save == null
                    || load == null || export == null || readExport == null || merge == null || readImport == null)
                { Check("tag library core", false, "Tags members missing"); return; }

                var lib = Activator.CreateInstance(libType, true);
                object Add(object target, string name, string color)
                {
                    var args = new object[] { target, name, color, null };
                    var tag = newTag.Invoke(null, args);
                    return tag;
                }
                var t1 = Add(lib, "好友", "yellow");
                var t2 = Add(lib, "常玩", "blue");
                var id1 = (string)tagType.GetField("Id", inst).GetValue(t1);
                var id2 = (string)tagType.GetField("Id", inst).GetValue(t2);
                var dup = Add(lib, " 好友 ", "green");
                var paletteOk = palette.SequenceEqual(new[] { "yellow", "blue", "green", "purple", "orange", "teal", "red", "pink", "sky", "lime" })
                    && (string)defaultColor.Invoke(null, new object[] { lib }) == "green";
                var coreOk = id1.Length == 8 && id2.Length == 8 && id1 != id2 && dup == null
                    && (bool)attach.Invoke(null, new object[] { lib, "76561198055677224", id1, null })
                    && (bool)attach.Invoke(null, new object[] { lib, "76561198055677224", id2, null })
                    && (bool)attach.Invoke(null, new object[] { lib, "e:ABCDEF1234567890", id1, null })
                    && !(bool)attach.Invoke(null, new object[] { lib, "76561198055677224", id1, null })
                    && !(bool)attach.Invoke(null, new object[] { lib, "bad host", id1, null });
                // reorder through the host list (first shown, +N)
                var hostList = (System.Collections.IList)hostTags.Invoke(null, new object[] { lib, "76561198055677224" });
                hostList.Remove(id1);
                hostList.Add(id1);
                var ordered = string.Join(",", hostList.Cast<string>()) == id2 + "," + id1;
                // rename keeps id; delete detaches from every host
                var renameOk = (bool)rename.Invoke(null, new object[] { lib, id1, "熟人", "purple", null })
                    && (string)tagType.GetField("Name", inst).GetValue(t1) == "熟人"
                    && (string)tagType.GetField("Color", inst).GetValue(t1) == "purple"
                    && (bool)rename.Invoke(null, new object[] { lib, id1, "常玩", "purple", null }) == false;
                var removed = (int)deleteTag.Invoke(null, new object[] { lib, id1 });
                var deletedOk = removed == 2 && ((System.Collections.IList)hostTags.Invoke(null, new object[] { lib, "e:ABCDEF1234567890" })).Count == 0
                    && ((System.Collections.IList)hostTags.Invoke(null, new object[] { lib, "76561198055677224" })).Count == 1;
                var capLib = Activator.CreateInstance(libType, true);
                var capOk = true;
                for (var i = 0; i < 30; i++) if (Add(capLib, "t" + i, palette[i % 6]) == null) capOk = false;
                var over = Add(capLib, "t30", "yellow");
                var hostCapOk = true;
                for (var i = 0; i < 10; i++)
                {
                    var id = (string)tagType.GetField("Id", inst).GetValue(((System.Collections.IList)libType.GetField("Tags", inst).GetValue(capLib))[i]);
                    if (!(bool)attach.Invoke(null, new object[] { capLib, "76561198000000001", id, null })) hostCapOk = false;
                }
                var eleventh = (string)tagType.GetField("Id", inst).GetValue(((System.Collections.IList)libType.GetField("Tags", inst).GetValue(capLib))[10]);
                hostCapOk = hostCapOk && !(bool)attach.Invoke(null, new object[] { capLib, "76561198000000001", eleventh, null });

                // save/load round trip through tags.json
                var home = Path.Combine(Home(), "tags-" + Guid.NewGuid().ToString("N"));
                var saveError = (string)save.Invoke(null, new object[] { home, lib });
                var back = load.Invoke(null, new object[] { home });
                var backList = (System.Collections.IList)libType.GetField("Tags", inst).GetValue(back);
                var backHosts = (System.Collections.IDictionary)libType.GetField("Hosts", inst).GetValue(back);
                var fileOk = saveError == null && File.Exists(Path.Combine(home, "lobbybrowser", "tags.json"))
                    && backList.Count == 1 && backHosts.Count == 1
                    && (string)tagType.GetField("Name", inst).GetValue(backList[0]) == "常玩";

                // tri-state matching over a host's ordered tags
                object RoomWith(string hostId, string entity)
                {
                    var room = Activator.CreateInstance(roomType, true);
                    roomType.GetField("HostId", inst).SetValue(room, hostId);
                    roomType.GetField("HostEntity", inst).SetValue(room, entity);
                    roomType.GetField("Platform", inst).SetValue(room, "steam");
                    return room;
                }
                var room = RoomWith("76561198055677224", "");
                bool M(HashSet<string> i, HashSet<string> e) => (bool)matches.Invoke(null, new object[] { lib, room, i, e });
                var inc = new HashSet<string> { id2 };
                var exc = new HashSet<string> { id2 };
                var none = new HashSet<string>();
                var matchOk = M(none, none) && M(inc, none) && !M(none, exc) && M(inc, new HashSet<string> { "zzzz" });

                // export / read / merge (same name reuses local tag and colour; new tag added; host union)
                var local2 = Activator.CreateInstance(libType, true);
                var localFriend = Add(local2, "好友", "green");
                var localFriendId = (string)tagType.GetField("Id", inst).GetValue(localFriend);
                var fileJson = "{\"version\":1,\"tags\":[{\"id\":\"a1b2c3d4\",\"name\":\"好友\",\"color\":\"yellow\"},"
                    + "{\"id\":\"e5f6a7b8\",\"name\":\"新标签\",\"color\":\"teal\"},{\"id\":\"ffffffff\",\"name\":\"怪色\",\"color\":\"nope\"}],"
                    + "\"hosts\":{\"76561198055677224\":[\"a1b2c3d4\",\"e5f6a7b8\",\"e5f6a7b8\"],\"bad host\":[\"a1b2c3d4\"],"
                    + "\"76561198055677225\":[\"ffffffff\",\"00000000\"]}}";
                var readArgs = new object[] { fileJson, null, 0, 0, null };
                var readOk = (bool)readExport.Invoke(null, readArgs);
                var fileLib = readArgs[1];
                var mergeArgs = new object[] { local2, fileLib, null, 0, 0, 0, 0, null };
                var mergeOk = (bool)merge.Invoke(null, mergeArgs);
                var merged = mergeArgs[2];
                var mergedList = (System.Collections.IList)libType.GetField("Tags", inst).GetValue(merged);
                var mergedHosts = (System.Collections.IDictionary)libType.GetField("Hosts", inst).GetValue(merged);
                var mergedIds = mergedList.Cast<object>().ToDictionary(t => (string)tagType.GetField("Name", inst).GetValue(t), t => (string)tagType.GetField("Id", inst).GetValue(t));
                var friendColor = mergedList.Cast<object>().Where(t => (string)tagType.GetField("Name", inst).GetValue(t) == "好友").Select(t => (string)tagType.GetField("Color", inst).GetValue(t)).FirstOrDefault();
                var host1 = mergedHosts.Contains("76561198055677224") ? ((System.Collections.IList)mergedHosts["76561198055677224"]).Cast<string>().ToList() : new List<string>();
                var host2 = mergedHosts.Contains("76561198055677225") ? ((System.Collections.IList)mergedHosts["76561198055677225"]).Cast<string>().ToList() : new List<string>();
                var mergeRules = readOk && mergeOk && mergedList.Count == 3 && mergedIds["好友"] == localFriendId
                    && friendColor == "green" && mergedIds.ContainsKey("新标签") && mergedIds["新标签"] == "e5f6a7b8"
                    && mergedIds.ContainsKey("怪色") && host1.SequenceEqual(new[] { localFriendId, "e5f6a7b8" })
                    && host2.SequenceEqual(new[] { mergedIds["怪色"] }) && (int)readArgs[2] == 2 && (int)readArgs[3] == 0
                    && (int)mergeArgs[6] == 2;
                // merge over 30 refuses; a too-long host list truncates to 10 on read
                var bigJson = export.Invoke(null, new object[] { capLib }) as string;
                var fullArgs = new object[] { bigJson, null, 0, 0, null };
                readExport.Invoke(null, fullArgs);
                var fullLib = fullArgs[1];
                var fullTags = (System.Collections.IList)libType.GetField("Tags", inst).GetValue(fullLib);
                for (var i = 0; i < 30; i++) tagType.GetField("Name", inst).SetValue(fullTags[i], "u" + i);
                var capLib2 = Activator.CreateInstance(libType, true);
                Add(capLib2, "extra", "yellow");
                var overArgs = new object[] { capLib2, fullLib, null, 0, 0, 0, 0, null };
                var overRefused = !(bool)merge.Invoke(null, overArgs) && overArgs[7] != null;
                var longHosts = string.Join(",", Enumerable.Range(0, 12).Select(i => "\"h" + i + "\""));
                var longTags = string.Join(",", Enumerable.Range(0, 12).Select(i => "{\"id\":\"1000000" + i.ToString("x") + "\",\"name\":\"x" + i + "\",\"color\":\"yellow\"}"));
                var longJson = "{\"version\":1,\"tags\":[" + longTags + "],\"hosts\":{\"76561198055677224\":["
                    + string.Join(",", Enumerable.Range(0, 12).Select(i => "\"1000000" + i.ToString("x") + "\"")) + "]}}";
                var longArgs = new object[] { longJson, null, 0, 0, null };
                var longOk = (bool)readExport.Invoke(null, longArgs) && (int)longArgs[3] == 1
                    && ((System.Collections.IList)((System.Collections.IDictionary)libType.GetField("Hosts", inst).GetValue(longArgs[1]))["76561198055677224"]).Count == 10;

                // upstream follows import via ReadImport: duplicate slot names merge, colours follow slot order,
                // ids get one tag, legacy array format gets 默认
                var legacyRaw = "{\"tags\":[\"好友\",\"常玩\",\"好友\"],\"ids\":{\"76561198055677224\":2,\"e:abcdef1234567890\":1}}";
                var legArgs = new object[] { legacyRaw, null, 0, 0, null, false, null };
                var legacyOkRead = (bool)readImport.Invoke(null, legArgs);
                var legacyLib = legArgs[1];
                var legTags = (System.Collections.IList)libType.GetField("Tags", inst).GetValue(legacyLib);
                var legHosts = (System.Collections.IDictionary)libType.GetField("Hosts", inst).GetValue(legacyLib);
                var legSlots = (string[])legArgs[4];
                var legHost1 = legHosts.Contains("76561198055677224") ? ((System.Collections.IList)legHosts["76561198055677224"]).Cast<string>().ToList() : new List<string>();
                var slotIds = legTags.Cast<object>().ToDictionary(t => (string)tagType.GetField("Name", inst).GetValue(t), t => (string)tagType.GetField("Id", inst).GetValue(t));
                var legacyOk = legacyOkRead && (bool)legArgs[5] && legTags.Count == 2 && legSlots[0] == "好友" && legSlots[2] == "好友"
                    && legHost1.SequenceEqual(new[] { slotIds["好友"] })
                    && ((System.Collections.IList)legHosts["e:ABCDEF1234567890"]).Cast<string>().FirstOrDefault() == slotIds["常玩"]
                    && (int)legArgs[2] == 0 && (int)legArgs[3] == 0;
                var legacyArrayRaw = "{\"tags\":[\"\",\"\",\"\",\"\",\"\",\"\",\"\",\"\",\"\"],\"ids\":[\"76561198055677224\"]}";
                var leg2Args = new object[] { legacyArrayRaw, null, 0, 0, null, false, null };
                var legacyListOk = (bool)readImport.Invoke(null, leg2Args);
                var leg2Tags = (System.Collections.IList)libType.GetField("Tags", inst).GetValue(leg2Args[1]);
                legacyListOk = legacyListOk && (bool)leg2Args[5] && leg2Tags.Count == 1
                    && (string)tagType.GetField("Name", inst).GetValue(leg2Tags[0]) == "默认";
                var ownArgs = new object[] { fileJson, null, 0, 0, null, false, null };
                var ownRead = (bool)readImport.Invoke(null, ownArgs);
                var ownImportOk = ownRead && !(bool)ownArgs[5] && ownArgs[4] == null
                    && ((System.Collections.IList)libType.GetField("Tags", inst).GetValue(ownArgs[1])).Count == 3;

                // presets: new fields survive save/load, old fields are not written, legacy resolves
                var presetType = asm.GetType("Hd2Qd.LobbyBrowser.Preset");
                var presetsType = asm.GetType("Hd2Qd.LobbyBrowser.Presets");
                var preset = Activator.CreateInstance(presetType, true);
                ((System.Collections.IList)presetType.GetField("TagIncludes", inst).GetValue(preset)).Add(id2);
                ((System.Collections.IList)presetType.GetField("MissionNames", inst).GetValue(preset)).Add("疏散高价值目标");
                var legacyPreset = presetType.GetMethod("FromJson", flags).Invoke(null, new object[]
                {
                    new Dictionary<string, object>
                    {
                        ["name"] = "old",
                        ["followTags"] = new List<object> { 0, 1 },
                        ["followTagExcludes"] = new List<object> { 2 },
                        ["missions"] = new List<object> { "c17a6e70" },
                        ["missionExcludes"] = new List<object> { "deadbeef" },
                    },
                });
                var pList = (System.Collections.IList)Activator.CreateInstance(typeof(List<>).MakeGenericType(presetType));
                pList.Add(preset);
                var pHome = Path.Combine(Home(), "presets-tag-" + Guid.NewGuid().ToString("N"));
                var pSave = (string)presetsType.GetMethod("Save", flags).Invoke(null, new object[] { pHome, pList });
                var pText = File.ReadAllText(Path.Combine(pHome, "lobbybrowser", "presets.json"));
                var pBack = (System.Collections.IList)presetsType.GetMethod("Load", flags).Invoke(null, new object[] { pHome });
                var pFirst = pBack[0];
                var presetNewOk = pSave == null && pText.Contains("tagIncludes") && pText.Contains("missionNames")
                    && !pText.Contains("followTags") && !pText.Contains("missionExcludes")
                    && ((System.Collections.IList)presetType.GetField("TagIncludes", inst).GetValue(pFirst)).Cast<string>().Contains(id2)
                    && ((System.Collections.IList)presetType.GetField("MissionNames", inst).GetValue(pFirst)).Cast<string>().Contains("疏散高价值目标");
                var resolve = presetsType.GetMethod("Resolve", flags);
                var resolveOk = false;
                if (resolve != null)
                {
                    var resolveLib = Activator.CreateInstance(libType, true);
                    var r1 = (string)tagType.GetField("Id", inst).GetValue(Add(resolveLib, "好友", "yellow"));
                    var r2 = (string)tagType.GetField("Id", inst).GetValue(Add(resolveLib, "常玩", "blue"));
                    var slotNames = new[] { "好友", "常玩", "缺" };
                    var noRooms = Activator.CreateInstance(typeof(List<>).MakeGenericType(roomType));
                    resolve.Invoke(null, new object[] { legacyPreset, resolveLib, slotNames, "zh-CN", noRooms });
                    var legacyIncludes = ((System.Collections.IList)presetType.GetField("TagIncludes", inst).GetValue(legacyPreset)).Cast<string>().ToList();
                    var legacyMissions = ((System.Collections.IList)presetType.GetField("MissionNames", inst).GetValue(legacyPreset)).Cast<string>().ToList();
                    resolveOk = legacyIncludes.SequenceEqual(new[] { r1, r2 }) && legacyMissions.SequenceEqual(new[] { "传播民主" });
                }

                // mission filter by display name, no exclude, empty means all
                var mHome = Path.Combine(Home(), "mission-name-" + Guid.NewGuid().ToString("N"));
                Directory.CreateDirectory(mHome);
                var page = NewLobbyPage(asm, pageType, mHome);
                var missions = (HashSet<string>)pageType.GetField("_missions", inst).GetValue(page);
                var matchesMission = pageType.GetMethod("MatchesMission", inst);
                var m1 = RoomWith("76561198055677224", "");
                roomType.GetField("Mission", inst).SetValue(m1, "疏散高价值目标");
                var m2 = RoomWith("76561198055677225", "");
                roomType.GetField("Mission", inst).SetValue(m2, "传播民主");
                var m3 = RoomWith("76561198055677226", "");
                roomType.GetField("Mission", inst).SetValue(m3, "");
                bool MM(object r) => (bool)matchesMission.Invoke(page, new object[] { r });
                var emptyAll = MM(m1) && MM(m2) && MM(m3);
                missions.Add("疏散高价值目标");
                var namedOk = MM(m1) && !MM(m2) && !MM(m3);
                var wordsType = asm.GetType("Hd2Qd.LobbyBrowser.Words");
                var unknownName = (string)wordsType.GetMethod("Get", BindingFlags.Public | BindingFlags.Static)
                    .Invoke(null, new object[] { "en", "unknown_mission" });
                missions.Clear();
                missions.Add(unknownName);
                var unknownOk = MM(m3) && !MM(m1);

                // page-level upstream import: converts presets and deletes the local follows.json
                var migHome = Path.Combine(Home(), "migrate-flow-" + Guid.NewGuid().ToString("N"));
                Directory.CreateDirectory(Path.Combine(migHome, "lobbybrowser"));
                var migFollows = Path.Combine(migHome, "lobbybrowser", "follows.json");
                File.WriteAllText(migFollows, "{\"tags\":[\"好友\",\"常玩\"],\"ids\":{\"76561198055677224\":0}}");
                File.WriteAllText(Path.Combine(migHome, "lobbybrowser", "presets.json"), "[{\"name\":\"p\",\"followTags\":[0]}]");
                var migPage = NewLobbyPage(asm, pageType, migHome);
                var migArgs = new object[] { File.ReadAllText(migFollows), null, 0, 0, null, false, null };
                var migParsed = (bool)readImport.Invoke(null, migArgs);
                var migLib = migArgs[1];
                var migSlots = (string[])migArgs[4];
                pageType.GetField("_tags", inst).SetValue(migPage, migLib);
                var finishImport = pageType.GetMethod("FinishUpstreamImport", inst);
                finishImport.Invoke(migPage, new object[] { migSlots, migFollows });
                var migHosts = (System.Collections.IDictionary)libType.GetField("Hosts", inst).GetValue(migLib);
                var migPresetText = File.Exists(Path.Combine(migHome, "lobbybrowser", "presets.json"))
                    ? File.ReadAllText(Path.Combine(migHome, "lobbybrowser", "presets.json")) : "";
                var migrationFlowOk = migParsed && !File.Exists(migFollows)
                    && migHosts.Contains("76561198055677224") && migPresetText.Contains("tagIncludes")
                    && !migPresetText.Contains("followTags");

                Check("tag library core",
                    paletteOk && coreOk && ordered && renameOk && deletedOk && capOk && over == null && hostCapOk && fileOk && matchOk,
                    "palette=" + paletteOk + " core=" + coreOk + " ordered=" + ordered + " rename=" + renameOk
                    + " deleted=" + deletedOk + " cap=" + capOk + "/" + hostCapOk + " file=" + fileOk + " match=" + matchOk);
                Check("tag export and merge",
                    mergeRules && overRefused && longOk,
                    "rules=" + mergeRules + " over=" + overRefused + " long=" + longOk);
                Check("upstream follows import", legacyOk && legacyListOk && ownImportOk && migrationFlowOk,
                    "legacy=" + legacyOk + " list=" + legacyListOk + " own=" + ownImportOk + " flow=" + migrationFlowOk);
                Check("preset tag fields and migration", presetNewOk && resolveOk, "new=" + presetNewOk + " resolve=" + resolveOk);
                Check("mission filter matches display name", emptyAll && namedOk && unknownOk,
                    "empty=" + emptyAll + " named=" + namedOk + " unknown=" + unknownOk);
            }
            catch (Exception e)
            {
                Check("tag library core", false, (e.InnerException ?? e).Message);
            }
        }

        /// <summary>A lowercase e: host id written into tags.json loads and matches the
        /// uppercase key a room's host entity produces, for both include and exclude filters.</summary>
        static void CheckFollowsLowercaseId(Assembly asm)
        {
            var flags = BindingFlags.NonPublic | BindingFlags.Static;
            var inst = BindingFlags.NonPublic | BindingFlags.Instance;
            try
            {
                var tags = asm.GetType("Hd2Qd.LobbyBrowser.Tags");
                var roomType = asm.GetType("Hd2Qd.LobbyBrowser.Room");
                var load = tags?.GetMethod("Load", flags);
                var keyOf = tags?.GetMethod("Key", flags);
                var matches = tags?.GetMethod("Matches", flags);
                if (tags == null || roomType == null || load == null || keyOf == null || matches == null)
                { Check("lowercase e: tag ids match a host", false, "Tags missing"); return; }

                var home = Path.Combine(Home(), "tags-lower-" + Guid.NewGuid().ToString("N"));
                var dir = Path.Combine(home, "lobbybrowser");
                Directory.CreateDirectory(dir);
                File.WriteAllText(Path.Combine(dir, "tags.json"),
                    "{\"version\":1,\"tags\":[{\"id\":\"aaaaaaaa\",\"name\":\"好友\",\"color\":\"yellow\"}],"
                    + "\"hosts\":{\"e:abcdef1234567890\":[\"aaaaaaaa\"]}}");
                var lib = load.Invoke(null, new object[] { home });

                var room = Activator.CreateInstance(roomType, true);
                roomType.GetField("HostId", inst).SetValue(room, "");
                roomType.GetField("HostEntity", inst).SetValue(room, "ABCDEF1234567890");
                roomType.GetField("Platform", inst).SetValue(room, "steam");
                var key = (string)keyOf.Invoke(null, new object[] { room });
                var inc = new HashSet<string> { "aaaaaaaa" };
                var exc = new HashSet<string> { "aaaaaaaa" };
                var none = new HashSet<string>();
                var included = (bool)matches.Invoke(null, new object[] { lib, room, inc, none });
                var excluded = (bool)matches.Invoke(null, new object[] { lib, room, none, exc });
                Check("lowercase e: tag ids match a host",
                    key == "e:ABCDEF1234567890" && included && !excluded,
                    "key=" + key + " included=" + included + " excluded=" + excluded);
            }
            catch (Exception e)
            {
                Check("lowercase e: tag ids match a host", false, (e.InnerException ?? e).Message);
            }
        }

        /// <summary>The old follow interface is gone; only the migration reader and the tag
        /// card remain, and no old follow controls or strings survive.</summary>
        static void CheckFollowsReload(Assembly asm)
        {
            try
            {
                var root = Path.GetFullPath(Path.Combine(Path.GetDirectoryName(asm.Location), "..", "src"));
                var page = File.ReadAllText(Path.Combine(root, "BrowserWindow.cs"));
                var tags = File.ReadAllText(Path.Combine(root, "Tags.cs"));
                var en = File.ReadAllText(Path.Combine(root, "Lang", "en.json"));
                var zh = File.ReadAllText(Path.Combine(root, "Lang", "zh-CN.json"));
                var gone = !page.Contains("void PickFollows()") && !page.Contains("void PickFollowTag(")
                    && !page.Contains("DressFollows") && !page.Contains("FollowBook") && !page.Contains("Follows.")
                    && !page.Contains("Tag='follow'") && !en.Contains("\"follows_open\"") && !zh.Contains("\"follows_open\"")
                    && !en.Contains("\"filter_follow_all\"") && !zh.Contains("\"filter_follow_all\"");
                var migrates = tags.Contains("ReadImport(") && tags.Contains("DeleteLegacy(")
                    && page.Contains("Tags.ReadImport(") && page.Contains("FinishUpstreamImport(")
                    && !page.Contains("ShowMigrationPrompt") && !page.Contains("MigrateFollowsNow");
                Check("old follow interface is gone, migration remains", gone && migrates,
                    "gone=" + gone + " migrates=" + migrates);
            }
            catch (Exception e)
            {
                Check("old follow interface is gone, migration remains", false, (e.InnerException ?? e).Message);
            }
        }

        /// <summary>Joining with the game closed ends the scan in flight on purpose: StopScan
        /// must not dispose the process the helper is still reading, and Finish must reset the
        /// busy state without reporting the deliberate stop as a scan error.</summary>
        static void CheckDeliberateScanStop(Assembly asm)
        {
            try
            {
                var root = Path.GetFullPath(Path.Combine(Path.GetDirectoryName(asm.Location), "..", "src"));
                var page = File.ReadAllText(Path.Combine(root, "BrowserWindow.cs"));
                Func<string, string, string> body = (src, signature) =>
                {
                    var at = src.LastIndexOf(signature, StringComparison.Ordinal);
                    if (at < 0) return "";
                    var open = src.IndexOf('{', at);
                    if (open < 0) return "";
                    var depth = 0;
                    for (var i = open; i < src.Length; i++)
                    {
                        if (src[i] == '{') depth++;
                        else if (src[i] == '}' && --depth == 0) return src.Substring(at, i - at + 1);
                    }
                    return "";
                };
                var stopScan = body(page, "void StopScan()");
                var finish = body(page, "void Finish(");
                var refresh = body(page, "internal void Refresh()");
                var field = asm.GetType("Hd2Qd.LobbyBrowser.LobbyPage")
                    ?.GetField("_scanStopped", BindingFlags.NonPublic | BindingFlags.Instance);
                var noDispose = stopScan.Length > 0 && !stopScan.Contains(".Dispose()");
                var marksStop = stopScan.Contains("_scanStopped = true;");
                var finishChecks = finish.IndexOf("if (_scanStopped)", StringComparison.Ordinal);
                var errorAt = finish.IndexOf("if (result.Error != null)", StringComparison.Ordinal);
                var busyAt = finish.IndexOf("_busy = false;", StringComparison.Ordinal);
                var refreshAt = finish.IndexOf("_refresh.IsEnabled = true;", StringComparison.Ordinal);
                var skipsError = finishChecks >= 0 && errorAt > finishChecks
                    && busyAt >= 0 && busyAt < finishChecks
                    && refreshAt >= 0 && refreshAt < finishChecks
                    && finish.IndexOf("_scanStopped = false;", StringComparison.Ordinal) > finishChecks;
                var clearsFlag = refresh.Contains("_scanStopped = false;");
                var ok = field != null && noDispose && marksStop && skipsError && clearsFlag;
                Check("joining stops the scan without a scan error", ok,
                    "field=" + (field != null) + " dispose=" + !noDispose + " mark=" + marksStop
                    + " finish=" + skipsError + " clear=" + clearsFlag);
            }
            catch (Exception e)
            {
                Check("joining stops the scan without a scan error", false, (e.InnerException ?? e).Message);
            }
        }

        static object NewLobbyPage(Assembly asm, Type pageType, string home)
        {
            var shellType = asm.GetType("Hd2Qd.LobbyBrowser.LobbyShell");
            var shell = System.Runtime.Serialization.FormatterServices.GetUninitializedObject(shellType);
            var host = new Dictionary<string, object> { ["lang"] = "en", ["home"] = home };
            return Activator.CreateInstance(pageType, BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public,
                null, new object[] { "en", host, shell }, null);
        }

        static object FromResult(Type tupleType, object value)
        {
            var method = typeof(System.Threading.Tasks.Task).GetMethods(BindingFlags.Public | BindingFlags.Static)
                .First(m => m.Name == "FromResult" && m.IsGenericMethodDefinition);
            return method.MakeGenericMethod(tupleType).Invoke(null, new[] { value });
        }

        static object CompletedTask(Type resultType, object result)
        {
            var tupleType = typeof(Tuple<,>).MakeGenericType(resultType, typeof(string));
            var tuple = Activator.CreateInstance(tupleType, new object[] { result, null });
            return FromResult(tupleType, tuple);
        }

        static object NullResultTask(Type resultType)
        {
            var tupleType = typeof(Tuple<,>).MakeGenericType(resultType, typeof(string));
            var tuple = Activator.CreateInstance(tupleType, new object[] { null, null });
            return FromResult(tupleType, tuple);
        }

        static object FaultedTask(Type resultType)
        {
            var tupleType = typeof(Tuple<,>).MakeGenericType(resultType, typeof(string));
            var tcsType = typeof(System.Threading.Tasks.TaskCompletionSource<>).MakeGenericType(tupleType);
            var tcs = Activator.CreateInstance(tcsType);
            tcsType.GetMethod("SetException", new[] { typeof(Exception) }).Invoke(tcs, new object[] { new Exception("boom") });
            return tcsType.GetProperty("Task").GetValue(tcs);
        }

        /// <summary>R2-1: joining before the scan child exists still marks the scan stopped and
        /// keeps Refresh's background task from starting a child. R2-2: a scan that already sent
        /// its final line still folds its platform/host metadata when Join races Finish, while a
        /// stopped scan with an error, a fault, or no result keeps the join status.</summary>
        static void CheckJoinScanRace(Assembly asm)
        {
            var flags = BindingFlags.NonPublic | BindingFlags.Instance;
            try
            {
                var pageType = asm.GetType("Hd2Qd.LobbyBrowser.LobbyPage", false);
                var roomType = asm.GetType("Hd2Qd.LobbyBrowser.Room", false);
                var resultType = asm.GetType("Hd2Qd.LobbyBrowser.ScanResult", false);
                if (pageType == null || roomType == null || resultType == null)
                { Check("joining stops a scan before its process starts", false, "LobbyPage/Room/ScanResult missing"); return; }

                var stoppedField = pageType.GetField("_scanStopped", flags);
                var stopScan = pageType.GetMethod("StopScan", flags);
                var finish = pageType.GetMethod("Finish", flags);
                var roomsField = pageType.GetField("_rooms", flags);
                var statusField = pageType.GetField("_status", flags);
                var missionsField = pageType.GetField("_missions", flags);
                if (stoppedField == null || stopScan == null || finish == null || roomsField == null
                    || statusField == null || missionsField == null)
                { Check("joining stops a scan before its process starts", false, "page members missing"); return; }

                var home = Path.Combine(Home(), "join-race-" + Guid.NewGuid().ToString("N"));
                Directory.CreateDirectory(home);

                // R2-1: no child process yet, StopScan must still mark the scan stopped
                var page = NewLobbyPage(asm, pageType, home);
                stopScan.Invoke(page, null);
                var marked = (bool)stoppedField.GetValue(page);
                Check("joining stops a scan before its process starts", marked, "scanStopped=" + marked);

                var root = Path.GetFullPath(Path.Combine(Path.GetDirectoryName(asm.Location), ".."));
                var pageSrc = File.Exists(Path.Combine(root, "src", "BrowserWindow.cs"))
                    ? File.ReadAllText(Path.Combine(root, "src", "BrowserWindow.cs")) : "";
                Func<string, string, string> body = (src, signature) =>
                {
                    var at = src.LastIndexOf(signature, StringComparison.Ordinal);
                    if (at < 0) return "";
                    var open = src.IndexOf('{', at);
                    if (open < 0) return "";
                    var depth = 0;
                    for (var i = open; i < src.Length; i++)
                    {
                        if (src[i] == '{') depth++;
                        else if (src[i] == '}' && --depth == 0) return src.Substring(at, i - at + 1);
                    }
                    return "";
                };
                var refresh = body(pageSrc, "internal void Refresh()");
                var helperAt = refresh.IndexOf("Helper.Scan(", StringComparison.Ordinal);
                var guardAt = helperAt > 0 ? refresh.LastIndexOf("if (_scanStopped)", helperAt, StringComparison.Ordinal) : -1;
                var callbackAt = helperAt > 0 ? refresh.IndexOf("_scanStopped", helperAt, StringComparison.Ordinal) : -1;
                Check("refresh starts no scan child after join", guardAt >= 0 && callbackAt > helperAt,
                    "helper=" + helperAt + " guard=" + guardAt + " callback=" + callbackAt);

                // R2-2: the scan finished before Join stopped it, so Finish must fold its result
                var page2 = NewLobbyPage(asm, pageType, home + "-2");
                var room = Activator.CreateInstance(roomType, true);
                roomType.GetField("Lobby", flags).SetValue(room, 12345UL);
                roomType.GetField("Privacy", flags).SetValue(room, 0);
                roomType.GetField("Session", flags).SetValue(room, true);
                roomType.GetField("Members", flags).SetValue(room, 1);
                roomType.GetField("Planet", flags).SetValue(room, 1);
                roomType.GetField("Host", flags).SetValue(room, "");
                roomType.GetField("Platform", flags).SetValue(room, "");
                ((System.Collections.IList)roomsField.GetValue(page2)).Add(room);
                var result = Activator.CreateInstance(resultType, true);
                var platforms = (System.Collections.IDictionary)resultType.GetField("Platforms", flags).GetValue(result);
                platforms["12345"] = new Dictionary<string, string> { ["platform"] = "psn", ["host"] = "ahe-meow" };
                resultType.GetField("Planets", flags).SetValue(result, 7);
                resultType.GetField("Self", flags).SetValue(result, "76561198055677224");
                stoppedField.SetValue(page2, true);
                finish.Invoke(page2, new object[] { CompletedTask(resultType, result), "en" });
                var platform = Convert.ToString(roomType.GetField("Platform", flags).GetValue(room));
                var host = Convert.ToString(roomType.GetField("Host", flags).GetValue(room));
                var scanned = (int)pageType.GetField("_scannedPlanets", flags).GetValue(page2);
                var self = Convert.ToString(pageType.GetField("_self", flags).GetValue(page2));
                var status = Convert.ToString(((System.Windows.Controls.TextBlock)statusField.GetValue(page2)).Text) ?? "";
                Check("finish folds a completed scan after join",
                    platform == "psn" && host == "ahe-meow" && scanned == 7 && self == "76561198055677224"
                    && !(bool)stoppedField.GetValue(page2) && status.Contains("7"),
                    "platform=" + platform + " host=" + host + " planets=" + scanned + " self=" + self + " status=" + status);

                // stopped mid-scan: an error keeps the join status and folds nothing
                var page3 = NewLobbyPage(asm, pageType, home + "-3");
                var status3 = (System.Windows.Controls.TextBlock)statusField.GetValue(page3);
                status3.Text = "joining";
                var failedResult = Activator.CreateInstance(resultType, true);
                resultType.GetField("Error", flags).SetValue(failedResult, "helper_stopped");
                stoppedField.SetValue(page3, true);
                finish.Invoke(page3, new object[] { CompletedTask(resultType, failedResult), "en" });
                Check("stopped scan error keeps the join status",
                    status3.Text == "joining" && !(bool)stoppedField.GetValue(page3), "status=" + status3.Text);

                // a faulted task after a stop is not reported as a scan error
                var page4 = NewLobbyPage(asm, pageType, home + "-4");
                var status4 = (System.Windows.Controls.TextBlock)statusField.GetValue(page4);
                status4.Text = "joining";
                stoppedField.SetValue(page4, true);
                finish.Invoke(page4, new object[] { FaultedTask(resultType), "en" });
                Check("stopped scan fault keeps the join status",
                    status4.Text == "joining" && !(bool)stoppedField.GetValue(page4), "status=" + status4.Text);

                // stopped before Helper.Scan: no result, no mission filter loss, join status kept
                var page5 = NewLobbyPage(asm, pageType, home + "-5");
                var status5 = (System.Windows.Controls.TextBlock)statusField.GetValue(page5);
                status5.Text = "joining";
                ((HashSet<string>)missionsField.GetValue(page5)).Add("abc");
                stoppedField.SetValue(page5, true);
                finish.Invoke(page5, new object[] { NullResultTask(resultType), "en" });
                var missionsKept = ((HashSet<string>)missionsField.GetValue(page5)).Contains("abc");
                Check("stopped pre-scan keeps the join status",
                    status5.Text == "joining" && missionsKept && !(bool)stoppedField.GetValue(page5),
                    "status=" + status5.Text + " missions=" + missionsKept);
            }
            catch (Exception e)
            {
                Check("joining stops a scan before its process starts", false, (e.InnerException ?? e).Message);
            }
        }

        /// <summary>R5-3: joining while Live.Pick is fetching must stop the refresh before the
        /// war-effects probe, or a degraded war host keeps the window busy for half a minute.</summary>
        static void CheckPrefetchStop(Assembly asm)
        {
            try
            {
                var root = Path.GetFullPath(Path.Combine(Path.GetDirectoryName(asm.Location), ".."));
                var pageSrc = File.Exists(Path.Combine(root, "src", "BrowserWindow.cs"))
                    ? File.ReadAllText(Path.Combine(root, "src", "BrowserWindow.cs")) : "";
                Func<string, string, string> body = (src, signature) =>
                {
                    var at = src.LastIndexOf(signature, StringComparison.Ordinal);
                    if (at < 0) return "";
                    var open = src.IndexOf('{', at);
                    if (open < 0) return "";
                    var depth = 0;
                    for (var i = open; i < src.Length; i++)
                    {
                        if (src[i] == '{') depth++;
                        else if (src[i] == '}' && --depth == 0) return src.Substring(at, i - at + 1);
                    }
                    return "";
                };
                var refresh = body(pageSrc, "internal void Refresh()");
                var pickAt = refresh.IndexOf("Live.Pick(", StringComparison.Ordinal);
                var warAt = refresh.IndexOf("War.Effects(", StringComparison.Ordinal);
                const string guard = "if (_scanStopped) return Tuple.Create<ScanResult, string>(null, note);";
                var guardAt = refresh.IndexOf(guard, StringComparison.Ordinal);
                var ok = pickAt >= 0 && warAt > pickAt && guardAt > pickAt && guardAt < warAt;
                Check("join during the pre-scan fetch skips war effects", ok,
                    "pick=" + pickAt + " war=" + warAt + " guard=" + guardAt);
            }
            catch (Exception e)
            {
                Check("join during the pre-scan fetch skips war effects", false, (e.InnerException ?? e).Message);
            }
        }

        static string _batchSelf;

        /// <summary>A room batch carries the player's own SteamID too: a crossplay lobby joined
        /// before the scan finishes needs it for the fallback in the join URI. The helper is
        /// driven by a fake scan process so the batch parsing is the real code path.</summary>
        static void CheckBatchCarriesSelf(Assembly asm)
        {
            var flags = BindingFlags.NonPublic | BindingFlags.Static;
            try
            {
                var helper = asm.GetType("Hd2Qd.LobbyBrowser.Helper");
                var roomType = asm.GetType("Hd2Qd.LobbyBrowser.Room");
                var filtersType = asm.GetType("Hd2Qd.LobbyBrowser.Filters");
                var scan = helper?.GetMethod("Scan", flags);
                var launchField = helper?.GetField("Launch", flags);
                if (helper == null || roomType == null || filtersType == null || scan == null || launchField == null)
                { Check("room batch carries the player's SteamID", false, "Helper.Scan/Launch missing"); return; }
                var ps = scan.GetParameters();
                var callbackType = ps.Length > 5 ? ps[5].ParameterType : null;
                var args = callbackType != null && callbackType.IsGenericType ? callbackType.GetGenericArguments() : new Type[0];
                if (args.Length != 4 || args[3] != typeof(string))
                { Check("room batch carries the player's SteamID", false, "batch callback has " + args.Length + " arguments"); return; }

                var saved = launchField.GetValue(null);
                _batchSelf = null;
                try
                {
                    launchField.SetValue(null, new Func<string, System.Diagnostics.Process>(request =>
                    {
                        var psi = new System.Diagnostics.ProcessStartInfo
                        {
                            FileName = Assembly.GetEntryAssembly().Location,
                            Arguments = "--fake-scan",
                            UseShellExecute = false,
                            RedirectStandardOutput = true,
                            CreateNoWindow = true,
                        };
                        return System.Diagnostics.Process.Start(psi);
                    }));
                    var listType = typeof(List<>).MakeGenericType(roomType);
                    var parameters = new[]
                    {
                        System.Linq.Expressions.Expression.Parameter(listType),
                        System.Linq.Expressions.Expression.Parameter(typeof(int)),
                        System.Linq.Expressions.Expression.Parameter(typeof(string)),
                        System.Linq.Expressions.Expression.Parameter(typeof(string)),
                    };
                    var capture = System.Linq.Expressions.Expression.Assign(
                        System.Linq.Expressions.Expression.Field(null,
                            typeof(Verify).GetField("_batchSelf", BindingFlags.NonPublic | BindingFlags.Static)),
                        parameters[3]);
                    var callback = System.Linq.Expressions.Expression.Lambda(callbackType, capture, parameters).Compile();
                    var filters = Activator.CreateInstance(filtersType, true);
                    var result = scan.Invoke(null, new object[] { null, filters, "en", null, null, callback, null, null });
                    var resultSelf = result == null ? null : Convert.ToString(
                        result.GetType().GetField("Self", BindingFlags.NonPublic | BindingFlags.Instance).GetValue(result));
                    const string expected = "76561198055677224";
                    Check("room batch carries the player's SteamID",
                        _batchSelf == expected && resultSelf == expected,
                        "batch=" + _batchSelf + " final=" + resultSelf);
                }
                finally
                {
                    launchField.SetValue(null, saved);
                }
            }
            catch (Exception e)
            {
                Check("room batch carries the player's SteamID", false, (e.InnerException ?? e).Message);
            }
        }

        /// <summary>The fake scan process for CheckBatchCarriesSelf: one room batch carrying the
        /// player's id, then the final line, with no Steam session.</summary>
        static int FakeScan()
        {
            Console.Out.WriteLine("{\"ready\":1}");
            Console.Out.WriteLine("{\"rooms\":[],\"planet\":1,\"selfLobby\":\"\",\"self\":\"76561198055677224\"}");
            Console.Out.WriteLine("{\"final\":1,\"planets\":1,\"skipped\":0,\"self\":\"76561198055677224\",\"selfLobby\":\"\",\"steamPings\":{},\"platforms\":{},\"error\":null}");
            Console.Out.Flush();
            return 0;
        }

        /// <summary>R3-2: a batch already queued on the dispatcher when Join stops the scan must
        /// be dropped like the progress callbacks, or it overwrites the join status with the
        /// found-so-far count.</summary>
        static void CheckLateBatchAfterStop(Assembly asm)
        {
            try
            {
                var root = Path.GetFullPath(Path.Combine(Path.GetDirectoryName(asm.Location), ".."));
                var pageSrc = File.Exists(Path.Combine(root, "src", "BrowserWindow.cs"))
                    ? File.ReadAllText(Path.Combine(root, "src", "BrowserWindow.cs")) : "";
                Func<string, string, string> body = (src, signature) =>
                {
                    var at = src.LastIndexOf(signature, StringComparison.Ordinal);
                    if (at < 0) return "";
                    var open = src.IndexOf('{', at);
                    if (open < 0) return "";
                    var depth = 0;
                    for (var i = open; i < src.Length; i++)
                    {
                        if (src[i] == '{') depth++;
                        else if (src[i] == '}' && --depth == 0) return src.Substring(at, i - at + 1);
                    }
                    return "";
                };
                var refresh = body(pageSrc, "internal void Refresh()");
                var batchAt = refresh.IndexOf("(batch, planet, selfLobby, self) =>", StringComparison.Ordinal);
                var actionAt = batchAt >= 0
                    ? refresh.IndexOf("dispatcher.BeginInvoke((Action)(() =>", batchAt, StringComparison.Ordinal) : -1;
                var open = actionAt >= 0 ? refresh.IndexOf('{', actionAt) : -1;
                var inner = "";
                if (open >= 0)
                {
                    var depth = 0;
                    for (var i = open; i < refresh.Length; i++)
                    {
                        if (refresh[i] == '{') depth++;
                        else if (refresh[i] == '}' && --depth == 0)
                        {
                            inner = refresh.Substring(open + 1, i - open - 1);
                            break;
                        }
                    }
                }
                const string guard = "if (_closed || _scanStopped) return;";
                var guardAt = inner.IndexOf(guard, StringComparison.Ordinal);
                var showAt = inner.IndexOf("ShowRows(true)", StringComparison.Ordinal);
                var ok = batchAt >= 0 && actionAt > batchAt && guardAt >= 0
                    && inner.TrimStart().StartsWith(guard, StringComparison.Ordinal)
                    && showAt > guardAt;
                Check("late scan batch after join is ignored", ok,
                    "batch=" + batchAt + " action=" + actionAt + " guard=" + guardAt + " show=" + showAt);
            }
            catch (Exception e)
            {
                Check("late scan batch after join is ignored", false, (e.InnerException ?? e).Message);
            }
        }

        /// <summary>The tag cell shows a host's first tag with a +N count of the rest, a + chip
        /// while untagged, and a dash when the host has no stable id.</summary>
        static void CheckFollowCellClickable(Assembly asm)
        {
            var flags = BindingFlags.NonPublic | BindingFlags.Instance;
            try
            {
                var pageType = asm.GetType("Hd2Qd.LobbyBrowser.LobbyPage", false);
                var roomType = asm.GetType("Hd2Qd.LobbyBrowser.Room", false);
                var tagsType = asm.GetType("Hd2Qd.LobbyBrowser.Tags", false);
                var wordsType = asm.GetType("Hd2Qd.LobbyBrowser.Words", false);
                var dress = pageType?.GetMethod("DressTags", flags);
                if (pageType == null || roomType == null || tagsType == null || dress == null)
                { Check("followed host row stays clickable", false, "DressTags missing"); return; }

                var home = Path.Combine(Home(), "tag-dress-" + Guid.NewGuid().ToString("N"));
                var dir = Path.Combine(home, "lobbybrowser");
                Directory.CreateDirectory(dir);
                File.WriteAllText(Path.Combine(dir, "tags.json"),
                    "{\"version\":1,\"tags\":[{\"id\":\"aaaaaaaa\",\"name\":\"常玩\",\"color\":\"blue\"},"
                    + "{\"id\":\"bbbbbbbb\",\"name\":\"好友\",\"color\":\"yellow\"}],"
                    + "\"hosts\":{\"76561198055677224\":[\"aaaaaaaa\",\"bbbbbbbb\"]}}");
                var page = NewLobbyPage(asm, pageType, home);
                var rooms = (System.Collections.IList)pageType.GetField("_rooms", flags).GetValue(page);
                Func<string, object> RoomOf = hostId =>
                {
                    var room = Activator.CreateInstance(roomType, true);
                    roomType.GetField("HostId", flags).SetValue(room, hostId);
                    roomType.GetField("HostEntity", flags).SetValue(room, "");
                    roomType.GetField("Platform", flags).SetValue(room, hostId == "" ? "psn" : "steam");
                    roomType.GetField("HostResolved", flags).SetValue(room, hostId != "");
                    rooms.Add(room);
                    return room;
                };
                var tagged = RoomOf("76561198055677224");
                var untagged = RoomOf("76561198055677225");
                var console = RoomOf("");
                dress.Invoke(page, null);
                Func<object, string, object> prop = (room, name) => roomType.GetProperty(name).GetValue(room, null);
                var getWord = wordsType?.GetMethod("Get", BindingFlags.Public | BindingFlags.Static);
                string Word(string key) => getWord == null ? "" : (string)getWord.Invoke(null, new object[] { "en", key });
                var taggedOk = (bool)prop(tagged, "TagShow") && (string)prop(tagged, "TagText") == "常玩"
                    && (string)prop(tagged, "TagMoreText") == "+1" && !(bool)prop(tagged, "TagAdd")
                    && !(bool)prop(tagged, "TagNone") && prop(tagged, "TagBrush") != null;
                var untaggedOk = !(bool)prop(untagged, "TagShow") && (bool)prop(untagged, "TagAdd")
                    && !(bool)prop(untagged, "TagNone") && (string)prop(untagged, "TagTip") == Word("tag_add_tip")
                    && (string)prop(untagged, "TagAddText") == "＋ " + Word("tag_add_tip");
                var consoleOk = !(bool)prop(console, "TagShow") && !(bool)prop(console, "TagAdd")
                    && (bool)prop(console, "TagNone") && (string)prop(console, "TagTip") == Word("tag_no_id");
                Check("followed host row stays clickable", taggedOk && untaggedOk && consoleOk,
                    "tagged=" + taggedOk + " untagged=" + untaggedOk + " console=" + consoleOk);
            }
            catch (Exception e)
            {
                Check("followed host row stays clickable", false, (e.InnerException ?? e).Message);
            }
        }

        /// <summary>R4-1: the random join's sliders must write the chosen age range back to
        /// _randMin/_randMax, or reopening the panel resets it and a saved preset keeps the old
        /// range.</summary>
        static void CheckRandomRangePersists(Assembly asm)
        {
            var flags = BindingFlags.NonPublic | BindingFlags.Instance;
            try
            {
                var pageType = asm.GetType("Hd2Qd.LobbyBrowser.LobbyPage", false);
                var pickRandom = pageType?.GetMethod("PickRandom", flags);
                var minField = pageType?.GetField("_randMin", flags);
                var maxField = pageType?.GetField("_randMax", flags);
                var popupField = pageType?.GetField("_openPopup", flags);
                if (pageType == null || pickRandom == null || minField == null || maxField == null || popupField == null)
                { Check("random join range survives reopen and preset", false, "PickRandom/_randMin/_randMax missing"); return; }

                var home = Path.Combine(Home(), "rand-range-" + Guid.NewGuid().ToString("N"));
                Directory.CreateDirectory(home);
                var page = NewLobbyPage(asm, pageType, home);
                void Collect(DependencyObject node, List<System.Windows.Controls.Slider> found)
                {
                    if (node == null) return;
                    if (node is System.Windows.Controls.Slider slider) found.Add(slider);
                    if (node is System.Windows.Controls.Panel panel)
                        foreach (var child in panel.Children.OfType<DependencyObject>()) Collect(child, found);
                    else if (node is System.Windows.Controls.Decorator decorator) Collect(decorator.Child, found);
                    else if (node is System.Windows.Controls.ContentControl content) Collect(content.Content as DependencyObject, found);
                }
                void CollectText(DependencyObject node, List<string> found)
                {
                    if (node == null) return;
                    if (node is System.Windows.Controls.TextBlock text) found.Add(text.Text);
                    if (node is System.Windows.Controls.Panel panel)
                        foreach (var child in panel.Children.OfType<DependencyObject>()) CollectText(child, found);
                    else if (node is System.Windows.Controls.Decorator decorator) CollectText(decorator.Child, found);
                    else if (node is System.Windows.Controls.ContentControl content) CollectText(content.Content as DependencyObject, found);
                }
                List<System.Windows.Controls.Slider> Sliders(System.Windows.Controls.Primitives.Popup popup)
                {
                    var found = new List<System.Windows.Controls.Slider>();
                    Collect(popup?.Child, found);
                    return found;
                }

                pickRandom.Invoke(page, null);
                var popup = popupField.GetValue(page) as System.Windows.Controls.Primitives.Popup;
                var sliders = Sliders(popup);
                if (sliders.Count != 2) { Check("random join range survives reopen and preset", false, "sliders=" + sliders.Count); return; }
                sliders[0].Value = 5;
                sliders[1].Value = 10;
                var savedMin = (int)minField.GetValue(page);
                var savedMax = (int)maxField.GetValue(page);
                popup.IsOpen = false;
                pickRandom.Invoke(page, null);
                var reopened = popupField.GetValue(page) as System.Windows.Controls.Primitives.Popup;
                var again = Sliders(reopened);
                var shownMin = again.Count == 2 ? (int)again[0].Value : -1;
                var shownMax = again.Count == 2 ? (int)again[1].Value : -1;
                reopened.IsOpen = false;
                Check("random join range survives reopen and preset",
                    savedMin == 5 && savedMax == 10 && shownMin == 5 && shownMax == 10,
                    "saved=" + savedMin + "/" + savedMax + " shown=" + shownMin + "/" + shownMax);

                // V36: the leftmost stop (-1) is the loadout slot: it persists like any other
                // value, and while it is chosen the longest-age slider is disabled and dimmed.
                pickRandom.Invoke(page, null);
                var ldPopup = popupField.GetValue(page) as System.Windows.Controls.Primitives.Popup;
                var ldSliders = Sliders(ldPopup);
                if (ldSliders.Count != 2)
                { Check("random join loadout slot at min -1", false, "sliders=" + ldSliders.Count); return; }
                var wordsType = asm.GetType("Hd2Qd.LobbyBrowser.Words", false);
                var getWord = wordsType?.GetMethod("Get", BindingFlags.Public | BindingFlags.Static);
                var expectMinLabel = getWord == null ? "" : (string)getWord.Invoke(null, new object[] { "en", "rand_min" });
                var labelsBefore = new List<string>();
                CollectText(ldPopup?.Child, labelsBefore);
                ldSliders[0].Value = -1;
                var labelsAfter = new List<string>();
                CollectText(ldPopup?.Child, labelsAfter);
                var labelStable = expectMinLabel != "" && labelsBefore.Contains(expectMinLabel) && labelsAfter.Contains(expectMinLabel);
                var ldMin = (int)minField.GetValue(page);
                var ldMaxDisabled = !ldSliders[1].IsEnabled && ldSliders[1].Opacity < 1;
                ldSliders[0].Value = 0;
                var maxBack = ldSliders[1].IsEnabled && ldSliders[1].Opacity >= 1;
                ldSliders[0].Value = -1;
                ldPopup.IsOpen = false;
                pickRandom.Invoke(page, null);
                var ldReopen = popupField.GetValue(page) as System.Windows.Controls.Primitives.Popup;
                var ldAgain = Sliders(ldReopen);
                var ldShown = ldAgain.Count == 2 ? (int)ldAgain[0].Value : -99;
                var ldDisabledAgain = ldAgain.Count == 2 && !ldAgain[1].IsEnabled && ldAgain[1].Opacity < 1;
                ldReopen.IsOpen = false;
                Check("random join loadout slot at min -1",
                    ldMin == -1 && ldMaxDisabled && maxBack && ldShown == -1 && ldDisabledAgain && labelStable,
                    "saved=" + ldMin + " disabled=" + ldMaxDisabled + " back=" + maxBack +
                    " shown=" + ldShown + " again=" + ldDisabledAgain + " label=" + labelStable);
            }
            catch (Exception e)
            {
                Check("random join range survives reopen and preset", false, (e.InnerException ?? e).Message);
            }
        }

        /// <summary>R4-2: a slow ping task from the previous scan must not rewrite a new scan's
        /// progress or the join status; Refresh and JoinRoom bump _pingRound so the existing
        /// round != _pingRound guard drops the stale callback.</summary>
        static void CheckPingRoundResetOnNewScan(Assembly asm)
        {
            var flags = BindingFlags.NonPublic | BindingFlags.Instance;
            try
            {
                var pageType = asm.GetType("Hd2Qd.LobbyBrowser.LobbyPage", false);
                var roundField = pageType?.GetField("_pingRound", flags);
                var refresh = pageType?.GetMethod("Refresh", flags);
                if (pageType == null || roundField == null || refresh == null)
                { Check("new scan or join drops the old ping task", false, "Refresh/_pingRound missing"); return; }

                var root = Path.GetFullPath(Path.Combine(Path.GetDirectoryName(asm.Location), ".."));
                var pageSrc = File.Exists(Path.Combine(root, "src", "BrowserWindow.cs"))
                    ? File.ReadAllText(Path.Combine(root, "src", "BrowserWindow.cs")) : "";
                Func<string, string, string> body = (src, signature) =>
                {
                    var at = src.LastIndexOf(signature, StringComparison.Ordinal);
                    if (at < 0) return "";
                    var open = src.IndexOf('{', at);
                    if (open < 0) return "";
                    var depth = 0;
                    for (var i = open; i < src.Length; i++)
                    {
                        if (src[i] == '{') depth++;
                        else if (src[i] == '}' && --depth == 0) return src.Substring(at, i - at + 1);
                    }
                    return "";
                };
                var joinRoom = body(pageSrc, "void JoinRoom(");
                var bumpsInJoin = joinRoom.Contains("++_pingRound;") || joinRoom.Contains("_pingRound++;");

                var home = Path.Combine(Home(), "ping-round-" + Guid.NewGuid().ToString("N"));
                Directory.CreateDirectory(home);
                var page = NewLobbyPage(asm, pageType, home);
                var helper = asm.GetType("Hd2Qd.LobbyBrowser.Helper", false);
                var launchField = helper?.GetField("Launch", BindingFlags.NonPublic | BindingFlags.Static);
                var saved = launchField?.GetValue(null);
                try
                {
                    // no scan child to start: Refresh bumps the round, then returns on its early guard
                    launchField?.SetValue(null, null);
                    roundField.SetValue(page, 7);
                    refresh.Invoke(page, null);
                    var afterRefresh = (int)roundField.GetValue(page);
                    Check("new scan or join drops the old ping task",
                        bumpsInJoin && afterRefresh == 8,
                        "refresh=" + afterRefresh + " joinBump=" + bumpsInJoin);
                }
                finally
                {
                    launchField?.SetValue(null, saved);
                }
            }
            catch (Exception e)
            {
                Check("new scan or join drops the old ping task", false, (e.InnerException ?? e).Message);
            }
        }

        /// <summary>Super Earth (index 0) is not a scan target: it must not be offered in the
        /// planet picker, where ticking it would silently run a worldwide scan.</summary>
        static void CheckPlanetPicker(Assembly asm)
        {
            var flags = BindingFlags.NonPublic | BindingFlags.Static;
            try
            {
                var tables = asm.GetType("Hd2Qd.LobbyBrowser.Tables");
                var planets = tables?.GetMethod("Planets", flags);
                var rowType = asm.GetType("Hd2Qd.LobbyBrowser.PlanetRow");
                if (tables == null || planets == null || rowType == null)
                { Check("planet picker skips Super Earth", false, "Tables.Planets missing"); return; }
                var index = rowType.GetField("Index", BindingFlags.NonPublic | BindingFlags.Instance);
                var rows = (System.Collections.IList)planets.Invoke(null, new object[] { "en" });
                var indices = rows.Cast<object>().Select(r => (int)index.GetValue(r)).ToList();
                Check("planet picker skips Super Earth",
                    rows.Count > 100 && !indices.Any(i => i <= 0) && indices.Contains(1),
                    "count=" + rows.Count + " zero=" + indices.Contains(0)
                    + " min=" + (indices.Count == 0 ? 0 : indices.Min()));
            }
            catch (Exception e)
            {
                Check("planet picker skips Super Earth", false, (e.InnerException ?? e).Message);
            }
        }

        static string Home()
        {
            var home = Path.Combine(Path.GetTempPath(), "hd2qd-lobbybrowser-verify");
            Directory.CreateDirectory(home);
            return home;
        }

        /// <summary>Platform filter is a local row filter with Steam/PSN/Xbox/Unknown; crossplay
        /// exclude forces Steam + Unknown and disables the button, then restores the choice.</summary>
        static void CheckPlatformFilter(Assembly asm)
        {
            var flags = BindingFlags.NonPublic | BindingFlags.Instance;
            try
            {
                var pageType = asm.GetType("Hd2Qd.LobbyBrowser.LobbyPage");
                var roomType = asm.GetType("Hd2Qd.LobbyBrowser.Room");
                if (pageType == null || roomType == null)
                { Check("platform filter is local and unknown-aware", false, "LobbyPage/Room missing"); return; }
                var home = Path.Combine(Home(), "platform-filter-" + Guid.NewGuid().ToString("N"));
                Directory.CreateDirectory(home);
                var page = NewLobbyPage(asm, pageType, home);
                var rooms = (System.Collections.IList)pageType.GetField("_rooms", flags).GetValue(page);
                Func<string, object> RoomOf = plat =>
                {
                    var r = Activator.CreateInstance(roomType, true);
                    roomType.GetField("Platform", flags).SetValue(r, plat);
                    rooms.Add(r);
                    return r;
                };
                var steam = RoomOf("steam");
                var psn = RoomOf("psn");
                var xbox = RoomOf("xbox");
                var unknown = RoomOf("");
                var matches = pageType.GetMethod("MatchesPlatform", flags);
                Func<object, bool> M = r => (bool)matches.Invoke(page, new object[] { r });
                var platforms = pageType.GetField("_platforms", flags).GetValue(page);
                var add = platforms.GetType().GetMethod("Add");
                var clear = platforms.GetType().GetMethod("Clear");
                var noneOk = M(steam) && M(psn) && M(xbox) && M(unknown);
                add.Invoke(platforms, new object[] { "steam" });
                add.Invoke(platforms, new object[] { "unknown" });
                var pickedOk = M(steam) && !M(psn) && !M(xbox) && M(unknown);
                clear.Invoke(platforms, null);
                add.Invoke(platforms, new object[] { "psn" });
                pageType.GetField("_crossMode", flags).SetValue(page, "exclude");
                pageType.GetMethod("UpdateFilterLabels", flags).Invoke(page, null);
                var button = (System.Windows.Controls.Button)pageType.GetField("_platformButton", flags).GetValue(page);
                var forcedOk = M(steam) && !M(psn) && !M(xbox) && M(unknown) && !button.IsEnabled;
                pageType.GetField("_crossMode", flags).SetValue(page, "");
                pageType.GetMethod("UpdateFilterLabels", flags).Invoke(page, null);
                var restoredOk = M(psn) && !M(steam) && !M(xbox) && !M(unknown) && button.IsEnabled;

                var root = Path.GetFullPath(Path.Combine(Path.GetDirectoryName(asm.Location), "..", "src"));
                var pageSrc = File.ReadAllText(Path.Combine(root, "BrowserWindow.cs"));
                var en = File.ReadAllText(Path.Combine(root, "Lang", "en.json"));
                var zh = File.ReadAllText(Path.Combine(root, "Lang", "zh-CN.json"));
                var iv = pageSrc.IndexOf("bar.Children.Add(_variantButton);", StringComparison.Ordinal);
                var ip = pageSrc.IndexOf("bar.Children.Add(_platformButton);", StringComparison.Ordinal);
                var ir = pageSrc.IndexOf("bar.Children.Add(_regionButton);", StringComparison.Ordinal);
                var orderOk = iv >= 0 && ip > iv && ir > ip;
                var wired = pageSrc.Contains("void PickPlatforms()") && pageSrc.Contains("MatchesPlatform(r)")
                    && pageSrc.Contains("plat_unknown") && pageSrc.Contains("platform_pick");
                var words = new[] { "filter_platform_all", "filter_platform_n", "platform_pick", "platform_tip", "platform_count", "plat_unknown", "tag_wait_name" };
                var wordsOk = words.All(k => en.Contains("\"" + k + "\"") && zh.Contains("\"" + k + "\""));
                Check("platform filter is local and unknown-aware",
                    noneOk && pickedOk && forcedOk && restoredOk && orderOk && wired && wordsOk,
                    "none=" + noneOk + " picked=" + pickedOk + " forced=" + forcedOk + " restored=" + restoredOk
                    + " order=" + orderOk + " wired=" + wired + " words=" + wordsOk);
            }
            catch (Exception e)
            {
                Check("platform filter is local and unknown-aware", false, (e.InnerException ?? e).Message);
            }
        }

        /// <summary>Every host with a stable id can be tagged (PlayFab entity ids included), but
        /// the add entry waits for the nickname conclusion; existing tags show at once and a
        /// failed nickname shows as a dash in the card.</summary>
        static void CheckTagScopeAndWait(Assembly asm)
        {
            var flags = BindingFlags.NonPublic | BindingFlags.Instance;
            var statics = BindingFlags.NonPublic | BindingFlags.Static;
            try
            {
                var pageType = asm.GetType("Hd2Qd.LobbyBrowser.LobbyPage");
                var roomType = asm.GetType("Hd2Qd.LobbyBrowser.Room");
                var tagsType = asm.GetType("Hd2Qd.LobbyBrowser.Tags");
                var wordsType = asm.GetType("Hd2Qd.LobbyBrowser.Words");
                if (pageType == null || roomType == null || tagsType == null)
                { Check("tags cover every host id and wait for the nickname conclusion", false, "types missing"); return; }
                var keyOf = tagsType.GetMethod("Key", statics);
                Func<object, string> Key = r => (string)keyOf.Invoke(null, new object[] { r });
                var home = Path.Combine(Home(), "tag-scope-" + Guid.NewGuid().ToString("N"));
                var dir = Path.Combine(home, "lobbybrowser");
                Directory.CreateDirectory(dir);
                File.WriteAllText(Path.Combine(dir, "tags.json"),
                    "{\"version\":1,\"tags\":[{\"id\":\"aaaaaaaa\",\"name\":\"常玩\",\"color\":\"blue\"}],"
                    + "\"hosts\":{\"e:ABCDEF1234567890\":[\"aaaaaaaa\"]}}");
                var page = NewLobbyPage(asm, pageType, home);
                var rooms = (System.Collections.IList)pageType.GetField("_rooms", flags).GetValue(page);
                Func<string, string, bool, object> RoomOf = (entity, platform, resolved) =>
                {
                    var r = Activator.CreateInstance(roomType, true);
                    roomType.GetField("HostEntity", flags).SetValue(r, entity);
                    roomType.GetField("Platform", flags).SetValue(r, platform);
                    roomType.GetField("HostResolved", flags).SetValue(r, resolved);
                    rooms.Add(r);
                    return r;
                };
                var psn = RoomOf("ABCDEF1234567890", "psn", false);
                var pending = RoomOf("1111222233334444", "xbox", false);
                var failed = RoomOf("5555666677778888", "", true);
                var noId = RoomOf("", "psn", true);
                var keysOk = Key(psn) == "e:ABCDEF1234567890" && Key(pending) == "e:1111222233334444"
                    && Key(failed) == "e:5555666677778888" && Key(noId) == "";
                pageType.GetMethod("DressTags", flags).Invoke(page, null);
                Func<object, string, object> prop = (r, name) => roomType.GetProperty(name).GetValue(r, null);
                var getWord = wordsType.GetMethod("Get", BindingFlags.Public | BindingFlags.Static);
                string Word(string key) => (string)getWord.Invoke(null, new object[] { "en", key });
                var existingOk = (bool)prop(psn, "TagShow") && (string)prop(psn, "TagText") == "常玩" && !(bool)prop(psn, "TagAdd");
                var pendingOk = !(bool)prop(pending, "TagShow") && !(bool)prop(pending, "TagAdd")
                    && (bool)prop(pending, "TagNone") && (string)prop(pending, "TagTip") == Word("tag_wait_name");
                var failedOk = !(bool)prop(failed, "TagShow") && (bool)prop(failed, "TagAdd")
                    && (string)prop(failed, "TagTip") == Word("tag_add_tip");
                var noIdOk = (bool)prop(noId, "TagNone") && (string)prop(noId, "TagTip") == Word("tag_no_id");
                var root = Path.GetFullPath(Path.Combine(Path.GetDirectoryName(asm.Location), "..", "src"));
                var tagsSrc = File.ReadAllText(Path.Combine(root, "Tags.cs"));
                var pageSrc = File.ReadAllText(Path.Combine(root, "BrowserWindow.cs"));
                var en = File.ReadAllText(Path.Combine(root, "Lang", "en.json"));
                var zh = File.ReadAllText(Path.Combine(root, "Lang", "zh-CN.json"));
                var keyWide = !tagsSrc.Contains("Platform == \"steam\"");
                var cardOk = pageSrc.Contains("Words.Get(_lang, \"no_host\")")
                    && pageSrc.Contains("room.HostResolved && list.Count < Tags.HostMax")
                    && pageSrc.Contains("_tagCardAdd && !room.HostResolved");
                var noConsoleClaim = !en.Contains("(PS/Xbox)") && !zh.Contains("PS/Xbox");
                Check("tags cover every host id and wait for the nickname conclusion",
                    keysOk && existingOk && pendingOk && failedOk && noIdOk && keyWide && cardOk && noConsoleClaim,
                    "keys=" + keysOk + " existing=" + existingOk + " pending=" + pendingOk + " failed=" + failedOk
                    + " noId=" + noIdOk + " keyWide=" + keyWide + " card=" + cardOk + " noConsole=" + noConsoleClaim);
            }
            catch (Exception e)
            {
                Check("tags cover every host id and wait for the nickname conclusion", false, (e.InnerException ?? e).Message);
            }
        }

        /// <summary>Nickname enrichment: conservative rate limits, persisted 429 cooldown,
        /// 30-minute failure cache, incremental update protocol and stale cache fallback.</summary>
        static void CheckEnrichmentPipeline(Assembly asm)
        {
            var flags = BindingFlags.NonPublic | BindingFlags.Static;
            var inst = BindingFlags.NonPublic | BindingFlags.Instance;
            try
            {
                var platforms = asm.GetType("Hd2Qd.LobbyBrowser.Platforms");
                var roomType = asm.GetType("Hd2Qd.LobbyBrowser.Room");
                if (platforms == null || roomType == null)
                { Check("nickname enrichment is rate-limited and incremental", false, "Platforms/Room missing"); return; }
                var workers = Convert.ToInt32(platforms.GetField("Workers", flags).GetRawConstantValue());
                var rate = Convert.ToDouble(platforms.GetField("RequestsPerSecond", flags).GetRawConstantValue());
                var ttlUnknown = Convert.ToInt32(platforms.GetField("TtlUnknown", flags).GetRawConstantValue());
                var pause = Convert.ToInt32(platforms.GetField("MinPauseSeconds", flags).GetRawConstantValue());
                var limitsOk = workers == 4 && Math.Abs(rate - 10.0) < 0.001 && ttlUnknown == 1800 && pause == 5;

                var load = platforms.GetMethod("Load", flags);
                var save = platforms.GetMethod("Save", flags);
                var cooldownField = platforms.GetField("_cooldownUntil", flags);
                var home = Path.Combine(Home(), "cooldown-" + Guid.NewGuid().ToString("N"));
                var dir = Path.Combine(home, "lobbybrowser");
                Directory.CreateDirectory(dir);
                var cachePath = Path.Combine(dir, "platforms.json");
                var until = DateTime.UtcNow.AddMinutes(10);
                File.WriteAllText(cachePath, "{\"ABCDEF1234567890\":{\"at\":" + DateTime.UtcNow.Ticks
                    + ",\"p\":\"psn\",\"n\":\"ahe-meow\"},\"@cooldown\":{\"at\":" + until.Ticks + ",\"p\":\"\",\"n\":\"\"}}");
                var cache = load.Invoke(null, new object[] { home }) as System.Collections.IDictionary;
                var cooldownRead = (DateTime)cooldownField.GetValue(null);
                save.Invoke(null, new object[] { home, cache });
                var saved = File.ReadAllText(cachePath);
                var cooldownOk = cache != null && cache.Count == 1 && cache.Contains("ABCDEF1234567890")
                    && !cache.Contains("@cooldown") && cooldownRead > DateTime.UtcNow.AddMinutes(5)
                    && saved.Contains("@cooldown") && saved.Contains("ahe-meow");

                // fresh failure cache resolves the room without a name; stale cache is remembered
                var home2 = Path.Combine(Home(), "stale-" + Guid.NewGuid().ToString("N"));
                var dir2 = Path.Combine(home2, "lobbybrowser");
                Directory.CreateDirectory(dir2);
                var old = DateTime.UtcNow.AddHours(-2).Ticks;
                File.WriteAllText(Path.Combine(dir2, "platforms.json"),
                    "{\"AAAABBBBCCCCDDDD\":{\"at\":" + DateTime.UtcNow.Ticks + ",\"p\":\"\",\"n\":\"\"},"
                    + "\"1111222233334444\":{\"at\":" + old + ",\"p\":\"xbox\",\"n\":\"old-name\"}}");
                cooldownField.SetValue(null, DateTime.MinValue);
                var enricherType = platforms.GetNestedType("Enricher", BindingFlags.NonPublic);
                var enricher = Activator.CreateInstance(enricherType, BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public,
                    null, new object[] { "", home2, null }, null);
                var applyCached = enricherType.GetMethod("ApplyCached", inst);
                Func<string, object> RoomOf = entity =>
                {
                    var r = Activator.CreateInstance(roomType, true);
                    roomType.GetField("HostEntity", inst).SetValue(r, entity);
                    return r;
                };
                var freshFail = RoomOf("AAAABBBBCCCCDDDD");
                var stale = RoomOf("1111222233334444");
                var listType = typeof(List<>).MakeGenericType(roomType);
                var list = (System.Collections.IList)Activator.CreateInstance(listType);
                list.Add(freshFail); list.Add(stale);
                applyCached.Invoke(enricher, new object[] { list });
                var freshOk = (bool)roomType.GetField("HostResolved", inst).GetValue(freshFail)
                    && (string)roomType.GetField("Platform", inst).GetValue(freshFail) == ""
                    && (string)roomType.GetField("Host", inst).GetValue(freshFail) == "";
                var staleKept = !(bool)roomType.GetField("HostResolved", inst).GetValue(stale)
                    && (string)roomType.GetField("Platform", inst).GetValue(stale) == "";
                var staleMap = enricherType.GetField("_stale", inst).GetValue(enricher) as System.Collections.IDictionary;
                var staleOk = staleKept && staleMap != null && staleMap.Contains("1111222233334444");
                enricherType.GetMethod("Finish", inst).Invoke(enricher, new object[] { 0 });

                var root = Path.GetFullPath(Path.Combine(Path.GetDirectoryName(asm.Location), "..", "src"));
                var programSrc = File.ReadAllText(Path.Combine(root, "ScanCommand.cs"));
                var helperSrc = File.ReadAllText(Path.Combine(root, "Helper.cs"));
                var pageSrc = File.ReadAllText(Path.Combine(root, "BrowserWindow.cs"));
                var protocolOk = programSrc.Contains("[\"updates\"]") && programSrc.Contains("[\"resolved\"]")
                    && programSrc.Contains("enricher.Finish(5)") && programSrc.Contains("Steam.Get();")
                    && helperSrc.Contains("TryGetValue(\"updates\"") && pageSrc.Contains("ApplyRoomUpdates(")
                    && pageSrc.Contains("room.HostResolved = true;");
                Check("nickname enrichment is rate-limited and incremental",
                    limitsOk && cooldownOk && freshOk && staleOk && protocolOk,
                    "limits=" + limitsOk + " cooldown=" + cooldownOk + " fresh=" + freshOk
                    + " stale=" + staleOk + " protocol=" + protocolOk);
            }
            catch (Exception e)
            {
                Check("nickname enrichment is rate-limited and incremental", false, (e.InnerException ?? e).Message);
            }
        }

        [STAThread]
        static int Main(string[] args)
        {
            if (args.Contains("--fake-scan")) return FakeScan();
            var path = Path.GetFullPath(args.Length > 0 ? args[0] : "release/HD2QD.LobbyBrowser.dll");
            var offline = args.Contains("--offline");
            if (args.Contains("--window")) return ShowWindow(path, 55, "window.png");
            if (args.Contains("--progress")) return ShowWindow(path, 1.6, "progress.png");
            var timed = args.FirstOrDefault(a => a.StartsWith("--progress=", StringComparison.Ordinal));
            if (timed != null) return ShowWindow(path,
                double.Parse(timed.Substring(11), System.Globalization.CultureInfo.InvariantCulture), "progress.png");
            if (args.Contains("--api")) return CheckApi(path);
            if (args.Contains("--war")) return CheckWar(path);
            // the dll is the argument that is not a flag: a child is started mode first
            var target = Path.GetFullPath(args.FirstOrDefault(a => !a.StartsWith("--", StringComparison.Ordinal))
                ?? "release/HD2QD.LobbyBrowser.dll");
            if (args.Contains("--scan-stdin")) return ScanHere(target);
            if (args.Contains("--run-scan")) return RunScanHere(target);
            if (args.Contains("--scan")) return ProbeScan(target);
            if (args.Contains("--presets")) return ShowPresets(path);
            if (args.Contains("--tags")) return ShowTags(path);
            if (args.Contains("--loadout")) return ShowLoadout(path);
            Console.WriteLine("Plugin: " + path);
            if (!File.Exists(path)) { Console.WriteLine("FAIL  file not found"); return 2; }

            var asm = Assembly.LoadFrom(path);
            var name = asm.GetName();

            // ---- naming and target ----
            Check("file name is HD2QD.<name>.dll", Path.GetFileName(path).StartsWith("HD2QD.") && path.EndsWith(".dll"));
            Check("assembly name matches the file", name.Name + ".dll" == Path.GetFileName(path), name.Name);
            var tfm = asm.GetCustomAttribute<TargetFrameworkAttribute>();
            Check("target framework is .NET Framework 4.8", tfm != null && tfm.FrameworkName == ".NETFramework,Version=v4.8",
                tfm != null ? tfm.FrameworkName : "none");

            // ---- the contract's class ----
            var exported = asm.GetExportedTypes();
            Check("exactly one public type", exported.Length == 1, string.Join(", ", exported.Select(t => t.FullName)));
            var plugin = exported.FirstOrDefault(t => t.Name == "Plugin");
            Check("public class is named Plugin", plugin != null);
            if (plugin == null) return 1;
            Check("Plugin is static", plugin.IsAbstract && plugin.IsSealed);

            var api = plugin.GetField("Api", BindingFlags.Public | BindingFlags.Static);
            Check("Api is const int 2", api != null && api.IsLiteral && api.FieldType == typeof(int) && (int)api.GetRawConstantValue() == 2);
            var kind = plugin.GetField("Kind", BindingFlags.Public | BindingFlags.Static);
            Check("Kind is const \"window\"", kind != null && kind.IsLiteral && Equals(kind.GetRawConstantValue(), "window"));

            Check("Title/Summary answer in en and zh-CN", Answers(plugin, "Title", "en", "zh-CN") && Answers(plugin, "Summary", "en", "zh-CN"));
            var open = plugin.GetMethod("Open", BindingFlags.Public | BindingFlags.Static);
            Check("Open(Window, Dictionary<string, object>)", open != null && open.ReturnType == typeof(void) &&
                open.GetParameters().Select(p => p.ParameterType).SequenceEqual(new[] { typeof(Window), typeof(Dictionary<string, object>) }));
            var run = plugin.GetMethod("Run", BindingFlags.Public | BindingFlags.Static);
            Check("Run(command, args, output, host)", run != null && run.GetParameters().Length == 4);

            // ---- what the plugin carries ----
            var resources = asm.GetManifestResourceNames();
            foreach (var r in new[] { "Lang.en.json", "Lang.zh-CN.json", "Data.planets.json", "Data.mission_names.json" })
                Check("resource " + r, resources.Contains(r), string.Join(", ", resources));

            // the manager reads a manifest resource named exactly "app.ico" for the card's icon
            var icon = resources.Contains("app.ico") ? asm.GetManifestResourceStream("app.ico") : null;
            var header = new byte[4];
            var read = icon != null ? icon.Read(header, 0, 4) : 0;
            Check("icon app.ico is an ICO", read == 4 && header[0] == 0 && header[1] == 0 && header[2] == 1 && header[3] == 0,
                read == 4 ? string.Join(" ", header) : "missing");

            // Requirement 5: no program carried inside — not by name, not by its bytes, and
            // nothing carried that is not one of the resources this plugin ships. Each
            // resource's full bytes are read, so a PE header past the first two bytes is not
            // missed, and the allowlist makes any new binary resource fail the check.
            var expected = resources.Where(r => r == "Ui.xaml" || r == "app.ico"
                || ((r.StartsWith("Lang.", StringComparison.Ordinal) || r.StartsWith("Data.", StringComparison.Ordinal))
                    && r.EndsWith(".json", StringComparison.Ordinal))).ToArray();
            var unexpected = resources.Where(r => !expected.Contains(r)).ToArray();
            var programs = resources.Where(r => r.EndsWith(".exe", StringComparison.OrdinalIgnoreCase)
                || r.EndsWith(".dll", StringComparison.OrdinalIgnoreCase)).ToArray();
            var mz = resources.Where(r =>
            {
                using (var stream = asm.GetManifestResourceStream(r))
                {
                    if (stream == null) return false;
                    var bytes = new byte[stream.Length];
                    var read = 0;
                    while (read < bytes.Length)
                    {
                        var n = stream.Read(bytes, read, bytes.Length - read);
                        if (n <= 0) break;
                        read += n;
                    }
                    return read >= 2 && bytes[0] == 0x4D && bytes[1] == 0x5A;
                }
            }).ToArray();
            Check("carries no exe or dll, and no PE header", programs.Length == 0 && mz.Length == 0 && unexpected.Length == 0,
                string.Join(", ", programs.Concat(mz).Concat(unexpected)));
            var repo = Path.GetFullPath(Path.Combine(Path.GetDirectoryName(path), ".."));
            var srcDir = Path.Combine(repo, "src");
            var sources = Directory.Exists(srcDir) ? Directory.GetFiles(srcDir, "*.cs").ToList() : new List<string>();
            var standaloneDir = Path.Combine(repo, "standalone");
            if (Directory.Exists(standaloneDir)) sources.AddRange(Directory.GetFiles(standaloneDir, "*.cs"));
            // Assembly.Load without its paren matches Load, LoadFrom and LoadFile alike
            var loads = sources.Where(f => File.ReadAllText(f).Contains("Assembly.Load")).ToArray();
            Check("nothing is loaded from a program at run time", sources.Count > 0 && loads.Length == 0,
                sources.Count == 0 ? "source not found: " + srcDir : string.Join(", ", loads.Select(Path.GetFileName)));

            // ---- dependencies: the framework and nothing else ----
            var outside = asm.GetReferencedAssemblies().Select(a => a.Name).Where(n => !Framework.Contains(n)).ToArray();
            Check("references the framework only", outside.Length == 0, string.Join(", ", outside));
            var beside = Directory.GetFiles(Path.GetDirectoryName(path), "*.dll")
                .Where(f => !Path.GetFileName(f).Equals(Path.GetFileName(path), StringComparison.OrdinalIgnoreCase)).ToArray();
            Check("no other file needed beside it", beside.Length == 0, string.Join(", ", beside.Select(Path.GetFileName)));

            CheckPresets(asm);
            CheckRandomJoin(asm);
            CheckV35Features(asm);
            CheckTagsSystem(asm);
            CheckFollowsLowercaseId(asm);
            CheckFollowsReload(asm);
            CheckDeliberateScanStop(asm);
            CheckJoinScanRace(asm);
            CheckBatchCarriesSelf(asm);
            CheckLateBatchAfterStop(asm);
            CheckPrefetchStop(asm);
            CheckFollowCellClickable(asm);
            CheckRandomRangePersists(asm);
            CheckPingRoundResetOnNewScan(asm);
            CheckPlatforms(asm);
            CheckPlatformFilter(asm);
            CheckTagScopeAndWait(asm);
            CheckEnrichmentPipeline(asm);
            CheckPlatformsMalformedKind(asm);
            CheckLiveLocation(asm);
            CheckLiveLocationBackoff(asm);
            CheckWarBackoff(asm);
            CheckApiStall(asm);
            CheckWarProbePartialDown(asm);
            CheckWarMalformedEffect(asm);
            CheckLiveEmptyRetry(asm);
            CheckData(asm);
            CheckPlanetPicker(asm);
            CheckSummary(asm);
            CheckFiles(asm);
            CheckMissionFeature(asm);
            CheckPicker(asm);
            CheckPingRoute(asm);
            CheckSteamPings(asm);
            CheckScanCommand(asm);
            CheckScanEntryPoint(path, offline);
            CheckStandalone(path);
            CheckRoomEstimates(asm);
            CheckIncrementalScanProtocol(asm);
            CheckIncrementalUiState(asm);
            CheckFinalMergeAndProgress(asm);
            CheckProgress(asm);
            CheckAge(asm);
            CheckLoadout(asm);
            CheckLanguage(asm);
            CheckScanSettings(asm);
            CheckScanChooseCount(asm);
            CheckJoinLaunch(asm);
            CheckUpstreamCredit(asm);
            CheckToggleRefilter(asm);
            CheckFrontFilterBehavior(asm);
            CheckTabAndUpstream(asm, path);
            CheckOpaquePopups(asm);

            // ---- a live scan through the plugin's own command ----
            if (!offline)
            {
                var host = new Dictionary<string, object>
                {
                    ["lang"] = "zh-CN", ["api"] = 2L, ["home"] = Home(),
                    // the manager's run_command, here: the scan in a process of its own
                    ["run_command"] = new Func<string, string, string[], string, System.Diagnostics.Process>(
                        (dll, command, argv, request) => RunScan(path, request)),
                };
                var output = new StringWriter();
                var code = (int)run.Invoke(null, new object[] { "lobbies", new string[0], output, host });
                var text = output.ToString();
                Check("lobbies command returns 0", code == 0, text.Split('\n').FirstOrDefault());
                var rows = text.Split('\n').Count(l => l.Length > 0 && char.IsDigit(l[0]));
                Check("lobbies command lists lobbies", rows > 1, rows + " rows");
                Check("lobbies carry a planet and a difficulty", text.Contains("难度") || text.Contains("Difficulty"));
                foreach (var line in text.Split('\n').Take(4)) Console.WriteLine("      " + line);
            }

            Console.WriteLine(_failed == 0
                ? "OK: every check passed" + (_skipped > 0 ? " (" + _skipped + " skipped)" : "") + "."
                : _failed + " check(s) failed.");
            return _failed == 0 ? 0 : 1;
        }

        static bool Answers(Type plugin, string member, params string[] langs)
        {
            var method = plugin.GetMethod(member, BindingFlags.Public | BindingFlags.Static);
            if (method == null) return false;
            var texts = langs.Select(l => (string)method.Invoke(null, new object[] { l })).ToArray();
            return texts.All(t => !string.IsNullOrWhiteSpace(t) && t != member) && texts.Distinct().Count() > 1;
        }

        /// <summary>The war-effect table the variant menu reads, asked the way the plugin asks
        /// it. Opt-in: this one really calls the community/official war-status API.</summary>
        static int CheckWar(string path)
        {
            var asm = Assembly.LoadFrom(path);
            var war = asm.GetType("Hd2Qd.LobbyBrowser.War", false);
            var effects = war?.GetMethod("Effects", BindingFlags.NonPublic | BindingFlags.Static);
            if (effects == null) { Check("war table answers", false, "War.Effects missing"); return 1; }
            try
            {
                var home = Path.Combine(Home(), "war-" + Guid.NewGuid().ToString("N"));
                var table = (System.Collections.IDictionary)effects.Invoke(null, new object[] { home });
                var keys = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                foreach (System.Collections.DictionaryEntry pair in table)
                    if (pair.Value is System.Collections.IEnumerable values)
                        foreach (var value in values) keys.Add(Convert.ToString(value, System.Globalization.CultureInfo.InvariantCulture));
                Check("war table answers", table.Count > 0 && keys.Count > 0,
                    table.Count + " planets, " + keys.Count + " variants: " + string.Join(",", keys.OrderBy(k => k)));
            }
            catch (Exception e)
            {
                Check("war table answers", false, (e.InnerException ?? e).Message);
            }
            return _failed == 0 ? 0 : 1;
        }

        /// <summary>The planet table the scan picks its targets from, asked the way the plugin
        /// asks it: a plain HttpWebRequest with the API's two headers.</summary>
        static int CheckApi(string path)
        {
            var asmForApi = Assembly.LoadFrom(path);
            var home = Path.Combine(Home(), "api-" + Guid.NewGuid().ToString("N"));
            try
            {
                var request = (System.Net.HttpWebRequest)System.Net.WebRequest.Create("https://api.helldivers2.dev/api/v1/planets");
                request.Timeout = 8000;
                request.UserAgent = "hd2qd-lobbybrowser";
                request.Headers["X-Super-Client"] = "hd2qd-lobbybrowser";
                request.Headers["X-Super-Contact"] = "local";
                using (var response = request.GetResponse())
                using (var reader = new StreamReader(response.GetResponseStream()))
                {
                    var text = reader.ReadToEnd();
                    Check("planet table answers", text.Length > 1000, text.Length + " bytes");
                }
                var live = asmForApi.GetType("Hd2Qd.LobbyBrowser.Live");
                var pick = live?.GetMethod("Pick", BindingFlags.NonPublic | BindingFlags.Static);
                // the real signature: fronts, home, lang, total, out note
                var args = new object[] { new List<string> { "Terminids", "Automatons", "Illuminate" }, home, "en", 5, null };
                var picks = pick == null ? null : (List<int>)pick.Invoke(null, args);
                var list = picks ?? new List<int>();
                var note = args[4] as string;
                var counts = (System.Collections.IDictionary)live.GetField("_counts", BindingFlags.NonPublic | BindingFlags.Static).GetValue(null);
                Check("planet table is read", counts.Count > 100, counts.Count + " planets");
                Check("active planets chosen", list.Count > 0 && !list.Contains(0),
                    list.Count + " picked: " + string.Join(",", list));
                Console.WriteLine("      api note: " + (note ?? "no planets"));
            }
            catch (Exception e)
            {
                Check("planet table answers", false, e.GetBaseException().Message);
            }
            finally
            {
                try { Directory.Delete(home, true); } catch { }
            }
            return _failed == 0 ? 0 : 1;
        }

        static IEnumerable<DependencyObject> Descendants(DependencyObject parent)
        {
            var count = System.Windows.Media.VisualTreeHelper.GetChildrenCount(parent);
            for (var i = 0; i < count; i++)
            {
                var child = System.Windows.Media.VisualTreeHelper.GetChild(parent, i);
                yield return child;
                foreach (var deeper in Descendants(child)) yield return deeper;
            }
        }

        /// <summary>Opens the plugin's window with the manager's own host dictionary shape, lets
        /// its scan run, and writes what a player sees to tests/window.png: the only check of the
        /// drawing itself, which needs no manager.</summary>
        /// <summary>The presets card alone: six names, each with Load and Delete on its own line.
        /// A picture of that part, for the README and for the person who asked for it
        /// (2026-11-25). The card is the plugin's own (PresetView.Card); only the window around it
        /// is the test's, and no scan is started for a shot.</summary>
        /// <summary>Renders the tag column, the filter card and the host tag card with sample
        /// rows, for visual review of the tag system.</summary>
        static int ShowTags(string path)
        {
            var asm = Assembly.LoadFrom(path);
            var pageType = asm.GetType("Hd2Qd.LobbyBrowser.LobbyPage");
            var roomType = asm.GetType("Hd2Qd.LobbyBrowser.Room");
            var theme = asm.GetType("Hd2Qd.LobbyBrowser.Theme");
            var flags = BindingFlags.NonPublic | BindingFlags.Instance;
            var home = Path.Combine(Home(), "tags-shot-" + Guid.NewGuid().ToString("N"));
            var dir = Path.Combine(home, "lobbybrowser");
            Directory.CreateDirectory(dir);
            File.WriteAllText(Path.Combine(dir, "tags.json"),
                "{\"version\":1,\"tags\":[{\"id\":\"aaaaaaaa\",\"name\":\"好友\",\"color\":\"yellow\"},"
                + "{\"id\":\"bbbbbbbb\",\"name\":\"常玩\",\"color\":\"blue\"},"
                + "{\"id\":\"cccccccc\",\"name\":\"黑名单\",\"color\":\"orange\"}],"
                + "\"hosts\":{\"76561198055677224\":[\"aaaaaaaa\",\"bbbbbbbb\"],\"76561198055677226\":[\"cccccccc\"]}}");
            var app = new Application { ShutdownMode = ShutdownMode.OnExplicitShutdown };
            var page = NewLobbyPage(asm, pageType, home);
            var rooms = (System.Collections.IList)pageType.GetField("_rooms", flags).GetValue(page);
            Func<ulong, string, string, string, object> Make = (lobby, hostId, host, mission) =>
            {
                var r = Activator.CreateInstance(roomType, true);
                roomType.GetField("Lobby", flags).SetValue(r, lobby);
                roomType.GetField("HostId", flags).SetValue(r, hostId);
                roomType.GetField("HostEntity", flags).SetValue(r, "");
                roomType.GetField("Platform", flags).SetValue(r, hostId == "" ? "psn" : "steam");
                roomType.GetField("Host", flags).SetValue(r, host);
                roomType.GetField("Mission", flags).SetValue(r, mission);
                roomType.GetField("Planet", flags).SetValue(r, 92);
                roomType.GetField("Difficulty", flags).SetValue(r, 7);
                roomType.GetField("Members", flags).SetValue(r, 2);
                roomType.GetField("Limit", flags).SetValue(r, 4);
                roomType.GetField("Privacy", flags).SetValue(r, 0);
                roomType.GetField("Session", flags).SetValue(r, true);
                roomType.GetField("Crossplay", flags).SetValue(r, lobby == 1 ? "0" : "1");
                roomType.GetMethod("Dress", flags).Invoke(r, new object[] { "zh-CN" });
                rooms.Add(r);
                return r;
            };
            var r1 = Make(1, "76561198055677224", "ahe-meow", "疏散高价值目标");
            Make(2, "76561198055677225", "DiverTwo", "传播民主");
            Make(3, "", "ConsoleHost", "紧急撤离");
            Make(4, "76561198055677226", "Tagged", "紧急撤离");
            pageType.GetMethod("DressTags", flags).Invoke(page, null);
            pageType.GetMethod("ShowRows", flags).Invoke(page, new object[] { false });
            var content = (FrameworkElement)pageType.GetProperty("Root", flags).GetValue(page);
            var window = new Window
            {
                Title = "tags", Width = 1300, Height = 800,
                Background = (Brush)theme.GetMethod("B", BindingFlags.NonPublic | BindingFlags.Static).Invoke(null, new object[] { "Ground900" }),
                Foreground = (Brush)theme.GetMethod("B", BindingFlags.NonPublic | BindingFlags.Static).Invoke(null, new object[] { "Ink" }),
                FontFamily = new FontFamily("Bahnschrift, Microsoft YaHei UI"), FontSize = 14, Content = content,
            };
            window.Show();
            var timer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(1.2) };
            timer.Tick += (s, e) =>
            {
                timer.Stop();
                content.UpdateLayout();
                void Shot(FrameworkElement element, string file)
                {
                    element.UpdateLayout();
                    var w = (int)Math.Max(1, element.ActualWidth);
                    var h = (int)Math.Max(1, element.ActualHeight);
                    var bitmap = new RenderTargetBitmap(w, h, 96, 96, PixelFormats.Pbgra32);
                    var ground = new DrawingVisual();
                    using (var dc = ground.RenderOpen()) dc.DrawRectangle(new SolidColorBrush(Color.FromRgb(0x0C, 0x0E, 0x11)), null, new Rect(0, 0, w, h));
                    bitmap.Render(ground);
                    bitmap.Render(element);
                    var encoder = new PngBitmapEncoder();
                    encoder.Frames.Add(BitmapFrame.Create(bitmap));
                    using (var stream = File.Create(Path.Combine(Directory.GetCurrentDirectory(), file))) encoder.Save(stream);
                    Console.WriteLine("PASS  " + file + " (" + w + "x" + h + ")");
                }
                var listBox = Descendants(content).OfType<System.Windows.Controls.ListBox>().FirstOrDefault();
                if (listBox != null && listBox.Items.Count > 0) listBox.SelectedIndex = 0;
                content.UpdateLayout();
                Shot(content, "tags-window.png");
                pageType.GetMethod("PickTags", flags).Invoke(page, null);
                var popup = (System.Windows.Controls.Primitives.Popup)pageType.GetField("_openPopup", flags).GetValue(page);
                if (popup != null && popup.Child is FrameworkElement filterCard)
                {
                    Shot(filterCard, "tags-filter.png");
                    var editBtn = Descendants(filterCard).OfType<System.Windows.Controls.Button>()
                        .FirstOrDefault(b => System.Windows.Automation.AutomationProperties.GetAutomationId(b) == "tag_edit_aaaaaaaa");
                    if (editBtn != null)
                    {
                        editBtn.RaiseEvent(new RoutedEventArgs(System.Windows.Controls.Primitives.ButtonBase.ClickEvent));
                        Shot(filterCard, "tags-filter-edit.png");
                    }
                    popup.IsOpen = false;
                }
                var tagBtn = Descendants(content).OfType<System.Windows.Controls.Button>()
                    .FirstOrDefault(b => Equals(b.Tag, "tag") && b.DataContext == r1);
                pageType.GetMethod("OpenTagCard", flags).Invoke(page, new object[] { r1, tagBtn });
                var card = (System.Windows.Controls.Primitives.Popup)pageType.GetField("_tagCard", flags).GetValue(page);
                if (card != null && card.Child is FrameworkElement hostCard) Shot(hostCard, "tags-card.png");
                pageType.GetMethod("CloseTagCard", flags).Invoke(page, null);
                pageType.GetField("_crossMode", flags).SetValue(page, "exclude");
                pageType.GetMethod("UpdateFilterLabels", flags).Invoke(page, null);
                content.UpdateLayout();
                Shot(content, "tags-window-cross.png");
                app.Shutdown();
            };
            timer.Start();
            app.Run();
            return 0;
        }

        /// <summary>Renders sample rows with a loadout room and the random-join panel in its
        /// loadout stop, in both languages, for visual review.</summary>
        static int ShowLoadout(string path)
        {
            var asm = Assembly.LoadFrom(path);
            var pageType = asm.GetType("Hd2Qd.LobbyBrowser.LobbyPage");
            var roomType = asm.GetType("Hd2Qd.LobbyBrowser.Room");
            var theme = asm.GetType("Hd2Qd.LobbyBrowser.Theme");
            var flags = BindingFlags.NonPublic | BindingFlags.Instance;
            var app = new Application { ShutdownMode = ShutdownMode.OnExplicitShutdown };
            var ground = (Brush)theme.GetMethod("B", BindingFlags.NonPublic | BindingFlags.Static).Invoke(null, new object[] { "Ground900" });
            var ink = (Brush)theme.GetMethod("B", BindingFlags.NonPublic | BindingFlags.Static).Invoke(null, new object[] { "Ink" });
            var shown = new List<Tuple<string, object, FrameworkElement, Window>>();
            foreach (var lang in new[] { "zh-CN", "en" })
            {
                var home = Path.Combine(Home(), "loadout-shot-" + Guid.NewGuid().ToString("N"));
                Directory.CreateDirectory(home);
                var shellType = asm.GetType("Hd2Qd.LobbyBrowser.LobbyShell");
                var shell = System.Runtime.Serialization.FormatterServices.GetUninitializedObject(shellType);
                var host = new Dictionary<string, object> { ["lang"] = lang, ["home"] = home };
                var page = Activator.CreateInstance(pageType, BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public,
                    null, new object[] { lang, host, shell }, null);
                var rooms = (System.Collections.IList)pageType.GetField("_rooms", flags).GetValue(page);
                var now = DateTimeOffset.UtcNow.ToUnixTimeSeconds();
                Func<ulong, long, bool, string, object> Make = (lobby, age, loadout, mission) =>
                {
                    var r = Activator.CreateInstance(roomType, true);
                    roomType.GetField("Lobby", flags).SetValue(r, lobby);
                    roomType.GetField("Planet", flags).SetValue(r, 92);
                    roomType.GetField("Difficulty", flags).SetValue(r, 7);
                    roomType.GetField("Members", flags).SetValue(r, 2);
                    roomType.GetField("Limit", flags).SetValue(r, 4);
                    roomType.GetField("Privacy", flags).SetValue(r, 0);
                    roomType.GetField("Session", flags).SetValue(r, true);
                    roomType.GetField("Crossplay", flags).SetValue(r, "1");
                    roomType.GetField("HostId", flags).SetValue(r, "76561198055677224");
                    roomType.GetField("Host", flags).SetValue(r, "ahe-meow");
                    roomType.GetField("MissionHash", flags).SetValue(r, mission);
                    roomType.GetField("HostResolved", flags).SetValue(r, true);
                    roomType.GetField("Ping", flags).SetValue(r, 42);
                    if (age > 0) roomType.GetField("Created", flags).SetValue(r, now - age);
                    roomType.GetProperty("Loadout", BindingFlags.Public | BindingFlags.Instance).SetValue(r, loadout);
                    roomType.GetMethod("Dress", flags).Invoke(r, new object[] { lang });
                    roomType.GetMethod("ShowPing", flags).Invoke(r, null);
                    rooms.Add(r);
                    return r;
                };
                Make(1, 0, true, "5b633ea7");
                Make(2, 120, false, "5b633ea7");
                Make(3, 0, false, "5b633ea7");
                pageType.GetMethod("DressTags", flags).Invoke(page, null);
                pageType.GetMethod("ShowRows", flags).Invoke(page, new object[] { false });
                var content = (FrameworkElement)pageType.GetProperty("Root", flags).GetValue(page);
                var window = new Window
                {
                    Title = "loadout " + lang, Width = 1300, Height = 800,
                    Background = ground, Foreground = ink,
                    FontFamily = new FontFamily("Bahnschrift, Microsoft YaHei UI"), FontSize = 14, Content = content,
                };
                window.Show();
                shown.Add(Tuple.Create(lang, page, content, window));
            }
            var timer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(1.2) };
            timer.Tick += (s, e) =>
            {
                timer.Stop();
                foreach (var item in shown)
                {
                    var lang = item.Item1;
                    var page = item.Item2;
                    var content = item.Item3;
                    var suffix = lang == "zh-CN" ? "zh" : "en";
                    content.UpdateLayout();
                    var listBox = Descendants(content).OfType<System.Windows.Controls.ListBox>().FirstOrDefault();
                    if (listBox != null && listBox.Items.Count > 0) listBox.SelectedIndex = 0;
                    content.UpdateLayout();
                    void Shot(FrameworkElement element, string file)
                    {
                        element.UpdateLayout();
                        var w = (int)Math.Max(1, element.ActualWidth);
                        var h = (int)Math.Max(1, element.ActualHeight);
                        var bitmap = new RenderTargetBitmap(w, h, 96, 96, PixelFormats.Pbgra32);
                        var groundVisual = new DrawingVisual();
                        using (var dc = groundVisual.RenderOpen())
                            dc.DrawRectangle(new SolidColorBrush(Color.FromRgb(0x0C, 0x0E, 0x11)), null, new Rect(0, 0, w, h));
                        bitmap.Render(groundVisual);
                        bitmap.Render(element);
                        var encoder = new PngBitmapEncoder();
                        encoder.Frames.Add(BitmapFrame.Create(bitmap));
                        using (var stream = File.Create(Path.Combine(Directory.GetCurrentDirectory(), file))) encoder.Save(stream);
                        Console.WriteLine("PASS  " + file + " (" + w + "x" + h + ")");
                    }
                    Shot(content, "loadout-window-" + suffix + ".png");
                    pageType.GetMethod("PickRandom", flags).Invoke(page, null);
                    var popup = (System.Windows.Controls.Primitives.Popup)pageType.GetField("_openPopup", flags).GetValue(page);
                    if (popup != null && popup.Child is FrameworkElement card)
                    {
                        card.UpdateLayout();
                        Shot(card, "loadout-random-normal-" + suffix + ".png");
                        var sliders = Descendants(card).OfType<System.Windows.Controls.Slider>().ToList();
                        if (sliders.Count >= 2) sliders[0].Value = -1;
                        card.UpdateLayout();
                        Shot(card, "loadout-random-" + suffix + ".png");
                        popup.IsOpen = false;
                    }
                    item.Item4.Close();
                }
                app.Shutdown();
            };
            timer.Start();
            app.Run();
            return 0;
        }

        static int ShowPresets(string path)
        {
            var asm = Assembly.LoadFrom(path);
            var preset = asm.GetType("Hd2Qd.LobbyBrowser.Preset");
            var view = asm.GetType("Hd2Qd.LobbyBrowser.PresetView");
            var theme = asm.GetType("Hd2Qd.LobbyBrowser.Theme");
            var list = (System.Collections.IList)Activator.CreateInstance(typeof(List<>).MakeGenericType(preset));
            foreach (var name in new[] { "深夜刷样本 · 难度 10", "东线 快速刷样本", "西线 机器人 7 级", "光能 紧急撤离", "萌新友好（3–5 级）", "SOS 救援" })
            {
                var item = Activator.CreateInstance(preset, true);
                preset.GetField("Name", BindingFlags.NonPublic | BindingFlags.Instance).SetValue(item, name);
                list.Add(item);
            }

            var app = new Application { ShutdownMode = ShutdownMode.OnExplicitShutdown };
            var ground = (System.Windows.Media.Brush)theme.GetMethod("B", BindingFlags.NonPublic | BindingFlags.Static).Invoke(null, new object[] { "Ground900" });
            var ink = (System.Windows.Media.Brush)theme.GetMethod("B", BindingFlags.NonPublic | BindingFlags.Static).Invoke(null, new object[] { "Ink" });

            var frame = new System.Windows.Controls.Border { Padding = new Thickness(16) };
            var window = new Window
            {
                Title = "presets", Width = 420, Height = 380, Background = ground, Foreground = ink,
                FontFamily = new FontFamily("Bahnschrift, Microsoft YaHei UI"), FontSize = 14,
                Content = frame,
            };
            // the card is built once the window's message loop is up: WPF elements made before
            // Application.Run have to reach their Dispatcher afterwards, and this shot is not
            // worth that risk
            window.Loaded += (s, e) =>
            {
                frame.Child = (FrameworkElement)view.GetMethod("Card", BindingFlags.NonPublic | BindingFlags.Static)
                    .Invoke(null, new object[] { list, "zh-CN", new Action<string>(name => { }), new Action<string>(name => { }), new Action(() => { }) });
                window.UpdateLayout();
            };
            window.Show();

            var timer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(1.2) };
            timer.Tick += (s, e) =>
            {
                timer.Stop();
                var content = window.Content as FrameworkElement;
                content.UpdateLayout();
                var width = (int)Math.Max(1, content.ActualWidth);
                var height = (int)Math.Max(1, content.ActualHeight);
                var bitmap = new RenderTargetBitmap(width, height, 96, 96, PixelFormats.Pbgra32);
                bitmap.Render(content);
                var encoder = new PngBitmapEncoder();
                encoder.Frames.Add(BitmapFrame.Create(bitmap));
                var file = Path.Combine(Directory.GetCurrentDirectory(), "presets.png");
                using (var stream = File.Create(file)) encoder.Save(stream);
                Console.WriteLine("PASS  presets card rendered to " + file + " (" + width + "x" + height + ")");
                app.Shutdown();
            };
            timer.Start();
            app.Run();
            return 0;
        }

        static int ShowWindow(string path, double seconds, string file)
        {
            var asm = Assembly.LoadFrom(path);
            var plugin = asm.GetType("Hd2Qd.LobbyBrowser.Plugin");
            var app = new Application { ShutdownMode = ShutdownMode.OnExplicitShutdown };
            Window shown = null;
            var host = new Dictionary<string, object>
            {
                ["api"] = 2L,
                ["lang"] = "zh-CN",
                ["home"] = Home(),
                ["window"] = new Func<string, FrameworkElement, Window>((title, content) =>
                {
                    // the manager's ChromeWindow, as near as a test needs it: Ground900 ground,
                    // a 48 px Ground700 caption, a grid line round both
                    var ground = new SolidColorBrush(Color.FromRgb(0x0C, 0x0E, 0x11));
                    var bar = new SolidColorBrush(Color.FromRgb(0x1A, 0x1D, 0x21));
                    var grid = new SolidColorBrush(Color.FromRgb(0x30, 0x35, 0x3C));
                    var ink = new SolidColorBrush(Color.FromRgb(0xF2, 0xEF, 0xE4));
                    var head = new System.Windows.Controls.Border
                    {
                        Background = bar, BorderBrush = grid, BorderThickness = new Thickness(0, 0, 0, 1), Height = 48,
                        Child = new System.Windows.Controls.TextBlock
                        {
                            Text = title, FontWeight = FontWeights.SemiBold, FontSize = 15,
                            VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(16, 0, 0, 0), Foreground = ink,
                        },
                    };
                    var dock = new System.Windows.Controls.DockPanel();
                    System.Windows.Controls.DockPanel.SetDock(head, System.Windows.Controls.Dock.Top);
                    dock.Children.Add(head);
                    dock.Children.Add(content);
                    shown = new Window
                    {
                        Title = title, Width = 1300, Height = 820, Background = ground, Foreground = ink,
                        FontFamily = new FontFamily("Bahnschrift, Microsoft YaHei UI"), FontSize = 14,
                        Content = new System.Windows.Controls.Border { BorderBrush = grid, BorderThickness = new Thickness(1), Child = dock },
                    };
                    return shown;
                }),
            };
            try
            {
                plugin.GetMethod("Open").Invoke(null, new object[] { null, host });
                Console.WriteLine("PASS  Open() drew the window: " + shown.Title);
            }
            catch (Exception e)
            {
                Console.WriteLine("FAIL  Open() threw: " + (e.InnerException ?? e).Message);
                return 1;
            }
            var timer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(seconds) };
            timer.Tick += (s, e) =>
            {
                timer.Stop();
                var content = shown.Content as FrameworkElement;
                var width = (int)Math.Max(1, content.ActualWidth);
                var height = (int)Math.Max(1, content.ActualHeight);
                foreach (var block in Descendants(content).OfType<System.Windows.Controls.TextBlock>().Take(3))
                {
                    var at = block.TranslatePoint(new Point(0, 0), content);
                    Console.WriteLine("      text at " + (int)at.X + "," + (int)at.Y + ": " + block.Text);
                }
                foreach (var list in Descendants(content).OfType<System.Windows.Controls.ListBox>())
                {
                    Console.WriteLine("      list width " + (int)list.ActualWidth + " of " + (int)content.ActualWidth);
                    var item = list.ItemContainerGenerator.ContainerFromIndex(0) as FrameworkElement;
                    if (item != null) Console.WriteLine("      row width " + (int)item.ActualWidth);
                    if (list.SelectedIndex < 0 && list.Items.Count > 0) list.SelectedIndex = 0;   // the chosen row, as a player sees it
                }
                content.UpdateLayout();
                var bitmap = new RenderTargetBitmap(width, height, 96, 96, PixelFormats.Pbgra32);
                var ground = new DrawingVisual();
                using (var dc = ground.RenderOpen())
                    dc.DrawRectangle(new SolidColorBrush(Color.FromRgb(0x0C, 0x0E, 0x11)), null, new Rect(0, 0, width, height));
                bitmap.Render(ground);
                bitmap.Render(content);
                var encoder = new PngBitmapEncoder();
                encoder.Frames.Add(BitmapFrame.Create(bitmap));
                var shot = Path.Combine(Directory.GetCurrentDirectory(), file);
                using (var stream = File.Create(shot)) encoder.Save(stream);
                Console.WriteLine("PASS  window rendered to " + shot + " (" + width + "x" + height + ")");
                app.Shutdown();
            };
            timer.Start();
            app.Run();
            return 0;
        }
    }
}
