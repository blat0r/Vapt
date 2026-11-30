using System.Globalization;

namespace Vapt.Core.Home;

/// <summary>O que se sabe de uma peça agora. Nulo é "sem leitura", nunca zero.</summary>
public sealed record PartReading
{
    public DateTime At { get; init; }

    public double? Temp { get; init; }

    public double? HotSpot { get; init; }

    /// <summary>Uso em %.</summary>
    public double? Load { get; init; }

    public double? ClockMHz { get; init; }

    public double? PowerW { get; init; }

    public double? PowerLimitW { get; init; }

    public long? Used { get; init; }

    public long? Total { get; init; }

    public long? Free { get; init; }

    /// <summary>Cada controlador de ventoinha, em %.</summary>
    public IReadOnlyList<double> Fans { get; init; } = [];

    /// <summary>"dormindo, economizando bateria", "na tomada"…</summary>
    public string? State { get; init; }

    /// <summary>A temperatura só aparece com administrador e PawnIO.</summary>
    public bool NeedsPermission { get; init; }

    /// <summary>Quente há várias leituras seguidas (um pico só não conta).</summary>
    public bool Hot { get; init; }
}

public enum Heat
{
    Normal,
    Hot,
    VeryHot,
}

/// <summary>Regras das leituras: o que é número de verdade e o que já passou da validade.</summary>
public static class ReadingRules
{
    /// <summary>Número mais velho que isto não aparece como ao vivo (o Início lê a cada 2 s).</summary>
    public static readonly TimeSpan MaxAge = TimeSpan.FromSeconds(5);

    /// <summary>PC minimizado ou voltando da suspensão: nada antigo aparece como se fosse de agora.</summary>
    public static bool Stale(DateTime at, DateTime now) => now - at > MaxAge || at - now > MaxAge;

    public static double? Temp(double? v) => v is >= 1 and <= 125 ? v : null;

    public static double? Percent(double? v) => v is >= 0 and <= 100 ? v : null;

    public static double? Power(double? v, double? limit) => v is > 0 && v <= (limit is > 0 ? limit * 2 : 2000) ? v : null;

    public static Heat HeatOf(double temp, bool gpu) => gpu
        ? temp >= 92 ? Heat.VeryHot : temp >= 83 ? Heat.Hot : Heat.Normal
        : temp >= 95 ? Heat.VeryHot : temp >= 85 ? Heat.Hot : Heat.Normal;

    /// <summary>Mediana das 3 últimas: um pico isolado não vira aviso.</summary>
    public static bool Sustained(IReadOnlyList<double> last, bool gpu) =>
        last.Count >= 3 && HeatOf(last.Skip(last.Count - 3).Order().ElementAt(1), gpu) == Heat.VeryHot;

    public static string Word(Heat h) => h switch { Heat.VeryHot => "muito quente", Heat.Hot => "quente", _ => "normal" };

    public static string FanText(double percent, double? temp) =>
        percent > 0 ? $"{Fmt.Number(percent)}% da velocidade"
        : temp is { } t && t < 60 ? "parada, normal com a placa fria" : "parada";
}

/// <summary>Números do Início, num lugar só (pt-BR).</summary>
public static class Fmt
{
    private static readonly CultureInfo PtBr = CultureInfo.GetCultureInfo("pt-BR");
    private static readonly string[] Units = ["B", "KB", "MB", "GB", "TB", "PB"];

    public static string Number(double v, int decimals = 0) => v.ToString("N" + decimals, PtBr);

    /// <summary>Base 1024, trocando de unidade a partir de 1000: nunca "1.100 GB".</summary>
    public static (string Value, string Unit) Size(long bytes)
    {
        double v = Math.Max(0, bytes);
        var u = 0;
        while (v >= 999.5 && u < Units.Length - 1)
        {
            v /= 1024;
            u++;
        }

        return (v.ToString(u == 0 || v >= 99.5 ? "0" : v >= 9.95 ? "0.#" : "0.##", PtBr), Units[u]);
    }

    public static string SizeText(long bytes) => Size(bytes) is var (v, u) ? $"{v} {u}" : "";

    public static string Temp(double? t, bool gpu) => t is { } v ? $"{Number(v)} °C, {ReadingRules.Word(ReadingRules.HeatOf(v, gpu))}" : "—";
}
