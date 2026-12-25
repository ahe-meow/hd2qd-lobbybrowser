using System;
using System.Collections;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using System.Web.Script.Serialization;
using System.Windows.Media;

namespace Hd2Qd.LobbyBrowser
{
    internal sealed class Tag
    {
        internal string Id = "";
        internal string Name = "";
        internal string Color = "yellow";
    }

    /// <summary>The shared tag library and every host's ordered tags. Kept in tags.json with the
    /// same schema as an export file: {"version":1,"tags":[{id,name,color}],"hosts":{key:[tagId]}}.</summary>
    internal sealed class TagLibrary
    {
        internal readonly List<Tag> Tags = new List<Tag>();
        internal readonly Dictionary<string, List<string>> Hosts = new Dictionary<string, List<string>>(StringComparer.OrdinalIgnoreCase);
        internal int SkippedCount;
        internal int TruncatedCount;
    }

    internal static class Tags
    {
        internal const int LibraryMax = 30;
        internal const int HostMax = 10;
        internal const int NameMax = 20;
        internal static readonly string[] Palette = { "yellow", "blue", "green", "purple", "orange", "teal", "red", "pink", "sky", "lime" };
        static readonly string[] Hex = { "#FFD23F", "#5AAAFF", "#4CC38A", "#A78BFA", "#F2A65A", "#4FD1C5", "#E5484D", "#F472B6", "#7DD3FC", "#A3E635" };
        static readonly Regex HostIdPattern = new Regex(@"^(\d{5,}|e:[0-9A-Fa-f]{6,})$", RegexOptions.Compiled);
        static readonly Regex TagIdPattern = new Regex(@"^[0-9a-f]{8}$", RegexOptions.Compiled);
        static readonly JavaScriptSerializer Json = new JavaScriptSerializer { MaxJsonLength = int.MaxValue };
        static readonly Dictionary<string, Brush> Brushes = new Dictionary<string, Brush>();

        internal static string PathOf(string home) => Files.PathOf(home, "tags.json");
        internal static string LegacyPathOf(string home) => Files.PathOf(home, "follows.json");

        internal static bool ValidHostId(string id) => !string.IsNullOrEmpty(id) && HostIdPattern.IsMatch(id);

        internal static bool ValidColor(string color) => color != null && Palette.Contains(color);

        internal static bool ValidName(string name, out string trimmed)
        {
            trimmed = name != null ? name.Trim() : "";
            return trimmed.Length > 0 && trimmed.Length <= NameMax;
        }

        internal static Brush Brush(string color)
        {
            var index = Array.IndexOf(Palette, color ?? "");
            if (index < 0) index = 0;
            lock (Brushes)
            {
                if (!Brushes.TryGetValue(Palette[index], out var brush))
                {
                    var c = (Color)ColorConverter.ConvertFromString(Hex[index]);
                    brush = new SolidColorBrush(c);
                    brush.Freeze();
                    Brushes[Palette[index]] = brush;
                }
                return brush;
            }
        }

        internal static Tag Find(TagLibrary lib, string id)
        {
            if (lib == null || string.IsNullOrEmpty(id)) return null;
            foreach (var tag in lib.Tags) if (tag.Id == id) return tag;
            return null;
        }

        internal static Tag ByName(TagLibrary lib, string name)
        {
            if (lib == null || name == null) return null;
            var trimmed = name.Trim();
            foreach (var tag in lib.Tags)
                if (string.Equals(tag.Name, trimmed, StringComparison.OrdinalIgnoreCase)) return tag;
            return null;
        }

        internal static string NewId(TagLibrary lib)
        {
            for (var attempt = 0; attempt < 100; attempt++)
            {
                var id = Guid.NewGuid().ToString("N").Substring(0, 8);
                if (Find(lib, id) == null) return id;
            }
            return Guid.NewGuid().ToString("N").Substring(0, 8);
        }

        /// <summary>First palette colour not used in the library; once all six are used, cycles by count.</summary>
        internal static string DefaultColor(TagLibrary lib)
        {
            foreach (var color in Palette)
            {
                var used = false;
                foreach (var tag in lib.Tags) if (tag.Color == color) { used = true; break; }
                if (!used) return color;
            }
            return Palette[lib.Tags.Count % Palette.Length];
        }

        internal static Tag NewTag(TagLibrary lib, string name, string color, out string error)
        {
            error = null;
            if (!ValidName(name, out var trimmed)) { error = "bad name"; return null; }
            if (ByName(lib, trimmed) != null) { error = "duplicate name"; return null; }
            if (lib.Tags.Count >= LibraryMax) { error = "library full"; return null; }
            var tag = new Tag
            {
                Id = NewId(lib), Name = trimmed,
                Color = ValidColor(color) ? color : DefaultColor(lib),
            };
            lib.Tags.Add(tag);
            return tag;
        }

