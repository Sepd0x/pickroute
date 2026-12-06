using System.IO;
using System.Text.RegularExpressions;
using SRT;
using SRT.Core;

// As animações num sítio só (Motion: tempos curtos, curva de entrada e de saída, nada com "reduzir animações" do Windows) e os sons
// feitos pela app (tools/tones.mjs), com um de alerta e um de aviso no lugar dos sons do Windows, que podem estar mudos.
static class MovimentoSonsTests
{
    static string Src(params string[] p) => File.ReadAllText(Path.Combine(new[] { SecurityTests.Repo(), "src" }.Concat(p).ToArray())).Replace("\r\n", "\n");

    public static void Run(Action<string, bool, string> check)
    {
        Tempos(check);
        Codigo(check);
        Sons(check);
        Textos(check);
    }

    // Textos que uma pessoa nova não percebia: o inglês partido da Connection, "start and close" sem dizer de quê, o ADB nas dicas
    // de Change IP e o History das Achievements, que está no menu ⋯
    static void Textos(Action<string, bool, string> check)
    {
        var xaml = Src("MainWindow.xaml");
        check("Textos: Connection diz \"Mobile data saving and weak connections:\" e \"app start and close, protection off\"",
            xaml.Contains("Text=\"Mobile data saving and weak connections:\"") && xaml.Contains("Text=\"app start and close, protection off\"")
            && !xaml.Contains("the fall back on a weak connection"), "");
        check("Textos: as dicas de Change IP mandam para Phone setup, sem falar de ADB",
            !xaml.Contains("set up over ADB") && !Src("Views", "MainWindow.Phone.cs").Contains("set up over ADB")
            && xaml.Contains("Needs Phone setup done first.") && Src("Views", "MainWindow.Phone.cs").Contains("Needs Phone setup done first."), "");
        check("Textos: Achievements diz onde está o History (⋯ > History)",
            MainWindow.AchAppliedText(3, 0).EndsWith("⋯ > History takes it back.") && MainWindow.AchLockAllText(2, "Portal 2").Item2.StartsWith("⋯ > History"), "");
        var de = File.ReadAllText(Path.Combine(SecurityTests.Repo(), "src", "Lang", "de.json"));
        check("Textos: as línguas têm as chaves novas (de como amostra)",
            de.Contains("\"Mobile data saving and weak connections:\"") && de.Contains("\"{0} changed. ⋯ > History takes it back.\"") && !de.Contains("Undo from History"), "");
    }

    static void Tempos(Action<string, bool, string> check)
    {
        check("Movimento: com as animações do Windows desligadas o tempo é zero (o fim chega logo)",
            Motion.Time(Motion.Enter, false) == TimeSpan.Zero && Motion.Time(Motion.Enter, true) == TimeSpan.FromMilliseconds(Motion.Enter), "");
        check("Movimento: nada demora (entrar até 200 ms, página e sair até 150 ms) e a página nunca começa ilegível",
            Motion.Enter <= 200 && Motion.Dialog <= Motion.Enter && Motion.Shade <= Motion.Dialog && Motion.Page <= 100 && Motion.Exit <= 150
            && Motion.PageFrom >= 0.75 && Motion.Rise <= 8 && Motion.DialogRise < Motion.Rise && Motion.Spin == 900, $"{Motion.Enter}/{Motion.Dialog}/{Motion.Page}/{Motion.Exit}");
        var p = MainWindow.FindPulse;
        check("Movimento: o piscar de Find a setting é suave (nunca abaixo de 0.4) e acaba a 1 em 1.2 s",
            p.Min(x => x.Opacity) >= 0.4 && p[^1].Opacity == 1 && p[^1].Ms == 1200, "");
        check("Movimento: o IP novo fica verde 2 s e volta ao branco nos últimos 0.6 s (não salta)",
            MainWindow.IpFlashMs == 2000 && MainWindow.IpSettleMs == 600, "");
    }

