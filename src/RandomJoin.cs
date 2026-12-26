using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;

namespace Hd2Qd.LobbyBrowser
{
    /// <summary>Upstream V33/V36 random join: a room from the rows the filters leave, preferring
    /// one created in the last minute or so (the same scan batch), then the lower ping, then the
    /// fewer players — an older room is more likely to have finished its battle. The nearest
    /// stop, min = -1, picks only rooms still in loadout (no age to compare).</summary>
    internal static class RandomJoin
    {
        /// <summary>The age range is minutes, 0–60; -1 is the loadout slot; a reversed pair is
        /// the same pair.</summary>
        internal static void Normalize(ref int min, ref int max)
        {
            min = Math.Max(-1, Math.Min(60, min));
            max = Math.Max(0, Math.Min(60, max));
            if (min > max) { var swap = min; min = max; max = swap; }
        }

        /// <summary>Rooms whose age (seconds; -1 is unknown) falls in the range, this player's
        /// own lobby left out; min = -1 is the loadout slot (rooms with Loadout set).</summary>
        internal static List<Room> Pool(IEnumerable<Room> rooms, int minMinutes, int maxMinutes, string selfLobby)
        {
            Normalize(ref minMinutes, ref maxMinutes);
            var self = selfLobby ?? "";
            if (minMinutes < 0)
                return rooms.Where(r => r.Loadout && r.Lobby.ToString(CultureInfo.InvariantCulture) != self).ToList();
            var lo = minMinutes * 60L;
            var hi = maxMinutes * 60L;
            return rooms.Where(r => !r.Loadout && r.Age >= lo && r.Age <= hi
                && r.Lobby.ToString(CultureInfo.InvariantCulture) != self).ToList();
        }

        /// <summary>A fresh room wins over a low ping: only the batch of the youngest room (30
        /// seconds is the same scan) is considered, and inside it ping, then members. A ping
        /// Steam did not answer for counts as 250 ms. In the loadout slot there is no age to
        /// compare, so the whole pool is one batch: ping, then members.</summary>
        internal static Room Pick(IEnumerable<Room> rooms, int minMinutes, int maxMinutes, string selfLobby)
        {
            Normalize(ref minMinutes, ref maxMinutes);
            var pool = Pool(rooms, minMinutes, maxMinutes, selfLobby);
            if (pool.Count == 0) return null;
            if (minMinutes < 0)
            {
                pool.Sort(ByPing);
                return pool[0];
            }
            var minAge = pool.Min(r => r.Age);
            var near = pool.Where(r => r.Age <= minAge + 30).ToList();
            near.Sort(ByPing);
            return near[0];
        }

        static int ByPing(Room a, Room b)
        {
            var ping = (a.Ping ?? 250).CompareTo(b.Ping ?? 250);
            return ping != 0 ? ping : a.Members.CompareTo(b.Members);
        }
    }
}
