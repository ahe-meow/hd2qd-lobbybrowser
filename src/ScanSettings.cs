using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Web.Script.Serialization;

namespace Hd2Qd.LobbyBrowser
{
    /// <summary>How many planets a refresh scans in total when no planet was picked by hand.
    /// The slider counts five to fifteen per selected front, so the saved absolute total is
    /// clamped to that range whenever the front selection changes. Absence or a broken file
    /// means five per front.</summary>
    internal static class ScanSettings
    {
        const int MinPerFront = 5;
        const int MaxPerFront = 15;
        const int DefaultPerFront = 5;
        static readonly JavaScriptSerializer Json = new JavaScriptSerializer { MaxJsonLength = int.MaxValue };

        internal static string PathOf(string home)
        {
            var folder = string.IsNullOrEmpty(home)
                ? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "HD2QD.LobbyBrowser")
                : Path.Combine(home, "lobbybrowser");
            return Path.Combine(folder, "scan.json");
        }

        internal static int Load(string home, int fronts)
        {
            try
            {
                var path = PathOf(home);
                if (!File.Exists(path)) return DefaultPerFront * Lines(fronts);
                var data = Json.Deserialize<Dictionary<string, object>>(File.ReadAllText(path));
                if (data != null)
                {
                    if (data.TryGetValue("scanTotal", out var total) && total != null)
                        return Clamp(Convert.ToInt32(total, CultureInfo.InvariantCulture), fronts);
                    // a setting written by the old per-front slider: three lines were selected
                    if (data.TryGetValue("scanPerFront", out var perFront) && perFront != null)
                        return Clamp(Convert.ToInt32(perFront, CultureInfo.InvariantCulture) * 3, fronts);
                }
            }
            catch { }
            return DefaultPerFront * Lines(fronts);
        }

        internal static void Save(string home, int total, int fronts)
        {
            try
            {
                var path = PathOf(home);
                Directory.CreateDirectory(Path.GetDirectoryName(path));
                File.WriteAllText(path, Json.Serialize(new Dictionary<string, object>
                {
                    ["scanTotal"] = Clamp(total, fronts),
                }));
            }
            catch { }
        }

        internal static int EstimateSeconds(int total) =>
            (int)Math.Round(5 + 1.2 * total);

        static int Lines(int fronts) => fronts > 0 ? fronts : 3;

        static int Clamp(int value, int fronts)
        {
            var lines = Lines(fronts);
            var min = MinPerFront * lines;
            var max = MaxPerFront * lines;
            return value < min ? min : value > max ? max : value;
        }
    }
}
