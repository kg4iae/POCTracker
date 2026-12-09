using System.Globalization;
using System.IO;
using System.Text;
using POCTracker.Data;
using QuestPDF.Fluent;
using QuestPDF.Helpers;
using QuestPDF.Infrastructure;

namespace POCTracker.Services;

public sealed class ReportTable
{
    public string Caption { get; set; } = "";
    public string[] Headers { get; set; } = Array.Empty<string>();
    public float[] Widths { get; set; } = Array.Empty<float>();
    public List<string[]> Rows { get; } = new();

    public void Add(params string[] cells) => Rows.Add(cells);
}

public sealed class ReportResult
{
    public string Title { get; set; } = "";
    public string Period { get; set; } = "";
    public string FileBase { get; set; } = "report";
    public List<ReportTable> Tables { get; } = new();
    public List<string> Summary { get; } = new();

    public ReportTable Main => Tables.Count > 0 ? Tables[0] : new ReportTable
    {
        Headers = new[] { "Info" },
        Widths = new[] { 1f }
    };
}

/// <summary>Builds the reports and writes PDF or CSV files.</summary>
public static class ReportService
{
    static ReportService()
    {
        QuestPDF.Settings.License = LicenseType.Community;
    }

    // ---------------- screening ----------------

    public static ReportResult Screening(int year, int month)
    {
        var (s, e) = DateRange.Month(year, month);
        return ScreeningPeriod("Monthly Screening Report", DateRange.Label(year, month),
            $"Screening-{year}-{month:00}", s, e);
    }

    public static ReportResult ScreeningYear(int year) =>
        ScreeningPeriod("Yearly Screening Report", "Year " + year, $"Screening-{year}-year",
            year + "-01-01", (year + 1) + "-01-01");

    private static ReportResult ScreeningPeriod(string title, string period, string fileBase,
        string s, string e)
    {
        var report = new ReportResult
        {
            Title = title,
            Period = period,
            FileBase = fileBase
        };

        var people = Db.ScalarLong(
            "SELECT COUNT(DISTINCT patient_id) FROM tests WHERE collection_date>=@s AND collection_date<@e;",
            ("s", s), ("e", e));

        var byType = new Dictionary<string, long>();
        foreach (var t in Options.TestTypes)
        {
            byType[t] = Db.ScalarLong("""
                SELECT COUNT(*) FROM tests WHERE test_type=@t AND collection_date>=@s AND collection_date<@e;
                """, ("t", t), ("s", s), ("e", e));
        }

        var reactive = Db.ScalarLong("""
            SELECT COUNT(*) FROM tests WHERE result='Reactive' AND collection_date>=@s AND collection_date<@e;
            """, ("s", s), ("e", e));

        var totalTests = byType["HIV"] + byType["HCV"];

        var confirmed = Db.ScalarLong("""
            SELECT COUNT(*) FROM tests WHERE confirmatory_result='Positive'
              AND collection_date>=@s AND collection_date<@e;
            """, ("s", s), ("e", e));

        var pending = Db.ScalarLong("""
            SELECT COUNT(*) FROM tests WHERE confirmatory_result='Pending'
              AND collection_date>=@s AND collection_date<@e;
            """, ("s", s), ("e", e));

        report.Summary.Add("People screened: " + people);
        report.Summary.Add("HIV tests: " + byType["HIV"]);
        report.Summary.Add("Hepatitis C tests: " + byType["HCV"]);
        report.Summary.Add("Reactive results: " + reactive);
        report.Summary.Add("Positivity rate: " + Rate(reactive, totalTests));
        report.Summary.Add("Confirmatory positive: " + confirmed);
        report.Summary.Add("Confirmatory pending: " + pending);

        var results = new ReportTable
        {
            Caption = "Results by test type",
            Headers = new[] { "Test type", "Result", "Count" },
            Widths = new[] { 1.2f, 1.6f, 0.8f }
        };

        var matrix = Db.Query("""
            SELECT test_type, result, COUNT(*) AS c FROM tests
            WHERE collection_date>=@s AND collection_date<@e
            GROUP BY test_type, result ORDER BY test_type, result;
            """,
            r => (Type: Db.Str(r, "test_type"), Result: Db.Str(r, "result"), Count: Db.Int(r, "c")),
            ("s", s), ("e", e));

        foreach (var type in Options.TestTypes)
        {
            foreach (var result in Options.Results)
            {
                var count = matrix.Where(m => m.Type == type && m.Result == result).Sum(m => m.Count);
                results.Add(type, result, count.ToString(CultureInfo.InvariantCulture));
            }
        }
        report.Tables.Add(results);

        var sites = new ReportTable
        {
            Caption = "By site",
            Headers = new[] { "Site", "People", "Tests", "Reactive" },
            Widths = new[] { 2.4f, 0.9f, 0.9f, 0.9f }
        };
        foreach (var row in Db.Query("""
            SELECT COALESCE(NULLIF(site,''),'(not recorded)') AS s,
                   COUNT(DISTINCT patient_id) AS people,
                   COUNT(*) AS tests,
                   SUM(CASE WHEN result='Reactive' THEN 1 ELSE 0 END) AS reactive
            FROM tests WHERE collection_date>=@s AND collection_date<@e
            GROUP BY s ORDER BY s;
            """,
            r => (Site: Db.Str(r, "s"), People: Db.Int(r, "people"), Tests: Db.Int(r, "tests"),
                  Reactive: Db.Int(r, "reactive")),
            ("s", s), ("e", e)))
        {
            sites.Add(row.Site, row.People.ToString(CultureInfo.InvariantCulture),
                row.Tests.ToString(CultureInfo.InvariantCulture), row.Reactive.ToString(CultureInfo.InvariantCulture));
        }
        if (sites.Rows.Count == 0) sites.Add("(no tests in this period)", "0", "0", "0");
        report.Tables.Add(sites);

        return report;
    }

