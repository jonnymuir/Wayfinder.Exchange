using System.Text;
using Wayfinder.Exchange.Excel;
using Wayfinder.Exchange.Runtime;
using Wayfinder.Exchange.Sources;

namespace Wayfinder.Exchange.Tests.Support;

public static class Simulate
{
    public static SimulationResult Csv(string blueprintYaml, string csv) =>
        BatchSimulator.Simulate(blueprintYaml, CsvSourceReader.Read(new MemoryStream(Encoding.UTF8.GetBytes(csv))));

    public static SimulationResult Xlsx(string blueprintYaml, byte[] workbook) =>
        BatchSimulator.Simulate(blueprintYaml, XlsxSourceReader.Read(new MemoryStream(workbook)));

    public static SimulatedRow Row(this SimulationResult result, string rowKey) =>
        result.RecordSets.SelectMany(r => r.Rows).Single(r => r.RowKey == rowKey);

    public static IEnumerable<string> Codes(this SimulatedRow row) => row.Issues.Select(i => i.Code);
}
