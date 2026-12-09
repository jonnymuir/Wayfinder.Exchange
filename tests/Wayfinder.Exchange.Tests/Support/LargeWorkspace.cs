using System.Globalization;
using System.Text;

namespace Wayfinder.Exchange.Tests.Support;

/// <summary>
/// A synthetic workspace with an extract over 20MB, written to a temporary folder: 30,000 members, each with 40
/// payments. An override names a payment of the last member and a worked example a member near the end, so a
/// sample must reach past its first members to hold them. Every value is made up.
/// </summary>
public static class LargeWorkspace
{
    public const int Members = 30_000;
    public const int PaymentsEach = 40;
    public const string Onboarding = "onboardings/large/onboarding.yaml";

    public static string Write()
    {
        var root = Directory.CreateTempSubdirectory("exchange-large").FullName;
        var folder = Path.Combine(root, "onboardings", "large");
        Directory.CreateDirectory(Path.Combine(folder, "extract"));
        WriteYaml(root, folder);
        WriteExtract(Path.Combine(folder, "extract"));
        return root;
    }

    private static void WriteYaml(string root, string folder)
    {
        File.WriteAllText(Path.Combine(root, "workspace.yaml"), $"title: A large synthetic extract\nexchange: {ExchangeVersion.Current}\n");
        File.WriteAllText(Path.Combine(root, "source.yaml"), """
            key: large
            version: 1
            files:
              members:
                key: memberNo
                columns:
                  memberNo: { header: Member No }
                  surname:  { header: Surname }
              payments:
                key: receiptNo
                belongsTo: { members: memberNo }
                columns:
                  receiptNo: { header: Receipt No }
                  memberNo:  { header: Member No }
                  amount:    { header: Amount, type: Decimal }
            """);
        File.WriteAllText(Path.Combine(root, "mapping.yaml"), """
            key: large-to-new-system
            version: 1
            source: source.yaml
            targets:
              people:
                from: members
                key: member_number
                columns:
                  member_number: memberNo
                  last_name:     surname
              payments:
                from: payments
                key: receipt_number
                columns:
                  receipt_number: receiptNo
                  person:         people(memberNo)
                  amount:         amount
            """);
        File.WriteAllText(Path.Combine(folder, "onboarding.yaml"), $"""
            key: large
            version: 1
            mapping: ../../mapping.yaml
            files:
              members: members.csv
              payments: payments.csv
            overrides:
              - {"{"} file: payments, key: R{Members * PaymentsEach}, column: amount, value: '1.00', reason: A test override., by: tester, on: 2026-12-07 {"}"}
            controls:
              - {"{"} name: Payments, rows: payments, expect: {Members * PaymentsEach} {"}"}
            examples:
              - name: A member near the end
                source: {"{"} members: M{Members - 5} {"}"}
                expect:
                  people: {"{"} last_name: Surname{Members - 5} {"}"}
            """);
    }

    private static void WriteExtract(string folder)
    {
        var members = new StringBuilder("Member No,Surname\n");
        var payments = new StringBuilder("Receipt No,Member No,Amount\n");
        for (var m = 1; m <= Members; m++)
        {
            members.Append(CultureInfo.InvariantCulture, $"M{m},Surname{m}\n");
            for (var p = 1; p <= PaymentsEach; p++)
            {
                payments.Append(CultureInfo.InvariantCulture, $"R{((m - 1) * PaymentsEach) + p},M{m},45.00\n");
            }
        }

        File.WriteAllText(Path.Combine(folder, "members.csv"), members.ToString());
        File.WriteAllText(Path.Combine(folder, "payments.csv"), payments.ToString());
    }
}
