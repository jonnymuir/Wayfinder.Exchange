using System.Text;

namespace Wayfinder.Exchange.Sources;

/// <summary>
/// Reads RFC 4180 delimited text (CSV, or TSV with a tab delimiter) into a snapshot with one
/// unnamed sheet. Quoted fields may hold delimiters, line breaks and doubled quotes. The text must
/// be valid UTF-8 (a byte order mark is allowed): invalid bytes reject the file rather than being
/// replaced, because a replaced character is a silently changed value.
/// </summary>
public static class CsvSourceReader
{
    private static readonly UTF8Encoding StrictUtf8 = new(encoderShouldEmitUTF8Identifier: false, throwOnInvalidBytes: true);

    public static RawBatchSnapshot Read(Stream stream, char delimiter = ',', SourceLimits? limits = null)
    {
        ArgumentNullException.ThrowIfNull(stream);
        limits ??= SourceLimits.Default;
        var bytes = SourceBytes.ReadAll(stream, limits);
        string text;
        try
        {
            text = StrictUtf8.GetString(bytes);
        }
        catch (DecoderFallbackException)
        {
            throw new SourceReadException("INVALID_ENCODING", "The file is not valid UTF-8 text.");
        }

        if (text.Length > 0 && text[0] == '﻿')
        {
            text = text[1..];
        }

        var rows = new CsvParser(text, delimiter, limits).Parse();
        return new RawBatchSnapshot(RawBatchSnapshot.HashOf(bytes), [new RawSheet(null, rows)]);
    }

    private sealed class CsvParser(string text, char delimiter, SourceLimits limits)
    {
        private readonly List<RawRow> _rows = [];
        private readonly List<RawCell> _cells = [];
        private readonly StringBuilder _field = new();
        private int _position;
        private int _rowNumber = 1;
        private int _column = 1;

        public List<RawRow> Parse()
        {
            while (_position < text.Length)
            {
                if (text[_position] == '"' && _field.Length == 0)
                {
                    ReadQuoted();
                }
                else
                {
                    ReadUnquotedChar();
                }
            }

            if (_field.Length > 0 || _cells.Count > 0 || _column > 1)
            {
                EndRow();
            }

            return _rows;
        }

        private void ReadUnquotedChar()
        {
            var c = text[_position++];
            if (c == delimiter)
            {
                EndField();
            }
            else if (c == '\r' || c == '\n')
            {
                if (c == '\r' && _position < text.Length && text[_position] == '\n')
                {
                    _position++;
                }

                EndRow();
            }
            else
            {
                Append(c);
            }
        }

        private void ReadQuoted()
        {
            var start = _position++;
            while (_position < text.Length)
            {
                var c = text[_position++];
                if (c != '"')
                {
                    Append(c);
                }
                else if (_position < text.Length && text[_position] == '"')
                {
                    Append('"');
                    _position++;
                }
                else
                {
                    RequireFieldEnd();
                    return;
                }
            }

            throw new SourceReadException("UNTERMINATED_QUOTE", $"A quoted field starting at character {start + 1} is never closed.");
        }

        private void RequireFieldEnd()
        {
            if (_position < text.Length && text[_position] is not ('\r' or '\n') && text[_position] != delimiter)
            {
                throw new SourceReadException(
                    "TEXT_AFTER_QUOTE",
                    $"Row {_rowNumber}, column {_column} has text after its closing quote.");
            }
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

        private void EndRow()
        {
            EndField();
            if (_cells.Count > 0)
            {
                if (_rows.Count >= limits.MaxRows)
                {
                    throw new SourceReadException("TOO_MANY_ROWS", $"The file has more than {limits.MaxRows} rows.");
                }

                _rows.Add(new RawRow(_rowNumber, [.. _cells]));
                _cells.Clear();
            }

            _rowNumber++;
            _column = 1;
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
