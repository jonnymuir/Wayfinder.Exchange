using System.Text;
using AwesomeAssertions;
using Wayfinder.Exchange.Onboarding;
using Wayfinder.Exchange.Sources;

namespace Wayfinder.Exchange.Tests.Onboarding;

/// <summary>An onboarding's extract files are read from disk a row at a time, each time they are needed.</summary>
public class ExtractFileTests
{
    private static FileInfo WriteFile(string text)
    {
        var path = Path.Combine(Directory.CreateTempSubdirectory("exchange-extract").FullName, "members.csv");
        File.WriteAllText(path, text, new UTF8Encoding(encoderShouldEmitUTF8Identifier: false));
        return new FileInfo(path);
    }

    [Fact]
    public void A_file_on_disk_is_named_by_the_hash_of_its_bytes_and_gives_its_rows_each_time_they_are_read()
    {
        var file = ExtractFile.Read("members", WriteFile("Member No\nJC0001\n"), ',', SourceLimits.Default);

        file.Hash.Should().Be(CsvSourceReader.Read(new MemoryStream(Encoding.UTF8.GetBytes("Member No\nJC0001\n"))).SourceFileHash);
        file.Rows().Select(row => row.Cells.Single().Value).Should().Equal("Member No", "JC0001");
        file.Rows().Should().HaveCount(2);
    }

    [Fact]
    public void A_file_that_changes_after_it_was_hashed_is_refused_when_it_is_read()
    {
        var path = WriteFile("Member No\nJC0001\n");
        var file = ExtractFile.Read("members", path, ',', SourceLimits.Default);
        File.WriteAllText(path.FullName, "Member No\nJC0002\n");

        FluentActions.Invoking(() => file.Rows().ToList()).Should().Throw<SourceReadException>().Which.Code.Should().Be("EXTRACT_CHANGED");
    }

    [Fact]
    public void A_workspace_extract_file_may_have_more_rows_than_an_upload()
    {
        var rows = SourceLimits.Default.MaxRows + 1;
        var text = new StringBuilder("Member No\n");
        for (var i = 0; i < rows; i++)
        {
            text.Append('M').Append(i).Append('\n');
        }

        var folder = WriteFile(text.ToString()).Directory!.FullName;
        File.WriteAllText(Path.Combine(folder, "workspace.yaml"), $"title: t\nexchange: {ExchangeVersion.Current}\n");
        File.WriteAllText(Path.Combine(folder, "onboarding.yaml"), "key: o\nversion: 1\nmapping: mapping.yaml\nfiles:\n  members: members.csv\n");

        Wayfinder.Exchange.Onboarding.Workspace.LoadExtract(Path.Combine(folder, "onboarding.yaml"), folder).Single().Rows().Count().Should().Be(rows + 1);
    }
}
