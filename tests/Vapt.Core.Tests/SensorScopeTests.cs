using System.Diagnostics;
using Vapt.Core.Perf;

namespace Vapt.Core.Tests;

/// <summary>O SensorHub é um só por processo: os testes que o ligam não podem rodar juntos.</summary>
[CollectionDefinition("SensorHub")]
public class SensorHubCollection;

[Collection("SensorHub")]
public class SensorScopeTests
{
    private static readonly TimeSpan S1 = TimeSpan.FromSeconds(1), S2 = TimeSpan.FromSeconds(2), S5 = TimeSpan.FromSeconds(5);

    private const SensorScope CpuGpu = SensorScope.Cpu | SensorScope.Gpu;

    [Fact]
    public void Effective_is_union_of_scopes_and_shortest_interval()
    {
        Assert.Equal(((SensorScope)0, S1), SensorPolicy.Effective([]));
        Assert.Equal((CpuGpu, S2), SensorPolicy.Effective([(CpuGpu, S2)]));
        Assert.Equal((SensorScope.All, S1), SensorPolicy.Effective([(CpuGpu, S2), (SensorScope.All, S1)]));
        Assert.Equal((CpuGpu | SensorScope.Memory, S2), SensorPolicy.Effective([(SensorScope.Memory, S5), (CpuGpu, S2)]));
    }

    [Theory]
    [InlineData(1, false, false, 1)]
    [InlineData(1, false, true, 2)]
    [InlineData(1, true, false, 5)]
    [InlineData(2, true, true, 5)]
    [InlineData(15, true, true, 15)] // o limite nunca acelera ninguém
    public void Leases_slow_down_in_background_and_on_battery(int asked, bool background, bool battery, int expected) =>
        Assert.Equal((SensorScope.Cpu, TimeSpan.FromSeconds(expected)),
            SensorPolicy.Plan([(SensorScope.Cpu, TimeSpan.FromSeconds(asked))], legacy: 0, background, battery));

    /// <summary>O overlay e o stress rodam com o Vapt minimizado e continuam lendo tudo a cada 1 s.</summary>
    [Fact]
    public void Legacy_users_keep_everything_at_one_second()
    {
        Assert.Equal((SensorScope.All, S1), SensorPolicy.Plan([(SensorScope.Cpu, S5)], legacy: 1, background: true, battery: true));
        Assert.Equal((SensorScope.All, S1), SensorPolicy.Plan([], legacy: 2, background: true, battery: true));
        Assert.Equal((SensorScope)0, SensorPolicy.Plan([], legacy: 0, background: false, battery: false).Scope);
    }

    [Fact]
    public void Computer_enables_only_what_the_scope_asks_for()
    {
        var home = new ComputerOptions(CpuGpu | SensorScope.Memory);
        Assert.True(home.IsCpuEnabled && home.IsGpuEnabled && home.IsMemoryEnabled);
        Assert.False(home.IsStorageEnabled || home.IsMotherboardEnabled || home.IsControllerEnabled);

        var all = new ComputerOptions(SensorScope.All);
        Assert.True(all.IsCpuEnabled && all.IsGpuEnabled && all.IsMemoryEnabled && all.IsMotherboardEnabled && all.IsStorageEnabled && all.IsControllerEnabled);
        Assert.Equal(default, new ComputerOptions(0));
    }

    [Fact]
    public void Disposing_a_lease_twice_releases_once()
    {
        using var other = SensorHub.Acquire(SensorScope.Memory, S2);
        var lease = SensorHub.Acquire(SensorScope.Cpu, S1);
        Assert.Equal(2, SensorHub.Users.Leases);
        lease.Dispose();
        lease.Dispose();
        Assert.Equal((1, 0), SensorHub.Users);
    }

    [Fact]
    public void Legacy_release_never_releases_a_lease()
    {
        using var lease = SensorHub.Acquire(SensorScope.Memory);
        SensorHub.Release();
        Assert.Equal((1, 0), SensorHub.Users);
        SensorHub.Acquire();
        lease.Dispose();
        Assert.Equal((0, 1), SensorHub.Users);
        SensorHub.Release();
        Assert.Equal((0, 0), SensorHub.Users);
    }

