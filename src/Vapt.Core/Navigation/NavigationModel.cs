using System.Globalization;
using System.Text;

namespace Vapt.Core.Navigation;

public sealed record NavTab(string Tag, string Label);

public sealed record NavSection(string Tag, string Label, string Description, string Glyph, IReadOnlyList<NavTab> Tabs);

public sealed record NavTarget(string Section, int Tab);

/// <summary>Menu em 7 seções (mais Configurações no rodapé) e as tags antigas das páginas.</summary>
public static class NavigationModel
{
    public static IReadOnlyList<NavSection> Sections { get; } =
    [
        new("inicio", "Início", "", "", []),
        new("espaco", "Liberar espaço",
            "O que dá para apagar sem perder nada seu, e o que está ocupando cada disco.", "",
            [new("cleanup", "Limpeza"), new("disk", "Mapa do disco"), new("duplicates", "Duplicados")]),
        new("acelerar", "Acelerar",
            "Ajustes que fazem diferença de verdade. Cada um guarda o valor original e dá para desfazer.", "",
            [new("tweaks", "Ajustes do Windows"), new("startup", "Inicialização"), new("turbo", "Turbo para jogar"), new("memory", "Memória")]),
        new("windows", "Limpar o Windows",
            "Tira o que veio com o Windows e você não usa: apps, anúncios, IA e coleta de dados. Dá para desfazer.", "", []),
        new("programas", "Programas",
            "Desinstala sem deixar rastro, atualiza tudo de uma vez e instala o básico depois de formatar.", "", []),
        new("hardware", "Hardware", "As peças do seu PC ao vivo: temperatura, saúde e testes.", "",
        [
            new("system", "Peças"), new("sensors", "Sensores"), new("bench", "Benchmark"),
            new("stress", "Stress"), new("oc", "Overclock"), new("overlay", "Overlay de FPS"),
        ]),
        new("ferramentas", "Ferramentas", "Internet, pendrive e reparo do Windows.", "",
            [new("network", "Rede"), new("usb", "Pendrive"), new("repair", "Reparar o Windows")]),
        new("configuracoes", "Configurações", "Como o Vapt funciona no seu PC.", "", []),
    ];

    // Tags antigas de páginas sem aba (as com aba vêm das próprias abas).
    static readonly Dictionary<string, NavTarget> Legacy = new(StringComparer.OrdinalIgnoreCase)
    {
        ["home"] = new("inicio", 0),
        ["debloat"] = new("windows", 0),
        ["apps"] = new("programas", 0),
        ["settings"] = new("configuracoes", 0),
    };

    static readonly Dictionary<string, NavTarget> Lookup = BuildLookup();

    static Dictionary<string, NavTarget> BuildLookup()
    {
        var map = new Dictionary<string, NavTarget>(Legacy, StringComparer.OrdinalIgnoreCase);
        foreach (var s in Sections)
        {
            map[s.Tag] = new(s.Tag, 0);
            for (var i = 0; i < s.Tabs.Count; i++) map[s.Tabs[i].Tag] = new(s.Tag, i);
        }
        return map;
    }

    /// <summary>Tag de seção, tag antiga ou de aba; nula ou desconhecida vai para o Início.</summary>
    public static NavTarget Resolve(string? tag) =>
        tag is not null && Lookup.TryGetValue(tag.Trim(), out var t) ? t : new("inicio", 0);

    /// <summary>Tag antiga da aba, ou a da seção quando ela não tem abas.</summary>
    public static string TagOf(NavTarget target)
    {
        var s = Sections.FirstOrDefault(x => x.Tag == target.Section);
        if (s is null) return "inicio";
        return target.Tab >= 0 && target.Tab < s.Tabs.Count ? s.Tabs[target.Tab].Tag : s.Tag;
    }

    /// <summary>Minúsculas, sem acentos, sem surrogates soltos e com espaços únicos, para comparar texto.</summary>
    internal static string Normalize(string text)
    {
        // Metade de um emoji digitado derrubaria o Normalize.
        var clean = new StringBuilder(text.Length);
        for (var i = 0; i < text.Length; i++)
        {
            var c = text[i];
            if (char.IsHighSurrogate(c) && i + 1 < text.Length && char.IsLowSurrogate(text[i + 1])) { clean.Append(c).Append(text[++i]); }
            else if (!char.IsSurrogate(c)) clean.Append(c);
        }
        var sb = new StringBuilder(clean.Length);
        foreach (var c in clean.ToString().Normalize(NormalizationForm.FormD))
            if (CharUnicodeInfo.GetUnicodeCategory(c) != UnicodeCategory.NonSpacingMark) sb.Append(c);
        return string.Join(' ', sb.ToString().ToLowerInvariant().Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries));
    }
}
