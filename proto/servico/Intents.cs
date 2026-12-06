using System.Collections;
using System.Net;
using System.Net.NetworkInformation;
using System.Net.Sockets;
using System.Reflection;
using System.Security.Principal;
using System.Text.Json;
using System.Text.Json.Nodes;
using SRT.Core;
using static Pickroute.ServiceProto.Native;

namespace Pickroute.ServiceProto;

public sealed class IntentException(string message) : Exception(message);

/// <summary>
/// The few things the service does, each checked as if any program of the user could ask it (verifying the client's exe is not
/// enough). There is no free command: no rule text, no netsh or PowerShell arguments, no gateway from the caller.
/// </summary>
public sealed class Intents
{
    public const string RulePrefix = "PickrouteProto";
    public const string KillRule = RulePrefix + " - kill switch";
    public const int MaxServers = 2000;

    readonly string _journalFile;
    readonly RecoveryJournal _journal;
    readonly object _gate = new();

    public Intents(string journalFile)
    {
        _journalFile = journalFile;
        var text = File.Exists(journalFile) ? File.ReadAllText(journalFile) : "[]";
        _journal = RecoveryJournal.FromJson(text, out var dropped);
        if (dropped != 0) PipeServer.Log($"journal: {dropped} entries left out");
    }

    static bool ServiceProcess => Environment.UserInteractive == false;

