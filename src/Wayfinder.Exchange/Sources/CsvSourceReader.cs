using System.Text;

namespace Wayfinder.Exchange.Sources;

/// <summary>
/// Reads RFC 4180 delimited text (CSV, or TSV with a tab delimiter). Quoted fields may hold delimiters,
/// line breaks and doubled quotes. The text must be valid UTF-8 (a byte order mark is allowed): invalid
/// bytes reject the file rather than being replaced, because a replaced character is a silently changed
/// value. <see cref="Read"/> reads a whole file into a snapshot with one unnamed sheet; <see cref="ReadRows"/>
/// reads a row at a time, so a file of any length can be read without holding it.
/// </summary>
public static class CsvSourceReader
{
    private static readonly UTF8Encoding StrictUtf8 = new(encoderShouldEmitUTF8Identifier: false, throwOnInvalidBytes: true);

    public static RawBatchSnapshot Read(Stream stream, char delimiter = ',', SourceLimits? limits = null)
    {
        ArgumentNullException.ThrowIfNull(stream);
        limits ??= SourceLimits.Default;
        var bytes = SourceBytes.ReadAll(stream, limits);
        var rows = ReadRows(new MemoryStream(bytes), delimiter, limits).ToList();
        return new RawBatchSnapshot(RawBatchSnapshot.HashOf(bytes), [new RawSheet(null, rows)]);
    }

    /// <summary>
    /// The file's rows, read as they are enumerated. Every limit but <see cref="SourceLimits.MaxFileBytes"/>
    /// applies; a problem found partway through is thrown when that row is reached.
    /// </summary>
    public static IEnumerable<RawRow> ReadRows(Stream stream, char delimiter = ',', SourceLimits? limits = null)
    {
        ArgumentNullException.ThrowIfNull(stream);
        return new CsvParser(new CharReader(new StreamReader(stream, StrictUtf8, detectEncodingFromByteOrderMarks: false)), delimiter, limits ?? SourceLimits.Default).Parse();
    }

    /// <summary>Characters read one at a time, with one of lookahead, counting how many have been read.</summary>
    private sealed class CharReader(TextReader reader)
    {
        private readonly char[] _buffer = new char[65_536];
        private int _length;
        private int _next;

        /// <summary>How many characters have been read.</summary>
        public int Position { get; private set; }

        public bool AtEnd => !Fill();

        /// <summary>The next character, without reading it; only valid when not <see cref="AtEnd"/>.</summary>
        public char Peek => _buffer[_next];

        public char Read()
        {
            Position++;
            return _buffer[_next++];
        }

        /// <summary>Moves past a byte order mark at the start, without counting it as a character.</summary>
        public void SkipByteOrderMark()
        {
            if (!AtEnd && Peek == '\uFEFF')
            {
                _next++;
            }
        }

        private bool Fill()
        {
            if (_next < _length)
            {
                return true;
            }

            try
            {
                _length = reader.Read(_buffer, 0, _buffer.Length);
            }
            catch (DecoderFallbackException)
            {
                throw new SourceReadException("INVALID_ENCODING", "The file is not valid UTF-8 text.");
            }

            _next = 0;
            return _length > 0;
        }
    }

    private sealed class CsvParser(CharReader text, char delimiter, SourceLimits limits)
    {
        private readonly List<RawCell> _cells = [];
        private readonly StringBuilder _field = new();
        private int _rowsRead;
        private int _rowNumber = 1;
        private int _column = 1;

        public IEnumerable<RawRow> Parse()
        {
            text.SkipByteOrderMark();
            while (NextRow() is { } row)
            {
                yield return row;
            }
        }

        /// <summary>The next row with any cells, or null at the end of the text.</summary>
        private RawRow? NextRow()
        {
            while (!text.AtEnd)
            {
                var row = text.Peek == '"' && _field.Length == 0 ? ReadQuoted() : ReadUnquotedChar();
                if (row is not null)
                {
                    return row;
                }
            }

            return RowInProgress ? EndRow() : null;
        }

