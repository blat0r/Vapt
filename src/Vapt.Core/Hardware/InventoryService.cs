using Vapt.Core.Data;

namespace Vapt.Core.Hardware;

public sealed record InventoryUpdate(Inventory Current, bool Changed, string? Notice);

/// <summary>As peças do PC: do cache na hora, e conferidas com o Windows em segundo plano.</summary>
public sealed class InventoryService
{
    private readonly IHardwareQueries _queries;
    private readonly string _path;

    public InventoryService(IHardwareQueries? queries = null, string? path = null)
    {
        _queries = queries ?? new WindowsHardware();
        _path = path ?? AppPaths.HardwareFile;
        try
        {
            using (SharedData.Lock(TimeSpan.FromMilliseconds(300)))
            {
                var read = SharedData.Read<Inventory>(_path).Value;
                Current = read is { Signature.Length: > 0, Cpus.Count: > 0, Ram.Sticks: not null, Gpus: not null, Drives: not null, Listed: not null } ? read : null;
            }
        }
        catch (Exception ex)
        {
            Log.Warn("Cache das peças: " + ex.Message);
        }
    }

    /// <summary>Nulo até a primeira leitura, se não havia cache.</summary>
    public Inventory? Current { get; private set; }

    public async Task<InventoryUpdate> RefreshAsync(TimeSpan? limit = null)
    {
        var raw = await HardwareProbe.ReadAsync(_queries, limit ?? TimeSpan.FromSeconds(6)).ConfigureAwait(false);
        // O cache de outra máquina (pasta copiada) não completa o que faltou nesta.
        var mine = Current is { } c && (raw.Chassis is null || c.Signature.StartsWith(raw.Chassis.Uuid + "|", StringComparison.Ordinal)) ? c : null;
        var next = InventoryRules.Build(raw, mine);
        var changed = !next.SameAs(Current);
        Current = next;
        // Incompleto e sem nada guardado: mostra, mas não grava como se fosse a lista certa.
        if (changed && (next.Missing.Count == 0 || mine is not null))
        {
            try
            {
                using (SharedData.Lock(TimeSpan.FromSeconds(2)))
                {
                    SharedData.Write(_path, next with { Missing = [] });
                }
            }
            catch (Exception ex)
            {
                Log.Warn("Cache das peças: " + ex.Message);
            }
        }

        var notice = next.Missing.Count == 0 ? null : $"O Windows não respondeu sobre {InventoryRules.Join(next.Missing)}. Tente Ferramentas → Reparar.";
        return new InventoryUpdate(next, changed, notice);
    }
}
