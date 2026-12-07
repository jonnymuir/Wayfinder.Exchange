using Wayfinder.Exchange.Blueprints;

namespace Wayfinder.Exchange.Runtime;

/// <summary>
/// Writes the values a run produces, and reads them back as the same types with the same text: a decimal
/// keeps its scale, so 45.00 reads back as 45.00, and a row's values keep their order.
/// </summary>
internal static class ValueCodec
{
    private enum Tag : byte
    {
        Null, Text, Decimal, True, False, Date, Integer, Long, Double, DateTime, DateTimeOffset, List, Group, Guid,
    }

    /// <summary>How each type a run keeps is written: its tag, then its bytes.</summary>
    private static readonly Dictionary<Type, Action<BinaryWriter, object>> Writers = new()
    {
        [typeof(string)] = (w, v) => { w.Write((byte)Tag.Text); w.Write((string)v); },
        [typeof(decimal)] = (w, v) => { w.Write((byte)Tag.Decimal); w.Write((decimal)v); },
        [typeof(bool)] = (w, v) => w.Write((byte)((bool)v ? Tag.True : Tag.False)),
        [typeof(DateOnly)] = (w, v) => { w.Write((byte)Tag.Date); w.Write(((DateOnly)v).DayNumber); },
        [typeof(int)] = (w, v) => { w.Write((byte)Tag.Integer); w.Write((int)v); },
        [typeof(long)] = (w, v) => { w.Write((byte)Tag.Long); w.Write((long)v); },
        [typeof(double)] = (w, v) => { w.Write((byte)Tag.Double); w.Write((double)v); },
        [typeof(DateTime)] = (w, v) => { w.Write((byte)Tag.DateTime); w.Write(((DateTime)v).ToBinary()); },
        [typeof(DateTimeOffset)] = (w, v) => { w.Write((byte)Tag.DateTimeOffset); w.Write(((DateTimeOffset)v).Ticks); w.Write((short)((DateTimeOffset)v).Offset.TotalMinutes); },
        [typeof(Guid)] = (w, v) => { w.Write((byte)Tag.Guid); w.Write(((Guid)v).ToByteArray()); },
    };

    /// <summary>How each tag is read back, in tag order.</summary>
    private static readonly Func<BinaryReader, object?>[] Readers =
    [
        _ => null,
        r => r.ReadString(),
        r => r.ReadDecimal(),
        _ => true,
        _ => false,
        r => DateOnly.FromDayNumber(r.ReadInt32()),
        r => r.ReadInt32(),
        r => r.ReadInt64(),
        r => r.ReadDouble(),
        r => DateTime.FromBinary(r.ReadInt64()),
        r => new DateTimeOffset(r.ReadInt64(), TimeSpan.FromMinutes(r.ReadInt16())),
        ReadList,
        ReadGroup,
        r => new Guid(r.ReadBytes(16)),
    ];

    public static void Write(BinaryWriter writer, object? value)
    {
        if (value is null)
        {
            writer.Write((byte)Tag.Null);
        }
        else if (Writers.TryGetValue(value.GetType(), out var write))
        {
            write(writer, value);
        }
        else if (value is IReadOnlyDictionary<string, object?> group)
        {
            writer.Write((byte)Tag.Group);
            WriteGroup(writer, group);
        }
        else
        {
            writer.Write((byte)Tag.List);
            WriteList(writer, value as System.Collections.IEnumerable ?? throw new NotSupportedException($"A run cannot keep a value of type {value.GetType().Name}."));
        }
    }

    public static object? Read(BinaryReader reader)
    {
        var tag = reader.ReadByte();
        return tag < Readers.Length ? Readers[tag](reader) : throw new InvalidDataException($"Unknown value tag {tag}.");
    }

    public static void WriteGroup(BinaryWriter writer, IReadOnlyDictionary<string, object?> group)
    {
        writer.Write(group.Count);
        foreach (var (name, value) in group)
        {
            writer.Write(name);
            Write(writer, value);
        }
    }

    public static OrderedDictionary<string, object?> ReadGroup(BinaryReader reader)
    {
        var count = reader.ReadInt32();
        var group = new OrderedDictionary<string, object?>(count, StringComparer.Ordinal);
        for (var i = 0; i < count; i++)
        {
            group.Add(reader.ReadString(), Read(reader));
        }

        return group;
    }

    private static void WriteList(BinaryWriter writer, System.Collections.IEnumerable list)
    {
        var items = list.Cast<object?>().ToList();
        writer.Write(items.Count);
        items.ForEach(item => Write(writer, item));
    }

    private static List<object?> ReadList(BinaryReader reader) => [.. Enumerable.Range(0, reader.ReadInt32()).Select(_ => Read(reader))];

    public static void WriteText(BinaryWriter writer, string? text)
    {
        writer.Write(text is not null);
        if (text is not null)
        {
            writer.Write(text);
        }
    }

    public static string? ReadText(BinaryReader reader) => reader.ReadBoolean() ? reader.ReadString() : null;

    public static void WriteIssues(BinaryWriter writer, IReadOnlyList<SimulationIssue> issues)
    {
        writer.Write(issues.Count);
        foreach (var issue in issues)
        {
            writer.Write(issue.Code);
            writer.Write((byte)issue.Severity);
            writer.Write(issue.Message);
            WriteText(writer, issue.Column);
            WriteText(writer, issue.Cell);
            WriteText(writer, issue.RawValue);
        }
    }

    public static List<SimulationIssue> ReadIssues(BinaryReader reader) =>
        [.. Enumerable.Range(0, reader.ReadInt32()).Select(_ => new SimulationIssue(
            reader.ReadString(), (IssueSeverity)reader.ReadByte(), reader.ReadString(), ReadText(reader), ReadText(reader), ReadText(reader)))];

    public static void WriteCorrections(BinaryWriter writer, IReadOnlyList<SourceCorrection>? corrections)
    {
        writer.Write(corrections?.Count ?? -1);
        foreach (var correction in corrections ?? [])
        {
            writer.Write(correction.RowKey);
            writer.Write(correction.Column);
            WriteText(writer, correction.Value);
            writer.Write(correction.CorrectedBy);
            Write(writer, correction.CorrectedAt);
        }
    }

    public static List<SourceCorrection>? ReadCorrections(BinaryReader reader)
    {
        var count = reader.ReadInt32();
        return count < 0 ? null : [.. Enumerable.Range(0, count).Select(_ => new SourceCorrection(
            reader.ReadString(), reader.ReadString(), ReadText(reader), reader.ReadString(), (DateTimeOffset)Read(reader)!))];
    }
}

/// <summary>A source row as a run decided it.</summary>
internal sealed class SimulatedRowCodec : IRowCodec<SimulatedRow>
{
    public static readonly SimulatedRowCodec Instance = new();

    public void Write(BinaryWriter writer, SimulatedRow row)
    {
        writer.Write(row.RowKey);
        writer.Write(row.SourceRow);
        writer.Write((byte)row.Status);
        ValueCodec.WriteText(writer, row.AggregateKey);
        ValueCodec.WriteGroup(writer, row.Values);
        ValueCodec.WriteIssues(writer, row.Issues);
        ValueCodec.WriteCorrections(writer, row.Corrections);
    }

    public SimulatedRow Read(BinaryReader reader) => new(
        reader.ReadString(), reader.ReadInt32(), (RowStatus)reader.ReadByte(), ValueCodec.ReadText(reader),
        ValueCodec.ReadGroup(reader), ValueCodec.ReadIssues(reader), ValueCodec.ReadCorrections(reader));
}