    private static string Rate(long part, long whole) =>
        whole == 0
            ? "no tests in this period"
            : (100.0 * part / whole).ToString("0.0", CultureInfo.InvariantCulture) + "% (" + part + " of " + whole + ")";

    // ---------------- mileage ----------------

    public static ReportResult Mileage(int year, int month)
    {
        var (s, e) = DateRange.Month(year, month);
        return MileagePeriod("Monthly Mileage Report", DateRange.Label(year, month),
            $"Mileage-{year}-{month:00}", s, e);
    }

    public static ReportResult MileageYear(int year) =>
        MileagePeriod("Yearly Mileage Report", "Year " + year, $"Mileage-{year}-year",
            year + "-01-01", (year + 1) + "-01-01");

    private static ReportResult MileagePeriod(string title, string period, string fileBase,
        string s, string e)
    {
        var report = new ReportResult
        {
            Title = title,
            Period = period,
            FileBase = fileBase
        };

        var trips = Repo.MileageInRange(s, e);
        var total = trips.Sum(t => t.Miles);

        report.Summary.Add("Trips: " + trips.Count);
        report.Summary.Add("Total miles: " + Fmt.Number(total));

        var table = new ReportTable
        {
            Caption = "Trips",
            Headers = new[] { "Date", "Staff", "Purpose", "Site", "Miles" },
            Widths = new[] { 1f, 1.2f, 1.8f, 1.8f, 0.7f }
        };
        foreach (var t in trips)
        {
            table.Add(t.Date, t.Staff, t.Purpose, t.Site, Fmt.Number(t.Miles));
        }
        if (trips.Count == 0) table.Add("(no trips in this period)", "", "", "", "0");
        table.Add("", "", "", "TOTAL", Fmt.Number(total));
        report.Tables.Add(table);

        var sites = new ReportTable
        {
            Caption = "By site",
            Headers = new[] { "Site", "Trips", "Miles" },
            Widths = new[] { 2.6f, 1f, 1f }
        };
        foreach (var g in trips.GroupBy(t => string.IsNullOrWhiteSpace(t.Site) ? "(not recorded)" : t.Site)
                     .OrderBy(g => g.Key))
        {
            sites.Add(g.Key, g.Count().ToString(CultureInfo.InvariantCulture), Fmt.Number(g.Sum(t => t.Miles)));
        }
        if (sites.Rows.Count == 0) sites.Add("(no trips in this period)", "0", "0");
        report.Tables.Add(sites);

        return report;
    }