    [Fact]
    public void Interval_must_be_positive()
    {
        Assert.Throws<ArgumentOutOfRangeException>(() => SensorHub.Acquire(SensorScope.Cpu, TimeSpan.Zero));
        Assert.Throws<ArgumentOutOfRangeException>(() => SensorHub.Acquire(SensorScope.Cpu, Timeout.InfiniteTimeSpan));
        Assert.Equal((0, 0), SensorHub.Users);
    }

    [Fact]
    public void Leases_from_many_threads_are_all_released()
    {
        using var keep = SensorHub.Acquire(SensorScope.Memory, S5);
        Parallel.For(0, 200, i =>
        {
            var l = SensorHub.Acquire(SensorScope.Memory, S5);
            Parallel.Invoke(l.Dispose, l.Dispose);
        });
        Assert.Equal((1, 0), SensorHub.Users);
    }

    [Fact]
    public async Task Readings_follow_the_scope_without_waiting_for_the_interval()
    {
        using var memory = SensorHub.Acquire(SensorScope.Memory, TimeSpan.FromMinutes(1));
        await Until(() => Kinds().SetEquals(["Memória"]));
        Assert.All(SensorHub.Readings, r => Assert.NotEqual("", r.Id));
        Assert.Equal(SensorHub.Readings.Count, SensorHub.Readings.Select(r => r.Id).Distinct().Count());

        using (SensorHub.Acquire(SensorScope.Cpu, TimeSpan.FromMinutes(1)))
        {
            await Until(() => Kinds().SetEquals(["Memória", "Processador"]));
        }

        // O que saiu do escopo some, não fica congelado.
        await Until(() => Kinds().SetEquals(["Memória"]));

        // E um usuário antigo ainda recebe leituras a cada segundo, com a GPU (que liga e desliga mais de uma vez).
        var n = 0;
        void Count() => Interlocked.Increment(ref n);
        SensorHub.Updated += Count;
        for (var round = 0; round < 2; round++)
        {
            SensorHub.Acquire();
            try
            {
                await Until(() => Kinds().Contains("Processador") && (!Nvml.Available || Kinds().Contains("Placa de vídeo")));
                Volatile.Write(ref n, 0);
                await Until(() => Volatile.Read(ref n) >= 3);
            }
            finally
            {
                SensorHub.Release();
            }

            await Until(() => Kinds().SetEquals(["Memória"]));
        }

        SensorHub.Updated -= Count;
    }

    [Fact]
    public async Task Stops_when_idle_and_restarts_after_a_fault()
    {
        Assert.Equal(TimeSpan.FromSeconds(15), SensorHub.IdleTimeout);
        SensorHub.IdleTimeout = S1;
        try
        {
            await Until(() => !SensorHub.Ready); // de um teste anterior
            using (SensorHub.Acquire(SensorScope.Memory, S1))
            {
                await Until(() => SensorHub.Ready);
            }

            await Until(() => !SensorHub.Ready);
            Assert.Empty(SensorHub.Readings);

            using (SensorHub.Acquire(SensorScope.Memory, S1))
            {
                await Until(() => SensorHub.Ready);
                void Break() => throw new InvalidOperationException("teste");
                SensorHub.Updated += Break;
                await Until(() => !SensorHub.Ready);
                SensorHub.Updated -= Break;
                Assert.Empty(SensorHub.Readings);

                // O próximo que pedir religa.
                using var next = SensorHub.Acquire(SensorScope.Memory, S1);
                await Until(() => SensorHub.Ready);
            }
        }
        finally
        {
            SensorHub.IdleTimeout = TimeSpan.FromSeconds(15);
        }
    }

    private static HashSet<string> Kinds() => [.. SensorHub.Readings.Select(r => r.HardwareKind)];

    private static async Task Until(Func<bool> ok)
    {
        var sw = Stopwatch.StartNew();
        while (!ok())
        {
            Assert.True(sw.Elapsed < TimeSpan.FromSeconds(30), "Não aconteceu em 30 s: " + string.Join(", ", Kinds()));
            await Task.Delay(50);
        }
    }
}
