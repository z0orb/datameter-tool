using DataMeter.Core.Models;

namespace DataMeter.Core.Comparison;

public static class SessionComparer
{
    public static double CalculateBytesPerHour(long bytes, int activeSeconds)
    {
        if (bytes <= 0 || activeSeconds <= 0)
        {
            return 0.0;
        }

        return bytes * 3600.0 / activeSeconds;
    }

    public static double? CalculateDeltaPercent(double baseline, double comparison)
    {
        if (baseline <= 0.0)
        {
            return comparison > 0.0 ? null : 0.0;
        }

        return (comparison - baseline) * 100.0 / baseline;
    }

    public static SessionComparisonReport Compare(SessionReport sessionA, SessionReport sessionB)
    {
        ArgumentNullException.ThrowIfNull(sessionA);
        ArgumentNullException.ThrowIfNull(sessionB);

        var recA = sessionA.Session;
        var recB = sessionB.Session;

        var totalA = recA.TotalBytes;
        var totalB = recB.TotalBytes;
        var deltaTotal = totalB - totalA;

        var rxA = recA.TotalRxBytes;
        var rxB = recB.TotalRxBytes;
        var txA = recA.TotalTxBytes;
        var txB = recB.TotalTxBytes;

        var rateA = CalculateBytesPerHour(totalA, recA.ActiveSeconds);
        var rateB = CalculateBytesPerHour(totalB, recB.ActiveSeconds);
        var deltaRate = rateB - rateA;

        var summary = new SessionComparisonSummary(
            recA,
            recB,
            totalA,
            totalB,
            deltaTotal,
            CalculateDeltaPercent(totalA, totalB),
            rxA,
            rxB,
            rxB - rxA,
            txA,
            txB,
            txB - txA,
            rateA,
            rateB,
            deltaRate,
            CalculateDeltaPercent(rateA, rateB));

        var categories = BuildCategoryRows(sessionA, sessionB);
        var apps = BuildAppRows(sessionA, sessionB);

        return new SessionComparisonReport(summary, categories, apps);
    }

    private static List<CategoryComparisonRow> BuildCategoryRows(SessionReport sessionA, SessionReport sessionB)
    {
        var totalsA = new Dictionary<ActionCategory, long>();
        foreach (var action in sessionA.TopActions)
        {
            totalsA[action.Category] = totalsA.GetValueOrDefault(action.Category) + action.TotalBytes;
        }

        var totalsB = new Dictionary<ActionCategory, long>();
        foreach (var action in sessionB.TopActions)
        {
            totalsB[action.Category] = totalsB.GetValueOrDefault(action.Category) + action.TotalBytes;
        }

        var allCategories = new HashSet<ActionCategory>(totalsA.Keys);
        allCategories.UnionWith(totalsB.Keys);

        var rows = new List<CategoryComparisonRow>(allCategories.Count);
        foreach (var category in allCategories)
        {
            var bytesA = totalsA.GetValueOrDefault(category);
            var bytesB = totalsB.GetValueOrDefault(category);
            var rateA = CalculateBytesPerHour(bytesA, sessionA.Session.ActiveSeconds);
            var rateB = CalculateBytesPerHour(bytesB, sessionB.Session.ActiveSeconds);

            rows.Add(new CategoryComparisonRow(
                category,
                bytesA,
                bytesB,
                bytesB - bytesA,
                rateA,
                rateB,
                rateB - rateA));
        }

        rows.Sort(static (a, b) =>
        {
            var cmp = Math.Abs(b.DeltaBytes).CompareTo(Math.Abs(a.DeltaBytes));
            if (cmp != 0)
            {
                return cmp;
            }

            cmp = Math.Max(b.SessionABytes, b.SessionBBytes).CompareTo(Math.Max(a.SessionABytes, a.SessionBBytes));
            return cmp != 0 ? cmp : a.Category.CompareTo(b.Category);
        });

        return rows;
    }

    private static List<AppComparisonRow> BuildAppRows(SessionReport sessionA, SessionReport sessionB)
    {
        var appsA = new Dictionary<string, AppTrafficSummary>(StringComparer.OrdinalIgnoreCase);
        foreach (var app in sessionA.Apps)
        {
            appsA[app.AppKey] = app;
        }

        var appsB = new Dictionary<string, AppTrafficSummary>(StringComparer.OrdinalIgnoreCase);
        foreach (var app in sessionB.Apps)
        {
            appsB[app.AppKey] = app;
        }

        var allKeys = new HashSet<string>(appsA.Keys, StringComparer.OrdinalIgnoreCase);
        allKeys.UnionWith(appsB.Keys);

        var rows = new List<AppComparisonRow>(allKeys.Count);
        foreach (var key in allKeys)
        {
            appsA.TryGetValue(key, out var appA);
            appsB.TryGetValue(key, out var appB);

            var displayName = appB?.DisplayName ?? appA!.DisplayName;
            var isService = appB?.IsService ?? appA!.IsService;
            var rxA = appA?.RxBytes ?? 0;
            var txA = appA?.TxBytes ?? 0;
            var rxB = appB?.RxBytes ?? 0;
            var txB = appB?.TxBytes ?? 0;
            var bytesA = rxA + txA;
            var bytesB = rxB + txB;
            var rateA = CalculateBytesPerHour(bytesA, sessionA.Session.ActiveSeconds);
            var rateB = CalculateBytesPerHour(bytesB, sessionB.Session.ActiveSeconds);

            rows.Add(new AppComparisonRow(
                key,
                displayName,
                isService,
                bytesA,
                bytesB,
                bytesB - bytesA,
                rateA,
                rateB,
                rateB - rateA,
                rxA,
                txA,
                rxB,
                txB));
        }

        rows.Sort(static (a, b) =>
        {
            var cmp = Math.Abs(b.DeltaBytes).CompareTo(Math.Abs(a.DeltaBytes));
            if (cmp != 0)
            {
                return cmp;
            }

            cmp = Math.Max(b.SessionABytes, b.SessionBBytes).CompareTo(Math.Max(a.SessionABytes, a.SessionBBytes));
            return cmp != 0 ? cmp : string.Compare(a.DisplayName, b.DisplayName, StringComparison.OrdinalIgnoreCase);
        });

        return rows;
    }
}
