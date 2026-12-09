using System;
using System.IO;

namespace Hd2Qd.LobbyBrowser
{
    /// <summary>Where the plugin keeps its files, and how it writes them: beside the manager's
    /// settings when it has a home (a plugin's own files live there), in LocalApplicationData
    /// otherwise; and whole, through a temporary, so a reader never sees half a file.</summary>
    internal static class Files
    {
        internal static string Folder(string home) => string.IsNullOrEmpty(home)
            ? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "HD2QD.LobbyBrowser")
            : Path.Combine(home, "lobbybrowser");

        internal static string PathOf(string home, string name) => Path.Combine(Folder(home), name);

        internal static void SaveText(string path, string text)
        {
            Directory.CreateDirectory(Path.GetDirectoryName(path));
            var temporary = path + ".tmp";
            try
            {
                File.WriteAllText(temporary, text);
                if (File.Exists(path)) File.Replace(temporary, path, null);
                else File.Move(temporary, path);
            }
            catch
            {
                // a failed write leaves no temporary behind for the next one to trip over
                try { File.Delete(temporary); } catch { }
                throw;
            }
        }
    }
}
