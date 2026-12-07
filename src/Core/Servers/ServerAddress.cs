namespace SRT.Core;

/// <summary>
/// Which servers the list keeps: a public IPv4 a game server can have, a port from 1 to 65535, each IP:port once. The window's list
/// (MainWindow.LoadServers) and a backup's restore question (SettingsBackup.Inspect) both go by it, so a restore never counts a
/// server the app drops when it opens.
/// </summary>
public static class ServerAddress
{
    /// <summary>A public IPv4 a game server can have. Local network addresses (the home router, the phone, a LAN) are refused:
    /// the kill switch would block them on every adapter except the phone and route them through it, which can cut the PC's DNS.</summary>
    public static bool ValidIp(string ip)
    {
        if (ip == null) return false;
        var p = ip.Split('.');
        // Digits only, 1 to 3 of them, no leading zero: int.TryParse also takes " 1" and "+1" (a space would split the netsh argument
        // it goes into), and "010" is read as 8 by some Windows tools.
        if (p.Length != 4 || !p.All(x => x.Length is >= 1 and <= 3 && x.All(char.IsAsciiDigit) && (x.Length == 1 || x[0] != '0') && int.Parse(x) <= 255)) return false;
        int a = int.Parse(p[0]), b = int.Parse(p[1]);
        if (a == 0 || a == 127 || a >= 224) return false;
        if (IsLocalNet(ip)) return false;
        if (a == 198 && b is 18 or 19) return false;                                                   // benchmarking
        return ip != Net.EchoIp;                                                                       // the app's own IP test
    }

    /// <summary>A local network address: private networks, carrier NAT and link-local (what the Log calls "local network").</summary>
    public static bool IsLocalNet(string ip)
    {
        var p = ip?.Split('.');
        if (p is not { Length: 4 } || !int.TryParse(p[0], out var a) || !int.TryParse(p[1], out var b)) return false;
        return a == 10 || (a == 172 && b is >= 16 and <= 31) || (a == 192 && b == 168)   // private networks
            || (a == 100 && b is >= 64 and <= 127) || (a == 169 && b == 254);            // carrier NAT, link-local
    }

    /// <summary>"IP:port" as the list writes it (<see cref="ServerItem.Key"/>), or null when it isn't a server the list keeps.</summary>
    public static string Key(string s)
    {
        var i = s?.LastIndexOf(':') ?? -1;
        if (i <= 0) return null;
        var port = s[(i + 1)..];
        if (port.Length is < 1 or > 5 || !port.All(char.IsAsciiDigit) || port[0] == '0' || !ValidPort(int.Parse(port))) return null;
        return ValidIp(s[..i]) ? $"{s[..i]}:{int.Parse(port)}" : null;
    }

    /// <summary>A port a server can have.</summary>
    public static bool ValidPort(int port) => port is >= 1 and <= 65535;

    /// <summary>The servers of <paramref name="list"/> the list keeps, in order: valid IP and port, the first of each IP:port.</summary>
    public static List<ServerItem> Kept(IEnumerable<ServerItem> list) =>
        list.Where(s => s != null && ValidIp(s.Ip) && ValidPort(s.Port)).GroupBy(s => s.Key).Select(g => g.First()).ToList();
}
