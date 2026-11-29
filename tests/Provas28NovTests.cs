#nullable enable
using System.IO;
using SRT.Core;

// 28 nov., as partes A e C do plano de 28 nov. (uma revisão externa): as provas à vista e o restore completo. Um teste por mudança.
// A regra exata das regiões (C1) e os casos de recuperação com admin (C3) estão em RegionTests.cs.
static class Provas28NovTests
{
    static string Repo(params string[] p) => File.ReadAllText(Path.Combine(new[] { SecurityTests.Repo() }.Concat(p).ToArray())).Replace("\r\n", "\n");

    public static void Run(Action<string, bool, string> check)
    {
        // C2: o tools/restore.cmd tira também a tarefa de Start with Windows, com o nome que a app lhe dá, e calado se não existir
        var cmd = Repo("tools", "restore.cmd");
        var line = cmd.Split('\n').FirstOrDefault(l => l.StartsWith("schtasks ", StringComparison.Ordinal)) ?? "";
        check("C2: o restore.cmd tira a tarefa agendada com o nome de Autostart.TaskName",
            line.Contains($"/Query /TN \"{Autostart.TaskName}\" >nul 2>&1") && line.Contains($"/Delete /TN \"{Autostart.TaskName}\" /F >nul 2>&1"), line);
        check("C2: só apaga depois de a encontrar, e só diz alguma coisa quando apagou",
            line.IndexOf("/Query", StringComparison.Ordinal) < line.IndexOf("&& schtasks /Delete", StringComparison.Ordinal)
            && line.TrimEnd().EndsWith("&& echo Removed the Start with Windows task.", StringComparison.Ordinal), line);
        check("C2: a tarefa sai antes do pause do fim", cmd.IndexOf(line, StringComparison.Ordinal) < cmd.LastIndexOf("pause", StringComparison.Ordinal), "");

        // A8: o dependabot vê também os pacotes NuGet da app e dos testes, não só as GitHub Actions
        var dep = Repo(".github", "dependabot.yml");
        check("A8: o dependabot vê os pacotes NuGet de src e de tests, e continua a ver as Actions",
            dep.Contains("package-ecosystem: nuget") && dep.Contains("- /src") && dep.Contains("- /tests") && dep.Contains("package-ecosystem: github-actions")
            && File.Exists(Path.Combine(SecurityTests.Repo(), "src", "ServerRouteTool.csproj")) && File.Exists(Path.Combine(SecurityTests.Repo(), "tests", "Tests.csproj")), "");
    }
}
