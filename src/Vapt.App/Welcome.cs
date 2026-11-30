using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Automation.Peers;
using Microsoft.UI.Xaml.Controls;
using Vapt.Core;
using Vapt.Core.Home;
using Vapt.Core.Perf;

namespace Vapt;

/// <summary>Primeira abertura: boas-vindas sem pedir nada e, depois, um pedido de permissão só, explicado.</summary>
internal static class Welcome
{
    private static bool _shown;

    public static bool Needed
    {
        get
        {
            var argv = Environment.GetCommandLineArgs();
#if DEBUG
            if (argv.Contains("--boasvindas"))
            {
                return !_shown;
            }
#endif
            // "--page" sem administrador é abertura automática (medição, captura): nada por cima da tela.
            return !_shown && !App.Busy && !argv.Contains("--sem-boasvindas") && (!argv.Contains("--page") || Elevation.IsAdministrator) && !AppState.Load().WelcomeDone;
        }
    }

    /// <summary>O leitor de sensores acabou de ser instalado.</summary>
    public static event Action? DriverInstalled;

    public static async Task RunAsync(XamlRoot root)
    {
        _shown = true;
        var start = Dialog(root, "Oi! Este é o Vapt.",
            "Ele dá uma olhada no seu PC e corrige o que deixa ele lento. Nada é mudado sem você ver antes, e os ajustes dá para desfazer.",
            "Começar", null);
        await start.ShowAsync();
        AppState.Change(s => s with { WelcomeDone = true });
        // O 1.x instalaria o driver sozinho se abrisse depois: a resposta daqui vale para ele também.
        App.Settings.PawnIoAutoTried = true;
        App.Settings.Save();
        if (!Elevation.IsAdministrator || SensorHub.CanOfferPawnIo)
        {
            await AskPermissionAsync(root);
        }
    }

    /// <summary>Explica e pede a permissão. O mesmo pedido das boas-vindas e da faixa do Início.</summary>
    public static async Task AskPermissionAsync(XamlRoot root)
    {
        if (App.Busy)
        {
            return;
        }

        var admin = Elevation.IsAdministrator;
        var offer = SensorHub.CanOfferPawnIo;
        if (admin && !offer)
        {
            return;
        }

        var text = admin ? "Para ver a temperatura do processador, o Vapt instala o PawnIO, um leitor de sensores gratuito e de código aberto."
            : offer ? "Para corrigir coisas do Windows e ver a temperatura do processador, o Windows vai perguntar se você permite o Vapt. Junto, ele instala o leitor de sensores PawnIO, gratuito e de código aberto. Clique em Sim."
            : "Para corrigir coisas do Windows e ver todas as leituras, o Windows vai perguntar se você permite o Vapt. Clique em Sim.";
        if (await Dialog(root, "Uma permissão só", text, "Permitir", "Agora não, só olhar").ShowAsync() != ContentDialogResult.Primary || App.Busy)
        {
            return;
        }

        if (offer)
        {
            // A instalação acontece já com administrador: assim o Windows pergunta uma vez só.
            AppState.Change(s => s with { DriverConsentAt = DateTime.UtcNow });
        }

        if (admin)
        {
            await InstallDriverIfAllowedAsync();
        }
        else if (!App.RestartAsAdmin("home"))
        {
            AppState.Change(s => s with { DriverConsentAt = null });
            await Ui.InfoAsync(root, "Tudo bem", "Você não deu permissão, então nada foi mudado.");
        }
    }

    /// <summary>Depois do "Permitir", na abertura como administrador. A permissão vale para uma tentativa.</summary>
    public static async Task InstallDriverIfAllowedAsync()
    {
        try
        {
            if (!Elevation.IsAdministrator || Environment.GetCommandLineArgs().Contains("--sem-boasvindas"))
            {
                return;
            }

            var state = AppState.Load();
            if (state.DriverConsentAt is null)
            {
                return;
            }

            AppState.Change(s => s with { DriverConsentAt = null });
            if (state.ConsentValid(DateTime.UtcNow) && SensorHub.CanOfferPawnIo)
            {
                var ok = await SensorHub.InstallPawnIoAsync();
                Log.Info($"PawnIO: {(ok ? "instalado" : "não instalado")} depois da permissão.");
                if (ok)
                {
                    DriverInstalled?.Invoke();
                }
            }
        }
        catch (Exception ex)
        {
            Log.Error("Instalar o leitor de sensores.", ex);
        }
    }

    private static ContentDialog Dialog(XamlRoot root, string title, string text, string primary, string? secondary)
    {
        var heading = Ui.Text(title, "SubtitleTextBlockStyle");
        AutomationProperties.SetHeadingLevel(heading, AutomationHeadingLevel.Level1);
        var dialog = new ContentDialog
        {
            XamlRoot = root,
            Content = new StackPanel
            {
                Spacing = 14,
                MaxWidth = 440,
                Children =
                {
                    new Controls.MonogramaGlyph { Size = 64, HorizontalAlignment = HorizontalAlignment.Left },
                    heading,
                    Ui.Text(text),
                },
            },
            PrimaryButtonText = primary,
            DefaultButton = ContentDialogButton.Primary,
            RequestedTheme = ElementTheme.Dark,
        };
        AutomationProperties.SetName(dialog, title);
        if (secondary is not null)
        {
            dialog.CloseButtonText = secondary;
        }

        return dialog;
    }
}
