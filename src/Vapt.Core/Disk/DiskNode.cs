namespace Vapt.Core.Disk;

public enum NodeKind : byte
{
    Directory,
    File,
    /// <summary>Espaço livre do volume (só na raiz, opcional).</summary>
    FreeSpace,
}

/// <summary>
/// Nó da árvore de espaço. Escrito por uma thread de varredura por pasta e lido pela interface
/// ao mesmo tempo: os filhos são publicados de uma vez (array novo) e o tamanho só muda
/// via Interlocked, então a interface sempre vê um estado coerente, só incompleto.
/// </summary>
public sealed class DiskNode
{
    // São milhões de nós: só pasta tem filhos e contagem, a data cabe em 4 bytes e o nome fica compacto.
    private sealed class Folder
    {
        public long Files;
        public DiskNode[] Children = [];
    }

    private readonly byte[] _name;
    private readonly Folder? _folder;
    private long _size;
    private uint _modified;
    private byte _flags;

    public DiskNode(string name, NodeKind kind, DiskNode? parent, long size = 0)
    {
        _name = CompactName.From(name);
        Kind = kind;
        Parent = parent;
        _size = size;
        _folder = kind == NodeKind.Directory ? new Folder() : null;
    }

    public string Name => CompactName.Text(_name);

    public NodeKind Kind { get; }

    public DiskNode? Parent { get; }

    /// <summary>Data da última mudança, em segundos (de 1970 a 2106).</summary>
    public DateTime Modified
    {
        get => _modified == 0 ? default : DateTime.UnixEpoch.AddSeconds(_modified);
        init => _modified = (uint)Math.Clamp((value.ToUniversalTime() - DateTime.UnixEpoch).TotalSeconds, 0, uint.MaxValue);
    }

    public bool IsDirectory => Kind == NodeKind.Directory;

    /// <summary>Tamanho total (para pastas, a soma de tudo encontrado até agora).</summary>
    public long Size => Volatile.Read(ref _size);

    /// <summary>Quantidade de arquivos dentro (recursivo).</summary>
    public long FileCount => _folder is { } f ? Volatile.Read(ref f.Files) : Kind == NodeKind.File ? 1 : 0;

    public DiskNode[] Children => _folder is { } f ? Volatile.Read(ref f.Children) : [];

    /// <summary>A pasta já foi listada (as subpastas podem ainda estar sendo lidas).</summary>
    public bool Listed
    {
        get => (_flags & 1) != 0;
        private set => _flags = (byte)(value ? _flags | 1 : _flags & ~1);
    }

    /// <summary>Não foi possível abrir (sem permissão etc.).</summary>
    public bool Denied
    {
        get => (_flags & 2) != 0;
        internal set => _flags = (byte)(value ? _flags | 2 : _flags & ~2);
    }

    internal void Publish(DiskNode[] children)
    {
        Volatile.Write(ref _folder!.Children, children);
        Listed = true;
    }

    /// <summary>Soma tamanho e contagem neste nó e em todos acima.</summary>
    internal void AddUp(long bytes, long files)
    {
        for (var n = this; n is not null; n = n.Parent)
        {
            Interlocked.Add(ref n._size, bytes);
            if (n._folder is { } f)
            {
                Interlocked.Add(ref f.Files, files);
            }
        }
    }

    /// <summary>Tira um nó da árvore (depois de apagá-lo do disco).</summary>
    public void Remove(DiskNode child)
    {
        var current = Children;
        var next = current.Where(c => !ReferenceEquals(c, child)).ToArray();
        if (next.Length == current.Length)
        {
            return;
        }

        Volatile.Write(ref _folder!.Children, next);
        AddUp(-child.Size, -child.FileCount);
    }

    public string FullPath
    {
        get
        {
            if (Parent is null)
            {
                return Name;
            }

            var parts = new Stack<string>();
            for (var n = this; n is not null; n = n.Parent)
            {
                parts.Push(n.Name);
            }

            return Path.Combine([.. parts]);
        }
    }

    public string Extension => Kind == NodeKind.File ? Path.GetExtension(Name).ToLowerInvariant() : "";

    public override string ToString() => $"{Name} ({Bytes.Format(Size)})";
}

/// <summary>
/// Nome de arquivo em UTF-8, com os repetidos ("index.js", "package.json") guardados uma vez só. Nome
/// com caractere fora do comum (surrogate, às vezes solto) fica em UTF-16, para voltar idêntico: é ele
/// que vai para o disco na hora de apagar.
/// </summary>
internal static class CompactName
{
    private const byte Utf16Mark = 0xFF; // nunca aparece em UTF-8
    private static readonly byte[]?[] Recent = new byte[]?[1 << 14];

    public static byte[] From(string name)
    {
        if (name.AsSpan().IndexOfAnyInRange('\uD800', '\uDFFF') >= 0)
        {
            var wide = new byte[1 + (name.Length * 2)];
            wide[0] = Utf16Mark;
            System.Runtime.InteropServices.MemoryMarshal.AsBytes(name.AsSpan()).CopyTo(wide.AsSpan(1));
            return wide;
        }

        Span<byte> buffer = name.Length <= 340 ? stackalloc byte[1024] : new byte[name.Length * 3];
        ReadOnlySpan<byte> utf8 = buffer[..System.Text.Encoding.UTF8.GetBytes(name, buffer)];
        var hash = new HashCode();
        hash.AddBytes(utf8);
        ref var slot = ref Recent[hash.ToHashCode() & (Recent.Length - 1)];
        if (Volatile.Read(ref slot) is { } known && utf8.SequenceEqual(known))
        {
            return known;
        }

        var bytes = utf8.ToArray();
        Volatile.Write(ref slot, bytes);
        return bytes;
    }

    public static string Text(byte[] name) =>
        name.Length > 0 && name[0] == Utf16Mark
            ? new string(System.Runtime.InteropServices.MemoryMarshal.Cast<byte, char>(name.AsSpan(1)))
            : System.Text.Encoding.UTF8.GetString(name);

    /// <summary>Depois da varredura, a tabela não segura nomes dela.</summary>
    public static void Forget() => Array.Clear(Recent);
}
