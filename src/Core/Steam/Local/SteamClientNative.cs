/* Copyright (c) 2024 Rick (rick 'at' gibbed 'dot' us)
 *
 * This software is provided 'as-is', without any express or implied
 * warranty. In no event will the authors be held liable for any damages
 * arising from the use of this software.
 *
 * Permission is granted to anyone to use this software for any purpose,
 * including commercial applications, and to alter it and redistribute it
 * freely, subject to the following restrictions:
 *
 * 1. The origin of this software must not be misrepresented; you must not
 *    claim that you wrote the original software. If you use this software
 *    in a product, an acknowledgment in the product documentation would
 *    be appreciated but is not required.
 *
 * 2. Altered source versions must be plainly marked as such, and must not
 *    be misrepresented as being the original software.
 *
 * 3. This notice may not be removed or altered from any source
 *    distribution.
 */

// ALTERED SOURCE VERSION. Based on SAM.API (Steam.cs, Client.cs, NativeWrapper.cs, NativeStrings.cs, Interfaces/*, Wrappers/*,
// Types/CallbackMessage.cs) of Steam Achievement Manager 7.0 (https://github.com/gibbed/SteamAchievementManager). Changes:
// - one file, 64-bit only: steamclient64.dll instead of steamclient.dll;
// - the vtables are read by slot number (the slot order is SAM's) instead of structs, and every getter passes its object
//   pointer (SAM's ISteamApps getter didn't, which only works by chance on 32-bit);
// - the callback message and UserStatsReceived are read with Steam's 8-byte packing (SAM reads them packed to 1 byte);
// - the DLL comes from Steam's own folder, signed by Valve, with the DLL search kept to System32 and Steam's folders;
// - every failure is a reason string instead of an exception or a dialog;
// - when Steam refuses the game, a second connection without it tells "not signed in" from "doesn't own it";
// - a connection without a game (SAM's picker) for the account's library.

using System.Runtime.InteropServices;
using System.Text;

namespace SRT.Core;

/// <summary>
/// The running Steam client of this Windows user, reached the way Steam Achievement Manager does: steamclient64.dll from Steam's own
/// folder (never a copy of Valve's files shipped with the app), <c>SteamAppId</c> set for this process, then the user's own Steam
/// pipe. Only the helper process uses it (<see cref="SteamHelper"/>), one game per process: Steam counts this process as that game
/// for as long as it lives. Not thread-safe: one thread calls it.
/// </summary>
public sealed class SteamClientNative : IDisposable
{
    // ------------------------------------------------------------ The DLL

    [DllImport("kernel32.dll", SetLastError = true, CharSet = CharSet.Unicode)]
    static extern IntPtr LoadLibraryExW(string path, IntPtr file, uint flags);

    [DllImport("kernel32.dll", SetLastError = true, CharSet = CharSet.Ansi, BestFitMapping = false, ThrowOnUnmappableChar = true)]
    static extern IntPtr GetProcAddress(IntPtr module, string name);

    [DllImport("kernel32.dll", SetLastError = true, CharSet = CharSet.Unicode)]
    static extern IntPtr AddDllDirectory(string path);

    // LOAD_LIBRARY_SEARCH_DLL_LOAD_DIR | LOAD_LIBRARY_SEARCH_DEFAULT_DIRS: its own neighbours (tier0_s64, vstdlib_s64), System32 and
    // the folders added with AddDllDirectory. Never the app's folder, the current folder or PATH.
    const uint SearchFlags = 0x100 | 0x1000;

    [UnmanagedFunctionPointer(CallingConvention.Cdecl, CharSet = CharSet.Ansi)]
    delegate IntPtr CreateInterfaceFn(string version, IntPtr returnCode);

