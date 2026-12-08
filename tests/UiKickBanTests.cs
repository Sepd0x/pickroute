using System.IO;
using SRT;
using SRT.Core;

// O toast de ban e de kick: diz o nome do servidor quando se sabe (nunca o IP), traz Change IP & rejoin quando o clique leva
// de volta, e o ban sai a vermelho sem ficar preso no ecrã (o tempo é o de sempre).
static class UiKickBanTests
{
    public static void Run(Action<string, bool, string> check)
    {
        var kick = File.ReadAllText(Path.Combine(SecurityTests.Repo(), "src", "Views", "MainWindow.Kick.cs")).Replace("\r\n", "\n");

        // O nome como aparece em Servers: o rótulo, senão o nome; sem nome nunca o IP:porta
        var named = new ServerItem { Ip = "203.0.113.7", Port = 27015, ServerName = "EU Retakes #1" };
        var labelled = new ServerItem { Ip = "203.0.113.7", Port = 27015, ServerName = "EU Retakes #1", Label = "Retakes" };
        var bare = new ServerItem { Ip = "203.0.113.7", Port = 27015 };
        check("Kick/ban: o nome do servidor é o da lista", MainWindow.ToastServerName(named) == "EU Retakes #1", MainWindow.ToastServerName(named) ?? "null");
        check("Kick/ban: o rótulo vem antes do nome, como na lista", MainWindow.ToastServerName(labelled) == "Retakes", "");
        check("Kick/ban: sem nome não sai o IP", MainWindow.ToastServerName(bare) == null && MainWindow.ToastServerName(null) == null, "");

        // Texto do kick: com nome diz qual; sem nome fica como estava
        check("Kick: sem nome fica o texto de antes", MainWindow.KickToast(" (AFK)", null) == "You were kicked from the server (AFK). Not a ban: you can rejoin.", MainWindow.KickToast(" (AFK)", null));
        check("Kick: com nome diz o servidor", MainWindow.KickToast(" (AFK)", "EU Retakes #1") == "You were kicked from EU Retakes #1 (AFK). Not a ban: you can rejoin.", MainWindow.KickToast(" (AFK)", "EU Retakes #1"));

        // Texto do ban: as cinco formas com nome, e sem nome iguais às de antes
        check("Ban: sem nome fica o texto de antes", MainWindow.BanToast(" for 30 minutes", "F10", "atlas") == "Banned for 30 minutes. Press F10 to rejoin with a new IP as atlas.", "");
        check("Ban: com nome diz o servidor", MainWindow.BanToast(" for 30 minutes", "F10", "atlas", server: "EU Retakes #1") == "Banned from EU Retakes #1 for 30 minutes. Press F10 to rejoin with a new IP as atlas.",
            MainWindow.BanToast(" for 30 minutes", "F10", "atlas", server: "EU Retakes #1"));
        var forms = new[]
        {
            MainWindow.BanToast("", "F10", null, server: "EU Retakes #1"),
            MainWindow.BanToast("", "F10", "atlas", marked: false, server: "EU Retakes #1"),
            MainWindow.BanToast("", "F10", "atlas", ipChanges: false, server: "EU Retakes #1"),
            MainWindow.BanToast("", "F10", "atlas", asksProtection: true, server: "EU Retakes #1"),
        };
        check("Ban: todas as formas com nome começam por ele", forms.All(f => f.StartsWith("Banned from EU Retakes #1. ", StringComparison.Ordinal)), string.Join(" | ", forms));
        check("Ban: as formas com nome dizem o mesmo que as de antes", forms[0].Contains("No other account") && forms[1].Contains("isn't in Accounts")
            && forms[2].Contains("the IP stays the same") && forms[3].Contains("Turn on protection"), "");
        check("Ban/kick: o toast usa o nome da lista e nunca o IP", kick.Contains("var name = ToastServerName(inList);") && kick.Contains("server: name)") && kick.Contains(": KickToast(why, name);"), "");

        // Tom: o ban a vermelho, o resto como estava
        check("Ban: tom vermelho (Error, o Bad da app)", MainWindow.KickToastTone(KickKind.Ban) == "Error", "");
        check("Kick e VPN: tom âmbar como antes", MainWindow.KickToastTone(KickKind.Kick) == "Warn" && MainWindow.KickToastTone(KickKind.Vpn) == "Warn", "");
        // A duração não muda: o vermelho dura o mesmo que o âmbar, e o toast do ban não fica preso até ao X
        check("Ban: o vermelho dura o mesmo que o âmbar", ToastStack.Life("Error", 120, false) == ToastStack.Life("Warn", 120, false) && ToastStack.Life("Error", 120, true) == ToastStack.Life("Warn", 120, true), "");
        var notice = kick.Contains("void KickNotice(") ? kick[kick.IndexOf("void KickNotice(", StringComparison.Ordinal)..] : "";
        check("Ban: o toast vermelho não fica preso (Sticky desligado e o temporizador armado)", notice.Contains("item.Sticky = false;") && notice.Contains("ShowToasts();"), "");
        check("Ban/kick: os toasts do kick passam pelo mesmo tom", kick.Contains("var tone = Enum.Parse<Tone>(KickToastTone(kind));")
            && kick.Contains("KickNotice(text, tone, null, null);") && kick.Contains("tone, Loc.T(\"Add\"), () => AddFromText(server));"), "");

        // Botão Change IP & rejoin: só quando leva de volta, como a oferta da app (OfferRejoin)
        check("Kick: com o servidor na lista e o comando pronto tem o botão", MainWindow.ToastRejoins(KickKind.Kick, true, true, false, false), "");
        check("Ban: com conta marcada e outra conta livre tem o botão", MainWindow.ToastRejoins(KickKind.Ban, true, true, true, true), "");
        check("Ban: sem outra conta, ou com a conta fora de Accounts, não tem botão",
            !MainWindow.ToastRejoins(KickKind.Ban, true, true, true, false) && !MainWindow.ToastRejoins(KickKind.Ban, true, true, false, true), "");
        check("Sem o servidor na lista, ou com o comando parado, não há botão",
            !MainWindow.ToastRejoins(KickKind.Kick, false, true, true, true) && !MainWindow.ToastRejoins(KickKind.Kick, true, false, true, true), "");
        check("Cheio, VPN, sem resposta e Steam não têm botão",
            new[] { KickKind.Full, KickKind.Vpn, KickKind.NoAnswer, KickKind.Steam }.All(k => !MainWindow.ToastRejoins(k, true, true, true, true)), "");
        check("O botão corre o mesmo comando, com as mesmas verificações do botão da Connection",
            kick.Contains("var canRejoin = RejoinEnabled(_changingIp || _rejoining, lastInList, _s.NoPhone, ChangeIpReady, OnHome && !BannedOnLast());")
            && kick.Contains("KickNotice(text, tone, Loc.T(\"Change IP & rejoin\"), () => ChangeIpAndRejoin(\"Toast\"));"), "");
    }
}
