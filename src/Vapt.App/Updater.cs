using System.Reflection;
using Velopack;
using Velopack.Sources;
using Vapt.Core;

namespace Vapt;

public enum UpdateState
{
    NotInstalled,
    UpToDate,
    Ready,
    Failed,
}

/// <summary>
/// Atualização automática pelas Releases do GitHub (Velopack). Toda versão nova publicada em
/// github.com/blat0r/Vapt/releases é baixada em segundo plano; o usuário escolhe reiniciar agora
/// ou ela é aplicada quando o Vapt fechar. Fora de uma instalação (build de desenvolvimento) não faz nada.
/// </summary>
internal static class Updater
{
    public const string RepoUrl = "https://github.com/blat0r/Vapt";

    /// <summary>Estável: só versões finais, do canal "win".</summary>
    private static readonly Lazy<UpdateManager> Stable = new(() => new UpdateManager(new GithubSource(RepoUrl, null, false), new UpdateOptions { ExplicitChannel = "win" }));

    /// <summary>Teste: as prévias, do canal "beta".</summary>
    private static readonly Lazy<UpdateManager> Beta = new(() => new UpdateManager(new GithubSource(RepoUrl, null, true), new UpdateOptions { ExplicitChannel = "beta" }));

    private static bool IsBeta => BuildVersion.Contains('-');

    private static Lazy<UpdateManager> Manager => IsBeta ? Beta : Stable;

    /// <summary>De qual canal veio a versão baixada (é ele que aplica).</summary>
    private static UpdateManager? _from;
    private static UpdateInfo? _ready;
    private static bool _applyingNow;

    public static bool IsInstalled
    {
        get
        {
            try
            {
                return Manager.Value.IsInstalled;
            }
            catch (Exception)
            {
                return false;
            }
        }
    }

    public static string CurrentVersion =>
        (IsInstalled ? Manager.Value.CurrentVersion?.ToString() : null)
        ?? BuildVersion;

    /// <summary>Versão da compilação com o sufixo de prévia ("2.0.0-alpha.1"), sem o "+commit" do SDK.</summary>
    public static string BuildVersion =>
        typeof(Updater).Assembly.GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion.Split('+')[0] ?? "?";

    public static string? ReadyVersion => _ready?.TargetFullRelease.Version.ToString();

    /// <summary>
    /// Quem está no estável só olha o estável. Quem está no teste olha os dois e fica com a mais nova:
    /// assim volta sozinho para o estável quando a versão final sai.
    /// </summary>
    private static async Task<(UpdateInfo? Info, UpdateManager? From)> NewestAsync()
    {
        if (!IsBeta)
        {
            return (await Stable.Value.CheckForUpdatesAsync(), Stable.Value);
        }

        UpdateInfo? beta = null, stable = null;
        Exception? error = null;
        try
        {
            beta = await Beta.Value.CheckForUpdatesAsync();
        }
        catch (Exception ex)
        {
            error = ex;
        }

        try
        {
            stable = await Stable.Value.CheckForUpdatesAsync();
        }
        catch (Exception ex)
        {
            error ??= ex;
        }

        if (stable is not null && (beta is null || stable.TargetFullRelease.Version > beta.TargetFullRelease.Version))
        {
            return (stable, Stable.Value);
        }

        if (beta is null && error is not null)
        {
            throw error;
        }

        return (beta, Beta.Value);
    }

    /// <summary>Procura e já baixa a versão nova. Devolve o estado para a interface.</summary>
    public static async Task<UpdateState> CheckAndDownloadAsync()
    {
        if (!IsInstalled)
        {
            return UpdateState.NotInstalled;
        }

        if (_ready is not null)
        {
            return UpdateState.Ready;
        }

        try
        {
            var (info, from) = await NewestAsync();
            if (info is null || from is null)
            {
                Log.Info($"Atualização: {CurrentVersion} é a mais nova.");
                return UpdateState.UpToDate;
            }

            Log.Info($"Atualização: baixando a {info.TargetFullRelease.Version}.");
            await from.DownloadUpdatesAsync(info);
            _from = from;
            _ready = info;
            return UpdateState.Ready;
        }
        catch (Exception ex)
        {
            Log.Warn("Atualização: não deu para procurar: " + ex.Message);
            return UpdateState.Failed;
        }
    }

    /// <summary>Fecha, atualiza e abre de novo.</summary>
    public static void ApplyAndRestart()
    {
        if (App.Busy)
        {
            return;
        }

        if (_ready is null)
        {
            return;
        }

        _applyingNow = true;
        Log.Info($"Atualização: aplicando a {ReadyVersion} e reiniciando.");
        (_from ?? Manager.Value).ApplyUpdatesAndRestart(_ready);
    }

    /// <summary>Chamado ao fechar a janela: se há versão baixada, ela entra quando o Vapt sair.</summary>
    public static void ApplyOnExitIfReady()
    {
        if (_ready is null || _applyingNow)
        {
            return;
        }

        try
        {
            (_from ?? Manager.Value).WaitExitThenApplyUpdates(_ready, silent: true, restart: false);
            Log.Info($"Atualização: a {ReadyVersion} será aplicada ao fechar.");
        }
        catch (Exception ex)
        {
            Log.Warn("Atualização ao fechar: " + ex.Message);
        }
    }
}