    public static string DataDir() => ServiceProcess
        ? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData), "PickrouteProto")
        : Path.Combine(Path.GetTempPath(), "PickrouteProto");

    public static string DefaultJournalFile() => Path.Combine(DataDir(), "journal.json");
    public static string LogFile() => Path.Combine(DataDir(), "service.log");

    public static Role RoleFor(string op) => op switch
    {
        "hello" or "status" => Role.Reader,
        "probe" or "killswitch.set" or "killswitch.clear" or "route.server" or "route.clear" or "restore" => Role.Operator,
        _ => Role.None,
    };

    public JsonObject Run(string op, JsonObject req, Caller caller)
    {
        lock (_gate)
        {
            return op switch
            {
                "hello" => Ok(new() { ["protocol"] = PipeServer.Protocol, ["service"] = WindowsIdentity.GetCurrent().Name, ["you"] = caller?.Name, ["role"] = Caller.RoleOf(caller, Caller.OperatorsSid() != null).ToString() }),
                "status" => Ok(new() { ["journal"] = JsonNode.Parse(_journal.ToJson()), ["rules"] = new JsonArray(Firewall.OurRules().Select(n => (JsonNode)n).ToArray()) }),
                "probe" => Ok(Probe.Run()),
                "killswitch.set" => KillSwitch(Servers(req["servers"]), LocalIp(req["allowLocalIp"])),
                "killswitch.clear" => ClearKillSwitch(),
                "route.server" => RouteServer(PublicIp(req["ip"]), Interface(req["ifIndex"])),
                "route.clear" => ClearRoute(PublicIp(req["ip"])),
                "restore" => Restore(),
                _ => throw new IntentException("no such intent"),
            };
        }
    }

    static JsonObject Ok(JsonObject o) { o["ok"] = true; return o; }

    // ------------------------------------------------------------ Checks on what the caller sends

    /// <summary>A unicast IPv4 a game server could have: not 0/8, loopback, link-local, multicast or broadcast.</summary>
    public static string PublicIp(JsonNode node)
    {
        var text = node?.GetValueKind() == JsonValueKind.String ? node.GetValue<string>() : null;
        if (text == null || text.Length > 15 || !IPAddress.TryParse(text, out var a) || a.AddressFamily != AddressFamily.InterNetwork || a.ToString() != text)
            throw new IntentException("not an IPv4 address");
        var b = a.GetAddressBytes();
        if (b[0] == 0 || b[0] == 127 || b[0] >= 224 || b[0] == 169 && b[1] == 254) throw new IntentException("not an address a server can have");
        return text;
    }

    public static List<string> Servers(JsonNode node)
    {
        if (node is not JsonArray list || list.Count == 0 || list.Count > MaxServers) throw new IntentException($"servers: 1 to {MaxServers} addresses");
        return list.Select(PublicIp).Distinct().ToList();
    }

    /// <summary>The allowed local IP must be one this PC has now on an adapter that is up: the caller can't name any other.</summary>
    public static string LocalIp(JsonNode node)
    {
        var ip = node?.GetValueKind() == JsonValueKind.String ? node.GetValue<string>() : null;
        var mine = NetworkInterface.GetAllNetworkInterfaces().Where(n => n.OperationalStatus == OperationalStatus.Up)
            .SelectMany(n => n.GetIPProperties().UnicastAddresses).Select(u => u.Address)
            .Where(a => a.AddressFamily == AddressFamily.InterNetwork && !IPAddress.IsLoopback(a)).Select(a => a.ToString());
        return ip != null && mine.Contains(ip) ? ip : throw new IntentException("allowLocalIp is not an address of this PC");
    }

    /// <summary>An adapter that is up with an IPv4 gateway; the route's next hop is that gateway, never one the caller gives.</summary>
    public static (int Index, string Gateway) Interface(JsonNode node)
    {
        if (node?.GetValueKind() != JsonValueKind.Number || !node.AsValue().TryGetValue<int>(out var index) || index <= 0) throw new IntentException("ifIndex: a positive number");
        foreach (var n in NetworkInterface.GetAllNetworkInterfaces())
        {
            if (n.OperationalStatus != OperationalStatus.Up) continue;
            var p = n.GetIPProperties();
            IPv4InterfaceProperties v4;
            try { v4 = p.GetIPv4Properties(); } catch { continue; }
            if (v4?.Index != index) continue;
            var gw = p.GatewayAddresses.Select(g => g.Address).FirstOrDefault(g => g.AddressFamily == AddressFamily.InterNetwork && !g.Equals(IPAddress.Any));
            return gw != null ? (index, gw.ToString()) : throw new IntentException("that adapter has no IPv4 gateway");
        }
        throw new IntentException("no adapter that is up has that index");
    }

    // ------------------------------------------------------------ Intents

    JsonObject KillSwitch(List<string> servers, string allow)
    {
        var rule = new Firewall.Rule(KillRule, servers, Firewall.AllExcept(allow));
        _journal.Want(RecoveryJournal.Kind.Rule, KillRule, rule.Fingerprint);
        _journal.Applied(RecoveryJournal.Kind.Rule, KillRule, rule.Fingerprint);
        Save();
        Firewall.Write(rule);
        var seen = Firewall.Read(KillRule);
        _journal.Observed(RecoveryJournal.Kind.Rule, KillRule, seen);
        // What Windows holds now is what a restore compares against (Windows may write the ranges its own way)
        if (seen != null) _journal.Applied(RecoveryJournal.Kind.Rule, KillRule, seen);
        Save();
        return Ok(new() { ["rule"] = KillRule, ["checked"] = seen != null });
    }

    JsonObject ClearKillSwitch()
    {
        _journal.Want(RecoveryJournal.Kind.Rule, KillRule, null);
        Firewall.Remove(KillRule);
        if (Firewall.Read(KillRule) == null) _journal.Removed(RecoveryJournal.Kind.Rule, KillRule);
        Save();
        return Ok(new() { ["removed"] = Firewall.Read(KillRule) == null });
    }

    static string RouteKey(string ip, int index, string hop) => $"{ip}/32|{index}|{hop}";

    JsonObject RouteServer(string ip, (int Index, string Gateway) via)
    {
        var key = RouteKey(ip, via.Index, via.Gateway);
        _journal.Want(RecoveryJournal.Kind.Route, key, key);
        _journal.Applied(RecoveryJournal.Kind.Route, key, key);
        Save();
        var err = Routes.Add(ip, via.Index, via.Gateway);
        if (err != 0 && err != 5010 /* ERROR_OBJECT_ALREADY_EXISTS */ && !Routes.Exists(ip, via.Index, via.Gateway)) _journal.Removed(RecoveryJournal.Kind.Route, key);
        _journal.Observed(RecoveryJournal.Kind.Route, key, Routes.Exists(ip, via.Index, via.Gateway) ? key : null);
        Save();
        return err == 0 || err == 5010 ? Ok(new() { ["route"] = key }) : PipeServer.Error("failed", $"route not added (error {err})");
    }

    JsonObject ClearRoute(string ip)
    {
        var removed = 0;
        foreach (var e in _journal.Entries.Where(e => e.Kind == RecoveryJournal.Kind.Route && e.Key.StartsWith(ip + "/32|", StringComparison.Ordinal)).ToList())
        {
            _journal.Want(e.Kind, e.Key, null);
            var (index, hop) = ParseKey(e.Key);
            if (Routes.Delete(ip, index, hop) is 0 or 1168 /* ERROR_NOT_FOUND */) { _journal.Removed(e.Kind, e.Key); removed++; }
        }
        Save();
        return Ok(new() { ["removed"] = removed });
    }

    static (int Index, string Hop) ParseKey(string key)
    {
        var parts = key.Split('|');
        return (int.Parse(parts[1]), parts[2]);
    }

    /// <summary>Undoes what the journal says is still exactly as the service wrote it; what someone changed since stays, and is said.</summary>
    JsonObject Restore()
    {
        var plan = RecoveryJournal.Plan(_journal.Entries, Observe);
        var done = new JsonArray();
        foreach (var s in plan)
        {
            _journal.Want(s.Entry.Kind, s.Entry.Key, null);
            if (s.Step == RecoveryJournal.Step.Undo)
            {
                if (s.Entry.Kind == RecoveryJournal.Kind.Rule) Firewall.Remove(s.Entry.Key);
                else if (s.Entry.Kind == RecoveryJournal.Kind.Route) { var (i, h) = ParseKey(s.Entry.Key); Routes.Delete(s.Entry.Key.Split('/')[0], i, h); }
            }
            if (s.Step != RecoveryJournal.Step.Leave && Observe(s.Entry.Kind, s.Entry.Key) == null) _journal.Removed(s.Entry.Kind, s.Entry.Key);
            done.Add(new JsonObject { ["key"] = s.Entry.Key, ["step"] = s.Step.ToString(), ["why"] = s.Why });
        }
        Save();
        return Ok(new() { ["steps"] = done });
    }

    static string Observe(RecoveryJournal.Kind kind, string key) => kind switch
    {
        RecoveryJournal.Kind.Rule => Firewall.Read(key),
        RecoveryJournal.Kind.Route => ParseKey(key) is var (i, h) && Routes.Exists(key.Split('/')[0], i, h) ? key : null,
        _ => null,
    };

    void Save()
    {
        Directory.CreateDirectory(Path.GetDirectoryName(_journalFile)!);
        var tmp = _journalFile + ".new";
        File.WriteAllText(tmp, _journal.ToJson());
        File.Move(tmp, _journalFile, true);
    }

    // ------------------------------------------------------------ Windows Firewall (COM by CLSID, as the app does)

    public static class Firewall
    {
        static readonly Guid PolicyClsid = new("E2B3C97F-6AE1-41AC-817A-F6F92166D7DD"), RuleClsid = new("2C5BC43E-3369-4C33-AB0C-BE9469677AF4");

        public sealed record Rule(string Name, IReadOnlyCollection<string> Remote, string Local)
        {
            public string Fingerprint => string.Join(",", Remote.OrderBy(r => r, StringComparer.Ordinal)) + "|" + Local + "|True";
        }

        static object Policy() => Activator.CreateInstance(Type.GetTypeFromCLSID(PolicyClsid, true)!);
        static object Get(object o, string n, params object[] a) => o.GetType().InvokeMember(n, BindingFlags.GetProperty, null, o, a);
        static void Set(object o, string n, object v) => o.GetType().InvokeMember(n, BindingFlags.SetProperty, null, o, new[] { v });
        static object Call(object o, string n, params object[] a) => o.GetType().InvokeMember(n, BindingFlags.InvokeMethod, null, o, a);

        static uint ToUInt(IPAddress a) => System.Buffers.Binary.BinaryPrimitives.ReadUInt32BigEndian(a.GetAddressBytes());
        static string ToIp(uint x) => new IPAddress(new[] { (byte)(x >> 24), (byte)(x >> 16), (byte)(x >> 8), (byte)x }).ToString();

        /// <summary>Every IPv4 source but <paramref name="allowed"/>, as ranges.</summary>
        public static string AllExcept(string allowed)
        {
            var a = ToUInt(IPAddress.Parse(allowed));
            var parts = new List<string>();
            if (a > 0) parts.Add(ToIp(0) + "-" + ToIp(a - 1));
            if (a < uint.MaxValue) parts.Add(ToIp(a + 1) + "-" + ToIp(uint.MaxValue));
            return string.Join(",", parts);
        }

        public static void Write(Rule r)
        {
            var rules = Get(Policy(), "Rules");
            Remove(r.Name);
            var rule = Activator.CreateInstance(Type.GetTypeFromCLSID(RuleClsid, true)!)!;
            Set(rule, "Name", r.Name);
            Set(rule, "Grouping", RulePrefix);
            Set(rule, "Direction", 2);   // outbound
            Set(rule, "Action", 0);      // block
            Set(rule, "Profiles", int.MaxValue);
            Set(rule, "RemoteAddresses", string.Join(",", r.Remote));
            Set(rule, "LocalAddresses", r.Local);
            Set(rule, "Enabled", true);
            Call(rules, "Add", rule);
        }

        public static void Remove(string name)
        {
            var rules = Get(Policy(), "Rules");
            for (var i = 0; i < 64 && Read(name) != null; i++) Call(rules, "Remove", name);
        }

        /// <summary>The rule's fingerprint as Windows holds it, or null when there is no rule of that name.</summary>
        public static string Read(string name)
        {
            foreach (var r in (IEnumerable)Get(Policy(), "Rules"))
            {
                if ((string)Get(r, "Name") != name) continue;
                var remote = ((string)Get(r, "RemoteAddresses") ?? "").Split(',').Select(s => s.Trim().Replace("/" + ToIp(uint.MaxValue), "")).OrderBy(s => s, StringComparer.Ordinal);
                return string.Join(",", remote) + "|" + (string)Get(r, "LocalAddresses") + "|" + Get(r, "Enabled");
            }
            return null;
        }

        public static List<string> OurRules()
        {
            var list = new List<string>();
            foreach (var r in (IEnumerable)Get(Policy(), "Rules"))
                if ((string)Get(r, "Name") is string n && n.StartsWith(RulePrefix + " - ", StringComparison.Ordinal)) list.Add(n);
            return list;
        }
    }

    // ------------------------------------------------------------ Routes through IP Helper (no netsh)

    public static class Routes
    {
        static uint Addr(string ip) => BitConverter.ToUInt32(IPAddress.Parse(ip).GetAddressBytes(), 0);

        static MIB_IPFORWARD_ROW2 Row(string ip, int index, string hop)
        {
            var row = new MIB_IPFORWARD_ROW2();
            InitializeIpForwardEntry(ref row);
            row.InterfaceIndex = (uint)index;
            row.DestinationPrefix.Prefix.si_family = 2;
            row.DestinationPrefix.Prefix.sin_addr = Addr(ip);
            row.DestinationPrefix.PrefixLength = 32;
            row.NextHop.si_family = 2;
            row.NextHop.sin_addr = Addr(hop);
            row.Metric = 1;
            row.Protocol = 3;   // MIB_IPPROTO_NETMGMT, "static"
            return row;
        }

        public static int Add(string ip, int index, string hop) { var r = Row(ip, index, hop); return CreateIpForwardEntry2(ref r); }
        public static int Delete(string ip, int index, string hop) { var r = Row(ip, index, hop); return DeleteIpForwardEntry2(ref r); }
        public static bool Exists(string ip, int index, string hop) { var r = Row(ip, index, hop); return GetIpForwardEntry2(ref r) == 0; }
    }
}
