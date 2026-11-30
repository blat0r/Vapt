using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Vapt.Core;
using Vapt.Core.Home;
using Vapt.Core.Tweaks;

namespace Vapt.Pages;

public sealed partial class SettingsPage : Page
{
    private readonly bool _loading;

    public SettingsPage()
    {
        _loading = true;
        InitializeComponent();
        var s = App.Settings;
        RestoreToggle.IsOn = s.RestorePointBeforeTweaks;
        RecycleToggle.IsOn = s.DeleteToRecycleBin;
        AlwaysAdminToggle.IsOn = s.AlwaysAdmin;
        AutoUpdateToggle.IsOn = s.AutoUpdate;
        AnimationsBox.SelectedIndex = (int)s.Animations;
        if (!Updater.IsInstalled)
        {
            UpdateCard.Description = "Disponível no Vapt instalado (pelo instalador do GitHub). Esta cópia é de desenvolvimento.";
            CheckUpdateButton.IsEnabled = false;
        }
        UnblockCard.Visibility = TweakEngine.JournalCorrupt ? Visibility.Visible : Visibility.Collapsed;
        var admin = Elevation.IsAdministrator;
        AdminCard.Description = admin
            ? "O Vapt está rodando como administrador: todas as funções estão liberadas."
            : "Limpeza do sistema, otimizações do sistema e o pendrive precisam de administrador.";
        AdminButton.Visibility = admin ? Visibility.Collapsed : Visibility.Visible;
        VersionText.Text = $"Versão {Updater.BuildVersion}";
        _loading = false;
        ShowHistory();
    }

    private void ShowHistory()
    {
        var entries = History.Default.Load();
        HistoryExpander.Items.Clear();
        HistoryExpander.Description = entries.Count == 0 ? "Nada ainda. Quando você usar o Corrigir do Início, aparece aqui." : "Cada ajuste pode ser desfeito sozinho. Arquivo apagado não volta.";
        foreach (var entry in entries.Take(30))
        {
            foreach (var item in entry.Items)
            {
                var card = new CommunityToolkit.WinUI.Controls.SettingsCard
                {
                    Header = item.Title,
                    Description = $"{entry.When.ToLocalTime():dd/MM/yyyy HH:mm} · {(item.Undone ? "desfeito" : item.Ok ? item.Result : "não deu certo: " + item.Result)}",
                };
                if (!item.Undone && item.Tweaks.Count > 0)
                {
                    var undo = new Button { Content = "Desfazer" };
                    Microsoft.UI.Xaml.Automation.AutomationProperties.SetName(undo, "Desfazer: " + item.Title);
                    undo.Click += async (_, _) =>
                    {
                        undo.IsEnabled = false;
                        try
                        {
                            var back = await History.Default.UndoAsync(entry, item);
                            Ui.ShowStatus(HistoryBar, InfoBarSeverity.Success, back > 0 ? "Desfeito: voltou ao que era." : "Já não estava aplicado pelo Vapt: nada foi mudado.");
                            ShowHistory();
                        }
                        catch (Exception ex)
                        {
                            Log.Error("Desfazer pelo histórico.", ex);
                            Ui.ShowStatus(HistoryBar, InfoBarSeverity.Warning, "Não deu para desfazer: " + History.Explain(ex) + ".");
                            undo.IsEnabled = true;
                        }
                    };
                    card.Content = undo;
                }

                HistoryExpander.Items.Add(card);
            }
        }
    }

    private void OnAnimationsChanged(object sender, SelectionChangedEventArgs e)
    {
        if (!_loading && AnimationsBox.SelectedIndex >= 0)
        {
            App.Settings.Animations = (AnimationMode)AnimationsBox.SelectedIndex;
            App.Settings.Save();
        }
    }

    private void OnRestoreToggled(object sender, RoutedEventArgs e)
    {
        if (!_loading)
        {
            App.Settings.RestorePointBeforeTweaks = RestoreToggle.IsOn;
            App.Settings.Save();
        }
    }

    private void OnRecycleToggled(object sender, RoutedEventArgs e)
    {
        if (!_loading)
        {
            App.Settings.DeleteToRecycleBin = RecycleToggle.IsOn;
            App.Settings.Save();
        }
    }

    private void OnAdmin(object sender, RoutedEventArgs e) => App.RestartAsAdmin("settings");

    private void OnAutoUpdateToggled(object sender, RoutedEventArgs e)
    {
        if (!_loading)
        {
            App.Settings.AutoUpdate = AutoUpdateToggle.IsOn;
            App.Settings.Save();
        }
    }

    private async void OnCheckUpdate(object sender, RoutedEventArgs e)
    {
        CheckUpdateButton.IsEnabled = false;
        CheckUpdateButton.Content = "Procurando…";
        var state = App.MainWindow is { } w ? await w.CheckUpdatesAsync() : UpdateState.Failed;
        UpdateCard.Description = state switch
        {
            UpdateState.UpToDate => $"Você já tem a versão mais nova ({Updater.CurrentVersion}).",
            UpdateState.Ready => $"A versão {Updater.ReadyVersion} foi baixada. Use \"Reiniciar e atualizar\" no aviso do topo.",
            UpdateState.Failed => "Não deu para falar com o GitHub agora. Confira a internet e tente de novo.",
            _ => UpdateCard.Description,
        };
        CheckUpdateButton.Content = "Procurar agora";
        CheckUpdateButton.IsEnabled = true;
    }

    private void OnAlwaysAdminToggled(object sender, RoutedEventArgs e)
    {
        if (!_loading)
        {
            App.Settings.AlwaysAdmin = AlwaysAdminToggle.IsOn;
            App.Settings.Save();
        }
    }

    private void OnOpenLogs(object sender, RoutedEventArgs e)
    {
        Directory.CreateDirectory(AppPaths.LogDirectory);
        Ui.Open(AppPaths.LogDirectory);
    }

    private async void OnUnblock(object sender, RoutedEventArgs e)
    {
        const string explanation = "Liberar deixa você aplicar ajustes de novo, mas os ajustes que já estavam aplicados não poderão ser desfeitos pelo Vapt.";
        if (!await Ui.ConfirmAsync(XamlRoot, "Liberar os ajustes?", explanation, "Liberar", destructive: true))
        {
            return;
        }

        try
        {
            TweakEngine.UnblockJournal();
        }
        catch (Exception ex)
        {
            Log.Error("Liberar ajustes.", ex);
            BackupCard.Description = $"Não deu para liberar agora: {ex.Message}";
            return;
        }

        UnblockCard.Visibility = Visibility.Collapsed;
        BackupCard.Description = "Ajustes liberados. A cópia danificada ficou na pasta, com o final .conferido.";
    }

    private void OnOpenData(object sender, RoutedEventArgs e)
    {
        Directory.CreateDirectory(AppPaths.DataDirectory);
        Ui.Open(AppPaths.DataDirectory);
    }
}
