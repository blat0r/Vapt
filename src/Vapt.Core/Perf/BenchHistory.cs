using System.Text.Json;
using System.Text.Json.Serialization;
using Vapt.Core.Data;

namespace Vapt.Core.Perf;

public sealed record BenchEntry(string Test, double Score, string Detail, DateTime When)
    {
        /// <summary>Campos que uma versão futura gravou e esta não conhece; voltam intactos no Save.</summary>
        [JsonExtensionData]
        public Dictionary<string, JsonElement>? Extra { get; init; }
    }

/// <summary>Últimos resultados dos benchmarks (%LOCALAPPDATA%\Vapt\bench.json), para comparar antes e depois.</summary>
public static class BenchHistory
{
    private static string File => Path.Combine(AppPaths.DataDirectory, "bench.json");

    public static IReadOnlyList<BenchEntry> All()
    {
        // Só para mostrar: se o arquivo estiver travado, a lista aparece vazia.
        try
        {
            return SharedData.ReadList<BenchEntry>(File);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return [];
        }
    }

    public static void Add(BenchEntry entry)
    {
        // Ler-e-gravar sob a trava, sem engolir erro de leitura: arquivo ilegível aborta em vez de ser sobrescrito.
        using var _ = SharedData.Lock();
        var list = SharedData.ReadList<BenchEntry>(File).Append(entry).OrderByDescending(e => e.When).Take(30).ToList();
        SharedData.Write(File, list);
    }

    public static BenchEntry? Best(string test) => All().Where(e => e.Test == test).MaxBy(e => e.Score);
}
