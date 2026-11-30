using System.Text.Json;
using System.Text.Json.Serialization;
using Vapt.Core.Data;

namespace Vapt.Core.Tweaks;

/// <summary>Novos ajustes bloqueados porque o backup das otimizações estava danificado.</summary>
public sealed class JournalBlockedException() : InvalidOperationException(
    "O backup das otimizações estava danificado e foi guardado à parte. Para aplicar ajustes de novo, abra Configurações → Backup das otimizações e toque em Liberar ajustes.");

/// <summary>Valor original de uma chave do registro, guardado antes de o Vapt mexer nela.</summary>
internal sealed record TweakJournalValue(string Kind, string Data)
{
    /// <summary>Campos que uma versão futura (Vapt 2) gravou e esta não conhece; voltam intactos no Save.</summary>
    [JsonExtensionData]
    public Dictionary<string, JsonElement>? Extra { get; init; }
}

/// <summary>O diário de desfazer (%LOCALAPPDATA%\Vapt\backup.json): o que existia antes de cada ajuste.</summary>
internal sealed class TweakJournal
{
    private static readonly JsonSerializerOptions Json = new() { WriteIndented = true };

    /// <summary>Valor original por "caminho\nome": null = não existia.</summary>
    public Dictionary<string, TweakJournalValue?> Registry { get; set; } = [];

    /// <summary>Start original de cada serviço.</summary>
    public Dictionary<string, int> Services { get; set; } = [];

    public HashSet<string> Applied { get; set; } = [];

    public int SchemaVersion { get; set; } = 1;

    /// <summary>Campos desconhecidos do nível raiz, preservados entre versões do Vapt.</summary>
    [JsonExtensionData]
    public Dictionary<string, JsonElement>? Extra { get; set; }

    /// <summary>
    /// Lê o diário. Arquivo ausente devolve um diário vazio; JSON danificado vai para quarentena
    /// (corrupt = true) e também devolve vazio. Erros de IO sobem para quem chamou.
    /// </summary>
    public static TweakJournal Load(string path, out bool corrupt)
    {
        var result = SharedData.Read<TweakJournal>(path, Json);
        corrupt = result.Corrupt;
        return result.Value ?? new();
    }

    /// <summary>True enquanto existir um backup.corrupt-*.json na pasta de dados (a quarentena é a marca).</summary>
    internal static bool IsBlocked(string dataDirectory) =>
        Directory.Exists(dataDirectory) && Directory.EnumerateFiles(dataDirectory, "backup.corrupt-*.json").Any();

    /// <summary>
    /// Lê o diário para ler-e-regravar: bloqueado ou danificado nunca segue com diário vazio
    /// (nem quando a quarentena falhou e o arquivo ruim continua no lugar).
    /// </summary>
    internal static TweakJournal LoadForChange(string path)
    {
        if (IsBlocked(Path.GetDirectoryName(path) ?? "."))
        {
            throw new JournalBlockedException();
        }

        var journal = Load(path, out var corrupt);
        if (corrupt)
        {
            throw new JournalBlockedException();
        }

        return journal;
    }

    /// <summary>
    /// Libera novos ajustes: renomeia cada backup.corrupt-*.json para "nome.conferido".
    /// Guarda a evidência; nunca apaga.
    /// </summary>
    internal static void Unblock(string dataDirectory)
    {
        if (!Directory.Exists(dataDirectory))
        {
            return;
        }

        foreach (var file in Directory.EnumerateFiles(dataDirectory, "backup.corrupt-*.json").ToList())
        {
            var target = file + ".conferido";
            for (var i = 1; File.Exists(target); i++)
            {
                target = $"{file}.conferido-{i}";
            }

            File.Move(file, target);
        }
    }

    public static void Save(string path, TweakJournal journal) => SharedData.Write(path, journal, Json);
}
