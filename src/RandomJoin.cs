using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;

namespace Hd2Qd.LobbyBrowser
{
    /// <summary>Upstream V33's random join: a room from the rows the filters leave, preferring
    /// one created in the last minute or so (the same scan batch), then the lower ping, then the
    /// fewer players — an older room is more likely to have finished its battle.</summary>
    internal static class RandomJoin
    {
        /// <summary>The age range is minutes, 0–60; a reversed pair is the same pair.</summary>
        internal static void Normalize(ref int min, ref int max)
        {
            min = Math.Max(0, Math.Min(60, min));
            max = Math.Max(0, Math.Min(60, max));
            if (min > max) { var swap = min; min = max; max = swap; }
        }

        /// <summary>Rooms whose age (seconds; -1 is unknown) falls in the range, this player's
        /// own lobby left out.</summary>
        internal static List<Room> Pool(IEnumerable<Room> rooms, int minMinutes, int maxMinutes, string selfLobby)
        {
            Normalize(ref minMinutes, ref maxMinutes);
            var lo = minMinutes * 60L;
            var hi = maxMinutes * 60L;
            return rooms.Where(r => r.Age >= lo && r.Age <= hi
                && r.Lobby.ToString(CultureInfo.InvariantCulture) != selfLobby).ToList();
        }

        /// <summary>A fresh room wins over a low ping: only the batch of the youngest room (30
        /// seconds is the same scan) is considered, and inside it ping, then members. A ping
        /// Steam did not answer for counts as 250 ms.</summary>
        internal static Room Pick(IEnumerable<Room> rooms, int minMinutes, int maxMinutes, string selfLobby)
        {
            var pool = Pool(rooms, minMinutes, maxMinutes, selfLobby);
            if (pool.Count == 0) return null;
            var minAge = pool.Min(r => r.Age);
            var near = pool.Where(r => r.Age <= minAge + 30).ToList();
            near.Sort((a, b) =>
            {
                var ping = (a.Ping ?? 250).CompareTo(b.Ping ?? 250);
                return ping != 0 ? ping : a.Members.CompareTo(b.Members);
            });
            return near[0];
        }
    }
}
