namespace Vapt.Core.Navigation;

public sealed record SearchHit(string Title, string Subtitle, string Tag)
{
    /// <summary>O que o leitor de tela lê na sugestão.</summary>
    public override string ToString() => Subtitle.Length > 0 ? $"{Title}, {Subtitle}" : Title;
}

/// <summary>Busca da barra do topo: seções, abas e sinônimos, sem acento nem caixa.</summary>
public static class SearchIndex
{
    // Palavras do dia a dia -> tag antiga da página.
    static readonly (string Tag, string[] Words)[] Synonyms =
    [
        ("network", ["lag", "internet lenta", "ping", "dns"]),
        ("overlay", ["travando", "fps", "desempenho"]),
        ("usb", ["formatar", "pendrive de boot", "iso"]),
        ("repair", ["windows quebrado", "sfc", "dism", "tela azul"]),
        ("sensors", ["esquentando", "temperatura", "desempenho"]),
        ("debloat", ["debloat", "anúncios", "recall", "telemetria"]),
        ("cleanup", ["disco cheio", "espaço"]),
        ("apps", ["desinstalar", "aplicativos", "atualizar programas"]),
        ("startup", ["inicialização", "boot lento"]),
        ("tweaks", ["otimizações", "otimizar", "desfazer", "ponto de restauração"]),
        ("turbo", ["jogo", "jogar", "fechar programas", "segundo plano"]),
        ("memory", ["cache da memória", "ram", "standby"]),
        // Nomes do menu da 1.2 que mudaram, e o que morava nas Configurações.
        ("system", ["meu pc", "exportar"]),
        ("disk", ["espaço em disco"]),
        ("duplicates", ["arquivos duplicados"]),
        ("bench", ["desempenho"]),
        ("stress", ["stress test", "desempenho"]),
        ("oc", ["desempenho"]),
        ("settings", ["atualizar o vapt", "atualização", "backup", "tema", "modo administrador"]),
    ];

    sealed record Entry(SearchHit Hit, string[] Texts, bool IsSynonym, int Order);

    static readonly Entry[] Entries = BuildEntries();

    static Entry[] BuildEntries()
    {
        var list = new List<Entry>();
        var order = new Dictionary<NavTarget, int>();
        var n = 0;
        foreach (var s in NavigationModel.Sections)
        {
            order.TryAdd(new(s.Tag, 0), n);
            list.Add(new(new(s.Label, s.Description, s.Tag), [NavigationModel.Normalize(s.Label)], false, n++));
            for (var i = 0; i < s.Tabs.Count; i++)
            {
                var t = s.Tabs[i];
                order.TryAdd(new(s.Tag, i), n);
                list.Add(new(new(t.Label, s.Label, t.Tag), [NavigationModel.Normalize(t.Label)], false, n++));
            }
        }
        foreach (var (tag, words) in Synonyms)
        {
            var target = NavigationModel.Resolve(tag);
            var section = NavigationModel.Sections.First(s => s.Tag == target.Section);
            var title = section.Tabs.Count > 0 ? section.Tabs[target.Tab].Label : section.Label;
            list.Add(new(new(title, section.Label, tag), words.Select(NavigationModel.Normalize).ToArray(), true, order[target]));
        }
        return [.. list];
    }

    // 3 prefixo de palavra do nome, 2 prefixo de palavra de um sinônimo, 1 trecho no meio.
    static int Score(Entry e, string q)
    {
        var best = 0;
        foreach (var text in e.Texts)
        {
            // Olha todas as ocorrências: a primeira pode estar no meio de uma palavra.
            for (var i = text.IndexOf(q, StringComparison.Ordinal); i >= 0; i = text.IndexOf(q, i + 1, StringComparison.Ordinal))
            {
                var wordStart = i == 0 || text[i - 1] == ' ';
                best = Math.Max(best, wordStart ? (e.IsSynonym ? 2 : 3) : 1);
            }
        }
        return best;
    }

    public static IReadOnlyList<SearchHit> Search(string? query, int max = 8)
    {
        if (max <= 0) return [];
        var q = NavigationModel.Normalize((query ?? "").Trim());
        if (q.Length == 0)
            return NavigationModel.Sections.Where(s => s.Tag != "configuracoes").Select(s => new SearchHit(s.Label, s.Description, s.Tag)).Take(max).ToList();

        return Entries
            .Select(e => (Entry: e, Score: Score(e, q)))
            .Where(x => x.Score > 0)
            .OrderByDescending(x => x.Score).ThenBy(x => x.Entry.Order)
            .GroupBy(x => NavigationModel.Resolve(x.Entry.Hit.Tag))   // um resultado por destino, o de maior nota
            .Select(g => g.First())
            .OrderByDescending(x => x.Score).ThenBy(x => x.Entry.Order)
            .Take(max)
            .Select(x => x.Entry.Hit)
            .ToList();
    }
}
