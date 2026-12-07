using System.Text.Json;

namespace Wayfinder.Exchange.Onboarding;

/// <summary>
/// Reads the target rows of a <c>result.json</c> a row at a time, with the table each is in, so a result of
/// any size is read without holding it. Everything else in the file, the source rows included, is passed over.
/// The file is read into a buffer that grows only if one row is larger than it.
/// </summary>
internal sealed class ResultTargetRows
{
    private readonly Stream _stream;
    private readonly Place _place = new();
    private byte[] _buffer = new byte[1 << 16];
    private int _length;
    private bool _final;
    private JsonReaderState _state;

    private ResultTargetRows(Stream stream) => _stream = stream;

    /// <summary>Where the reading is: in the targets, which table, whether in its rows, and whether the result has ended.</summary>
    private sealed class Place
    {
        public bool InTargets { get; set; }

        public bool InRows { get; set; }

        public bool ExpectTable { get; set; }

        public string Table { get; set; } = "";

        public bool Done { get; set; }
    }

    public static IEnumerable<(string Table, JsonElement Row)> Read(Stream stream) => new ResultTargetRows(stream).Rows();

    private IEnumerable<(string Table, JsonElement Row)> Rows()
    {
        while (!_place.Done)
        {
            Fill();
            var rows = new List<(string, JsonElement)>();
            var consumed = Chunk(rows);
            foreach (var row in rows)
            {
                yield return row;
            }

            Shift(consumed);
        }
    }

    private void Fill()
    {
        if (_final || _length == _buffer.Length)
        {
            return;
        }

        var read = _stream.Read(_buffer, _length, _buffer.Length - _length);
        _length += read;
        _final = read == 0;
    }

    /// <summary>Keeps what was not read for the next pass, growing the buffer when a row will not fit in it.</summary>
    private void Shift(int consumed)
    {
        if (consumed > 0)
        {
            Buffer.BlockCopy(_buffer, consumed, _buffer, 0, _length - consumed);
            _length -= consumed;
        }
        else if (Truncated)
        {
            throw new JsonException("The result ends partway through.");
        }
        else if (_length == _buffer.Length)
        {
            Array.Resize(ref _buffer, _buffer.Length * 2);
        }
    }

    /// <summary>The file has ended but the result has not.</summary>
    private bool Truncated => _final && !_place.Done;

    /// <summary>Reads what it can of the buffer: each whole target row is parsed; a row not yet whole waits for more.</summary>
    /// <returns>How many bytes were read.</returns>
    private int Chunk(List<(string, JsonElement)> rows)
    {
        var reader = new Utf8JsonReader(_buffer.AsSpan(0, _length), _final, _state);
        while (!_place.Done && Next(ref reader, rows))
        {
        }

        _state = reader.CurrentState;
        return (int)reader.BytesConsumed;
    }

    /// <summary>Reads one token, or one whole target row; false when the buffer runs out first.</summary>
    private bool Next(ref Utf8JsonReader reader, List<(string, JsonElement)> rows)
    {
        var before = reader;
        if (!reader.Read())
        {
            return false;
        }

        if (!IsRow(ref reader))
        {
            Track(ref reader);
            return true;
        }

        var probe = reader;
        if (!probe.TrySkip())
        {
            reader = before;
            return false;
        }

        using var row = JsonDocument.ParseValue(ref reader);
        rows.Add((_place.Table, row.RootElement.Clone()));
        return true;
    }

    /// <summary>A target row starts: an object inside a table's rows.</summary>
    private bool IsRow(ref Utf8JsonReader reader) =>
        _place.InRows && reader.TokenType == JsonTokenType.StartObject && reader.CurrentDepth == 4;

    private void Track(ref Utf8JsonReader reader)
    {
        switch (reader.TokenType)
        {
            case JsonTokenType.PropertyName when reader.CurrentDepth == 1:
                _place.InTargets = reader.ValueTextEquals("targets"u8);
                break;
            case JsonTokenType.PropertyName when reader.CurrentDepth == 3 && _place.InTargets:
                _place.ExpectTable = reader.ValueTextEquals("table"u8);
                _place.InRows = reader.ValueTextEquals("rows"u8);
                break;
            case JsonTokenType.String when _place.ExpectTable:
                _place.Table = reader.GetString()!;
                _place.ExpectTable = false;
                break;
            case JsonTokenType.EndArray when reader.CurrentDepth == 3:
                _place.InRows = false;
                break;
            case JsonTokenType.EndObject when reader.CurrentDepth == 0:
                _place.Done = true;
                break;
        }
    }
}
