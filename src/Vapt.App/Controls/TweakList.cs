using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Controls.Primitives;
using Vapt.Core;
using Vapt.Core.Tweaks;

namespace Vapt.Controls;

/// <summary>
/// Lista de otimizações com interruptor (aplica e desfaz na hora, como o app Configurações).
/// Usada na aba Ajustes do Windows e em "IA e Recall" de Limpar o Windows.
/// </summary>
internal sealed partial class TweakList : StackPanel
{
    /// <summary>Um ponto de restauração por sessão basta.</summary>
    private static bool _restorePointDone;
    private static bool _restorePointFailed;

    /// <summary>A próxima mudança de sistema vai criar um ponto de restauração.</summary>
    public static bool RestorePointPending => App.Settings.RestorePointBeforeTweaks && !_restorePointDone && Elevation.IsAdministrator;

    /// <summary>A pessoa aceitou seguir sem o ponto: não pergunta de novo nesta sessão.</summary>
    public static void AcceptWithoutRestorePoint() => _restorePointDone = true;

    /// <summary>Como cada ajuste que precisa reiniciar estava antes da primeira mudança desta sessão.</summary>
    private static readonly Dictionary<string, bool> AtBoot = [];

    private static readonly HashSet<string> WaitingReboot = [];

    private static event Action? RebootChanged;

    private readonly InfoBar _reboot = new() { Severity = InfoBarSeverity.Informational, IsClosable = false };

    static TweakList()
    {
        // Vale para qualquer tela: lista, "Desfazer os N ajustes", Histórico e Corrigir.
        foreach (var t in TweakCatalog.All.Where(t => t.RequiresReboot))
        {
            _ = Task.Run(async () =>
            {
                var on = await TweakEngine.IsAppliedAsync(t);
                lock (AtBoot)
                {
                    AtBoot.TryAdd(t.Id, on);
                }
            });
        }

        TweakEngine.Changed += id => _ = Task.Run(async () =>
        {
            if (TweakCatalog.All.FirstOrDefault(t => t.Id == id && t.RequiresReboot) is not { } tweak)
            {
                return;
            }

            var now = await TweakEngine.IsAppliedAsync(tweak);
            lock (AtBoot)
            {
                // Ligar e desligar de novo antes de reiniciar dá no mesmo: sai da conta.
                if (AtBoot.TryGetValue(id, out var before) && before == now)
                {
                    WaitingReboot.Remove(id);
                }
                else
                {
                    WaitingReboot.Add(id);
                }
            }

            RebootChanged?.Invoke();
        });
    }

    private void OnRebootChanged() => DispatcherQueue.TryEnqueue(ShowReboot);

    private void ShowReboot()
    {
        int n;
        lock (AtBoot)
        {
            n = WaitingReboot.Count;
        }

        _reboot.Message = n == 1 ? "1 ajuste espera reiniciar o PC." : $"{n} ajustes esperam reiniciar o PC.";
        _reboot.IsOpen = n > 0;
        if (_reboot.ActionButton is null)
        {
            var now = new Button { Content = "Reiniciar agora" };
            now.Click += async (_, _) =>
            {
                if (!App.Busy && !await Ui.ConfirmAsync(XamlRoot, "Reiniciar o PC agora?", "Salve o que estiver aberto: os programas vão fechar.", "Reiniciar", destructive: true))
                {
                    return;
                }

                if (App.Busy)
                {
                    await Ui.InfoAsync(XamlRoot, "Só um instante", "O Vapt está terminando um trabalho. Reinicie quando ele acabar.");
                }
                else
                {
                    var r = await ProcessRunner.RunAsync(Path.Combine(ProcessRunner.System32, "shutdown.exe"), "/r /t 5");
                    if (!r.Ok)
                    {
                        Show(InfoBarSeverity.Error, "O Windows não aceitou reiniciar agora. Reinicie pelo menu Iniciar.", null);
                    }
                }
            };
            _reboot.ActionButton = now;
        }
    }

    private readonly Dictionary<Tweak, ToggleSwitch> _toggles = [];
    private readonly InfoBar _status;
    private readonly HashSet<ToggleSwitch> _syncing = [];

    public TweakList(IEnumerable<Tweak> tweaks, InfoBar status, bool groupHeaders)
    {
        _status = status;
        Spacing = (double)Application.Current.Resources["SettingsCardSpacing"];
        Children.Add(_reboot);
        ShowReboot();
        TweakGroup? last = null;
        foreach (var tweak in tweaks)
        {
            if (groupHeaders && tweak.Group != last)
            {
                Children.Add(new TextBlock
                {
                    Text = TweakCatalog.GroupName(tweak.Group),
                    Style = (Style)Application.Current.Resources["SectionHeaderStyle"],
                });
                last = tweak.Group;
            }

            Children.Add(BuildCard(tweak));
        }

        Loaded += async (_, _) =>
        {
            RebootChanged += OnRebootChanged;
            ShowReboot();
            await RefreshAsync();
        };
        Unloaded += (_, _) => RebootChanged -= OnRebootChanged;
    }