    // ---------------- inventory ----------------

    public static ReportResult Inventory(int year, int month)
    {
        var (s, e) = DateRange.Month(year, month);
        return InventoryPeriod("Monthly Kit Usage Report", DateRange.Label(year, month),
            $"KitUsage-{year}-{month:00}", s, e);
    }

    public static ReportResult InventoryYear(int year) =>
        InventoryPeriod("Yearly Kit Usage Report", "Year " + year, $"KitUsage-{year}-year",
            year + "-01-01", (year + 1) + "-01-01");

    private static ReportResult InventoryPeriod(string title, string period, string fileBase,
        string s, string e)
    {
        var report = new ReportResult
        {
            Title = title,
            Period = period,
            FileBase = fileBase
        };

        var rows = Db.Query("""
            SELECT l.test_type, l.lot_number, l.expiration_date, l.quantity_left,
                   SUM(CASE WHEN m.delta < 0 AND m.reason='Test used' THEN -m.delta ELSE 0 END) AS used,
                   SUM(CASE WHEN m.delta < 0 AND m.reason<>'Test used' THEN -m.delta ELSE 0 END) AS discarded
            FROM stock_movements m JOIN kit_lots l ON l.id = m.lot_id
            WHERE m.movement_date>=@s AND m.movement_date<@e
            GROUP BY l.id ORDER BY l.test_type, l.expiration_date;
            """,
            r => (Type: Db.Str(r, "test_type"), Lot: Db.Str(r, "lot_number"),
                  Exp: Db.Str(r, "expiration_date"), Left: Db.Int(r, "quantity_left"),
                  Used: Db.Int(r, "used"), Discarded: Db.Int(r, "discarded")),
            ("s", s), ("e", e));

        report.Summary.Add("Kits used: " + rows.Sum(r => r.Used));
        report.Summary.Add("Kits discarded: " + rows.Sum(r => r.Discarded));
        report.Summary.Add("Lots with movement in this period: " + rows.Count);

        var table = new ReportTable
        {
            Caption = "Lots with activity in this period",
            Headers = new[] { "Test", "Lot", "Expires", "Used", "Discarded", "Left" },
            Widths = new[] { 0.7f, 1.6f, 1.1f, 0.7f, 1f, 0.7f }
        };
        foreach (var r in rows)
        {
            table.Add(r.Type, r.Lot, r.Exp, r.Used.ToString(CultureInfo.InvariantCulture),
                r.Discarded.ToString(CultureInfo.InvariantCulture), r.Left.ToString(CultureInfo.InvariantCulture));
        }
        if (rows.Count == 0) table.Add("(no activity in this period)", "", "", "0", "0", "");
        report.Tables.Add(table);

        var onHand = new ReportTable
        {
            Caption = "Kits on hand now",
            Headers = new[] { "Test", "Lot", "Expires", "Left", "Status" },
            Widths = new[] { 0.7f, 1.6f, 1.1f, 0.7f, 1.8f }
        };
        var expiredLeft = 0;
        foreach (var lot in Repo.Lots().Where(l => l.QuantityLeft > 0))
        {
            if (lot.Status.StartsWith("EXPIRED", StringComparison.OrdinalIgnoreCase)) expiredLeft += lot.QuantityLeft;
            onHand.Add(lot.TestType, lot.LotNumber, lot.ExpirationDate,
                lot.QuantityLeft.ToString(CultureInfo.InvariantCulture), lot.Status);
        }
        if (onHand.Rows.Count == 0) onHand.Add("(no stock on hand)", "", "", "", "");
        report.Tables.Add(onHand);

        report.Summary.Add("Expired kits still on hand: " + expiredLeft);
        return report;
    }

    // ---------------- audit log report ----------------

