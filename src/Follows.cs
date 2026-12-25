using System;
using System.Collections;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Text;
using System.Text.RegularExpressions;
using System.Web.Script.Serialization;

namespace Hd2Qd.LobbyBrowser
{
    /// <summary>Upstream V34's follows: nine named tag slots and the hosts placed in them, kept
    /// in follows.json the way upstream keeps them: {"tags": [9 names], "ids": {"key": 0..8}}.
    /// A key is the host's SteamID64, or e:&lt;PlayFab entity id&gt; for a crossplay lobby whose
    /// host is on Steam; a console host has no stable id and cannot be followed.</summary>
    internal sealed class FollowBook
    {
        internal readonly string[] Tags = new string[9];
        internal readonly Dictionary<string, int> Ids = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);

        internal FollowBook()
        {
            for (var i = 0; i < Tags.Length; i++) Tags[i] = "";
        }
    }

    internal static class Follows
    {
        internal const int TagCount = 9;
        internal const int TagNameMax = 20;
        static readonly Regex IdPattern = new Regex(@"^(\d{5,}|e:[0-9A-Fa-f]{6,})$", RegexOptions.Compiled);
        static readonly JavaScriptSerializer Json = new JavaScriptSerializer { MaxJsonLength = int.MaxValue };

        internal static string PathOf(string home) => Files.PathOf(home, "follows.json");

        internal static bool ValidId(string id) => !string.IsNullOrEmpty(id) && IdPattern.IsMatch(id);

        /// <summary>The stable key a room is followed by, or empty when it has none.</summary>
        internal static string Key(Room room)
        {
            if (room == null) return "";
            if (!string.IsNullOrEmpty(room.HostId)) return room.HostId;
            if (!string.IsNullOrEmpty(room.HostEntity) && room.Platform == "steam") return "e:" + room.HostEntity;
            return "";
        }

        internal static int TagOf(FollowBook book, string key) =>
            book != null && !string.IsNullOrEmpty(key) && book.Ids.TryGetValue(key, out var slot) ? slot : -1;

        /// <summary>Same contains-any / exclude-any rule as the map and variant filters: a room
        /// matches when its host's tag is selected (include) and not excluded.</summary>
        internal static bool Matches(FollowBook book, Room room, HashSet<int> include, HashSet<int> exclude)
        {
            if (include.Count == 0 && exclude.Count == 0) return true;
            var slot = TagOf(book, Key(room));
            if (slot >= 0 && exclude.Contains(slot)) return false;
            return include.Count == 0 || (slot >= 0 && include.Contains(slot));
        }

        internal static FollowBook Load(string home)
        {
            var book = new FollowBook();
            try
            {
                var path = PathOf(home);
                if (!File.Exists(path)) return book;
                var parsed = Json.Deserialize<Dictionary<string, object>>(File.ReadAllText(path));
                if (parsed == null) return book;
                if (parsed.TryGetValue("tags", out var tags) && tags is IList list)
                {
                    var i = 0;
                    foreach (var entry in list)
                    {
                        if (i >= TagCount) break;
                        book.Tags[i++] = entry == null ? "" : Convert.ToString(entry);
                    }
                }
                if (parsed.TryGetValue("ids", out var ids))
                {
                    if (ids is Dictionary<string, object> map)
                    {
                        foreach (var pair in map)
                        {
                            if (!ValidId(pair.Key)) continue;
                            int slot;
                            try { slot = Convert.ToInt32(pair.Value); }
                            catch { continue; }
                            if (slot >= 0 && slot < TagCount) book.Ids[pair.Key] = slot;
                        }
                    }
                    else if (ids is IList legacy)
                    {
                        // upstream's older file: a plain list of ids, all in tag 1
                        if (book.Tags[0] == "") book.Tags[0] = "默认";
                        foreach (var entry in legacy)
                        {
                            var id = Convert.ToString(entry);
                            if (ValidId(id)) book.Ids[id] = 0;
                        }
                    }
                }
            }
            catch
            {
                // a broken file is no follows, not a broken window
            }
            return book;
        }

        internal static string Save(string home, FollowBook book)
        {
            try
            {
                var sb = new StringBuilder();
                sb.Append("{\n  \"tags\": [");
                for (var i = 0; i < TagCount; i++)
                {
                    sb.Append(i == 0 ? "" : ", ");
                    sb.Append(Json.Serialize(book.Tags[i] ?? ""));
                }
                sb.Append("],\n  \"ids\": {");
                var first = true;
                foreach (var pair in book.Ids)
                {
                    if (!ValidId(pair.Key) || pair.Value < 0 || pair.Value >= TagCount) continue;
                    sb.Append(first ? "\n    " : ",\n    ");
                    first = false;
                    sb.Append(Json.Serialize(pair.Key)).Append(": ").Append(pair.Value);
                }
                sb.Append(first ? "}\n}\n" : "\n  }\n}\n");
                Files.SaveText(PathOf(home), sb.ToString());
                return null;
            }
            catch (Exception e)
            {
                return e.Message;
            }
        }

        /// <summary>Open follows.json in its usual editor, creating an empty file first when
        /// there is none yet. Returns null, or the reason it could not.</summary>
        internal static string Open(string home)
        {
            try
            {
                var path = PathOf(home);
                if (!File.Exists(path))
                {
                    var error = Save(home, new FollowBook());
                    if (error != null) return error;
                }
                Process.Start(new ProcessStartInfo { FileName = path, UseShellExecute = true });
                return null;
            }
            catch (Exception e)
            {
                return e.Message;
            }
        }
    }
}