        internal static bool Rename(TagLibrary lib, string id, string name, string color, out string error)
        {
            error = null;
            var tag = Find(lib, id);
            if (tag == null) { error = "missing tag"; return false; }
            if (!ValidName(name, out var trimmed)) { error = "bad name"; return false; }
            var same = ByName(lib, trimmed);
            if (same != null && same.Id != id) { error = "duplicate name"; return false; }
            if (!ValidColor(color)) { error = "bad color"; return false; }
            tag.Name = trimmed;
            tag.Color = color;
            return true;
        }

        internal static List<string> HostTags(TagLibrary lib, string hostId)
        {
            if (lib == null || string.IsNullOrEmpty(hostId)) return new List<string>();
            return lib.Hosts.TryGetValue(hostId, out var list) ? list : new List<string>();
        }

        internal static bool Attach(TagLibrary lib, string hostId, string tagId, out string error)
        {
            error = null;
            if (!ValidHostId(hostId)) { error = "bad host id"; return false; }
            if (Find(lib, tagId) == null) { error = "missing tag"; return false; }
            if (!lib.Hosts.TryGetValue(hostId, out var list))
            {
                list = new List<string>();
                lib.Hosts[hostId] = list;
            }
            if (list.Contains(tagId)) { error = "already attached"; return false; }
            if (list.Count >= HostMax) { error = "host full"; return false; }
            list.Add(tagId);
            return true;
        }

        internal static bool Detach(TagLibrary lib, string hostId, string tagId)
        {
            if (lib == null || string.IsNullOrEmpty(hostId) || !lib.Hosts.TryGetValue(hostId, out var list)) return false;
            var removed = list.Remove(tagId);
            if (list.Count == 0) lib.Hosts.Remove(hostId);
            return removed;
        }

        internal static bool Move(TagLibrary lib, string hostId, int from, int to)
        {
            if (lib == null || !lib.Hosts.TryGetValue(hostId, out var list)) return false;
            if (from < 0 || from >= list.Count || to < 0 || to >= list.Count || from == to) return false;
            var id = list[from];
            list.RemoveAt(from);
            list.Insert(to, id);
            return true;
        }

        /// <summary>Deletes a tag from the library and detaches it from every host; returns how many hosts had it.</summary>
        internal static int DeleteTag(TagLibrary lib, string tagId)
        {
            if (lib == null) return 0;
            var tag = Find(lib, tagId);
            if (tag == null) return 0;
            lib.Tags.Remove(tag);
            var affected = 0;
            foreach (var key in lib.Hosts.Keys.ToList())
            {
                var list = lib.Hosts[key];
                if (!list.Remove(tagId)) continue;
                affected++;
                if (list.Count == 0) lib.Hosts.Remove(key);
            }
            return affected;
        }

        internal static string Key(Room room)
        {
            if (room == null) return "";
            if (!string.IsNullOrEmpty(room.HostId)) return room.HostId;
            if (!string.IsNullOrEmpty(room.HostEntity) && room.Platform == "steam") return "e:" + room.HostEntity;
            return "";
        }

        /// <summary>Tri-state tag filter over a host's ordered tags: any excluded tag hides the host;
        /// with no included tag every remaining host matches; otherwise one included tag must be on it.</summary>
        internal static bool Matches(TagLibrary lib, Room room, HashSet<string> include, HashSet<string> exclude)
        {
            if (include.Count == 0 && exclude.Count == 0) return true;
            var key = Key(room);
            var list = HostTags(lib, key);
            if (exclude.Count > 0 && list.Any(exclude.Contains)) return false;
            if (include.Count == 0) return true;
            return list.Any(include.Contains);
        }

        internal static TagLibrary Clone(TagLibrary lib)
        {
            var copy = new TagLibrary();
            foreach (var tag in lib.Tags) copy.Tags.Add(new Tag { Id = tag.Id, Name = tag.Name, Color = tag.Color });
            foreach (var pair in lib.Hosts) copy.Hosts[pair.Key] = new List<string>(pair.Value);
            return copy;
        }

