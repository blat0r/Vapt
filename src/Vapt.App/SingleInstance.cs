using System.Diagnostics;
using System.Runtime.InteropServices;

namespace Vapt;

/// <summary>
/// Instância única entre versões. O marcador é um mutex nomeado (só presença, não posse):
/// versões antigas (sem mutex) ainda são achadas pelo nome do processo em <see cref="FocusExisting"/>.
/// </summary>
internal static class SingleInstance
{
    public const string MutexName = @"Local\Vapt.Instance";

    // Fica vivo durante todo o processo: é ele que sinaliza "já tem um Vapt aberto".
    private static Mutex? _marker;

    /// <summary>
    /// Verdadeiro se esta instância pode seguir. Falso se já havia outra (a janela dela é trazida para frente).
    /// Com --elevated (reinício como administrador, enquanto a instância antiga ainda segura o marcador)
    /// ou --smoke, nunca recusa, mas ainda guarda o próprio marcador.
    /// </summary>
    public static bool TryClaim(string[] args)
    {
        var bypass = args.Contains("--elevated") || args.Contains("--smoke");
        var created = true;
        try
        {
            _marker = Core.NamedMutex.Create(MutexName, out created);
        }
        catch (UnauthorizedAccessException)
        {
            // Marcador de outro nível de elevação sem permissão para nós: conta como "já existe".
            created = false;
        }
        catch (Exception ex)
        {
            // Nunca derruba o Main: segue só com a busca por processo.
            Core.Log.Error("Falha ao criar o marcador de instância única.", ex);
        }

        if (bypass)
        {
            return true;
        }

        // Um 1.2.2 aberto não tem o marcador, então a busca por processo roda mesmo com o mutex recém-criado.
        if (FocusExisting())
        {
            return false;
        }

        if (!created)
        {
            // Marcador existe mas sem janela ainda (outra instância abrindo): espera até 3 s.
            // Se nenhuma janela aparecer, segue abrindo (um duplicado raro é melhor que sumir calado).
            for (var waited = 0; waited < 3000; waited += 250)
            {
                Thread.Sleep(250);
                if (FocusExisting())
                {
                    return false;
                }
            }
        }

        return true;
    }

    /// <summary>Traz para frente a janela de outro processo "Vapt" (inclusive uma 1.2.2 sem mutex).</summary>
    public static bool FocusExisting()
    {
        using var current = Process.GetCurrentProcess();
        foreach (var other in Process.GetProcessesByName(current.ProcessName))
        {
            using (other)
            {
                if (other.Id == current.Id || other.MainWindowHandle == 0)
                {
                    continue;
                }

                if (IsIconic(other.MainWindowHandle))
                {
                    ShowWindow(other.MainWindowHandle, 9 /* SW_RESTORE */);
                }

                SetForegroundWindow(other.MainWindowHandle);
                return true;
            }
        }

        return false;
    }

    [DllImport("user32.dll")]
    private static extern bool SetForegroundWindow(nint hwnd);

    [DllImport("user32.dll")]
    private static extern bool ShowWindow(nint hwnd, int cmd);

    [DllImport("user32.dll")]
    private static extern bool IsIconic(nint hwnd);
}
