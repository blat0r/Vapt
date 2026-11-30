using Vapt.Core.Data;

namespace Vapt.Core.Home;

/// <summary>O que o Vapt 2 lembra fora do settings.json, que o Vapt 1 regrava inteiro.</summary>
public sealed record AppState
{
    /// <summary>A permissão vale por pouco tempo: não fica guardada para instalar algo um dia qualquer.</summary>
    private static readonly TimeSpan ConsentLife = TimeSpan.FromMinutes(5);

    public bool WelcomeDone { get; init; }

    public bool PermissionDismissed { get; init; }

    public DateTime? DriverConsentAt { get; init; }

    public bool ConsentValid(DateTime now) => DriverConsentAt is { } at && now >= at && now - at < ConsentLife;

    private static string Default => Path.Combine(AppPaths.DataDirectory, "v2", "state.json");

    public static AppState Load(string? path = null)
    {
        try
        {
            using (SharedData.Lock(TimeSpan.FromSeconds(2)))
            {
                return SharedData.Read<AppState>(path ?? Default).Value ?? new AppState();
            }
        }
        catch (Exception ex)
        {
            Log.Warn("Estado do Vapt: " + ex.Message);
            return new AppState();
        }
    }

    public static void Change(Func<AppState, AppState> change, string? path = null)
    {
        try
        {
            using (SharedData.Lock(TimeSpan.FromSeconds(2)))
            {
                SharedData.Write(path ?? Default, change(SharedData.Read<AppState>(path ?? Default).Value ?? new AppState()));
            }
        }
        catch (Exception ex)
        {
            Log.Warn("Estado do Vapt: " + ex.Message);
        }
    }
}
