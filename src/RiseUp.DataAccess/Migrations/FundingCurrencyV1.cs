namespace RiseUp.DataAccess.Migrations;

/// <summary>Frozen one-time funding conversion. Existing commerce amounts already use taka.</summary>
internal static class FundingCurrencyV1
{
    internal const string ConvertToTaka = """
        UPDATE Startups SET FundingGoalUsd = ROUND(FundingGoalUsd * 120, 2);
        UPDATE InvestorProfiles SET TicketMinUsd = ROUND(TicketMinUsd * 120, 2), TicketMaxUsd = ROUND(TicketMaxUsd * 120, 2);
        UPDATE PitchPackages SET AskAmountUsd = ROUND(AskAmountUsd * 120, 2), ValuationUsd = ROUND(ValuationUsd * 120, 2), MinTicketUsd = ROUND(MinTicketUsd * 120, 2);
        """;

    internal const string ConvertToDollars = """
        UPDATE Startups SET FundingGoalBdt = ROUND(FundingGoalBdt / 120.0, 2);
        UPDATE InvestorProfiles SET TicketMinBdt = ROUND(TicketMinBdt / 120.0, 2), TicketMaxBdt = ROUND(TicketMaxBdt / 120.0, 2);
        UPDATE PitchPackages SET AskAmountBdt = ROUND(AskAmountBdt / 120.0, 2), ValuationBdt = ROUND(ValuationBdt / 120.0, 2), MinTicketBdt = ROUND(MinTicketBdt / 120.0, 2);
        """;

    internal const string RenameSqliteColumns = """
        ALTER TABLE Startups RENAME COLUMN FundingGoalUsd TO FundingGoalBdt;
        ALTER TABLE InvestorProfiles RENAME COLUMN TicketMinUsd TO TicketMinBdt;
        ALTER TABLE InvestorProfiles RENAME COLUMN TicketMaxUsd TO TicketMaxBdt;
        ALTER TABLE PitchPackages RENAME COLUMN AskAmountUsd TO AskAmountBdt;
        ALTER TABLE PitchPackages RENAME COLUMN ValuationUsd TO ValuationBdt;
        ALTER TABLE PitchPackages RENAME COLUMN MinTicketUsd TO MinTicketBdt;
        """;

    // Only update original fictional seed text owned by the matching demo account.
    // An edited slide, metric or message may describe a different transaction.
    internal static IEnumerable<string> DemoTextUpdates(bool sqlServer, bool forward)
    {
        string Literal(string text) => (sqlServer ? "N'" : "'") + text.Replace("'", "''") + "'";
        foreach (var (table, column, owner, original, from, to) in DemoText)
        {
            var startup = $"SELECT s.Id FROM Startups s JOIN UserAccounts u ON u.Id = s.OwnerAccountId WHERE u.Email = {Literal(owner)}";
            var scope = table == "PitchSlides"
                ? $"PackageId IN (SELECT Id FROM PitchPackages WHERE StartupId IN ({startup}))"
                : $"StartupId IN ({startup})";
            var updated = original.Replace(from, to);
            yield return $"UPDATE {table} SET [{column}] = {Literal(forward ? updated : original)} WHERE {scope} AND [{column}] = {Literal(forward ? original : updated)}";
        }
    }

    private static readonly (string Table, string Column, string Owner, string Original, string From, string To)[] DemoText =
    [
        ("PitchSlides", "Body", "farhan@nodifreight.example", "$4.1B domestic road freight; 68% moved by SMEs without contracts.", "$4.1B", "৳49,200 crore"),
        ("PitchSlides", "Body", "farhan@nodifreight.example", "$600,000", "$600,000", "৳7,20,00,000"),
        ("PitchSlides", "Body", "hello@takaledger.example", "$2.3B unmet SME micro-credit demand.", "$2.3B", "৳27,600 crore"),
        ("PitchSlides", "Body", "hello@takaledger.example", "$250,000", "$250,000", "৳3,00,00,000"),
        ("PitchSlides", "Body", "team@shasthyolink.example", "$900,000", "$900,000", "৳10,80,00,000"),
        ("PitchSlides", "Body", "sabbir@pathshalabyte.example", "$150,000", "$150,000", "৳1,80,00,000"),
        ("PitchSlides", "Body", "ishrat@sobujgrid.example", "400+ chars; $180M annual kerosene spend.", "$180M", "৳2,160 crore"),
        ("PitchSlides", "Body", "ishrat@sobujgrid.example", "4,300 households, 98.6% uptime · ARPU $4.10, 92% mobile-money top-ups · Blended-finance pilot approved for 3 islands", "$4.10", "৳492"),
        ("PitchSlides", "Body", "ishrat@sobujgrid.example", "$1,200,000", "$1,200,000", "৳14,40,00,000"),
        ("PitchSlides", "Body", "rk@haatbazar.example", "$11B FMCG + fresh wholesale in Dhaka and Chattogram.", "$11B", "৳1,32,000 crore"),
        ("PitchSlides", "Body", "rk@haatbazar.example", "$9.4M annual GMV, 14,200 retailers · Contribution margin 6.2% · Hub utilisation 81%", "$9.4M", "৳112.8 crore"),
        ("PitchSlides", "Body", "rk@haatbazar.example", "$3,000,000", "$3,000,000", "৳36,00,00,000"),
        ("PitchSlides", "Body", "tasnim@juteloop.example", "$400,000", "$400,000", "৳4,80,00,000"),
        ("PitchPackages", "Highlights", "ishrat@sobujgrid.example", "4,300 households, 98.6% uptime\nARPU $4.10, 92% mobile-money top-ups\nBlended-finance pilot approved for 3 islands", "$4.10", "৳492"),
        ("PitchPackages", "Highlights", "rk@haatbazar.example", "$9.4M annual GMV, 14,200 retailers\nContribution margin 6.2%\nHub utilisation 81%", "$9.4M", "৳112.8 crore"),
        ("StartupMetrics", "Value", "farhan@nodifreight.example", "$310k", "$310k", "৳3.72 crore"),
        ("StartupMetrics", "Value", "rk@haatbazar.example", "$9.4M", "$9.4M", "৳112.8 crore"),
        ("ConnectionRequests", "Message", "hello@takaledger.example", "Taka Ledger is turning 8,900 shop ledgers into credit histories. We are raising $250k.", "$250k", "৳3 crore"),
        ("ConnectionRequests", "Message", "tasnim@juteloop.example", "Jute Loop supplies export-grade moulded jute packaging. Seeking $400k for a second press line — EU buyers have signed LOIs for 1.1M trays.", "$400k", "৳4.8 crore"),
    ];
}