        static string Serialize(TagLibrary lib)
        {
            var sb = new StringBuilder();
            sb.Append("{\n  \"version\": 1,\n  \"tags\": [");
            var first = true;
            foreach (var tag in lib.Tags)
            {
                sb.Append(first ? "\n    " : ",\n    ");
                first = false;
                sb.Append("{\"id\": ").Append(Json.Serialize(tag.Id))
                    .Append(", \"name\": ").Append(Json.Serialize(tag.Name))
                    .Append(", \"color\": ").Append(Json.Serialize(tag.Color)).Append("}");
            }
            sb.Append(first ? "],\n" : "\n  ],\n");
            sb.Append("  \"hosts\": {");
            first = true;
            foreach (var pair in lib.Hosts)
            {
                if (pair.Value.Count == 0) continue;
                sb.Append(first ? "\n    " : ",\n    ");
                first = false;
                sb.Append(Json.Serialize(pair.Key)).Append(": [");
                for (var i = 0; i < pair.Value.Count; i++)
                {
                    if (i > 0) sb.Append(", ");
                    sb.Append(Json.Serialize(pair.Value[i]));
                }
                sb.Append("]");
            }
            sb.Append(first ? "}\n}\n" : "\n  }\n}\n");
            return sb.ToString();
        }

        internal static string ExportJson(TagLibrary lib) => Serialize(lib);

        internal static string Save(string home, TagLibrary lib)
        {
            try
            {
                Files.SaveText(PathOf(home), Serialize(lib));
                return null;
            }
            catch (Exception e)
            {
                return e.Message;
            }
        }

        internal static TagLibrary Load(string home)
        {
            var lib = new TagLibrary();
            try
            {
                var path = PathOf(home);
                if (!File.Exists(path)) return lib;
                var parsed = Json.Deserialize<Dictionary<string, object>>(File.ReadAllText(path));
                if (parsed == null) return lib;
                FillLenient(lib, parsed);
            }
            catch
            {
                // a broken file is an empty library, not a broken window
            }
            return lib;
        }

        static void FillLenient(TagLibrary lib, Dictionary<string, object> parsed)
        {
            var idMap = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            if (parsed.TryGetValue("tags", out var tags) && tags is IList list)
            {
                foreach (var entry in list)
                {
                    if (lib.Tags.Count >= LibraryMax) break;
                    if (!(entry is Dictionary<string, object> d)) continue;
                    var id = d.TryGetValue("id", out var idValue) ? Convert.ToString(idValue) : "";
                    var name = d.TryGetValue("name", out var nameValue) ? Convert.ToString(nameValue) : "";
                    var color = d.TryGetValue("color", out var colorValue) ? Convert.ToString(colorValue) : "";
                    if (string.IsNullOrEmpty(id) || idMap.Contains(id)) continue;
                    if (!ValidName(name, out var trimmed)) continue;
                    if (ByName(lib, trimmed) != null) continue;
                    var tag = new Tag { Id = id, Name = trimmed, Color = ValidColor(color) ? color : DefaultColor(lib) };
                    lib.Tags.Add(tag);
                    idMap.Add(id);
                }
            }
            if (parsed.TryGetValue("hosts", out var hosts) && hosts is Dictionary<string, object> map)
            {
                foreach (var pair in map)
                {
                    if (!ValidHostId(pair.Key)) continue;
                    if (!(pair.Value is IList ids)) continue;
                    var hostList = new List<string>();
                    foreach (var entry in ids)
                    {
                        var id = Convert.ToString(entry);
                        if (string.IsNullOrEmpty(id) || !idMap.Contains(id) || hostList.Contains(id)) continue;
                        if (hostList.Count >= HostMax) break;
                        hostList.Add(id);
                    }
                    if (hostList.Count > 0) lib.Hosts[pair.Key] = hostList;
                }
            }
        }