    [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
    [return: MarshalAs(UnmanagedType.I1)]
    delegate bool GetCallbackFn(int pipe, out CallbackMsg message, out int call);

    [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
    [return: MarshalAs(UnmanagedType.I1)]
    delegate bool FreeLastCallbackFn(int pipe);

    /// <summary>Steam's CallbackMsg_t, 8-byte packed as Steam builds it on Windows (24 bytes on 64-bit).</summary>
    [StructLayout(LayoutKind.Sequential)]
    struct CallbackMsg { public int User; public int Id; public IntPtr Param; public int ParamSize; }

    static IntPtr _module;
    static CreateInterfaceFn _createInterface;
    static GetCallbackFn _getCallback;
    static FreeLastCallbackFn _freeLastCallback;

    public const string DllName = "steamclient64.dll";

    /// <summary>The client DLL in Steam's folder, or null.</summary>
    public static string DllPath(string steamDir) => string.IsNullOrEmpty(steamDir) ? null : Path.Combine(steamDir, DllName);

    /// <summary>
    /// Loads steamclient64.dll from <paramref name="steamDir"/> once. Null when it's loaded, otherwise why not. <paramref name="checkSigned"/>
    /// (the default) refuses a DLL that isn't signed by Valve: the helper would run it as you.
    /// </summary>
    public static string Load(string steamDir, bool checkSigned = true)
    {
        if (_module != IntPtr.Zero) return null;
        var dll = DllPath(steamDir);
        if (dll == null || !File.Exists(dll)) return "Steam isn't installed on this PC (no " + DllName + ").";
        if (checkSigned && !Adb.IsValveSigned(dll)) return DllName + " in Steam's folder isn't signed by Valve, so it wasn't loaded.";
        AddDllDirectory(steamDir);
        var bin = Path.Combine(steamDir, "bin");
        if (Directory.Exists(bin)) AddDllDirectory(bin);
        var module = LoadLibraryExW(dll, IntPtr.Zero, SearchFlags);
        if (module == IntPtr.Zero) return $"Couldn't load {DllName} (Windows error {Marshal.GetLastWin32Error()}).";
        T Export<T>(string name) where T : Delegate =>
            GetProcAddress(module, name) is var p && p != IntPtr.Zero ? Marshal.GetDelegateForFunctionPointer<T>(p) : null;
        _createInterface = Export<CreateInterfaceFn>("CreateInterface");
        _getCallback = Export<GetCallbackFn>("Steam_BGetCallback");
        _freeLastCallback = Export<FreeLastCallbackFn>("Steam_FreeLastCallback");
        if (_createInterface == null || _getCallback == null || _freeLastCallback == null) return DllName + " doesn't have the functions this version knows.";
        _module = module;
        return null;
    }

    // ------------------------------------------------------------ Interfaces (slot numbers from SAM.API/Interfaces)

    /// <summary>A C++ object of the client: its address and its vtable.</summary>
    sealed class Native
    {
        readonly IntPtr _self, _vtable;
        readonly Dictionary<int, Delegate> _cache = new();
        public Native(IntPtr self) { _self = self; _vtable = Marshal.ReadIntPtr(self); }
        public IntPtr Self => _self;
        public T Fn<T>(int slot) where T : Delegate
        {
            if (!_cache.TryGetValue(slot, out var d)) _cache[slot] = d = Marshal.GetDelegateForFunctionPointer<T>(Marshal.ReadIntPtr(_vtable, slot * IntPtr.Size));
            return (T)d;
        }
        public static Native Of(IntPtr p) => p == IntPtr.Zero ? null : new Native(p);
    }

    // ISteamClient018
    const int ClientCreateSteamPipe = 0, ClientReleaseSteamPipe = 1, ClientConnectToGlobalUser = 2, ClientReleaseUser = 4,
        ClientGetISteamUser = 5, ClientGetISteamUtils = 9, ClientGetISteamUserStats = 13, ClientGetISteamApps = 15;
    // ISteamUser012
    const int UserLoggedOn = 1, UserGetSteamID = 2;
    // ISteamUtils005
    const int UtilsGetAppID = 9;
    // ISteamApps008
    const int AppsGetCurrentGameLanguage = 4, AppsIsSubscribedApp = 6, AppsGetEarliestPurchaseUnixTime = 8;
    // ISteamUserStats013 (the 1.61 SDK version, without RequestCurrentStats)
    const int StatsSetAchievement = 6, StatsClearAchievement = 7, StatsGetAchievementAndUnlockTime = 8, StatsStoreStats = 9, StatsRequestUserStats = 15;

    [UnmanagedFunctionPointer(CallingConvention.ThisCall)] delegate int IntOfSelf(IntPtr self);
    [UnmanagedFunctionPointer(CallingConvention.ThisCall)] delegate uint UIntOfSelf(IntPtr self);
    [UnmanagedFunctionPointer(CallingConvention.ThisCall)] [return: MarshalAs(UnmanagedType.I1)] delegate bool BoolOfSelf(IntPtr self);
    [UnmanagedFunctionPointer(CallingConvention.ThisCall)] [return: MarshalAs(UnmanagedType.I1)] delegate bool BoolOfInt(IntPtr self, int a);
    [UnmanagedFunctionPointer(CallingConvention.ThisCall)] delegate int IntOfInt(IntPtr self, int a);
    [UnmanagedFunctionPointer(CallingConvention.ThisCall)] delegate void VoidOfIntInt(IntPtr self, int a, int b);
    [UnmanagedFunctionPointer(CallingConvention.ThisCall)] delegate IntPtr PtrOfIntIntStr(IntPtr self, int user, int pipe, IntPtr version);
    [UnmanagedFunctionPointer(CallingConvention.ThisCall)] delegate IntPtr PtrOfIntStr(IntPtr self, int pipe, IntPtr version);
    [UnmanagedFunctionPointer(CallingConvention.ThisCall)] delegate IntPtr PtrOfSelf(IntPtr self);
    // CSteamID is returned through a hidden pointer by MSVC member functions (SAM's signature)
    [UnmanagedFunctionPointer(CallingConvention.ThisCall)] delegate void SteamIdOut(IntPtr self, out ulong id);
    [UnmanagedFunctionPointer(CallingConvention.ThisCall)] [return: MarshalAs(UnmanagedType.I1)] delegate bool BoolOfUInt(IntPtr self, uint a);
    [UnmanagedFunctionPointer(CallingConvention.ThisCall)] delegate uint UIntOfUInt(IntPtr self, uint a);
    [UnmanagedFunctionPointer(CallingConvention.ThisCall)] [return: MarshalAs(UnmanagedType.I1)] delegate bool BoolOfStr(IntPtr self, IntPtr name);
    [UnmanagedFunctionPointer(CallingConvention.ThisCall)] [return: MarshalAs(UnmanagedType.I1)]
    delegate bool AchievementAndTime(IntPtr self, IntPtr name, [MarshalAs(UnmanagedType.I1)] out bool achieved, out uint unlockTime);
    [UnmanagedFunctionPointer(CallingConvention.ThisCall)] delegate ulong CallOfULong(IntPtr self, ulong steamId);

    /// <summary>A NUL-terminated UTF-8 copy of the text, freed by the caller.</summary>
    static IntPtr Utf8(string s)
    {
        var b = Encoding.UTF8.GetBytes(s ?? "");
        var p = Marshal.AllocHGlobal(b.Length + 1);
        Marshal.Copy(b, 0, p, b.Length);
        Marshal.WriteByte(p, b.Length, 0);
        return p;
    }

    static string FromUtf8(IntPtr p) => p == IntPtr.Zero ? null : Marshal.PtrToStringUTF8(p);

    static T WithUtf8<T>(string s, Func<IntPtr, T> call)
    {
        var p = Utf8(s);
        try { return call(p); } finally { Marshal.FreeHGlobal(p); }
    }

    // ------------------------------------------------------------ The connection

    Native _client, _user, _utils, _apps, _stats;
    int _pipe, _hUser;

    public uint AppId { get; private set; }

    /// <summary>The last <see cref="Connect"/> failed only because Steam wasn't ready yet (still starting or signing in): worth a
    /// moment's wait. False for every other failure (not owned, locked, no Steam installed).</summary>
    public bool NotReady { get; private set; }

    /// <summary>
    /// Why Steam refused to take the game (ConnectToGlobalUser gave no user), from a second look without the game: whether Steam has a
    /// signed-in account, and whether that account owns the game (null = Steam didn't say). With the second piece, whether waiting a
    /// moment can help (only while Steam isn't signed in yet).
    /// </summary>
    public static (string Why, bool NotReady) Refused(bool signedIn, bool? owns) =>
        !signedIn ? ("Steam isn't signed in to an account yet.", true)
        : owns == false ? ("This Steam account doesn't own the game (it may be installed by another account).", false)
        : owns == true ? ("Steam won't run the game now, though this account has it (Family Sharing may have locked it).", false)
        : ("Steam won't run the game for this account (it may not own it, or Family Sharing locked it).", false);

    /// <summary>
    /// Connects this process to the signed-in Steam user as game <paramref name="appId"/> (SAM's Client.Initialize). Null when connected,
    /// otherwise why not. Sets SteamAppId for this process first: Steam reads it when the pipe opens.
    /// </summary>
    public string Connect(string steamDir, uint appId, bool checkSigned = true)
    {
        NotReady = false;
        if (appId == 0) return "No game was given.";
        Environment.SetEnvironmentVariable("SteamAppId", appId.ToString(System.Globalization.CultureInfo.InvariantCulture));
        if (Load(steamDir, checkSigned) is string why) return why;
        _client = Native.Of(_createInterface("SteamClient018", IntPtr.Zero));
        if (_client == null) return "This Steam doesn't offer the client interface this version knows (SteamClient018).";
        _pipe = _client.Fn<IntOfSelf>(ClientCreateSteamPipe)(_client.Self);
        if (_pipe == 0) { NotReady = true; return "Steam isn't running."; }
        _hUser = _client.Fn<IntOfInt>(ClientConnectToGlobalUser)(_client.Self, _pipe);
        if (_hUser == 0)
        {
            var (refused, wait) = Refused(SignedInWithoutGame(appId, out var owns), owns);
            NotReady = wait;
            return refused;
        }
        _utils = WithUtf8("SteamUtils005", v => Native.Of(_client.Fn<PtrOfIntStr>(ClientGetISteamUtils)(_client.Self, _pipe, v)));
        if (_utils == null) return "This Steam doesn't offer SteamUtils005.";
        AppId = _utils.Fn<UIntOfSelf>(UtilsGetAppID)(_utils.Self);
        if (AppId != appId) return $"Steam took this process as game {AppId}, not {appId}.";
        _user = WithUtf8("SteamUser012", v => Native.Of(_client.Fn<PtrOfIntIntStr>(ClientGetISteamUser)(_client.Self, _hUser, _pipe, v)));
        _stats = WithUtf8("STEAMUSERSTATS_INTERFACE_VERSION013", v => Native.Of(_client.Fn<PtrOfIntIntStr>(ClientGetISteamUserStats)(_client.Self, _hUser, _pipe, v)));
        _apps = WithUtf8("STEAMAPPS_INTERFACE_VERSION008", v => Native.Of(_client.Fn<PtrOfIntIntStr>(ClientGetISteamApps)(_client.Self, _hUser, _pipe, v)));
        if (_user == null || _stats == null || _apps == null) return "This Steam doesn't offer the user, stats or apps interfaces this version knows.";
        return null;
    }

    /// <summary>
    /// Connects this process to the signed-in Steam user without a game (no SteamAppId, as SAM's game picker): Steam shows no game for it
    /// and counts no hours. Only <see cref="SteamId"/>, <see cref="LoggedOn"/> and <see cref="Owns"/> are for use then. Null when connected
    /// with an account signed in, otherwise why not (<see cref="NotReady"/> while Steam is still starting or signing in).
    /// </summary>
    public string ConnectWithoutGame(string steamDir, bool checkSigned = true)
    {
        NotReady = false;
        Environment.SetEnvironmentVariable("SteamAppId", null);
        if (Load(steamDir, checkSigned) is string why) return why;
        _client = Native.Of(_createInterface("SteamClient018", IntPtr.Zero));
        if (_client == null) return "This Steam doesn't offer the client interface this version knows (SteamClient018).";
        _pipe = _client.Fn<IntOfSelf>(ClientCreateSteamPipe)(_client.Self);
        if (_pipe == 0) { NotReady = true; return "Steam isn't running."; }
        _hUser = _client.Fn<IntOfInt>(ClientConnectToGlobalUser)(_client.Self, _pipe);
        if (_hUser == 0) { NotReady = true; return "Steam isn't signed in to an account yet."; }
        _user = WithUtf8("SteamUser012", v => Native.Of(_client.Fn<PtrOfIntIntStr>(ClientGetISteamUser)(_client.Self, _hUser, _pipe, v)));
        _apps = WithUtf8("STEAMAPPS_INTERFACE_VERSION008", v => Native.Of(_client.Fn<PtrOfIntIntStr>(ClientGetISteamApps)(_client.Self, _hUser, _pipe, v)));
        if (_user == null || _apps == null) return "This Steam doesn't offer the user or apps interfaces this version knows.";
        if (!LoggedOn) { NotReady = true; return "Steam isn't signed in to an account yet."; }
        return null;
    }

    /// <summary>
    /// After Steam refused the game: the pipe that asked for it goes, and a second one opens without SteamAppId, as Steam's plain
    /// client (SAM's game picker connects this way; Steam shows no game for it). True when Steam has an account signed in;
    /// <paramref name="owns"/> then says whether that account owns <paramref name="appId"/>. Everything it opens is released.
    /// </summary>
    bool SignedInWithoutGame(uint appId, out bool? owns)
    {
        owns = null;
        _client.Fn<BoolOfInt>(ClientReleaseSteamPipe)(_client.Self, _pipe);
        _pipe = 0;
        Environment.SetEnvironmentVariable("SteamAppId", null);
        var pipe = _client.Fn<IntOfSelf>(ClientCreateSteamPipe)(_client.Self);
        if (pipe == 0) return false;
        try
        {
            var user = _client.Fn<IntOfInt>(ClientConnectToGlobalUser)(_client.Self, pipe);
            if (user == 0) return false;
            try
            {
                var u = WithUtf8("SteamUser012", v => Native.Of(_client.Fn<PtrOfIntIntStr>(ClientGetISteamUser)(_client.Self, user, pipe, v)));
                if (u == null || !u.Fn<BoolOfSelf>(UserLoggedOn)(u.Self)) return false;
                var apps = WithUtf8("STEAMAPPS_INTERFACE_VERSION008", v => Native.Of(_client.Fn<PtrOfIntIntStr>(ClientGetISteamApps)(_client.Self, user, pipe, v)));
                if (apps != null) owns = apps.Fn<BoolOfUInt>(AppsIsSubscribedApp)(apps.Self, appId);
                return true;
            }
            finally { _client.Fn<VoidOfIntInt>(ClientReleaseUser)(_client.Self, pipe, user); }
        }
        finally { _client.Fn<BoolOfInt>(ClientReleaseSteamPipe)(_client.Self, pipe); }
    }

    public bool LoggedOn => _user != null && _user.Fn<BoolOfSelf>(UserLoggedOn)(_user.Self);

    public ulong SteamId
    {
        get
        {
            if (_user == null) return 0;
            _user.Fn<SteamIdOut>(UserGetSteamID)(_user.Self, out var id);
            return id;
        }
    }

    public string Language => _apps == null ? null : FromUtf8(_apps.Fn<PtrOfSelf>(AppsGetCurrentGameLanguage)(_apps.Self));

    public bool Owns(uint appId) => _apps != null && _apps.Fn<BoolOfUInt>(AppsIsSubscribedApp)(_apps.Self, appId);

    /// <summary>When the account first got the game (Unix seconds), 0 when Steam doesn't say.</summary>
    public uint PurchasedAt(uint appId) => _apps == null ? 0 : _apps.Fn<UIntOfUInt>(AppsGetEarliestPurchaseUnixTime)(_apps.Self, appId);

    /// <summary>Asks Steam for this user's stats of the game; the answer is the UserStatsReceived callback. 0 = Steam refused.</summary>
    public ulong RequestUserStats(ulong steamId) => _stats == null ? 0 : _stats.Fn<CallOfULong>(StatsRequestUserStats)(_stats.Self, steamId);

    public bool GetAchievement(string id, out bool achieved, out uint unlockTime)
    {
        bool a = false; uint t = 0;
        var ok = _stats != null && WithUtf8(id, p => _stats.Fn<AchievementAndTime>(StatsGetAchievementAndUnlockTime)(_stats.Self, p, out a, out t));
        achieved = a; unlockTime = t;
        return ok;
    }

    public bool SetAchievement(string id, bool on) =>
        _stats != null && WithUtf8(id, p => _stats.Fn<BoolOfStr>(on ? StatsSetAchievement : StatsClearAchievement)(_stats.Self, p));

    public bool StoreStats() => _stats != null && _stats.Fn<BoolOfSelf>(StatsStoreStats)(_stats.Self);

    /// <summary>Callback ids this file reads.</summary>
    public const int UserStatsReceivedId = 1101, UserStatsStoredId = 1102;

    /// <summary>A callback Steam posted for this process: its id and, for the two stats callbacks, the game and the result.</summary>
    public readonly record struct Callback(int Id, ulong GameId, int Result);

    /// <summary>Every callback waiting on the pipe (SAM's RunCallbacks). UserStatsReceived_t and UserStatsStored_t start with the game id
    /// (8 bytes) and the result (4 bytes), 8-byte packed.</summary>
    public List<Callback> Callbacks()
    {
        var list = new List<Callback>();
        if (_pipe == 0 || _getCallback == null) return list;
        for (var i = 0; i < 256 && _getCallback(_pipe, out var msg, out _); i++)
        {
            ulong game = 0; var result = 0;
            if (msg.Id is UserStatsReceivedId or UserStatsStoredId && msg.Param != IntPtr.Zero && msg.ParamSize >= 12)
            {
                game = (ulong)Marshal.ReadInt64(msg.Param);
                result = Marshal.ReadInt32(msg.Param, 8);
            }
            list.Add(new Callback(msg.Id, game, result));
            _freeLastCallback(_pipe);
        }
        return list;
    }

    public void Dispose()
    {
        try
        {
            if (_client != null && _pipe != 0)
            {
                if (_hUser != 0) _client.Fn<VoidOfIntInt>(ClientReleaseUser)(_client.Self, _pipe, _hUser);
                _client.Fn<BoolOfInt>(ClientReleaseSteamPipe)(_client.Self, _pipe);
            }
        }
        catch { }
        _hUser = _pipe = 0;
        _client = _user = _utils = _apps = _stats = null;
    }
}
