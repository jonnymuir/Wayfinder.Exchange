namespace Wayfinder.Exchange.Runtime;

/// <summary>Writes one kind of row to a binary stream and reads it back exactly.</summary>
internal interface IRowCodec<T>
{
    void Write(BinaryWriter writer, T row);

    T Read(BinaryReader reader);
}

/// <summary>
/// Rows written once, in order, then read back in that order as many times as needed. In memory for a
/// small run; for a large one, in a file in the run's <see cref="SpillFolder"/>, so a run holds only the
/// row it is working on.
/// </summary>
internal sealed class RowSpill<T> : IDisposable
{
    private readonly IRowCodec<T> _codec;
    private readonly List<T>? _memory;
    private readonly string? _path;
    private BinaryWriter? _writer;

    public RowSpill(IRowCodec<T> codec, SpillFolder? folder)
    {
        _codec = codec;
        if (folder is null)
        {
            _memory = [];
            return;
        }

        _path = folder.NewFile();
        _writer = new BinaryWriter(new BufferedStream(new FileStream(_path, FileMode.CreateNew, FileAccess.Write, FileShare.None), 1 << 16));
    }

    public int Count { get; private set; }

    public void Add(T row)
    {
        Count++;
        if (_memory is not null)
        {
            _memory.Add(row);
            return;
        }

        _codec.Write(_writer ?? throw new InvalidOperationException("Rows cannot be added once they have been read."), row);
    }

    /// <summary>Every row, in the order written. Once rows have been read, no more can be added.</summary>
    public IEnumerable<T> Read()
    {
        if (_memory is not null)
        {
            return _memory;
        }

        _writer?.Dispose();
        _writer = null;
        return ReadFile();
    }

    private IEnumerable<T> ReadFile()
    {
        using var reader = new BinaryReader(new BufferedStream(new FileStream(_path!, FileMode.Open, FileAccess.Read, FileShare.Read), 1 << 16));
        for (var i = 0; i < Count; i++)
        {
            yield return _codec.Read(reader);
        }
    }

    public void Dispose() => _writer?.Dispose();
}

/// <summary>
/// The folder a large run keeps its rows in while it works: a new folder in the system's temporary folder,
/// readable only by the user running it, removed with everything in it when the run is disposed. The rows
/// are the extract's own data, so they stay on this machine and last no longer than the run.
/// </summary>
internal sealed class SpillFolder : IDisposable
{
    private readonly DirectoryInfo _folder = Directory.CreateTempSubdirectory("wayfinder-exchange-run-");
    private int _files;

    public string Path => _folder.FullName;

    public string NewFile() => System.IO.Path.Combine(_folder.FullName, $"{_files++:D6}.rows");

    public void Dispose()
    {
        if (_folder.Exists)
        {
            _folder.Delete(recursive: true);
        }
    }
}