    public static ReportResult AuditReport(List<AuditRow> rows, string period, string filterText)
    {
        var report = new ReportResult
        {
            Title = "Audit Log",
            Period = period,
            FileBase = "Audit-log-" + DateTime.Now.ToString("yyyyMMdd-HHmmss")
        };

        report.Summary.Add("Rows in this export: " + rows.Count);
        report.Summary.Add("Filter: " + (filterText.Length == 0 ? "newest rows, no filter" : filterText));
        report.Summary.Add("Exported by: " + Db.CurrentUser);

        var table = new ReportTable
        {
            Caption = "Who did what",
            Headers = new[] { "When", "User", "Action", "Record", "Detail" },
            Widths = new[] { 1.35f, 0.8f, 1.5f, 1.1f, 3f }
        };
        foreach (var row in rows)
        {
            table.Add(row.Ts, row.User, row.Action, row.Ref, row.Detail);
        }
        if (rows.Count == 0) table.Add("(no rows)", "", "", "", "");
        report.Tables.Add(table);

        return report;
    }

    // ---------------- filled state form ----------------

    /// <summary>Writes a state virology form PDF with the patient and test values already filled in.</summary>
    public static void FilledStateForm(TestDetail test, string path)
    {
        var org = Db.Setting("OrgName", "");
        var state = Db.Setting("StateName", "");
        var orgLine = string.Join("   |   ",
            new[] { org, state }.Where(x => !string.IsNullOrWhiteSpace(x)));
        if (orgLine.Length == 0) orgLine = "POC Tracker";

        var rows = new (string Label, string Value)[]
        {
            ("Patient code", test.Code),
            ("Patient name", test.Name),
            ("Date of birth", test.Dob),
            ("Sex", test.Sex),
            ("Address", test.Address),
            ("Phone", test.Phone),
            ("Test type", test.Type),
            ("Collection date", test.Date),
            ("Test site", test.Site),
            ("Tester", test.Tester),
            ("Kit lot", test.Lot),
            ("Screening result", test.Result),
            ("Confirmatory result", test.Confirmatory),
            ("Confirmatory date", test.ConfirmDate),
            ("Linkage to care", test.Linkage)
        };

        Document.Create(document =>
        {
            document.Page(page =>
            {
                page.Size(PageSizes.A4);
                page.Margin(42);
                page.DefaultTextStyle(t => t.FontSize(10).FontColor("#1B2430"));

                page.Header().Column(col =>
                {
                    col.Item().Text(t => t.Span(orgLine).FontSize(11).SemiBold());
                    col.Item().PaddingTop(2).Text(t =>
                        t.Span("State Virology Form").FontSize(18).Bold().FontColor("#0F5C4A"));
                    col.Item().Text(t => t.Span("Filled from the test record. Check every value before you sign.")
                        .FontSize(9).FontColor("#5D6B75"));
                    col.Item().PaddingTop(8).Height(1).Background("#DCE3E7");
                });

                page.Content().PaddingTop(12).Column(col =>
                {
                    col.Item().Table(grid =>
                    {
                        grid.ColumnsDefinition(c =>
                        {
                            c.ConstantColumn(150);
                            c.RelativeColumn();
                        });

                        foreach (var (label, value) in rows)
                        {
                            grid.Cell().Background("#E8F3EF").Padding(6).Text(t => t.Span(label).SemiBold());
                            grid.Cell().Padding(6).BorderBottom(1).BorderColor("#E6EAEC")
                                .Text(t => t.Span(value.Length == 0 ? " " : value));
                        }
                    });

                    col.Item().PaddingTop(24).Text(t => t.Span(
                        "Tester signature: ______________________________     Date: ______________")
                        .FontSize(10));
                    col.Item().PaddingTop(18).Text(t => t.Span(
                        "Supervisor signature: ___________________________     Date: ______________")
                        .FontSize(10));
                });

                page.Footer().AlignRight().Text(t =>
                {
                    t.Span("Generated " + DateTime.Now.ToString("yyyy-MM-dd HH:mm", CultureInfo.InvariantCulture)
                        + "  |  POC Tracker").FontColor("#5D6B75");
                });
            });
        }).GeneratePdf(path);
    }

    // ---------------- export ----------------

