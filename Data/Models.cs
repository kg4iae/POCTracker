using System.Globalization;

namespace POCTracker.Data;

public static class Fmt
{
    public static string D(DateTime d) => d.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
    public static string Today => D(DateTime.Today);
    public static DateTime? Parse(string iso) =>
        DateTime.TryParseExact(iso, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var d)
            ? d
            : null;
    public static string Number(double value) => value.ToString("0.##", CultureInfo.InvariantCulture);
}

public static class Options
{
    public static readonly string[] TestTypes = { "HIV", "HCV" };
    public static readonly string[] Results = { "Non-reactive", "Reactive", "Indeterminate", "Invalid" };
    public static readonly string[] Confirmatory = { "", "Positive", "Negative", "Pending" };
    public static readonly string[] Sexes = { "Female", "Male", "Other", "Unknown" };
    public static readonly string[] FormTypes = { "Blank Template", "Completed" };
    public static readonly string[] AdjustReasons = { "Stock adjust", "Expired/Waste", "Count correction", "Damaged" };
}

public class Patient
{
    public long Id { get; set; }
    public string Code { get; set; } = "";
    public string FirstName { get; set; } = "";
    public string LastName { get; set; } = "";
    public string Dob { get; set; } = "";
    public string Sex { get; set; } = "";
    public string Phone { get; set; } = "";
    public string Address { get; set; } = "";
    public string Race { get; set; } = "";
    public string Ethnicity { get; set; } = "";
    public string Notes { get; set; } = "";
    public int Tests { get; set; }

    public string Name => (FirstName + " " + LastName).Trim();
    public string Display => string.IsNullOrWhiteSpace(Name) ? Code : Code + " - " + Name;
    public string Created { get; set; } = "";

    public override string ToString() => Display;
}

public class KitLot
{
    public long Id { get; set; }
    public string TestType { get; set; } = "";
    public string LotNumber { get; set; } = "";
    public string Manufacturer { get; set; } = "";
    public string ReceivedDate { get; set; } = "";
    public string ExpirationDate { get; set; } = "";
    public int QuantityReceived { get; set; }
    public int QuantityLeft { get; set; }
    public string Notes { get; set; } = "";

    public string Stock => QuantityLeft + " of " + QuantityReceived;

    public string Status
    {
        get
        {
            var exp = Fmt.Parse(ExpirationDate);
            if (exp == null) return "No date";
            var days = (exp.Value.Date - DateTime.Today).Days;
            if (days < 0) return "EXPIRED " + (-days) + " days";
            if (days == 0) return "Expires today";
            return "Expires in " + days + " days";
        }
    }

    public string Display => LotNumber + " - exp " + ExpirationDate + " - " + QuantityLeft + " left";

    public override string ToString() => Display;
}

public class TestRow
{
    public long Id { get; set; }
    public string Date { get; set; } = "";
    public string Patient { get; set; } = "";
    public string Type { get; set; } = "";
    public string Lot { get; set; } = "";
    public string Result { get; set; } = "";
    public string Confirmatory { get; set; } = "";
    public string Site { get; set; } = "";
    public string Tester { get; set; } = "";
}

public class FormRow
{
    public long Id { get; set; }
    public string Title { get; set; } = "";
    public string FormType { get; set; } = "";
    public string State { get; set; } = "";
    public string Patient { get; set; } = "";
    public string TestLabel { get; set; } = "";
    public string FileName { get; set; } = "";
    public string Uploaded { get; set; } = "";
    public string Path { get; set; } = "";
    public string Display => Title + " (" + FileName + ")";
}

public class TestRef
{
    public long Id { get; set; }
    public string Display { get; set; } = "";

    public override string ToString() => Display;
}

public class MileageRow
{
    public long Id { get; set; }
    public string Date { get; set; } = "";
    public string Staff { get; set; } = "";
    public string Purpose { get; set; } = "";
    public string Site { get; set; } = "";
    public double Start { get; set; }
    public double End { get; set; }
    public double Miles { get; set; }
    public string Notes { get; set; } = "";
}

public class MovementRow
{
    public long Id { get; set; }
    public string Date { get; set; } = "";
    public int Delta { get; set; }
    public string Reason { get; set; } = "";
    public string User { get; set; } = "";
    public string Change => Delta > 0 ? "+" + Delta : Delta.ToString();
    public string Text => Date + "  " + Change + "  " + Reason + "  " + User;
}

public class AuditRow
{
    public long Id { get; set; }
    public string Ts { get; set; } = "";
    public string User { get; set; } = "";
    public string Action { get; set; } = "";
    public string Entity { get; set; } = "";
    public string EntityId { get; set; } = "";
    public string Detail { get; set; } = "";

    /// <summary>The record the row points at, as the audit screen shows it.</summary>
    public string Ref => EntityId.Length == 0 ? Entity : Entity + " #" + EntityId;
}

public class WarningRow
{
    public string Level { get; set; } = "warn"; // danger | warn | info
    public string Text { get; set; } = "";
}

/// <summary>A reactive test that still waits for a confirmatory result.</summary>
public class PendingConfirmRow
{
    public long Id { get; set; }
    public string Date { get; set; } = "";
    public string Patient { get; set; } = "";
    public string Type { get; set; } = "";
    public string Result { get; set; } = "";
    public string Confirmatory { get; set; } = "";
    public string Site { get; set; } = "";
    public int Days { get; set; }

    public string Waiting => Confirmatory.Length == 0 ? Days + " days, no result" : "Pending " + Days + " days";
}

/// <summary>One test with the patient data that a state form needs.</summary>
public class TestDetail
{
    public long Id { get; set; }
    public long PatientId { get; set; }
    public string Code { get; set; } = "";
    public string FirstName { get; set; } = "";
    public string LastName { get; set; } = "";
    public string Dob { get; set; } = "";
    public string Sex { get; set; } = "";
    public string Address { get; set; } = "";
    public string Phone { get; set; } = "";
    public string Date { get; set; } = "";
    public string Type { get; set; } = "";
    public string Lot { get; set; } = "";
    public string Site { get; set; } = "";
    public string Tester { get; set; } = "";
    public string Result { get; set; } = "";
    public string Confirmatory { get; set; } = "";
    public string ConfirmDate { get; set; } = "";
    public string Linkage { get; set; } = "";

    public string Name => (FirstName + " " + LastName).Trim();
    public string Display => Date + "  " + Type + "  " + Result + "  (" + Code + ")";

    public override string ToString() => Display;
}

/// <summary>A login that the user list on the settings screen shows.</summary>
public class UserRow
{
    public string Username { get; set; } = "";
    public string Role { get; set; } = "";
    public string Created { get; set; } = "";
}
