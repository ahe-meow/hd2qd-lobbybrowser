using System;
using System.Runtime.InteropServices;
using System.Text;

namespace Hd2Qd.P2PProbe
{
    /// <summary>Local experiment only. Asks Steam for one live lobby, opens a real
    /// ConnectP2P to its owner, samples m_nPing, then closes it. This deliberately sends
    /// a connection attempt to a real host, so keep runs short and few.</summary>
    internal static class Program
    {
        const uint AppId = 553850;
        const int LobbyMatchListCallback = 510;

        [UnmanagedFunctionPointer(CallingConvention.Cdecl)] delegate int InitFlatFn(IntPtr err);
        [UnmanagedFunctionPointer(CallingConvention.Cdecl)] delegate void VoidFn();
        [UnmanagedFunctionPointer(CallingConvention.Cdecl)] delegate IntPtr InterfaceFn();
        [UnmanagedFunctionPointer(CallingConvention.Cdecl)] delegate void AddDistanceFn(IntPtr self, int distance);
        [UnmanagedFunctionPointer(CallingConvention.Cdecl)] delegate void AddCountFn(IntPtr self, int count);
        [UnmanagedFunctionPointer(CallingConvention.Cdecl)] delegate ulong RequestLobbyFn(IntPtr self);
        [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
        [return: MarshalAs(UnmanagedType.I1)] delegate bool CompletedFn(IntPtr self, ulong call, out byte failed);
        [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
        [return: MarshalAs(UnmanagedType.I1)] delegate bool ResultFn(IntPtr self, ulong call, IntPtr buffer, int size, int callback, out byte failed);
        [UnmanagedFunctionPointer(CallingConvention.Cdecl)] delegate ulong LobbyAtFn(IntPtr self, int index);
        [UnmanagedFunctionPointer(CallingConvention.Cdecl)] delegate int CountFn(IntPtr self, ulong lobby);
        [UnmanagedFunctionPointer(CallingConvention.Cdecl)] delegate ulong OwnerFn(IntPtr self, ulong lobby);
        [UnmanagedFunctionPointer(CallingConvention.Cdecl)] delegate ulong MemberAtFn(IntPtr self, ulong lobby, int index);
        [UnmanagedFunctionPointer(CallingConvention.Cdecl)] delegate IntPtr DataFn(IntPtr self, ulong lobby, IntPtr key);
        [UnmanagedFunctionPointer(CallingConvention.Cdecl)] delegate ulong SteamIdFn(IntPtr self);
        [UnmanagedFunctionPointer(CallingConvention.Cdecl)] delegate void IdentityFn(IntPtr identity);
        [UnmanagedFunctionPointer(CallingConvention.Cdecl)] delegate void IdentityIdFn(IntPtr identity, ulong steamId);
        [UnmanagedFunctionPointer(CallingConvention.Cdecl)] delegate void NetInitFn(IntPtr self);
        [UnmanagedFunctionPointer(CallingConvention.Cdecl)] delegate uint ConnectFn(IntPtr self, IntPtr identity, int port, int options, IntPtr config);
        [UnmanagedFunctionPointer(CallingConvention.Cdecl)] delegate int StatusFn(IntPtr self, uint connection, IntPtr status, out int lanes, IntPtr laneStatus);
        [UnmanagedFunctionPointer(CallingConvention.Cdecl)] delegate bool CloseFn(IntPtr self, uint connection, int reason, IntPtr debug, byte linger);

        [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
        static extern IntPtr LoadLibraryEx(string path, IntPtr file, uint flags);
        [DllImport("kernel32.dll", EntryPoint = "GetProcAddress", CharSet = CharSet.Ansi, SetLastError = true)]
        static extern IntPtr GetProcAddress(IntPtr module, string name);

        static IntPtr _lib;
        static T Fn<T>(string name) where T : Delegate
        {
            var p = GetProcAddress(_lib, name);
            if (p == IntPtr.Zero) throw new Exception("missing export: " + name);
            return (T)Marshal.GetDelegateForFunctionPointer(p, typeof(T));
        }

        static void Main(string[] args)
        {
            Console.OutputEncoding = Encoding.UTF8;
            var dll = Environment.GetEnvironmentVariable("HD2_STEAM_API")
                ?? @"C:\Program Files (x86)\Steam\steamapps\common\Helldivers 2\bin\steam_api64.dll";
            if (!System.IO.File.Exists(dll)) { Console.WriteLine("steam_api64.dll not found: " + dll); return; }
            Environment.SetEnvironmentVariable("SteamAppId", AppId.ToString());
            Environment.SetEnvironmentVariable("SteamGameId", AppId.ToString());
            _lib = LoadLibraryEx(dll, IntPtr.Zero, 0x8);
            if (_lib == IntPtr.Zero) _lib = LoadLibraryEx(dll, IntPtr.Zero, 0);
            if (_lib == IntPtr.Zero) { Console.WriteLine("LoadLibrary failed"); return; }

            try
            {
                var message = Marshal.AllocHGlobal(1024);
                for (var i = 0; i < 1024; i++) Marshal.WriteByte(message, i, 0);
                var rc = Fn<InitFlatFn>("SteamAPI_InitFlat")(message);
                if (rc != 0) { Console.WriteLine("SteamAPI_InitFlat rc=" + rc); return; }
                var run = Fn<VoidFn>("SteamAPI_RunCallbacks");
                var utils = Fn<InterfaceFn>("SteamAPI_SteamUtils_v010")();
                var match = Fn<InterfaceFn>("SteamAPI_SteamMatchmaking_v009")();
                var sockets = Fn<InterfaceFn>("SteamAPI_SteamNetworkingSockets_SteamAPI_v012")();

                var net = GetProcAddress(_lib, "SteamAPI_SteamNetworkingUtils_v003") != IntPtr.Zero
                    ? Fn<InterfaceFn>("SteamAPI_SteamNetworkingUtils_v003")()
                    : IntPtr.Zero;
                if (net == IntPtr.Zero && GetProcAddress(_lib, "SteamAPI_SteamNetworkingUtils_SteamAPI_v004") != IntPtr.Zero)
                    net = Fn<InterfaceFn>("SteamAPI_SteamNetworkingUtils_SteamAPI_v004")();
                if (net != IntPtr.Zero)
                {
                    var init = Fn<NetInitFn>("SteamAPI_ISteamNetworkingUtils_InitRelayNetworkAccess");
                    if (init != null) init(net);
                }
                Console.WriteLine("Steam session up. sockets=" + (sockets != IntPtr.Zero));

                ulong lobby = 0, owner = 0;
                if (args.Length > 0 && ulong.TryParse(args[0], out var given) && given != 0) lobby = given;
                else
                {
                    Fn<AddDistanceFn>("SteamAPI_ISteamMatchmaking_AddRequestLobbyListDistanceFilter")(match, 3);
                    Fn<AddCountFn>("SteamAPI_ISteamMatchmaking_AddRequestLobbyListResultCountFilter")(match, 20);
                    var call = Fn<RequestLobbyFn>("SteamAPI_ISteamMatchmaking_RequestLobbyList")(match);
                    var done = Fn<CompletedFn>("SteamAPI_ISteamUtils_IsAPICallCompleted");
                    var result = Fn<ResultFn>("SteamAPI_ISteamUtils_GetAPICallResult");
                    Console.WriteLine("lobby query call=" + call);
                    var countBuf = Marshal.AllocHGlobal(8);
                    var until = DateTime.UtcNow.AddSeconds(12);
                    var completed = false;
                    while (DateTime.UtcNow < until)
                    {
                        run();
                        byte failed = 0;
                        if (done(utils, call, out failed))
                        {
                            completed = true;
                            for (var i = 0; i < 4; i++) Marshal.WriteByte(countBuf, i, 0);
                            if (result(utils, call, countBuf, 4, LobbyMatchListCallback, out failed) && failed == 0)
                            {
                                var count = Marshal.ReadInt32(countBuf);
                                Console.WriteLine("lobbies found: " + count);
                                var at = Fn<LobbyAtFn>("SteamAPI_ISteamMatchmaking_GetLobbyByIndex");
                                var members = Fn<CountFn>("SteamAPI_ISteamMatchmaking_GetNumLobbyMembers");
                                var data = Fn<DataFn>("SteamAPI_ISteamMatchmaking_GetLobbyData");
                                Func<ulong, string, string> key = (lid, name) =>
                                {
                                    var p = Marshal.StringToHGlobalAnsi(name);
                                    var v = data(match, lid, p);
                                    var s = v == IntPtr.Zero ? "" : Marshal.PtrToStringAnsi(v);
                                    Marshal.FreeHGlobal(p);
                                    return s ?? "";
                                };
                                for (var i = 0; i < Math.Min(count, 20); i++)
                                {
                                    var id = at(match, i);
                                    var n = members(match, id);
                                    var k3 = key(id, "3");
                                    if (i < 3) Console.WriteLine("  lobby[" + i + "] " + id + " members=" + n + " k3=" + k3 + " k20=" + key(id, "20"));
                                    // key 3 is a SteamID64 only on native-Steam lobbies (key 20 == "1");
                                    // on crossplay lobbies it is a PlayFab entity id.
                                    if (n > 0 && ulong.TryParse(k3, out var sid)
                                        && sid >= 76561197960265728UL && sid < 76561200000000000UL)
                                    { lobby = id; owner = sid; Console.WriteLine("picked native lobby " + id + " host=" + sid); break; }
                                    // crossplay: key 3 is a PlayFab entity id, but the Steam member
                                    // (usually the host) still has a real SteamID in the lobby list
                                    if (n > 0 && owner == 0)
                                    {
                                        var m0 = Fn<MemberAtFn>("SteamAPI_ISteamMatchmaking_GetLobbyMemberByIndex")(match, id, 0);
                                        var own0 = Fn<OwnerFn>("SteamAPI_ISteamMatchmaking_GetLobbyOwner")(match, id);
                                        if (i < 3) Console.WriteLine("    member0=" + m0 + " owner=" + own0);
                                        if (m0 >= 76561197960265728UL && m0 < 76561200000000000UL)
                                        { lobby = id; owner = m0; Console.WriteLine("picked crossplay lobby " + id + " member0=" + m0); break; }
                                    }
                                }
                            }
                            break;
                        }
                        System.Threading.Thread.Sleep(100);
                    }
                    Marshal.FreeHGlobal(countBuf);
                    Console.WriteLine("query completed=" + completed);
                }
                if (lobby == 0 || owner == 0)
                {
                    // control: no SteamID is published by HD2 lobbies, so prove ConnectP2P
                    // itself works by targeting our own SteamID (no real host is contacted)
                    owner = Fn<SteamIdFn>("SteamAPI_ISteamUser_GetSteamID")(Fn<InterfaceFn>("SteamAPI_SteamUser_v023")());
                    Console.WriteLine("no host SteamID published; control probe against self=" + owner);
                }

                if (lobby != 0) owner = Fn<OwnerFn>("SteamAPI_ISteamMatchmaking_GetLobbyOwner")(match, lobby);
                if (owner != 0 && lobby != 0 && owner < 76561197960265728UL) owner = 0;
                if (owner == 0)
                {
                    var data = Fn<DataFn>("SteamAPI_ISteamMatchmaking_GetLobbyData");
                    var key = Marshal.StringToHGlobalAnsi("3");
                    var value = data(match, lobby, key);
                    if (value != IntPtr.Zero)
                    {
                        var text = Marshal.PtrToStringAnsi(value);
                        if (ulong.TryParse(text, out var parsed) && parsed > 76561197960265728UL) owner = parsed;
                    }
                    Marshal.FreeHGlobal(key);
                    Console.WriteLine("owner=0; using lobby key 3 as host candidate");
                }
                Console.WriteLine("lobby=" + lobby + " host=" + owner);
                if (owner == 0) { Console.WriteLine("no owner SteamID (crossplay lobby?)"); return; }

                var identity = Marshal.AllocHGlobal(256);
                for (var i = 0; i < 256; i++) Marshal.WriteByte(identity, i, 0);
                Fn<IdentityFn>("SteamAPI_SteamNetworkingIdentity_Clear")(identity);
                Fn<IdentityIdFn>("SteamAPI_SteamNetworkingIdentity_SetSteamID64")(identity, owner);

                var connect = Fn<ConnectFn>("SteamAPI_ISteamNetworkingSockets_ConnectP2P");
                var status = Fn<StatusFn>("SteamAPI_ISteamNetworkingSockets_GetConnectionRealTimeStatus");
                var close = Fn<CloseFn>("SteamAPI_ISteamNetworkingSockets_CloseConnection");

                // 0 is by far the commonest P2P virtual port; try a couple more quietly
                for (var port = 0; port <= 2; port++)
                {
                    var conn = connect(sockets, identity, port, 0, IntPtr.Zero);
                    Console.WriteLine("port " + port + " -> connection " + conn);
                    if (conn == 0) continue;
                    var stateBuf = Marshal.AllocHGlobal(256);
                    var until = DateTime.UtcNow.AddSeconds(6);
                    var lastState = -1;
                    while (DateTime.UtcNow < until)
                    {
                        run();
                        for (var i = 0; i < 256; i++) Marshal.WriteByte(stateBuf, i, 0);
                        int lanes;
                        var eresult = status(sockets, conn, stateBuf, out lanes, IntPtr.Zero);
                        var state = Marshal.ReadInt32(stateBuf, 0);
                        var ping = Marshal.ReadInt32(stateBuf, 4);
                        if (state != lastState)
                        {
                            Console.WriteLine("  state=" + state + " ping=" + ping + " ms lanes=" + lanes + " eresult=" + eresult);
                            lastState = state;
                        }
                        if (state == 3 /* Connected */ || state == 4 || state == 5) break;
                        System.Threading.Thread.Sleep(100);
                    }
                    close(sockets, conn, 0, IntPtr.Zero, 0);
                    Console.WriteLine("  closed connection " + conn);
                    Marshal.FreeHGlobal(stateBuf);
                    if (lastState == 3) break;
                }
                Marshal.FreeHGlobal(identity);
            }
            catch (Exception e) { Console.WriteLine("ERR: " + e.Message); }
        }
    }
}