    private FrameworkElement BuildCard(Tweak tweak)
    {
        // "Sim/Não": o nome já diz a ação ("Desligar o ID de anúncio"), então "Ligado" confundiria.
        var toggle = new ToggleSwitch { OnContent = "Sim", OffContent = "Não", IsEnabled = false };
        _toggles[tweak] = toggle;
        toggle.Toggled += async (_, _) => await OnToggled(tweak, toggle);

        var content = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 12 };
        content.Children.Add(toggle);
        var description = tweak.Description;
        if (tweak.NeedsAdmin && !Elevation.IsAdministrator)
        {
            description += " · Precisa de administrador.";
        }

        var card = Ui.Card(tweak.Name, description, tweak.Glyph, content);
        AutomationProperties.SetName(toggle, tweak.Name);
        if (tweak.Warning is { } warning)
        {
            card.Description = Ui.WithWarning(description, warning);
            AutomationProperties.SetHelpText(toggle, warning);
        }

        return card;
    }

    public async Task RefreshAsync()
    {
        foreach (var toggle in _toggles.Values)
        {
            toggle.IsEnabled = false;
        }

        foreach (var (tweak, toggle) in _toggles)
        {
            var on = await TweakEngine.IsAppliedAsync(tweak);
            _syncing.Add(toggle);
            toggle.IsOn = on;
            _syncing.Remove(toggle);
        }

        foreach (var (tweak, toggle) in _toggles)
        {
            toggle.IsEnabled = !tweak.NeedsAdmin || Elevation.IsAdministrator;
        }
    }

    private async Task OnToggled(Tweak tweak, ToggleSwitch toggle)
    {
        if (_syncing.Contains(toggle))
        {
            return;
        }

        var done = false;
        var apply = toggle.IsOn;
        toggle.IsEnabled = false;
        try
        {
            if (apply && tweak.NeedsAdmin)
            {
                await EnsureRestorePointAsync();
            }

            if (apply)
            {
                await TweakEngine.ApplyAsync(tweak);
            }
            else
            {
                await TweakEngine.RevertAsync(tweak);
            }

            done = true;
        }
        catch (JournalBlockedException ex)
        {
            // Backup danificado: mostra a mensagem do bloqueio como está.
            Log.Error($"Otimização {tweak.Id}.", ex);
            Show(InfoBarSeverity.Error, ex.Message, null);
        }
        catch (Exception ex)
        {
            Log.Error($"Otimização {tweak.Id}.", ex);
            Show(InfoBarSeverity.Error, $"Não foi possível mudar \"{tweak.Name}\": {ex.Message}", null);
        }

        // O estado de verdade, lido antes: a trava vale só para a atribuição, e só neste botão.
        var now = await TweakEngine.IsAppliedAsync(tweak);
        _syncing.Add(toggle);
        toggle.IsOn = now;
        _syncing.Remove(toggle);
        toggle.IsEnabled = !tweak.NeedsAdmin || Elevation.IsAdministrator;
        if (!done)
        {
            return;
        }

        if (now != apply)
        {
            Show(InfoBarSeverity.Warning, $"O Windows não manteve \"{tweak.Name}\" {(apply ? "ligado" : "desligado")}.", null);
            return;
        }

        // Feito, com o desfazer na mão: usa o próprio botão, que passa pelo mesmo caminho.
        var undo = new Button { Content = apply ? "Desfazer" : "Ligar de novo" };
        undo.Click += (_, _) =>
        {
            undo.IsEnabled = false;
            toggle.IsOn = !apply;
        };
        var tail = tweak.RequiresReboot ? " Vale depois de reiniciar o PC." : "";
        if (tweak.RestartExplorer)
        {
            tail = " Para ver a mudança, reinicie o Explorador em Ferramentas → Reparar o Windows, ou saia e entre na conta.";
        }

        Show(InfoBarSeverity.Success, $"Feito: \"{tweak.Name}\" {(apply ? "ligado" : "desligado")}.{tail}", undo);
    }

    /// <summary>Cria o ponto de restauração antes da primeira mudança de sistema da sessão.</summary>
    public static async Task<bool> EnsureRestorePointAsync(InfoBar? status = null)
    {
        if (!RestorePointPending || (status is not null && _restorePointFailed))
        {
            return true;
        }

        if (status is not null)
        {
            Ui.ShowStatus(status, InfoBarSeverity.Informational, "Criando um ponto de restauração antes da primeira mudança…");
        }

        var ok = await TweakEngine.CreateRestorePointAsync("Vapt: antes das otimizações");
        _restorePointDone = ok;
        _restorePointFailed = !ok;
        if (!ok && status is not null)
        {
            Ui.ShowStatus(status, InfoBarSeverity.Warning, "Não deu para criar o ponto de restauração (a Proteção do Sistema pode estar desligada). As mudanças podem ser desfeitas pelo Vapt.");
        }
        else if (status is not null)
        {
            status.IsOpen = false;
        }

        return ok;
    }

    private void Show(InfoBarSeverity severity, string message, ButtonBase? action) => Ui.ShowStatus(_status, severity, message, action);
}
