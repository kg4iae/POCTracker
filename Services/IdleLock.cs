namespace POCTracker.Services;

/// <summary>Decides when the screen must lock because nobody used the app.</summary>
public static class IdleLock
{
    /// <summary>
    /// True when the idle time is at or past the limit.
    /// A limit of 0 or less turns the lock off.
    /// </summary>
    public static bool Due(TimeSpan idle, double minutes)
    {
        if (minutes <= 0) return false;
        if (idle < TimeSpan.Zero) return false;
        return idle >= TimeSpan.FromMinutes(minutes);
    }
}