    static void Codigo(Action<string, bool, string> check)
    {
        var feedback = Src("Views", "MainWindow.Feedback.cs");
        check("Movimento: o toast entra a subir 8 px pelo Motion e sai pelo Motion; um toast já à vista só troca o texto",
            feedback.Contains("if (!showing) Motion.FadeIn(ToastBox, Motion.Enter, ToastBox.Opacity, Motion.Rise);") && feedback.Contains("Motion.FadeOut(ToastBox,"), "");
        check("Movimento: o diálogo entra (sombra e caixa) só quando não estava aberto",
            feedback.Contains("if (Dialog.Visibility != Visibility.Visible) { Motion.FadeIn(Dialog, Motion.Shade); Motion.FadeIn(DialogBox, Motion.Dialog, 0, Motion.DialogRise); }"), "");
        check("Movimento: a página que abre aparece logo a 0.75 (nunca parece desligada) e acaba de aparecer em 100 ms",
            Src("Views", "MainWindow.Window.cs").Contains("Motion.FadeIn(el, Motion.Page, Motion.PageFrom);"), "");
        check("Movimento: a roda da atividade e o piscar das Settings param com menos animações no Windows",
            Src("Views", "MainWindow.Activity.cs").Contains("ActivitySpin.HasAnimatedProperties == false && Motion.On")
            && Src("Views", "MainWindow.SettingsFind.cs").Contains("if (Motion.On)"), "");
        // Nenhuma animação nova com um tempo à parte: tudo passa pelo Motion (a roda da atividade é a única que roda sem parar)
        var loose = Directory.GetFiles(Path.Combine(SecurityTests.Repo(), "src", "Views"), "*.cs")
            .Where(f => !f.EndsWith("Motion.cs")).SelectMany(f => Regex.Matches(File.ReadAllText(f), @"new (Double|Color|Thickness)Animation\(").Select(_ => Path.GetFileName(f))).ToList();
        check("Movimento: as animações passam todas pelo Motion (só a roda da atividade tem a sua)", loose.SequenceEqual(["MainWindow.Activity.cs"]), string.Join(", ", loose));
    }

    static void Sons(Action<string, bool, string> check)
    {
        foreach (var k in Enum.GetValues<Tones.Kind>())
        {
            var wav = Tones.Make(k);
            var n = (wav.Length - 44) / 2;
            short S(int i) => BitConverter.ToInt16(wav, 44 + i * 2);
            var peak = Enumerable.Range(0, n).Max(i => Math.Abs((int)S(i)));
            check($"Som {k}: curto (até 0.7 s), sem passar de -3 dBFS e sem estalo no fim",
                n <= 44100 * 0.7 && peak <= 23200 && Math.Abs((int)S(n - 1)) < 200 && Math.Abs((int)S(0)) < 200, $"{n / 44.1:0} ms, pico {peak}");
        }
        double Rms(Tones.Kind k)
        {
            var w = Tones.Make(k);
            var s = Enumerable.Range(0, (w.Length - 44) / 2).Select(i => BitConverter.ToInt16(w, 44 + i * 2) / 32768.0).ToList();
            var on = s.Where(x => Math.Abs(x) > s.Max(Math.Abs) * 0.05).ToList();
            return Math.Sqrt(on.Average(x => x * x));
        }
        check("Som: o alerta é o mais forte (é o que se tem de ouvir com o jogo a dar)",
            Enum.GetValues<Tones.Kind>().Where(k => k != Tones.Kind.Alert).All(k => Rms(k) < Rms(Tones.Kind.Alert)), "");
        // Os sons do Windows só ficam para quem desligou os sons da app (como antes)
        var views = Directory.GetFiles(Path.Combine(SecurityTests.Repo(), "src", "Views"), "*.cs").Select(File.ReadAllText).ToList();
        var system = views.Sum(t => Regex.Matches(t, @"SystemSounds\.(Hand|Asterisk)").Count);
        check("Som: proteção a cair, kick e IP igual tocam o alerta da app; jogador seguido e vaga tocam o aviso (os do Windows só com os sons desligados)",
            system == 2 && views.Sum(t => Regex.Matches(t, @"NeedsYou\(Tones\.Kind\.Alert\)").Count) == 4 && views.Sum(t => Regex.Matches(t, @"NeedsYou\(Tones\.Kind\.Notice\)").Count) == 2,
            $"{system} do Windows");
    }
}
