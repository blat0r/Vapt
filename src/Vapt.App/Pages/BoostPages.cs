using CommunityToolkit.WinUI.Controls;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using Vapt.Core;
using Vapt.Core.Perf;
using Vapt.Core.Tweaks;

namespace Vapt.Pages;

/// <summary>"Turbo para jogar": fecha o que roda em segundo plano antes de abrir um jogo.</summary>
public sealed partial class TurboPage : Page
{
    private readonly List<(BackgroundApp App, CheckBox Check)> _checks = [];
    private int _version;
    private bool _busy;
    private readonly StackPanel _list = new() { Spacing = 4 };
    private readonly Button _close = new() { Style = (Style)Application.Current.Resources["AccentButtonStyle"] };

    public TurboPage()
    {
        InitializeComponent();
        Column.Children.Add(Ui.Text("Fecha o que roda em segundo plano antes de abrir um jogo. Volta ao normal quando você reiniciar o PC. Programa com janela recebe o pedido normal de fechar; o que roda escondido é encerrado na hora.", secondary: true));
        _close.Margin = new Thickness(0, 12, 0, 12);
        _close.Click += async (_, _) => await CloseAsync();
        var refresh = new Button { Content = "Atualizar a lista", Margin = new Thickness(8, 12, 0, 12) };
        refresh.Click += async (_, _) => await FillAsync();
        Column.Children.Add(new StackPanel { Orientation = Orientation.Horizontal, Children = { _close, refresh } });
        Column.Children.Add(_list);
        Loaded += async (_, _) => await FillAsync();
    }

    private async Task FillAsync()
    {
        var version = ++_version;
        IReadOnlyList<BackgroundApp> apps;
        try
        {
            apps = await Task.Run(() => GameBoost.List().Take(25).ToList());
        }
        catch (Exception ex)
        {
            Log.Error("Turbo para jogar.", ex);
            Ui.ShowStatus(Status, InfoBarSeverity.Error, "Não deu para ver os programas abertos.");
            return;
        }

        if (version != _version || _busy)
        {
            return;
        }

        _list.Children.Clear();
        _checks.Clear();
        foreach (var app in apps)
        {
            var check = new CheckBox { IsChecked = app.Suggested, MinWidth = 0 };
            AutomationProperties.SetName(check, app.Title);
            check.Click += (_, _) => Update();
            _checks.Add((app, check));
            var detail = $"{Bytes.Format(app.MemoryBytes)} de memória{(app.Count > 1 ? $" · {app.Count} processos" : "")}{(app.HasWindow ? " · tem janela aberta (vai pedir para fechar)" : "")}";
            _list.Children.Add(new SettingsCard { Header = app.Title, Description = detail, Content = check });
        }

        if (apps.Count == 0)
        {
            _list.Children.Add(Ui.Text("Não há nada em segundo plano que valha a pena fechar agora.", secondary: true));
        }

        Update();
    }

    private void Update()
    {
        var n = _checks.Count(c => c.Check.IsChecked == true);
        _close.IsEnabled = n > 0 && !_busy;
        _close.Content = n == 0 ? "Nenhum programa marcado" : n == 1 ? "Fechar 1 programa" : $"Fechar {n} programas";
    }

    private async Task CloseAsync()
    {
        var chosen = _checks.Where(c => c.Check.IsChecked == true).Select(c => c.App).ToList();
        if (chosen.Count == 0 || _busy)
        {
            return;
        }

        var ask = string.Join(", ", chosen.Where(c => c.HasWindow).Select(c => c.Title));
        var kill = string.Join(", ", chosen.Where(c => !c.HasWindow).Select(c => c.Title));
        var text = string.Join("\n\n", new[] { ask.Length > 0 ? "Vão receber o pedido de fechar: " + ask + "." : "", kill.Length > 0 ? "Serão encerrados na hora, sem salvar: " + kill + "." : "" }.Where(t => t.Length > 0));
        if (!await Ui.ConfirmAsync(XamlRoot, chosen.Count == 1 ? "Fechar 1 programa?" : $"Fechar {chosen.Count} programas?", text, "Fechar", destructive: true) || _busy)
        {
            return;
        }

        _busy = true;
        Update();
        try
        {
            var (closed, notClosed) = await Task.Run(() => GameBoost.Close(chosen));
            // Com a memória de verdade acabando, devolve também o cache (só nesse caso ajuda).
            var purged = await Task.Run(() => StandbyCache.Query() is { } m && StandbyCache.WorthIt(m) ? StandbyCache.Purge() : null);
            var extra = purged is { Ok: true } ? $" A memória estava no limite: {purged.Message}" : "";
            Ui.ShowStatus(Status, notClosed.Count == 0 ? InfoBarSeverity.Success : InfoBarSeverity.Informational,
                (notClosed.Count == 0
                    ? $"{(closed.Count == 1 ? "1 programa fechado" : $"{closed.Count} programas fechados")}. Bom jogo!"
                    : $"{closed.Count} fechados. {string.Join(", ", notClosed)} ainda {(notClosed.Count == 1 ? "está aberto" : "estão abertos")} (talvez perguntando se quer salvar).") + extra);
        }
        catch (Exception ex)
        {
            Log.Error("Turbo para jogar.", ex);
            Ui.ShowStatus(Status, InfoBarSeverity.Error, "Não deu para fechar tudo: " + ex.Message);
        }

        _busy = false;
        Update();
        await FillAsync();
    }
}

/// <summary>
/// Memória guardada para abrir as coisas mais rápido (cache standby). O texto diz quando vale a
/// pena limpar, em vez de prometer "PC mais rápido".
/// </summary>
public sealed partial class MemoryPage : Page
{
    private readonly SettingsCard _card;
    private readonly Button _purge = new() { Content = "Limpar agora", IsEnabled = Elevation.IsAdministrator };

    public MemoryPage()
    {
        InitializeComponent();
        if (!Elevation.IsAdministrator)
        {
            Column.Children.Add(Ui.AdminBar("memory", "Ver e limpar a memória guardada precisa do Vapt aberto como administrador."));
        }

        Column.Children.Add(Ui.Text("O Windows guarda na memória que sobra os arquivos que você usou, para abrir tudo mais rápido, e libera sozinho quando precisa. Limpar só ajuda em PC com pouca memória (8 GB ou menos) que dá travadinhas em jogo.", secondary: true));
        _card = new SettingsCard { Header = "Memória guardada para abrir as coisas mais rápido", HeaderIcon = new FontIcon { Glyph = "" }, Content = _purge, Margin = new Thickness(0, 12, 0, 0) };
        Column.Children.Add(_card);
        _purge.Click += async (_, _) =>
        {
            _purge.IsEnabled = false;
            var r = await Task.Run(StandbyCache.Purge);
            _purge.IsEnabled = true;
            Describe();
            Ui.ShowStatus(Status, r.Ok ? InfoBarSeverity.Success : InfoBarSeverity.Warning, r.Message);
        };
        Loaded += (_, _) => Describe();
    }

    private void Describe()
    {
        if (!Elevation.IsAdministrator || StandbyCache.Query() is not { } m)
        {
            _card.Description = "Sem leitura agora.";
            return;
        }

        _card.Description = $"Agora: {Bytes.Format(m.FreeBytes)} livres ({m.FreePercent:0}%), {Bytes.Format(m.StandbyBytes)} guardados. "
            + (StandbyCache.WorthIt(m) ? "A memória livre está no limite: aqui limpar pode ajudar." : "Tem memória livre de sobra: não precisa limpar.");
    }
}
