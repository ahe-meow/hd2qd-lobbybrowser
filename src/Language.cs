using System;
using System.Collections.Generic;
using System.Web.Script.Serialization;

namespace Hd2Qd.LobbyBrowser
{
    /// <summary>The window's language: the one HD2QD is showing. HD2QD keeps its language in
    /// gui.json in the folder it hands us as host["home"], and hands a snapshot over at every
    /// open. Reading the file says what the manager shows now, so a window opened after the
    /// manager's language changed follows it; the snapshot is the fallback when the file says
    /// nothing.</summary>
    internal static class Language
    {
        internal const string Zh = "zh-CN";
        internal const string En = "en";

        /// <summary>The two tags this plugin has, from any tag the manager may use: zh, zh-CN,
        /// zh-TW and zh-Hans are all Chinese here; anything else is English.</summary>
        internal static string Tag(string tag) =>
            string.IsNullOrEmpty(tag) ? En
            : tag.StartsWith("zh", StringComparison.OrdinalIgnoreCase) ? Zh : En;

        /// <summary>What HD2QD shows now, from its own gui.json; the snapshot the manager handed
        /// over when the file says nothing.</summary>
        internal static string Manager(string home, string handed)
        {
            try
            {
                if (!string.IsNullOrEmpty(home))
                {
                    var path = System.IO.Path.Combine(home, "gui.json");
                    if (System.IO.File.Exists(path))
                    {
                        var settings = new JavaScriptSerializer().Deserialize<Dictionary<string, object>>(System.IO.File.ReadAllText(path));
                        if (settings != null && settings.TryGetValue("lang", out var value) && value is string tag && tag != "")
                            return Tag(tag);
                    }
                }
            }
            catch
            {
                // an unreadable settings file leaves the snapshot the manager gave
            }
            return Tag(handed);
        }
    }
}