        /// <summary>Strict reader for an export file. Structure errors refuse the whole file;
        /// unknown colours fall back to an unused palette colour; bad host ids and unknown tag
        /// references are skipped; host lists over 10 are cut to 10 and counted.</summary>
        internal static bool ReadExport(string json, out TagLibrary lib, out int skipped, out int truncated, out string error)
        {
            lib = null;
            skipped = 0;
            truncated = 0;
            error = null;
            Dictionary<string, object> parsed;
            try
            {
                parsed = Json.Deserialize<Dictionary<string, object>>(json);
            }
            catch (Exception e)
            {
                error = e.Message;
                return false;
            }
            if (parsed == null) { error = "not a JSON object"; return false; }
            if (!parsed.TryGetValue("version", out var version) || version == null || Convert.ToInt32(version) != 1)
            { error = "unsupported version"; return false; }
            if (!parsed.TryGetValue("tags", out var tagsValue) || !(tagsValue is IList tags) || tags == null)
            { error = "tags missing"; return false; }
            if (!parsed.TryGetValue("hosts", out var hostsValue) || !(hostsValue is Dictionary<string, object> hosts))
            { error = "hosts missing"; return false; }
            if (tags.Count > LibraryMax) { error = "too many tags"; return false; }

            lib = new TagLibrary();
            var byFileId = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            foreach (var entry in tags)
            {
                if (!(entry is Dictionary<string, object> d)) { error = "bad tag entry"; return false; }
                var id = d.TryGetValue("id", out var idValue) ? Convert.ToString(idValue) : null;
                var name = d.TryGetValue("name", out var nameValue) ? Convert.ToString(nameValue) : null;
                var color = d.TryGetValue("color", out var colorValue) ? Convert.ToString(colorValue) : "";
                if (string.IsNullOrEmpty(id)) { error = "tag id missing"; return false; }
                if (byFileId.ContainsKey(id)) { error = "duplicate tag id"; return false; }
                if (!ValidName(name, out var trimmed)) { error = "bad tag name"; return false; }
                if (ByName(lib, trimmed) != null) { error = "duplicate tag name"; return false; }
                var tag = new Tag { Id = id, Name = trimmed, Color = ValidColor(color) ? color : DefaultColor(lib) };
                lib.Tags.Add(tag);
                byFileId[id] = tag.Id;
            }
            foreach (var pair in hosts)
            {
                if (!ValidHostId(pair.Key)) { skipped++; continue; }
                if (!(pair.Value is IList ids)) { skipped++; continue; }
                var hostList = new List<string>();
                foreach (var entry in ids)
                {
                    var id = Convert.ToString(entry);
                    if (string.IsNullOrEmpty(id) || !byFileId.ContainsKey(id)) { skipped++; continue; }
                    var mapped = byFileId[id];
                    if (hostList.Contains(mapped)) continue;
                    if (hostList.Count >= HostMax) { continue; }
                    hostList.Add(mapped);
                }
                if (ids.Count > 0 && hostList.Count < CountDistinct(ids))
                {
                    // counted once per host below
                }
                var distinctRefs = ids.Cast<object>().Select(Convert.ToString)
                    .Where(id => !string.IsNullOrEmpty(id) && byFileId.ContainsKey(id)).Distinct().Count();
                if (distinctRefs > HostMax) truncated++;
                if (hostList.Count > 0) lib.Hosts[pair.Key] = hostList;
            }
            lib.SkippedCount = skipped;
            lib.TruncatedCount = truncated;
            return true;
        }

        static int CountDistinct(IList ids) => ids.Cast<object>().Select(Convert.ToString).Distinct().Count();

        /// <summary>Merge a validated file into the local library: tags match by name (the local
        /// tag, id and colour win), new names create tags with the file colour, host tag lists
        /// union with local order first and new tags appended. Refuses when the result would
        /// exceed 30 tags (error carries the count).</summary>
        internal static bool Merge(TagLibrary local, TagLibrary file, out TagLibrary merged,
            out int newTags, out int updatedHosts, out int truncated, out int skipped, out string error)
        {
            merged = null;
            newTags = 0;
            updatedHosts = 0;
            truncated = file.TruncatedCount;
            skipped = file.SkippedCount;
            error = null;
            var result = Clone(local);
            var map = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            var overflow = 0;
            foreach (var tag in file.Tags)
            {
                var existing = ByName(result, tag.Name);
                if (existing != null) { map[tag.Id] = existing.Id; continue; }
                if (result.Tags.Count >= LibraryMax) { overflow++; continue; }
                var id = TagIdPattern.IsMatch(tag.Id ?? "") && Find(result, tag.Id) == null ? tag.Id : NewId(result);
                var added = new Tag
                {
                    Id = id, Name = tag.Name,
                    Color = ValidColor(tag.Color) ? tag.Color : DefaultColor(result),
                };
                result.Tags.Add(added);
                map[tag.Id] = added.Id;
                newTags++;
            }
            if (overflow > 0)
            {
                error = (result.Tags.Count + overflow).ToString(CultureInfo.InvariantCulture);
                return false;
            }
            foreach (var pair in file.Hosts)
            {
                var incoming = new List<string>();
                foreach (var id in pair.Value)
                {
                    if (!map.TryGetValue(id, out var mapped)) { skipped++; continue; }
                    if (!incoming.Contains(mapped)) incoming.Add(mapped);
                }
                if (incoming.Count == 0) continue;
                if (!result.Hosts.TryGetValue(pair.Key, out var hostList))
                {
                    hostList = new List<string>();
                    result.Hosts[pair.Key] = hostList;
                }
                var changed = false;
                foreach (var id in incoming)
                {
                    if (hostList.Contains(id)) continue;
                    if (hostList.Count >= HostMax) { truncated++; break; }
                    hostList.Add(id);
                    changed = true;
                }
                if (changed) updatedHosts++;
            }
            merged = result;
            return true;
        }

