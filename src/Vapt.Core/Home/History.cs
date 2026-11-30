using Vapt.Core.Data;
using Vapt.Core.Tweaks;

namespace Vapt.Core.Home;

/// <summary>Um conserto feito (ou que falhou). Tweaks vazio = não tem volta (arquivos apagados).</summary>
public sealed record HistoryItem(string Id, string Title, string Result, bool Ok, IReadOnlyList<string> Tweaks, long Freed, bool Undone = false);

public sealed record HistoryEntry(DateTime When, IReadOnlyList<HistoryItem> Items);

/// <summary>O que o "Corrigir" já fez, guardado para ver e desfazer depois.</summary>
public sealed class History(string path)
{
    private const int Keep = 50;
    private static readonly Lock Gate = new();

    public static History Default { get; } = new(Path.Combine(AppPaths.DataDirectory, "v2", "history.json"));

    public IReadOnlyList<HistoryEntry> Load()
    {
        lock (Gate)
        {
            try
            {
                using (SharedData.Lock())
                {
                    return Valid(SharedData.ReadList<HistoryEntry>(path));
                }
            }
            catch (Exception ex)
            {
                Log.Warn("Histórico: " + ex.Message);
                return [];
            }
        }
    }

    /// <summary>Guardar é um extra: se não der, o conserto continua valendo.</summary>
    public void Add(HistoryEntry entry) => Change(list => list.Insert(0, entry));

    public void MarkUndone(HistoryEntry entry, string itemId) => Change(list =>
    {
        var i = list.FindIndex(e => e.When == entry.When);
        if (i >= 0)
        {
            list[i] = list[i] with { Items = list[i].Items.Select(x => x.Id == itemId ? x with { Undone = true } : x).ToList() };
        }
    });

    /// <summary>Troca a entrada (o conserto vai gravando item a item).</summary>
    public void Update(HistoryEntry entry) => Change(list =>
    {
        var i = list.FindIndex(e => e.When == entry.When);
        if (i >= 0)
        {
            list[i] = entry;
        }
        else
        {
            list.Insert(0, entry);
        }
    });

    /// <summary>
    /// O ajuste foi mudado por outra tela (ou por um conserto mais novo): as entradas antigas deixam
    /// de ser donas dele, para o desfazer nunca mexer numa escolha que não é delas.
    /// </summary>
    public void Release(string tweakId) => Change(list =>
    {
        for (var i = 0; i < list.Count; i++)
        {
            if (list[i].Items.Any(x => x.Tweaks.Contains(tweakId)))
            {
                list[i] = list[i] with { Items = list[i].Items.Select(x => x with { Tweaks = x.Tweaks.Where(t => t != tweakId).ToList() }).ToList() };
            }
        }
    }, onlyIfExists: true);

    /// <summary>
    /// Volta um item ao que era. Só mexe no que esta entrada ligou e ainda está ligado.
    /// Devolve quantos ajustes voltaram (zero = já não estavam aplicados).
    /// </summary>
    public async Task<int> UndoAsync(HistoryEntry entry, HistoryItem item)
    {
        var owned = Load().FirstOrDefault(e => e.When == entry.When)?.Items.FirstOrDefault(i => i.Id == item.Id)?.Tweaks ?? [];
        var applied = TweakEngine.AppliedIdsOrThrow();
        var count = 0;
        foreach (var tweak in TweakCatalog.All.Where(t => owned.Contains(t.Id) && applied.Contains(t.Id)).ToList())
        {
            if (await TweakEngine.IsAppliedAsync(tweak))
            {
                await TweakEngine.RevertAsync(tweak);
                count++;
            }
        }

        MarkUndone(entry, item.Id);
        Undone?.Invoke(item.Id);
        return count;
    }

    /// <summary>Um item do histórico foi desfeito (o Início atualiza a nota e a lista).</summary>
    public static event Action<string>? Undone;

    /// <summary>"Pronto. Liberou 4,2 GB. Desligou o Recall."</summary>
    public static string Summary(IReadOnlyList<HistoryItem> items)
    {
        var ok = items.Where(i => i.Ok).ToList();
        var failed = items.Where(i => !i.Ok).ToList();
        var parts = new List<string> { failed.Count == 0 ? "Pronto." : $"Corrigi {ok.Count} de {items.Count}." };
        var freed = ok.Sum(i => i.Freed);
        if (freed > 0)
        {
            parts.Add($"Liberou {Fmt.SizeText(freed)}.");
        }

        parts.AddRange(ok.Where(i => i.Freed == 0).Select(i => Sentence(i.Result)));
        parts.AddRange(failed.Select(i => Sentence($"{i.Title}: {i.Result}")));
        return string.Join(" ", parts);
    }

    /// <summary>O motivo da falha em palavras de gente, com o que fazer.</summary>
    public static string Explain(Exception ex) => ex switch
    {
        JournalBlockedException => ex.Message,
        UnauthorizedAccessException or System.Security.SecurityException => "o Windows não deu permissão. Abra o Vapt como administrador e tente de novo",
        IOException => "um arquivo estava em uso. Feche os programas abertos e tente de novo",
        TimeoutException => "o Windows demorou demais. Reinicie o PC e tente de novo",
        InvalidOperationException => ex.Message + " Tente reiniciar o PC e abrir o Vapt de novo",
        _ => ex.Message,
    };

    private static string Sentence(string s)
    {
        s = s.Trim();
        return s.Length == 0 ? s : char.ToUpperInvariant(s[0]) + s[1..] + (s[^1] is '.' or '!' or '?' ? "" : ".");
    }

    private void Change(Action<List<HistoryEntry>> change, bool onlyIfExists = false)
    {
        if (onlyIfExists && !File.Exists(path))
        {
            return;
        }

        lock (Gate)
        {
            try
            {
                using (SharedData.Lock())
                {
                    var list = Valid(SharedData.ReadList<HistoryEntry>(path));
                    change(list);
                    SharedData.Write(path, list.Take(Keep).ToList());
                }
            }
            catch (Exception ex)
            {
                Log.Warn("Histórico: " + ex.Message);
            }
        }
    }

    private static List<HistoryEntry> Valid(List<HistoryEntry> list) =>
        list.Where(e => e?.Items is not null && e.Items.All(i => i is { Id: not null, Title: not null, Result: not null, Tweaks: not null })).ToList();
}
