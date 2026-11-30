using System.Diagnostics;
using Microsoft.UI.Xaml;
using Vapt.Core;

namespace Vapt;

public partial class App : Application
{
    private MainWindow? _window;

    public App()
    {
        Log.Initialize("vapt");
        InitializeComponent();
        UnhandledException += (_, e) =>
        {
            Log.Error("Exceção não tratada na interface.", e.Exception);
            e.Handled = true;
        };
    }

    public static MainWindow? MainWindow => (Current as App)?._window;

    public static Settings Settings { get; } = Settings.Load();

    protected override void OnLaunched(LaunchActivatedEventArgs args)
    {
        var argv = Environment.GetCommandLineArgs();
        Log.Info($"Vapt iniciado (admin: {Elevation.IsAdministrator}) args: {string.Join(' ', argv.Skip(1))}");
        if (argv.Contains("--smoke"))
        {
            // Verificação sem janela visível: monta cada página e sai.
            _window = new MainWindow();
            var failures = _window.SmokeTest();
            Environment.Exit(failures);
            return;
        }

        // "Sempre abrir como administrador": se o usuário recusar o UAC, abre normal mesmo.
        if (Settings.AlwaysAdmin && !Elevation.IsAdministrator && !argv.Contains("--elevated"))
        {
            var page0 = argv.SkipWhile(a => a != "--page").Skip(1).FirstOrDefault() ?? "home";
            RestartAsAdmin(page0);
        }

        Core.Tweaks.TweakEngine.Changed += Core.Home.History.Default.Release;
        _window = new MainWindow();
        var page = argv.SkipWhile(a => a != "--page").Skip(1).FirstOrDefault();
        if (page is not null)
        {
            _window.NavigateTo(page);
        }

        _window.Activate();
        _ = Welcome.InstallDriverIfAllowedAsync();
    }

    /// <summary>Há um conserto em andamento: nada pode fechar o app no meio dele.</summary>
    public static bool Busy => _busy > 0;

    private static int _busy;

    /// <summary>Marca um trabalho que não pode ser interrompido, até o Dispose.</summary>
    public static IDisposable BeginBusy() => new BusyScope();

    private sealed partial class BusyScope : IDisposable
    {
        private int _done;

        public BusyScope() => Interlocked.Increment(ref _busy);

        public void Dispose()
        {
            if (Interlocked.Exchange(ref _done, 1) == 0)
            {
                Interlocked.Decrement(ref _busy);
            }
        }
    }

    /// <summary>
    /// Reabre o Vapt como administrador (UAC) na mesma página e fecha esta janela.
    /// Devolve falso se o usuário recusou.
    /// </summary>
    public static bool RestartAsAdmin(string page)
    {
        if (Busy)
        {
            return false;
        }

        try
        {
            var exe = Environment.ProcessPath!;
            Process.Start(new ProcessStartInfo(exe, $"--page {page} --elevated")
            {
                UseShellExecute = true,
                Verb = "runas",
            });
            Environment.Exit(0);
            return true;
        }
        catch (System.ComponentModel.Win32Exception)
        {
            return false;
        }
    }

}
