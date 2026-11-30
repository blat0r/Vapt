using System.Text.Json;
using System.Text.Json.Serialization;
using Vapt.Core.Data;

namespace Vapt.Core;

public enum AppTheme
{
    System,
    Light,
    Dark,
}

/// <summary>Preferências do Vapt em %LOCALAPPDATA%\Vapt\settings.json.</summary>
/// <summary>Animações da interface.</summary>
public enum AnimationMode
{
    /// <summary>Segue o Windows.</summary>
    System,
    Reduced,
    Off,
}

public sealed class Settings
{
    private static readonly JsonSerializerOptions Json = new()
    {
        WriteIndented = true,
        Converters = { new JsonStringEnumConverter() },
    };

    public AppTheme Theme { get; set; } = AppTheme.System;

    /// <summary>Criar ponto de restauração antes de aplicar otimizações.</summary>
    public bool RestorePointBeforeTweaks { get; set; } = true;

    /// <summary>Apagar no mapa do disco manda para a Lixeira (em vez de apagar de vez).</summary>
    public bool DeleteToRecycleBin { get; set; } = true;

    public string? LastScanPath { get; set; }

    /// <summary>Procura e baixa versões novas no GitHub sozinho.</summary>
    public bool AutoUpdate { get; set; } = true;

    /// <summary>O que aparece no overlay de FPS.</summary>
    public Perf.OverlayOptions Overlay { get; set; } = new();

    /// <summary>Liga o overlay sozinho quando o Vapt abre.</summary>
    public bool OverlayAtStart { get; set; }

    /// <summary>Pede administrador (UAC) toda vez que o Vapt abre.</summary>
    public bool AlwaysAdmin { get; set; }

    /// <summary>Já tentou instalar o PawnIO sozinho (só tenta uma vez; depois fica o botão em Sensores).</summary>
    public bool PawnIoAutoTried { get; set; }

    public AnimationMode Animations { get; set; } = AnimationMode.System;

    /// <summary>Versão do formato do arquivo; o Vapt 2 usa para saber o que esperar.</summary>
    public int SchemaVersion { get; set; } = 1;

    /// <summary>Campos desconhecidos (de uma versão futura), preservados no Save.</summary>
    [JsonExtensionData]
    public Dictionary<string, JsonElement>? Extra { get; set; }

    /// <summary>Arquivo existia mas não pôde ser lido: Save não grava, para o padrão não apagar as preferências reais.</summary>
    private bool _unreadable;

    public static Settings Load() => Load(AppPaths.SettingsFile);

    internal static Settings Load(string path)
    {
        try
        {
            // Arquivo danificado vai para quarentena e recomeça do padrão (a evidência fica guardada).
            return SharedData.Read<Settings>(path, Json).Value ?? new();
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            Log.Warn($"settings.json ilegível, usando o padrão sem sobrescrever: {ex.Message}");
            return new() { _unreadable = true };
        }
    }

    public void Save() => Save(AppPaths.SettingsFile);

    internal void Save(string path)
    {
        if (_unreadable)
        {
            Log.Warn("Configurações não salvas: o arquivo não pôde ser lido ao abrir.");
            return;
        }

        try
        {
            using var _ = SharedData.Lock();
            SharedData.Write(path, this, Json);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or TimeoutException)
        {
            Log.Error("Não foi possível salvar as configurações.", ex);
        }
    }
}
