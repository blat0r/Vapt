using System.Text.Json;

namespace Vapt.Core.Data;

/// <summary>Resultado de uma leitura: valor, se o arquivo estava danificado e para onde foi movido.</summary>
public sealed record ReadResult<T>(T? Value, bool Corrupt, string? QuarantinedTo) where T : class;

/// <summary>
/// Acesso seguro aos JSON em %LOCALAPPDATA%\Vapt, que mais de um processo (Vapt 1 e Vapt 2)
/// pode usar: trava entre processos, gravação atômica e quarentena de arquivo danificado.
/// </summary>
public static class SharedData
{
    public const string MutexName = @"Local\Vapt.Data";

    private static readonly TimeSpan DefaultTimeout = TimeSpan.FromSeconds(10);

    /// <summary>Pega a trava global dos dados. Deve ser liberada (Dispose) na mesma thread.</summary>
    public static IDisposable Lock(TimeSpan? timeout = null)
    {
        Mutex mutex;
        try
        {
            mutex = NamedMutex.Create(MutexName, out _);
        }
        catch (UnauthorizedAccessException ex)
        {
            Log.Error("Sem permissão para abrir a trava dos dados.", ex);
            throw new TimeoutException("Não deu para travar os dados do Vapt (permissão).");
        }

        try
        {
            try
            {
                if (!mutex.WaitOne(timeout ?? DefaultTimeout))
                {
                    throw new TimeoutException("Não foi possível obter a trava dos dados do Vapt a tempo.");
                }
            }
            catch (AbandonedMutexException)
            {
                // O dono anterior morreu sem soltar; a trava agora é nossa.
                Log.Warn("Trava dos dados estava abandonada por outro processo; assumida.");
            }
        }
        catch
        {
            mutex.Dispose();
            throw;
        }

        return new Releaser(mutex);
    }

    /// <summary>
    /// Lê um JSON. Arquivo ausente devolve Value nulo; JSON danificado é movido para quarentena.
    /// Erros de IO ou de acesso (arquivo travado ou ilegível) são registrados e relançados:
    /// nunca viram "vazio", para quem lê-e-regrava não sobrescrever dados bons.
    /// </summary>
    public static ReadResult<T> Read<T>(string path, JsonSerializerOptions? options = null) where T : class
    {
        try
        {
            if (!File.Exists(path))
            {
                // Um File.Replace interrompido pode deixar só o .bak: recupera em vez de ler como "vazio".
                var bak = path + ".bak";
                if (!File.Exists(bak))
                {
                    return new ReadResult<T>(null, false, null);
                }

                Log.Warn($"{path} sumiu; restaurando a cópia {bak}.");
                File.Copy(bak, path);
            }

            string json;
            using (var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete))
            using (var reader = new StreamReader(stream))
            {
                json = reader.ReadToEnd();
            }

            try
            {
                return new ReadResult<T>(JsonSerializer.Deserialize<T>(json, options), false, null);
            }
            catch (JsonException ex)
            {
                return Quarantine<T>(path, ex);
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            Log.Error($"Falha ao ler {path}", ex);
            throw;
        }
    }

    /// <summary>Lista vazia só se o arquivo não existe ou estava danificado (e foi para quarentena); erros de IO são relançados.</summary>
    public static List<T> ReadList<T>(string path, JsonSerializerOptions? options = null) =>
        Read<List<T>>(path, options).Value ?? [];

    public static void Write<T>(string path, T value, JsonSerializerOptions? options = null)
    {
        var dir = Path.GetDirectoryName(path);
        if (!string.IsNullOrEmpty(dir))
        {
            Directory.CreateDirectory(dir);
        }

        var tmp = path + ".tmp";
        using (var stream = new FileStream(tmp, FileMode.Create, FileAccess.Write, FileShare.None))
        {
            JsonSerializer.Serialize(stream, value, options);
            stream.Flush(flushToDisk: true);
        }

        if (File.Exists(path))
        {
            try
            {
                File.Replace(tmp, path, path + ".bak");
            }
            catch (IOException)
            {
                // Erro 1177: o original já virou .bak e o novo não entrou. Devolve o .bak ao lugar.
                if (!File.Exists(path) && File.Exists(path + ".bak"))
                {
                    File.Move(path + ".bak", path);
                }

                throw;
            }
        }
        else
        {
            File.Move(tmp, path);
        }
    }

    private static ReadResult<T> Quarantine<T>(string path, JsonException cause) where T : class
    {
        var dir = Path.GetDirectoryName(path) ?? ".";
        var baseName = $"{Path.GetFileNameWithoutExtension(path)}.corrupt-{DateTime.Now:yyyyMMdd-HHmmss}";
        var target = Path.Combine(dir, baseName + ".json");
        try
        {
            // Nunca sobrescreve evidência: em colisão no mesmo segundo, acrescenta -1, -2...
            for (var i = 1; File.Exists(target); i++)
            {
                target = Path.Combine(dir, $"{baseName}-{i}.json");
            }

            File.Move(path, target);
            Log.Error($"JSON danificado em {path}; movido para {target}", cause);
            return new ReadResult<T>(null, true, target);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            Log.Error($"JSON danificado em {path} e não foi possível movê-lo", ex);
            return new ReadResult<T>(null, true, null);
        }
    }

    private sealed class Releaser(Mutex mutex) : IDisposable
    {
        private Mutex? _mutex = mutex;

        public void Dispose()
        {
            var m = Interlocked.Exchange(ref _mutex, null);
            if (m is null)
            {
                return;
            }

            try
            {
                m.ReleaseMutex();
            }
            finally
            {
                m.Dispose();
            }
        }
    }
}