    public static void ExportPdf(ReportResult report, string path)
    {
        var org = Db.Setting("OrgName", "");
        var state = Db.Setting("StateName", "");
        var orgLine = string.Join("   |   ",
            new[] { org, state }.Where(x => !string.IsNullOrWhiteSpace(x)));
        if (orgLine.Length == 0) orgLine = "POC Tracker";

        Document.Create(document =>
        {
            document.Page(page =>
            {
                page.Size(PageSizes.A4);
                page.Margin(36);
                // The bundled Lato font is used, so the PDF does not depend on fonts installed on the PC.
                page.DefaultTextStyle(t => t.FontSize(9).FontColor("#1B2430"));

                page.Header().Column(col =>
                {
                    col.Item().Text(t => t.Span(orgLine).FontSize(11).SemiBold());
                    col.Item().PaddingTop(2).Text(t => t.Span(report.Title).FontSize(18).Bold().FontColor("#0F5C4A"));
                    col.Item().Text(t => t.Span(report.Period).FontSize(10).FontColor("#5D6B75"));
                    col.Item().PaddingTop(8).Height(1).Background("#DCE3E7");
                });

                page.Content().PaddingTop(10).Column(col =>
                {
                    foreach (var line in report.Summary)
                    {
                        col.Item().PaddingBottom(1).Text(t => t.Span(line).SemiBold());
                    }

                    foreach (var table in report.Tables)
                    {
                        if (!string.IsNullOrWhiteSpace(table.Caption))
                        {
                            col.Item().PaddingTop(12).PaddingBottom(4)
                                .Text(t => t.Span(table.Caption).FontSize(11).SemiBold().FontColor("#0F5C4A"));
                        }

                        col.Item().Table(grid =>
                        {
                            grid.ColumnsDefinition(c =>
                            {
                                foreach (var w in table.Widths.Length == table.Headers.Length
                                             ? table.Widths
                                             : Enumerable.Repeat(1f, table.Headers.Length).ToArray())
                                {
                                    c.RelativeColumn(w);
                                }
                            });

                            foreach (var header in table.Headers)
                            {
                                grid.Cell().Background("#E8F3EF").Padding(4)
                                    .Text(t => t.Span(header).SemiBold());
                            }

                            foreach (var row in table.Rows)
                            {
                                for (var i = 0; i < table.Headers.Length; i++)
                                {
                                    var value = i < row.Length ? row[i] : "";
                                    grid.Cell().Padding(4).BorderBottom(1).BorderColor("#E6EAEC")
                                        .Text(t => t.Span(value));
                                }
                            }
                        });
                    }
                });

                page.Footer().AlignRight().Text(t =>
                {
                    t.Span("Generated " + DateTime.Now.ToString("yyyy-MM-dd HH:mm", CultureInfo.InvariantCulture)
                        + "  |  POC Tracker").FontColor("#5D6B75");
                });
            });
        }).GeneratePdf(path);
    }

    public static void ExportCsv(ReportResult report, string path)
    {
        var org = Db.Setting("OrgName", "");
        var state = Db.Setting("StateName", "");
        var orgLine = string.Join(" | ",
            new[] { org, state }.Where(x => !string.IsNullOrWhiteSpace(x)));

        var sb = new StringBuilder();
        if (orgLine.Length > 0) sb.AppendLine(Esc(orgLine));
        sb.AppendLine(Esc(report.Title));
        sb.AppendLine(Esc(report.Period));
        sb.AppendLine();

        foreach (var table in report.Tables)
        {
            if (!string.IsNullOrWhiteSpace(table.Caption)) sb.AppendLine(Esc(table.Caption));
            sb.AppendLine(string.Join(",", table.Headers.Select(Esc)));
            foreach (var row in table.Rows) sb.AppendLine(string.Join(",", row.Select(Esc)));
            sb.AppendLine();
        }

        foreach (var line in report.Summary) sb.AppendLine(Esc(line));

        File.WriteAllText(path, sb.ToString(), new UTF8Encoding(true));
    }

    private static string Esc(string value)
    {
        if (value.Contains(',') || value.Contains('"') || value.Contains('\n') || value.Contains('\r'))
        {
            return "\"" + value.Replace("\"", "\"\"") + "\"";
        }
        return value;
    }
}