        /// <summary>Reads one character outside quotes, returning the row it ends, if it ends one.</summary>
        private RawRow? ReadUnquotedChar()
        {
            var c = text.Read();
            if (c == delimiter)
            {
                EndField();
            }
            else if (IsLineBreak(c))
            {
                return EndLine(c);
            }
            else
            {
                Append(c);
            }

            return null;
        }

        private RawRow? ReadQuoted()
        {
            var start = text.Position;
            text.Read();
            while (!text.AtEnd)
            {
                var c = text.Read();
                if (c != '"')
                {
                    Append(c);
                }
                else if (Consume('"'))
                {
                    Append('"');
                }
                else
                {
                    RequireFieldEnd();
                    return null;
                }
            }

            throw new SourceReadException("UNTERMINATED_QUOTE", $"A quoted field starting at character {start + 1} is never closed.");
        }

        private void RequireFieldEnd()
        {
            if (!AtFieldEnd)
            {
                throw new SourceReadException(
                    "TEXT_AFTER_QUOTE",
                    $"Row {_rowNumber}, column {_column} has text after its closing quote.");
            }
        }

        /// <summary>A row has started: some text, a cell, or a delimiter since the last line break.</summary>
        private bool RowInProgress => _field.Length > 0 || _cells.Count > 0 || _column > 1;

        /// <summary>At the end of the text, a line break or a delimiter: where a closing quote must be.</summary>
        private bool AtFieldEnd => text.AtEnd || IsLineBreak(text.Peek) || text.Peek == delimiter;

        private static bool IsLineBreak(char c) => c is '\r' or '\n';

        /// <summary>Moves past the next character if it is <paramref name="expected"/>.</summary>
        private bool Consume(char expected)
        {
            if (text.AtEnd || text.Peek != expected)
            {
                return false;
            }

            text.Read();
            return true;
        }

        /// <summary>Ends the row at a line break, treating CR LF as one break.</summary>
        private RawRow? EndLine(char lineBreak)
        {
            if (lineBreak == '\r')
            {
                _ = Consume('\n');
            }

            return EndRow();
        }

        private void Append(char c)
        {
            if (_field.Length >= limits.MaxCellLength)
            {
                throw new SourceReadException("CELL_TOO_LONG", $"Row {_rowNumber}, column {_column} is longer than {limits.MaxCellLength} characters.");
            }

            _field.Append(c);
        }

        private void EndField()
        {
            if (_field.Length > 0)
            {
                _cells.Add(new RawCell(_column, _field.ToString()));
                _field.Clear();
            }

            if (++_column > limits.MaxColumns)
            {
                throw new SourceReadException("TOO_MANY_COLUMNS", $"Row {_rowNumber} has more than {limits.MaxColumns} columns.");
            }
        }

        /// <summary>Ends the row, returning it unless it has no cells.</summary>
        private RawRow? EndRow()
        {
            EndField();
            RawRow? row = null;
            if (_cells.Count > 0)
            {
                if (_rowsRead++ >= limits.MaxRows)
                {
                    throw new SourceReadException("TOO_MANY_ROWS", $"The file has more than {limits.MaxRows} rows.");
                }

                row = new RawRow(_rowNumber, [.. _cells]);
                _cells.Clear();
            }

            _rowNumber++;
            _column = 1;
            return row;
        }
    }
}

/// <summary>Reads a whole stream into memory, refusing anything over <see cref="SourceLimits.MaxFileBytes"/>.</summary>
public static class SourceBytes
{
    public static byte[] ReadAll(Stream stream, SourceLimits limits)
    {
        using var buffer = new MemoryStream();
        var chunk = new byte[81_920];
        int read;
        while ((read = stream.Read(chunk, 0, chunk.Length)) > 0)
        {
            if (buffer.Length + read > limits.MaxFileBytes)
            {
                throw new SourceReadException("FILE_TOO_LARGE", $"The file is larger than {limits.MaxFileBytes} bytes.");
            }

            buffer.Write(chunk, 0, read);
        }

        return buffer.ToArray();
    }
}
