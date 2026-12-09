using System.Globalization;
using System.IO;
using System.Text;
using POCTracker.Data;

namespace POCTracker.Services;

/// <summary>
/// Writes every table to a CSV file in one folder, so the record can be read
/// without the app (for a handover or a new PC).
/// </summary>
public static class DataExport
{
    public static List<string> ExportAll(string folder)
    {
        Directory.CreateDirectory(folder);
        var written = new List<string>();

        void Write(string name, string[] headers,
            IEnumerable<string[]> rows)
        {
            var sb = new StringBuilder();
            sb.AppendLine(string.Join(",", headers.Select(Esc)));
            foreach (var row in rows) sb.AppendLine(string.Join(",", row.Select(Esc)));
            var path = Path.Combine(folder, name);
            File.WriteAllText(path, sb.ToString(), new UTF8Encoding(true));
            written.Add(name);
        }

        Write("patients.csv",
            new[] { "id", "patient_code", "first_name", "last_name", "dob", "sex", "phone", "address",
                    "race", "ethnicity", "notes", "created_at" },
            Repo.Patients().Select(p => new[]
            {
                p.Id.ToString(CultureInfo.InvariantCulture), p.Code, p.FirstName, p.LastName, p.Dob, p.Sex,
                p.Phone, p.Address, p.Race, p.Ethnicity, p.Notes, p.Created
            }));

        Write("tests.csv",
            new[] { "id", "collection_date", "patient", "test_type", "lot", "result", "confirmatory",
                    "site", "tester" },
            Db.Query("""
                SELECT t.id, t.collection_date, t.test_type, t.result,
                       COALESCE(t.confirmatory_result,'') AS confirmatory_result,
                       COALESCE(t.site,'') AS site, COALESCE(t.tester,'') AS tester,
                       COALESCE(t.confirmatory_date,'') AS confirmatory_date,
                       COALESCE(t.linkage_note,'') AS linkage_note,
                       COALESCE(l.lot_number,'') AS lot_number,
                       p.patient_code, COALESCE(p.first_name,'') AS first_name, COALESCE(p.last_name,'') AS last_name
                FROM tests t JOIN patients p ON p.id=t.patient_id
                LEFT JOIN kit_lots l ON l.id=t.kit_lot_id
                ORDER BY t.collection_date, t.id;
                """,
                r =>
                {
                    var name = (Db.Str(r, "first_name") + " " + Db.Str(r, "last_name")).Trim();
                    var code = Db.Str(r, "patient_code");
                    return new[]
                    {
                        Db.Lng(r, "id").ToString(CultureInfo.InvariantCulture),
                        Db.Str(r, "collection_date"),
                        string.IsNullOrWhiteSpace(name) ? code : code + " - " + name,
                        Db.Str(r, "test_type"),
                        Db.Str(r, "lot_number"),
                        Db.Str(r, "result"),
                        Db.Str(r, "confirmatory_result"),
                        Db.Str(r, "site"),
                        Db.Str(r, "tester")
                    };
                }));

        Write("kit_lots.csv",
            new[] { "id", "test_type", "lot_number", "manufacturer", "received_date", "expiration_date",
                    "quantity_received", "quantity_left", "status", "notes" },
            Repo.Lots().Select(l => new[]
            {
                l.Id.ToString(CultureInfo.InvariantCulture), l.TestType, l.LotNumber, l.Manufacturer,
                l.ReceivedDate, l.ExpirationDate,
                l.QuantityReceived.ToString(CultureInfo.InvariantCulture),
                l.QuantityLeft.ToString(CultureInfo.InvariantCulture),
                l.Status, l.Notes
            }));

        Write("forms.csv",
            new[] { "id", "title", "form_type", "state", "patient", "test", "file_name", "uploaded_at" },
            Repo.Forms().Select(f => new[]
            {
                f.Id.ToString(CultureInfo.InvariantCulture), f.Title, f.FormType, f.State, f.Patient,
                f.TestLabel, f.FileName, f.Uploaded
            }));

        Write("mileage.csv",
            new[] { "id", "trip_date", "staff", "purpose", "site", "start_odometer", "end_odometer",
                    "miles", "notes" },
            Repo.RecentMileage(100000).Select(m => new[]
            {
                m.Id.ToString(CultureInfo.InvariantCulture), m.Date, m.Staff, m.Purpose, m.Site,
                Fmt.Number(m.Start), Fmt.Number(m.End), Fmt.Number(m.Miles), m.Notes
            }));

        Write("audit_log.csv",
            new[] { "id", "when", "user", "action", "record", "detail" },
            Db.Query("""
                SELECT id, ts, COALESCE(username,'') AS username, action,
                       COALESCE(entity,'') AS entity, COALESCE(entity_id,'') AS entity_id,
                       COALESCE(detail,'') AS detail
                FROM audit_log ORDER BY id;
                """,
                r =>
                {
                    var entity = Db.Str(r, "entity");
                    var id = Db.Str(r, "entity_id");
                    return new[]
                    {
                        Db.Lng(r, "id").ToString(CultureInfo.InvariantCulture),
                        Db.Str(r, "ts"),
                        Db.Str(r, "username"),
                        Db.Str(r, "action"),
                        id.Length == 0 ? entity : entity + " #" + id,
                        Db.Str(r, "detail")
                    };
                }));

        Write("settings.csv", new[] { "key", "value" },
            Db.Query("SELECT key, value FROM settings ORDER BY key;",
                r => new[] { Db.Str(r, "key"), Db.Str(r, "value") }));

        Db.Log("All data exported", "system", "", folder + " (" + string.Join(", ", written) + ")");
        return written;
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
