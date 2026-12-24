using Nexus.Models;

namespace Nexus.Services;

public sealed record PlayActivitySummary(long Last7DaysMilliseconds, int Last7DaysSessionCount);

/// <summary>Pure, dependency-free helpers over <see cref="PlaySession"/> history.</summary>
public static class PlaySessionStats
{
    private const int WindowDays = 7;

    /// <summary>
    /// Rolling 7*24h window ending at <paramref name="nowUtc"/>. Sessions spanning the
    /// cutoff are prorated to their overlap with the window; ends past
    /// <paramref name="nowUtc"/> are clamped to it. Sessions with
    /// EndedUtc &lt;= StartedUtc, or with no positive overlap, are ignored.
    /// </summary>
    public static PlayActivitySummary GetLast7Days(IEnumerable<PlaySession>? sessions, DateTime nowUtc)
    {
        if (sessions is null)
            return new PlayActivitySummary(0, 0);

        var cutoff = nowUtc.AddDays(-WindowDays);
        long totalMilliseconds = 0;
        var count = 0;

        foreach (var session in sessions)
        {
            if (session is null || session.EndedUtc <= session.StartedUtc)
                continue;

            var overlapStart = session.StartedUtc > cutoff ? session.StartedUtc : cutoff;
            var overlapEnd = session.EndedUtc < nowUtc ? session.EndedUtc : nowUtc;
            if (overlapEnd <= overlapStart)
                continue;

            totalMilliseconds += (overlapEnd - overlapStart).Ticks / TimeSpan.TicksPerMillisecond;
            count++;
        }

        return new PlayActivitySummary(totalMilliseconds, count);
    }

    /// <summary>Newest first by StartedUtc, then EndedUtc.</summary>
    public static IReadOnlyList<PlaySession> GetRecentSessions(IEnumerable<PlaySession>? sessions, int count = 5)
    {
        if (sessions is null || count <= 0)
            return Array.Empty<PlaySession>();

        return sessions
            .Where(session => session is not null)
            .OrderByDescending(session => session.StartedUtc)
            .ThenByDescending(session => session.EndedUtc)
            .Take(count)
            .ToList();
    }

    /// <summary>
    /// Keeps the newest <paramref name="maxCount"/> sessions (by StartedUtc, then
    /// EndedUtc) in place and restores chronological ascending order. Returns
    /// whether anything was removed. Only this list is mutated; no aggregates
    /// are touched.
    /// </summary>
    public static bool PruneSessions(List<PlaySession> sessions, int maxCount = 200)
    {
        if (sessions is null)
            return false;

        var kept = sessions
            .Where(session => session is not null)
            .OrderByDescending(session => session.StartedUtc)
            .ThenByDescending(session => session.EndedUtc)
            .Take(Math.Max(0, maxCount))
            .OrderBy(session => session.StartedUtc)
            .ThenBy(session => session.EndedUtc)
            .ToList();

        var removed = kept.Count != sessions.Count;
        sessions.Clear();
        sessions.AddRange(kept);
        return removed;
    }
}
