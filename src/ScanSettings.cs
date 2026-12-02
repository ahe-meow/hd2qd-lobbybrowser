using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Web.Script.Serialization;

namespace Hd2Qd.LobbyBrowser
{
    /// <summary>How many planets per front a refresh scans when no planet was picked by hand.
    /// Kept beside the presets; absence or a broken file means five, the shipped default.</summary>
    internal static class ScanSettings
    {
        const int Default = 5;
        const int Min = 3;
        const int Max = 10;
        static readonly JavaScriptSerializer Json = new JavaScriptSerializer { MaxJsonLength = int.MaxValue };

        internal static string PathOf(string home)
        {
            var folder = string.IsNullOrEmpty(home)
                ? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "HD2QD.LobbyBrowser")
                : Path.Combine(home, "lobbybrowser");
            return Path.Combine(folder, "scan.json");
        }

        internal static int Load(string home)
        {
            try
            {
                var path = PathOf(home);
                if (!File.Exists(path)) return Default;
                var data = Json.Deserialize<Dictionary<string, object>>(File.ReadAllText(path));
                if (data != null && data.TryGetValue("scanPerFront", out var value) && value != null)
                    return Clamp(Convert.ToInt32(value, CultureInfo.InvariantCulture));
            }
            catch { }
            return Default;
        }

        internal static void Save(string home, int perFront)
        {
            try
            {
                var path = PathOf(home);
                Directory.CreateDirectory(Path.GetDirectoryName(path));
                File.WriteAllText(path, Json.Serialize(new Dictionary<string, object>
                {
                    ["scanPerFront"] = Clamp(perFront),
                }));
            }
            catch { }
        }

        internal static int EstimateSeconds(int perFront) =>
            (int)Math.Round(5 + 1.2 * (Clamp(perFront) * 3));

        static int Clamp(int value) => value < Min ? Min : value > Max ? Max : value;
    }
}