        internal static bool LegacyStats(string home, out int hostCount, out int slotCount)
        {
            hostCount = 0;
            slotCount = 0;
            try
            {
                var path = LegacyPathOf(home);
                if (!File.Exists(path)) return false;
                var parsed = Json.Deserialize<Dictionary<string, object>>(File.ReadAllText(path));
                if (parsed == null) return false;
                if (parsed.TryGetValue("tags", out var tags) && tags is IList list)
                    foreach (var entry in list)
                    {
                        var name = entry != null ? Convert.ToString(entry).Trim() : "";
                        if (name != "") slotCount++;
                    }
                if (parsed.TryGetValue("ids", out var ids))
                {
                    if (ids is Dictionary<string, object> map)
                        foreach (var pair in map) if (ValidHostId(pair.Key)) hostCount++;
                    else if (ids is IList legacy)
                        foreach (var entry in legacy) if (ValidHostId(Convert.ToString(entry))) hostCount++;
                }
                return hostCount > 0 || slotCount > 0;
            }
            catch
            {
                return false;
            }
        }

        internal static bool HasLegacy(string home) => LegacyStats(home, out _, out _);

        /// <summary>Reads follows.json into a fresh library: each named slot becomes a tag
        /// (colours by slot order, duplicate names merged), each host gets its slot's tag, and
        /// the legacy array format puts every host in a 默认 tag. Does not write or delete anything.</summary>
        internal static TagLibrary MigrateLegacy(string home, out Dictionary<int, string> slotTagIds,
            out string[] slotNames, out int tagCount, out int hostCount, out string error)
        {
            slotTagIds = new Dictionary<int, string>();
            slotNames = new string[9];
            tagCount = 0;
            hostCount = 0;
            error = null;
            var lib = new TagLibrary();
            try
            {
                var path = LegacyPathOf(home);
                if (!File.Exists(path)) { error = "follows.json not found"; return lib; }
                var parsed = Json.Deserialize<Dictionary<string, object>>(File.ReadAllText(path));
                if (parsed == null) { error = "follows.json is not an object"; return lib; }
                for (var i = 0; i < slotNames.Length; i++) slotNames[i] = "";
                if (parsed.TryGetValue("tags", out var tags) && tags is IList list)
                {
                    var i = 0;
                    foreach (var entry in list)
                    {
                        if (i >= 9) break;
                        var name = entry != null ? Convert.ToString(entry).Trim() : "";
                        if (name.Length > NameMax) name = name.Substring(0, NameMax);
                        slotNames[i] = name;
                        if (name != "")
                        {
                            var tag = ByName(lib, name);
                            if (tag == null) tag = NewTag(lib, name, DefaultColor(lib), out _);
                            if (tag != null) slotTagIds[i] = tag.Id;
                        }
                        i++;
                    }
                }
                if (parsed.TryGetValue("ids", out var ids))
                {
                    if (ids is Dictionary<string, object> map)
                    {
                        foreach (var pair in map)
                        {
                            if (!ValidHostId(pair.Key)) continue;
                            int slot;
                            try { slot = Convert.ToInt32(pair.Value); }
                            catch { continue; }
                            if (!slotTagIds.TryGetValue(slot, out var tagId)) continue;
                            lib.Hosts[pair.Key] = new List<string> { tagId };
                        }
                    }
                    else if (ids is IList legacy)
                    {
                        var tag = ByName(lib, "默认") ?? NewTag(lib, "默认", DefaultColor(lib), out _);
                        if (tag != null)
                            foreach (var entry in legacy)
                            {
                                var key = Convert.ToString(entry);
                                if (ValidHostId(key)) lib.Hosts[key] = new List<string> { tag.Id };
                            }
                    }
                }
            }
            catch (Exception e)
            {
                error = e.Message;
            }
            tagCount = lib.Tags.Count;
            hostCount = lib.Hosts.Count;
            return lib;
        }

        internal static string DeleteLegacy(string home)
        {
            try
            {
                var path = LegacyPathOf(home);
                if (File.Exists(path)) File.Delete(path);
                return null;
            }
            catch (Exception e)
            {
                return e.Message;
            }
        }
    }
}
