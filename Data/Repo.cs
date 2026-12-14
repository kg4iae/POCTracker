using System.IO;

namespace POCTracker.Data;

/// <summary>All database reads and writes for the screens.</summary>
public static class Repo
{
    // ---------- users ----------

    public static void EnsureUser(string username, string role, string pwdHash)
    {
        var exists = Db.ScalarLong("SELECT COUNT(*) FROM users WHERE username=@u;", ("u", username));
        if (exists == 0)
        {
            Db.Insert("INSERT INTO users(username, password_hash, role, created_at) VALUES(@u,@h,@r,@c);",
                ("u", username), ("h", pwdHash), ("r", role), ("c", DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss")));
        }
    }

    public static string UserRole(string username) =>
        Db.ScalarText("SELECT role FROM users WHERE username=@u;", ("u", username));

    public static void UpdateUserHash(string username, string pwdHash) =>
        Db.Exec("UPDATE users SET password_hash=@h WHERE username=@u;", ("h", pwdHash), ("u", username));

    // ---------- patients ----------

    private const string PatientSelect = """
        SELECT p.id, p.patient_code, p.first_name, p.last_name, p.dob, p.sex, p.phone, p.address,
               p.race, p.ethnicity, p.notes, p.created_at,
               (SELECT COUNT(*) FROM tests t WHERE t.patient_id = p.id) AS test_count
        FROM patients p
        """;

    private static Patient MapPatient(Microsoft.Data.Sqlite.SqliteDataReader r) => new()
    {
        Id = Db.Lng(r, "id"),
        Code = Db.Str(r, "patient_code"),
        FirstName = Db.Str(r, "first_name"),
        LastName = Db.Str(r, "last_name"),
        Dob = Db.Str(r, "dob"),
        Sex = Db.Str(r, "sex"),
        Phone = Db.Str(r, "phone"),
        Address = Db.Str(r, "address"),
        Race = Db.Str(r, "race"),
        Ethnicity = Db.Str(r, "ethnicity"),
        Notes = Db.Str(r, "notes"),
        Created = Db.Str(r, "created_at"),
        Tests = Db.Int(r, "test_count")
    };

    public static List<Patient> Patients(string? search = null)
    {
        if (string.IsNullOrWhiteSpace(search))
        {
            return Db.Query(PatientSelect + " ORDER BY p.patient_code;", MapPatient);
        }
        var like = "%" + search.Trim() + "%";
        return Db.Query(PatientSelect + """
             WHERE p.patient_code LIKE @q OR p.first_name LIKE @q OR p.last_name LIKE @q OR p.phone LIKE @q
             ORDER BY p.patient_code;
            """, MapPatient, ("q", like));
    }

    public static Patient? PatientById(long id) =>
        Db.Query(PatientSelect + " WHERE p.id=@id;", MapPatient, ("id", id)).FirstOrDefault();

    public static long SavePatient(long? id, string code, string first, string last, string dob, string sex,
        string phone, string address, string race, string ethnicity, string notes)
    {
        if (id == null)
        {
            var newId = Db.Insert("""
                INSERT INTO patients(patient_code, first_name, last_name, dob, sex, phone, address, race,
                                     ethnicity, notes, created_at)
                VALUES(@c,@f,@l,@d,@s,@p,@a,@r,@e,@n,@t);
                """,
                ("c", code), ("f", first), ("l", last), ("d", dob), ("s", sex), ("p", phone),
                ("a", address), ("r", race), ("e", ethnicity), ("n", notes),
                ("t", DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss")));
            Db.Log("Patient created", "patients", newId.ToString(), "code " + code);
            return newId;
        }

        Db.Exec("""
            UPDATE patients SET patient_code=@c, first_name=@f, last_name=@l, dob=@d, sex=@s,
                                phone=@p, address=@a, race=@r, ethnicity=@e, notes=@n
            WHERE id=@id;
            """,
            ("c", code), ("f", first), ("l", last), ("d", dob), ("s", sex), ("p", phone),
            ("a", address), ("r", race), ("e", ethnicity), ("n", notes), ("id", id.Value));
        Db.Log("Patient updated", "patients", id.Value.ToString(), "code " + code);
        return id.Value;
    }

    // ---------- kit lots ----------

    private static KitLot MapLot(Microsoft.Data.Sqlite.SqliteDataReader r) => new()
    {
        Id = Db.Lng(r, "id"),
        TestType = Db.Str(r, "test_type"),
        LotNumber = Db.Str(r, "lot_number"),
        Manufacturer = Db.Str(r, "manufacturer"),
        ReceivedDate = Db.Str(r, "received_date"),
        ExpirationDate = Db.Str(r, "expiration_date"),
        QuantityReceived = Db.Int(r, "quantity_received"),
        QuantityLeft = Db.Int(r, "quantity_left"),
        Notes = Db.Str(r, "notes")
    };

    public static List<KitLot> Lots() => Db.Query("""
        SELECT * FROM kit_lots ORDER BY test_type, expiration_date;
        """, MapLot);

    public static List<KitLot> AvailableLots(string testType)
    {
        var today = Fmt.Today;
        return Db.Query("""
            SELECT * FROM kit_lots
            WHERE test_type=@t AND quantity_left > 0 AND expiration_date >= @today
            ORDER BY expiration_date;
            """, MapLot, ("t", testType), ("today", today));
    }

    public static KitLot? LotById(long id) =>
        Db.Query("SELECT * FROM kit_lots WHERE id=@id;", MapLot, ("id", id)).FirstOrDefault();

    public static long ReceiveLot(string testType, string lotNumber, string manufacturer, string received,
        string expiry, int qty, string notes)
    {
        var id = Db.Insert("""
            INSERT INTO kit_lots(test_type, lot_number, manufacturer, received_date, expiration_date,
                                 quantity_received, quantity_left, notes, created_at)
            VALUES(@t,@l,@m,@r,@e,@q,@q,@n,@c);
            """,
            ("t", testType), ("l", lotNumber), ("m", manufacturer), ("r", received), ("e", expiry),
            ("q", qty), ("n", notes), ("c", DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss")));

        Db.Exec("""
            INSERT INTO stock_movements(lot_id, movement_date, delta, reason, username)
            VALUES(@id,@d,@q,'Received',@u);
            """, ("id", id), ("d", Fmt.Today), ("q", qty), ("u", Db.CurrentUser));
        Db.Log("Lot received", "kit_lots", id.ToString(), testType + " lot " + lotNumber + " qty " + qty);
        return id;
    }

    public static void AdjustStock(long lotId, int delta, string reason)
    {
        Db.Exec("UPDATE kit_lots SET quantity_left = MAX(0, quantity_left + @d) WHERE id=@id;",
            ("d", delta), ("id", lotId));
        Db.Exec("""
            INSERT INTO stock_movements(lot_id, movement_date, delta, reason, username)
            VALUES(@id,@d,@q,@r,@u);
            """, ("id", lotId), ("d", Fmt.Today), ("q", delta), ("r", reason), ("u", Db.CurrentUser));
        Db.Log("Stock adjusted", "kit_lots", lotId.ToString(), "delta " + delta + ", reason " + reason);
    }

    public static List<MovementRow> Movements(long lotId, int limit = 200) => Db.Query("""
        SELECT id, movement_date, delta, COALESCE(reason,'') AS reason, COALESCE(username,'') AS username
        FROM stock_movements WHERE lot_id=@id ORDER BY id DESC LIMIT @n;
        """,
        r => new MovementRow
        {
            Id = Db.Lng(r, "id"),
            Date = Db.Str(r, "movement_date"),
            Delta = Db.Int(r, "delta"),
            Reason = Db.Str(r, "reason"),
            User = Db.Str(r, "username")
        }, ("id", lotId), ("n", limit));

    // ---------- tests ----------

    private const string TestSelect = """
        SELECT t.id, t.collection_date, t.test_type, t.result,
               COALESCE(t.confirmatory_result,'') AS confirmatory_result,
               COALESCE(t.site,'') AS site, COALESCE(t.tester,'') AS tester,
               COALESCE(l.lot_number,'') AS lot_number,
               p.patient_code, COALESCE(p.first_name,'') AS first_name, COALESCE(p.last_name,'') AS last_name
        FROM tests t
        JOIN patients p ON p.id = t.patient_id
        LEFT JOIN kit_lots l ON l.id = t.kit_lot_id
        """;

    private static TestRow MapTest(Microsoft.Data.Sqlite.SqliteDataReader r)
    {
        var name = (Db.Str(r, "first_name") + " " + Db.Str(r, "last_name")).Trim();
        var code = Db.Str(r, "patient_code");
        return new TestRow
        {
            Id = Db.Lng(r, "id"),
            Date = Db.Str(r, "collection_date"),
            Patient = string.IsNullOrWhiteSpace(name) ? code : code + " - " + name,
            Type = Db.Str(r, "test_type"),
            Lot = Db.Str(r, "lot_number"),
            Result = Db.Str(r, "result"),
            Confirmatory = Db.Str(r, "confirmatory_result"),
            Site = Db.Str(r, "site"),
            Tester = Db.Str(r, "tester")
        };
    }

    public static List<TestRow> RecentTests(int limit = 60) =>
        Db.Query(TestSelect + " ORDER BY t.id DESC LIMIT @n;", MapTest, ("n", limit));

    public static List<TestRow> TestsForPatient(long patientId) =>
        Db.Query(TestSelect + " WHERE t.patient_id=@id ORDER BY t.collection_date DESC, t.id DESC;",
            MapTest, ("id", patientId));

    public static long SaveTest(long patientId, string testType, long lotId, string date, string site,
        string tester, string result, string confirmatory, string confirmDate, string linkage, string notes)
    {
        Db.Exec("BEGIN;");
        try
        {
            var id = Db.Insert("""
                INSERT INTO tests(patient_id, test_type, kit_lot_id, collection_date, site, tester, result,
                                  confirmatory_result, confirmatory_date, linkage_note, notes, created_at)
                VALUES(@p,@t,@l,@d,@s,@u,@r,@c,@cd,@ln,@n,@now);
                """,
                ("p", patientId), ("t", testType), ("l", lotId), ("d", date), ("s", site), ("u", tester),
                ("r", result), ("c", confirmatory), ("cd", confirmDate), ("ln", linkage), ("n", notes),
                ("now", DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss")));

            Db.Exec("UPDATE kit_lots SET quantity_left = MAX(0, quantity_left - 1) WHERE id=@id;", ("id", lotId));
            Db.Exec("""
                INSERT INTO stock_movements(lot_id, movement_date, delta, reason, username)
                VALUES(@id,@d,-1,'Test used',@u);
                """, ("id", lotId), ("d", date), ("u", Db.CurrentUser));

            Db.Exec("COMMIT;");
            Db.Log("Test recorded", "tests", id.ToString(),
                testType + ", result " + result + ", patient id " + patientId);
            return id;
        }
        catch
        {
            Db.Exec("ROLLBACK;");
            throw;
        }
    }

    // ---------- forms ----------

    private static FormRow MapForm(Microsoft.Data.Sqlite.SqliteDataReader r) => new()
    {
        Id = Db.Lng(r, "id"),
        Title = Db.Str(r, "title"),
        FormType = Db.Str(r, "form_type"),
        State = Db.Str(r, "state"),
        Patient = Db.Str(r, "patient_label"),
        TestLabel = Db.Str(r, "test_label"),
        FileName = Db.Str(r, "file_name"),
        Uploaded = Db.Str(r, "uploaded_at"),
        Path = Db.Str(r, "file_path")
    };

    public static List<FormRow> Forms() => Db.Query("""
        SELECT f.id, f.title, f.form_type, COALESCE(f.state,'') AS state, f.file_name, f.file_path,
               f.uploaded_at,
               COALESCE(p.patient_code || CASE WHEN TRIM(COALESCE(p.first_name,'') || ' ' || COALESCE(p.last_name,'')) = ''
                                               THEN '' ELSE ' - ' || TRIM(COALESCE(p.first_name,'') || ' ' || COALESCE(p.last_name,'')) END, '') AS patient_label,
               COALESCE(t.collection_date || ' ' || t.test_type || ' ' || t.result, '') AS test_label
        FROM forms f
        LEFT JOIN patients p ON p.id = f.patient_id
        LEFT JOIN tests t ON t.id = f.test_id
        ORDER BY f.id DESC;
        """, MapForm);

    public static List<FormRow> FormsForPatient(long patientId) => Db.Query("""
        SELECT f.id, f.title, f.form_type, COALESCE(f.state,'') AS state, f.file_name, f.file_path,
               f.uploaded_at, '' AS patient_label,
               COALESCE(t.collection_date || ' ' || t.test_type || ' ' || t.result, '') AS test_label
        FROM forms f LEFT JOIN tests t ON t.id = f.test_id
        WHERE f.patient_id=@id ORDER BY f.id DESC;
        """, MapForm, ("id", patientId));

    public static List<TestRef> TestRefsForPatient(long patientId) => Db.Query("""
        SELECT t.id, t.collection_date, t.test_type, t.result
        FROM tests t WHERE t.patient_id=@id ORDER BY t.id DESC;
        """,
        r => new TestRef
        {
            Id = Db.Lng(r, "id"),
            Display = Db.Str(r, "collection_date") + "  " + Db.Str(r, "test_type") + "  " + Db.Str(r, "result")
        }, ("id", patientId));

    public static long SaveForm(string title, string formType, string state, long? patientId, long? testId,
        string sourcePath)
    {
        AppPaths.Ensure();
        var ext = System.IO.Path.GetExtension(sourcePath);
        var stored = Guid.NewGuid().ToString("N") + ext;
        var target = System.IO.Path.Combine(AppPaths.FormsDir, stored);
        File.Copy(sourcePath, target, true);

        var id = Db.Insert("""
            INSERT INTO forms(title, form_type, state, patient_id, test_id, file_name, file_path,
                              uploaded_at, uploaded_by)
            VALUES(@t,@ft,@s,@p,@te,@fn,@fp,@u,@by);
            """,
            ("t", title), ("ft", formType), ("s", state), ("p", patientId), ("te", testId),
            ("fn", System.IO.Path.GetFileName(sourcePath)), ("fp", target),
            ("u", DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss")), ("by", Db.CurrentUser));

        Db.Log("Form uploaded", "forms", id.ToString(),
            formType + ": " + title +
            (patientId is long p ? ", patient id " + p : ", no patient") +
            (testId is long t ? ", test id " + t : ""));
        return id;
    }

    public static void DeleteForm(long id)
    {
        var path = Db.ScalarText("SELECT file_path FROM forms WHERE id=@id;", ("id", id));
        Db.Exec("DELETE FROM forms WHERE id=@id;", ("id", id));
        try
        {
            if (path.Length > 0 && File.Exists(path)) File.Delete(path);
        }
        catch
        {
            // The record is gone even if the file is locked.
        }
        Db.Log("Form deleted", "forms", id.ToString());
    }

    // ---------- mileage ----------

    private static MileageRow MapMileage(Microsoft.Data.Sqlite.SqliteDataReader r) => new()
    {
        Id = Db.Lng(r, "id"),
        Date = Db.Str(r, "trip_date"),
        Staff = Db.Str(r, "staff"),
        Purpose = Db.Str(r, "purpose"),
        Site = Db.Str(r, "site"),
        Start = Db.Dbl(r, "start_odometer"),
        End = Db.Dbl(r, "end_odometer"),
        Miles = Db.Dbl(r, "miles"),
        Notes = Db.Str(r, "notes")
    };

    public static long SaveMileage(string date, string staff, string purpose, string site, double start,
        double end, double miles, string notes)
    {
        var id = Db.Insert("""
            INSERT INTO mileage(trip_date, staff, purpose, site, start_odometer, end_odometer, miles, notes)
            VALUES(@d,@s,@p,@si,@st,@en,@m,@n);
            """,
            ("d", date), ("s", staff), ("p", purpose), ("si", site), ("st", start), ("en", end),
            ("m", miles), ("n", notes));
        Db.Log("Mileage added", "mileage", id.ToString(), Fmt.Number(miles) + " miles on " + date);
        return id;
    }

    public static List<MileageRow> MileageForMonth(int year, int month)
    {
        var (start, end) = DateRange.Month(year, month);
        return Db.Query("""
            SELECT * FROM mileage WHERE trip_date >= @s AND trip_date < @e
            ORDER BY trip_date, id;
            """, MapMileage, ("s", start), ("e", end));
    }

    public static List<MileageRow> RecentMileage(int limit = 100) => Db.Query("""
        SELECT * FROM mileage ORDER BY trip_date DESC, id DESC LIMIT @n;
        """, MapMileage, ("n", limit));

    public static List<MileageRow> MileageInRange(string start, string end) => Db.Query("""
        SELECT * FROM mileage WHERE trip_date >= @s AND trip_date < @e
        ORDER BY trip_date, id;
        """, MapMileage, ("s", start), ("e", end));

    public static double MileageTotal(int year, int month)
    {
        var (start, end) = DateRange.Month(year, month);
        return Db.ScalarDouble("""
            SELECT COALESCE(SUM(miles),0) FROM mileage WHERE trip_date >= @s AND trip_date < @e;
            """, ("s", start), ("e", end));
    }

    // ---------- dashboard ----------

    public static long CountTests(int year, int month)
    {
        var (start, end) = DateRange.Month(year, month);
        return Db.ScalarLong("SELECT COUNT(*) FROM tests WHERE collection_date >= @s AND collection_date < @e;",
            ("s", start), ("e", end));
    }

    public static long CountTestsOfType(int year, int month, string type)
    {
        var (start, end) = DateRange.Month(year, month);
        return Db.ScalarLong("""
            SELECT COUNT(*) FROM tests WHERE test_type=@t AND collection_date >= @s AND collection_date < @e;
            """, ("t", type), ("s", start), ("e", end));
    }

    public static long CountPeople(int year, int month)
    {
        var (start, end) = DateRange.Month(year, month);
        return Db.ScalarLong("""
            SELECT COUNT(DISTINCT patient_id) FROM tests WHERE collection_date >= @s AND collection_date < @e;
            """, ("s", start), ("e", end));
    }

    // ---------- audit ----------

    public static List<AuditRow> AuditLog(int limit = 300, int offset = 0, string from = "", string to = "",
        string user = "", string action = "") => Db.Query("""
        SELECT id, ts, COALESCE(username,'') AS username, action, COALESCE(entity,'') AS entity,
               COALESCE(entity_id,'') AS entity_id, COALESCE(detail,'') AS detail
        FROM audit_log
        WHERE (@from = '' OR ts >= @from)
          AND (@to = '' OR ts <= @to)
          AND (@user = '' OR username LIKE @user)
          AND (@action = '' OR action LIKE @action)
        ORDER BY id DESC LIMIT @n OFFSET @o;
        """,
        r => new AuditRow
        {
            Id = Db.Lng(r, "id"),
            Ts = Db.Str(r, "ts"),
            User = Db.Str(r, "username"),
            Action = Db.Str(r, "action"),
            Entity = Db.Str(r, "entity"),
            EntityId = Db.Str(r, "entity_id"),
            Detail = Db.Str(r, "detail")
        },
        ("n", limit), ("o", offset), ("from", from), ("to", to),
        ("user", user.Length == 0 ? "" : "%" + user + "%"),
        ("action", action.Length == 0 ? "" : "%" + action + "%"));

    public static long AuditCount(string from = "", string to = "", string user = "", string action = "") =>
        Db.ScalarLong("""
            SELECT COUNT(*) FROM audit_log
            WHERE (@from = '' OR ts >= @from)
              AND (@to = '' OR ts <= @to)
              AND (@user = '' OR username LIKE @user)
              AND (@action = '' OR action LIKE @action);
            """,
            ("from", from), ("to", to),
            ("user", user.Length == 0 ? "" : "%" + user + "%"),
            ("action", action.Length == 0 ? "" : "%" + action + "%"));

    // ---------- confirmatory follow-up ----------

    /// <summary>Reactive tests with no confirmatory result, and tests still marked pending.</summary>
    public static List<PendingConfirmRow> PendingConfirmatory() => Db.Query("""
        SELECT t.id, t.collection_date, t.test_type, t.result,
               COALESCE(t.confirmatory_result,'') AS confirmatory_result, COALESCE(t.site,'') AS site,
               p.patient_code, COALESCE(p.first_name,'') AS first_name, COALESCE(p.last_name,'') AS last_name
        FROM tests t JOIN patients p ON p.id = t.patient_id
        WHERE t.result = 'Reactive'
          AND COALESCE(t.confirmatory_result,'') IN ('', 'Pending')
        ORDER BY t.collection_date, t.id;
        """,
        r =>
        {
            var name = (Db.Str(r, "first_name") + " " + Db.Str(r, "last_name")).Trim();
            var code = Db.Str(r, "patient_code");
            var date = Db.Str(r, "collection_date");
            var days = Fmt.Parse(date) is DateTime d ? Math.Max(0, (DateTime.Today - d.Date).Days) : 0;
            return new PendingConfirmRow
            {
                Id = Db.Lng(r, "id"),
                Date = date,
                Patient = string.IsNullOrWhiteSpace(name) ? code : code + " - " + name,
                Type = Db.Str(r, "test_type"),
                Result = Db.Str(r, "result"),
                Confirmatory = Db.Str(r, "confirmatory_result"),
                Site = Db.Str(r, "site"),
                Days = days
            };
        });

    public static void SaveConfirmatory(long testId, string result, string date, string note = "")
    {
        Db.Exec("UPDATE tests SET confirmatory_result=@r, confirmatory_date=@d WHERE id=@id;",
            ("r", result), ("d", date), ("id", testId));
        Db.Log("Confirmatory result set", "tests", testId.ToString(), result + " on " + date +
            (note.Length == 0 ? "" : ", " + note));
    }

    public static TestDetail? TestDetailById(long testId) => Db.Query("""
        SELECT t.id, t.patient_id, t.collection_date, t.test_type, t.result,
               COALESCE(t.site,'') AS site, COALESCE(t.tester,'') AS tester,
               COALESCE(t.confirmatory_result,'') AS confirmatory_result,
               COALESCE(t.confirmatory_date,'') AS confirmatory_date,
               COALESCE(t.linkage_note,'') AS linkage_note,
               COALESCE(l.lot_number,'') AS lot_number,
               p.patient_code, COALESCE(p.first_name,'') AS first_name, COALESCE(p.last_name,'') AS last_name,
               COALESCE(p.dob,'') AS dob, COALESCE(p.sex,'') AS sex,
               COALESCE(p.address,'') AS address, COALESCE(p.phone,'') AS phone
        FROM tests t JOIN patients p ON p.id = t.patient_id
        LEFT JOIN kit_lots l ON l.id = t.kit_lot_id
        WHERE t.id=@id;
        """,
        r => new TestDetail
        {
            Id = Db.Lng(r, "id"),
            PatientId = Db.Lng(r, "patient_id"),
            Code = Db.Str(r, "patient_code"),
            FirstName = Db.Str(r, "first_name"),
            LastName = Db.Str(r, "last_name"),
            Dob = Db.Str(r, "dob"),
            Sex = Db.Str(r, "sex"),
            Address = Db.Str(r, "address"),
            Phone = Db.Str(r, "phone"),
            Date = Db.Str(r, "collection_date"),
            Type = Db.Str(r, "test_type"),
            Lot = Db.Str(r, "lot_number"),
            Site = Db.Str(r, "site"),
            Tester = Db.Str(r, "tester"),
            Result = Db.Str(r, "result"),
            Confirmatory = Db.Str(r, "confirmatory_result"),
            ConfirmDate = Db.Str(r, "confirmatory_date"),
            Linkage = Db.Str(r, "linkage_note")
        }, ("id", testId)).FirstOrDefault();

    public static void SaveGeneratedForm(string title, long? patientId, long? testId, string fileName,
        string filePath)
    {
        var id = Db.Insert("""
            INSERT INTO forms(title, form_type, state, patient_id, test_id, file_name, file_path,
                              uploaded_at, uploaded_by)
            VALUES(@t,'Completed',@s,@p,@te,@fn,@fp,@u,@by);
            """,
            ("t", title), ("s", Db.Setting("StateName", "")), ("p", patientId), ("te", testId),
            ("fn", fileName), ("fp", filePath),
            ("u", DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss")), ("by", Db.CurrentUser));

        Db.Log("Form generated from test", "forms", id.ToString(),
            "State form: " + title + (patientId is long p ? ", patient id " + p : "") +
            (testId is long t ? ", test id " + t : ""));
    }

    // ---------- users ----------

    public static List<UserRow> UsersInDatabase() => Db.Query("""
        SELECT username, role, created_at FROM users ORDER BY username;
        """,
        r => new UserRow
        {
            Username = Db.Str(r, "username"),
            Role = Db.Str(r, "role"),
            Created = Db.Str(r, "created_at")
        });
}

public static class DateRange
{
    /// <summary>First day of the month and first day of the next month, as ISO text.</summary>
    public static (string Start, string End) Month(int year, int month)
    {
        var start = new DateTime(Math.Clamp(year, 1900, 2200), Math.Clamp(month, 1, 12), 1);
        return (Fmt.D(start), Fmt.D(start.AddMonths(1)));
    }

    public static string Label(int year, int month) =>
        new DateTime(Math.Clamp(year, 1900, 2200), Math.Clamp(month, 1, 12), 1)
            .ToString("MMMM yyyy", System.Globalization.CultureInfo.InvariantCulture);
}
