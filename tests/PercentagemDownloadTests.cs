#nullable enable
using System.Reflection;
using System.Windows.Controls;
using System.Windows.Media;
using SRT;
using SRT.Core;

// A percentagem do download de um update vê-se em qualquer página: no lugar da versão, por baixo do botão Update, e a versão volta no fim.
static class PercentagemDownloadTests
{
    const BindingFlags Inst = BindingFlags.NonPublic | BindingFlags.Public | BindingFlags.Instance;
    static void Set(object o, string nome, object? v) => typeof(MainWindow).GetField(nome, Inst)!.SetValue(o, v);
    static void Chama(object o, string nome, params object[] a) => typeof(MainWindow).GetMethod(nome, Inst)!.Invoke(o, a);

    public static void Run(Action<string, bool, string> check)
    {
        Exception? erro = null;
        var sta = new Thread(() => { try { NaJanela(check); } catch (Exception ex) { erro = ex.GetBaseException(); } });
        sta.SetApartmentState(ApartmentState.STA);
        sta.Start();
        sta.Join();
        check("Percentagem do download: os cenários da janela correram até ao fim", erro == null, erro?.ToString() ?? "");
    }

    static void NaJanela(Action<string, bool, string> check)
    {
        var w = TentarMaisTardeTests.JanelaComAvisos();
        var cinza = new SolidColorBrush(Colors.Gray);
        var versao = new TextBlock { Text = "v1.2.6", Foreground = cinza };
        Set(w, "VersionText", versao);
        var d = new UpdateDownload();
        Set(w, "_download", d);

        Chama(w, "ShowDownloadPercent", 12);
        check("Percentagem do download: sem download fica a versão", versao.Text == "v1.2.6", versao.Text);
        var fim = new TaskCompletionSource<string>();
        var run = d.Run(_ => fim.Task);
        Chama(w, "ShowDownloadPercent", 12);
        Chama(w, "ShowDownloadPercent", 43);
        check("Percentagem do download: com o download a correr vê-se quanto já veio", versao.Text == "43 %" && versao.Foreground != cinza, versao.Text);
        fim.SetResult("x");
        run.Wait();
        Chama(w, "HideDownloadPercent");
        Chama(w, "ShowDownloadPercent", 99);
        check("Percentagem do download: no fim a versão volta como estava, e um aviso atrasado não a tira", versao.Text == "v1.2.6" && versao.Foreground == cinza, versao.Text);
    }
}
