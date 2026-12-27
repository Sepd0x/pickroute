using System.IO;
using SRT.Core;

// A limpeza da Steam: a pasta de cima, esvaziada a meio, não passa a junção enquanto a de dentro vai para a Reciclagem
static class EscritasLimpezaTests
{
    public static void Run(Action<string, bool, string> check, string tmp)
    {
        string lixo = EscritasTests.Pasta(tmp, "limpar", "lixo"), fora = EscritasTests.Pasta(tmp, "limpar", "fora");
        var pai = EscritasTests.Pasta(tmp, "limpar", "Local", "Steam");
        var cache = EscritasTests.Pasta(pai, "htmlcache");
        File.WriteAllText(Path.Combine(cache, "a"), "a");
        File.WriteAllText(Path.Combine(EscritasTests.Pasta(fora, "htmlcache"), "b"), "do outro lado");
        bool Bin(string p, string nome) { if (!Directory.Exists(p)) return false; Directory.Move(p, Path.Combine(lixo, nome)); return true; }
        var item = new CleanupItem(CleanupKind.WebCache, cache, 0, 0, null);

        var feita = false;
        var tirada = Path.Combine(tmp, "limpar", "tirada");
        var r = SteamCleanup.Run([item], () => true, p =>
        {
            Directory.Move(p, tirada);
            feita = EscritasTests.Junta(pai, fora);
            return Bin(p, "um");
        }, _ => true);
        check("Escritas: a pasta de cima, esvaziada a meio da limpeza, não passa a junção, e nada sai do outro lado",
            !feita && r.Moved == 0 && r.Left.Count == 1 && File.Exists(Path.Combine(fora, "htmlcache", "b")), $"{feita} {r.Moved}");

        var pai2 = EscritasTests.Pasta(tmp, "limpar", "Local2", "Steam");
        var item2 = item with { Path = EscritasTests.Pasta(pai2, "htmlcache") };
        r = SteamCleanup.Run([item2], () => true, p => Bin(p, "dois"), _ => true);
        check("Escritas: numa pasta normal a cache sai como sempre, e a app não deixa lá nada",
            r.Moved == 1 && r.Left.Count == 0 && Directory.Exists(Path.Combine(lixo, "dois")) && Directory.GetFileSystemEntries(pai2).Length == 0, $"{r.Moved}");
    }
}
