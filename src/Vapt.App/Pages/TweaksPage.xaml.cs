using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Vapt.Controls;
using Vapt.Core;
using Vapt.Core.Perf;
using Vapt.Core.Tweaks;

namespace Vapt.Pages;

public sealed partial class TweaksPage : Page
{
    private readonly TweakList _list;

    public TweaksPage()
    {
        InitializeComponent();
        if (!Elevation.IsAdministrator)
        {
            Body.Children.Insert(1, Ui.AdminBar("tweaks", "Os ajustes do sistema (hibernação, GPU, Windows Update…) só podem ser mudados como administrador. Os da sua conta funcionam já."));
        }

        // Privacidade, anúncios e IA ficam em Limpar o Windows (agrupados por objetivo); aqui é "como o Windows funciona".
        var moved = new InfoBar
        {
            Severity = InfoBarSeverity.Informational,
            Title = "Privacidade, anúncios e IA estão em Limpar o Windows",
            Message = "Lá ficam junto com os apps, serviços e tarefas de coleta de cada assunto.",
            IsClosable = true,
            IsOpen = true,
        };
        var go = new Button { Content = "Abrir Limpar o Windows" };
        go.Click += (_, _) => App.MainWindow?.NavigateTo("debloat");
        moved.ActionButton = go;
        Body.Children.Insert(Body.Children.IndexOf(StatusBar), moved);

        _list = new TweakList(
            TweakCatalog.Available.Where(t => t.Group is TweakGroup.Interface or TweakGroup.Performance or TweakGroup.Gaming).OrderBy(t => t.Group),
            StatusBar,
            groupHeaders: true);
        Groups.Children.Add(_list);
        Loaded += (_, _) =>
        {
            TweakEngine.Changed += OnTweakChanged;
            CountUndo();
        };
        Unloaded += (_, _) => TweakEngine.Changed -= OnTweakChanged;
    }

    private int _countVersion;

    private void OnTweakChanged(string id) => DispatcherQueue.TryEnqueue(CountUndo);

    /// <summary>O link diz o alcance: "Desfazer os 12 ajustes do Vapt".</summary>
    private async void CountUndo()
    {
        var version = ++_countVersion;
        var n = await Task.Run(() => TweakEngine.AppliedIds().Count(id => TweakCatalog.All.Any(t => t.Id == id)));
        if (version != _countVersion)
        {
            return;
        }

        UndoAllButton.Content = n == 1 ? "Desfazer o ajuste do Vapt" : $"Desfazer os {n} ajustes do Vapt";
        UndoAllButton.Visibility = n > 0 || TweakEngine.JournalCorrupt ? Visibility.Visible : Visibility.Collapsed;
    }

    private async void OnUndoAll(object sender, RoutedEventArgs e)
    {
        var applied = TweakEngine.AppliedIds();
        if (TweakEngine.JournalCorrupt)
        {
            Ui.ShowStatus(StatusBar, InfoBarSeverity.Error, new JournalBlockedException().Message);
            return;
        }

        var tweaks = TweakCatalog.All.Where(t => applied.Contains(t.Id)).ToList();
        if (tweaks.Count == 0)
        {
            Ui.ShowStatus(StatusBar, InfoBarSeverity.Informational, "Nenhum ajuste do Vapt está aplicado.");
            return;
        }

        if (!await Ui.ConfirmAsync(XamlRoot, "Desfazer todos os ajustes?", "Voltam ao que eram antes do Vapt:\n\n" + string.Join("\n", tweaks.Select(t => "• " + t.Name)), "Desfazer"))
        {
            return;
        }

        using var busy = App.BeginBusy();
        UndoAllButton.IsEnabled = false;
        var failed = 0;
        foreach (var t in tweaks)
        {
            try
            {
                await TweakEngine.RevertAsync(t);
            }
            catch (JournalBlockedException ex)
            {
                Log.Error($"Desfazer {t.Id}.", ex);
                UndoAllButton.IsEnabled = true;
                await _list.RefreshAsync();
                Ui.ShowStatus(StatusBar, InfoBarSeverity.Error, ex.Message);
                return;
            }
            catch (Exception ex)
            {
                failed++;
                Log.Error($"Desfazer {t.Id}.", ex);
            }
        }

        UndoAllButton.IsEnabled = true;
        await _list.RefreshAsync();
        Ui.ShowStatus(StatusBar, failed == 0 ? InfoBarSeverity.Success : InfoBarSeverity.Warning,
            failed == 0 ? "Tudo voltou ao que era. Reinicie o Explorador ou o PC para ver todas as mudanças." : $"{failed} não puderam ser desfeitas (talvez precisem de administrador).");
    }
}
