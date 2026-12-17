namespace Tankbuch.Core.Statistics;

/// <summary>Zeitraum der Auswertung. <c>null</c> = offen (z. B. "Gesamt").</summary>
public sealed record StatisticsPeriod(DateTime? From, DateTime? To)
{
    public static StatisticsPeriod All { get; } = new(null, null);

    public static StatisticsPeriod Last12Months(DateTime today) =>
        new(new DateTime(today.Year, today.Month, 1).AddMonths(-11), today.Date);

    public static StatisticsPeriod Year(int year) =>
        new(new DateTime(year, 1, 1), new DateTime(year, 12, 31));

    public bool Contains(DateTime date) =>
        (From is null || date.Date >= From.Value.Date) && (To is null || date.Date <= To.Value.Date);
}

/// <summary>Kennzahlen eines Zeitraums.</summary>
/// <param name="EntryCount">Anzahl Tank-/Ladevorgänge.</param>
/// <param name="DistanceKm">Gefahrene km (Summe der Strecken seit dem jeweils vorherigen Eintrag).</param>
/// <param name="TotalAmount">Getankte Liter bzw. geladene kWh.</param>
/// <param name="TotalCost">Summe aller bekannten Preise.</param>
/// <param name="AverageConsumptionPer100Km">Gewichteter Durchschnitt über alle Verbrauchsabschnitte.</param>
/// <param name="AverageCostPer100Km">Gewichteter Durchschnitt über alle Abschnitte mit vollständigen Preisen.</param>
/// <param name="AveragePricePerUnit">Mengengewichteter Durchschnittspreis.</param>
/// <param name="AverageDistanceBetweenKm">Ø km zwischen zwei Tank-/Ladevorgängen.</param>
/// <param name="AverageCostPerMonth">Kosten geteilt durch die Monate des Zeitraums.</param>
/// <param name="PendingPriceCount">Einträge ohne Preis ("Abrechnung offen").</param>
/// <param name="UnknownAmountCount">Einträge ohne Mengenangabe (z. B. kostenlos privat geladen).</param>
/// <param name="FreeCount">Kostenlose Tank-/Ladevorgänge.</param>
public sealed record StatisticsSummary(
    int EntryCount,
    int DistanceKm,
    double TotalAmount,
    double TotalCost,
    double? AverageConsumptionPer100Km,
    double? AverageCostPer100Km,
    double? AveragePricePerUnit,
    double? AverageDistanceBetweenKm,
    double? AverageCostPerMonth,
    int PendingPriceCount,
    int UnknownAmountCount = 0,
    int FreeCount = 0);

/// <summary>Ein Balken: Kosten eines Monats oder Jahres.</summary>
public sealed record CostBucket(DateTime Start, double Cost);

/// <summary>Ein Punkt einer Zeitreihe (Verbrauch oder Preis).</summary>
public sealed record SeriesPoint(DateTime Date, double Value);

/// <summary>Eine Zeile der Jahresübersicht.</summary>
public sealed record YearSummary(
    int Year,
    int EntryCount,
    int DistanceKm,
    double TotalAmount,
    double TotalCost,
    double? AverageConsumptionPer100Km);

/// <summary>Ein Bestwert mit Datum, z. B. niedrigster Verbrauch.</summary>
public sealed record RecordValue(DateTime Date, double Value);

public sealed record StatisticsRecords(
    RecordValue? LowestConsumption,
    RecordValue? HighestConsumption,
    RecordValue? LowestPrice,
    RecordValue? HighestPrice,
    RecordValue? LongestDistance);

public sealed record StatisticsReport(
    StatisticsSummary Summary,
    IReadOnlyList<CostBucket> MonthlyCosts,
    IReadOnlyList<CostBucket> YearlyCosts,
    IReadOnlyList<SeriesPoint> Consumption,
    IReadOnlyList<SeriesPoint> PricePerUnit,
    IReadOnlyList<YearSummary> Years,
    StatisticsRecords Records);

/// <summary>
/// Wertet berechnete Einträge (<see cref="FuelStatistics.Calculate"/>) für einen Zeitraum aus.
/// Die Einträge dürfen von mehreren Fahrzeugen stammen, solange jedes Fahrzeug für sich berechnet wurde –
/// Summen bleiben dann richtig. Ob Verbrauch und Preis über Fahrzeuge hinweg sinnvoll sind
/// (gleiche Einheit), entscheidet der Aufrufer.
/// </summary>
public static class StatisticsCalculator
{
    /// <summary>Höchstens so viele Monatsbalken werden geliefert (die jüngsten).</summary>
    public const int MaxMonths = 12;

    public static StatisticsReport Build(IEnumerable<EntryStatistics> allStats, StatisticsPeriod period, DateTime today)
    {
        // Verbrauch braucht den Vorgänger – deshalb vorher über alle Einträge berechnet und erst jetzt gefiltert.
        var stats = allStats
            .Where(s => period.Contains(s.Entry.Date))
            .OrderBy(s => s.Entry.Date)
            .ThenBy(s => s.Entry.OdometerKm)
            .ToList();

        return new StatisticsReport(
            Summarize(stats, period, today),
            BuildMonthlyCosts(stats, period, today),
            BuildYearlyCosts(stats),
            stats.Where(s => s.ConsumptionPer100Km is not null)
                .Select(s => new SeriesPoint(s.Entry.Date.Date, s.ConsumptionPer100Km!.Value))
                .ToList(),
            stats.Where(s => s.Entry.PricePerUnit is not null)
                .Select(s => new SeriesPoint(s.Entry.Date.Date, s.Entry.PricePerUnit!.Value))
                .ToList(),
            stats.GroupBy(s => s.Entry.Date.Year)
                .OrderByDescending(g => g.Key)
                .Select(g =>
                {
                    var year = g.ToList();
                    var (consumption, _) = WeightedAverages(year);
                    return new YearSummary(
                        g.Key,
                        year.Count,
                        year.Sum(s => s.DistanceSincePreviousKm ?? 0),
                        year.Sum(s => s.Entry.Amount ?? 0),
                        year.Sum(s => s.Entry.TotalPrice ?? 0),
                        consumption);
                })
                .ToList(),
            FindRecords(stats));
    }

    private static StatisticsSummary Summarize(List<EntryStatistics> stats, StatisticsPeriod period, DateTime today)
    {
        if (stats.Count == 0)
        {
            return new StatisticsSummary(0, 0, 0, 0, null, null, null, null, null, 0);
        }

        var distances = stats.Where(s => s.DistanceSincePreviousKm is > 0).Select(s => s.DistanceSincePreviousKm!.Value).ToList();
        var priced = stats.Where(s => s.Entry.TotalPrice is not null).ToList();
        var totalCost = priced.Sum(s => s.Entry.TotalPrice!.Value);
        // Ø Preis pro Einheit nur über Einträge mit bekannter Menge.
        var withAmount = priced.Where(s => s.Entry.HasAmount).ToList();
        var pricedAmount = withAmount.Sum(s => s.Entry.Amount!.Value);
        var (consumption, costPer100) = WeightedAverages(stats);

        // Offener Zeitraum: vom ersten bis zum letzten Eintrag. Laufendes Jahr: nur bis heute.
        var first = period.From ?? stats[0].Entry.Date;
        var last = period.To switch
        {
            null => stats[^1].Entry.Date,
            { } to when to > today => today,
            { } to => to,
        };
        var months = MonthsBetween(first, last);

        return new StatisticsSummary(
            EntryCount: stats.Count,
            DistanceKm: distances.Sum(),
            TotalAmount: stats.Sum(s => s.Entry.Amount ?? 0),
            TotalCost: totalCost,
            AverageConsumptionPer100Km: consumption,
            AverageCostPer100Km: costPer100,
            AveragePricePerUnit: pricedAmount > 0 ? withAmount.Sum(s => s.Entry.TotalPrice!.Value) / pricedAmount : null,
            AverageDistanceBetweenKm: distances.Count > 0 ? distances.Average() : null,
            AverageCostPerMonth: priced.Count > 0 && months > 0 ? totalCost / months : null,
            PendingPriceCount: stats.Count(s => s.Entry.IsPricePending && !s.IsMissedRefuel),
            UnknownAmountCount: stats.Count(s => !s.Entry.HasAmount && !s.IsMissedRefuel),
            FreeCount: stats.Count(s => s.Entry.IsFree));
    }

    /// <summary>Durchschnitt = Summe Menge / Summe km (gewichtet, nicht Mittel der Mittel).</summary>
    private static (double? Consumption, double? CostPer100Km) WeightedAverages(IEnumerable<EntryStatistics> stats)
    {
        double consumptionKm = 0, consumptionAmount = 0, costKm = 0, costSum = 0;
        foreach (var s in stats)
        {
            if (s.ConsumptionSpanKm is not { } km)
            {
                continue;
            }

            // Kosten auch für Abschnitte mit unbekannter Menge (z. B. kostenlos privat geladen)
            if (s.ConsumptionPer100Km is { } per100)
            {
                consumptionKm += km;
                consumptionAmount += per100 * km / 100.0;
            }

            if (s.CostPer100Km is { } cost)
            {
                costKm += km;
                costSum += cost * km / 100.0;
            }
        }

        return (
            consumptionKm > 0 ? consumptionAmount / consumptionKm * 100.0 : null,
            costKm > 0 ? costSum / costKm * 100.0 : null);
    }

    /// <summary>Lückenlose Monate (auch ohne Kosten) – die letzten <see cref="MaxMonths"/> des Zeitraums.</summary>
    private static List<CostBucket> BuildMonthlyCosts(List<EntryStatistics> stats, StatisticsPeriod period, DateTime today)
    {
        if (stats.Count == 0 && period.From is null)
        {
            return [];
        }

        var end = period.To is { } to && to < today ? to : today;
        if (period.To is null && stats.Count > 0 && stats[^1].Entry.Date > end)
        {
            end = stats[^1].Entry.Date;
        }

        var endMonth = new DateTime(end.Year, end.Month, 1);
        var startMonth = endMonth.AddMonths(-(MaxMonths - 1));
        var periodStart = period.From ?? (stats.Count > 0 ? stats[0].Entry.Date : endMonth);
        var firstMonth = new DateTime(periodStart.Year, periodStart.Month, 1);
        if (firstMonth > startMonth)
        {
            startMonth = firstMonth;
        }

        var costs = stats
            .Where(s => s.Entry.TotalPrice is not null)
            .GroupBy(s => new DateTime(s.Entry.Date.Year, s.Entry.Date.Month, 1))
            .ToDictionary(g => g.Key, g => g.Sum(s => s.Entry.TotalPrice!.Value));

        var result = new List<CostBucket>();
        for (var month = startMonth; month <= endMonth; month = month.AddMonths(1))
        {
            result.Add(new CostBucket(month, costs.GetValueOrDefault(month)));
        }

        return result;
    }

    private static List<CostBucket> BuildYearlyCosts(List<EntryStatistics> stats)
    {
        if (stats.Count == 0)
        {
            return [];
        }

        var costs = stats
            .Where(s => s.Entry.TotalPrice is not null)
            .GroupBy(s => s.Entry.Date.Year)
            .ToDictionary(g => g.Key, g => g.Sum(s => s.Entry.TotalPrice!.Value));

        var result = new List<CostBucket>();
        for (var year = stats[0].Entry.Date.Year; year <= stats[^1].Entry.Date.Year; year++)
        {
            result.Add(new CostBucket(new DateTime(year, 1, 1), costs.GetValueOrDefault(year)));
        }

        return result;
    }

    private static StatisticsRecords FindRecords(List<EntryStatistics> stats)
    {
        static RecordValue? Pick(IEnumerable<(DateTime Date, double Value)> values, bool highest)
        {
            var list = values.ToList();
            if (list.Count == 0)
            {
                return null;
            }

            var best = highest ? list.MaxBy(v => v.Value) : list.MinBy(v => v.Value);
            return new RecordValue(best.Date, best.Value);
        }

        var consumption = stats.Where(s => s.ConsumptionPer100Km is not null)
            .Select(s => (s.Entry.Date.Date, s.ConsumptionPer100Km!.Value)).ToList();
        var prices = stats.Where(s => s.Entry.PricePerUnit is not null)
            .Select(s => (s.Entry.Date.Date, s.Entry.PricePerUnit!.Value)).ToList();
        var distances = stats.Where(s => s.DistanceSincePreviousKm is > 0)
            .Select(s => (s.Entry.Date.Date, (double)s.DistanceSincePreviousKm!.Value)).ToList();

        return new StatisticsRecords(
            Pick(consumption, highest: false),
            Pick(consumption, highest: true),
            Pick(prices, highest: false),
            Pick(prices, highest: true),
            Pick(distances, highest: true));
    }

    /// <summary>Angefangene Monate zwischen zwei Daten, beide einschließlich (Jan–Mär = 3).</summary>
    public static int MonthsBetween(DateTime from, DateTime to)
    {
        if (to < from)
        {
            return 0;
        }

        return (to.Year - from.Year) * 12 + to.Month - from.Month + 1;
    }
}

/// <summary>"Runde" Achsenskala für Diagramme: 0 / 50 / 100 / 150 statt 0 / 47,3 / 94,6 …</summary>
public static class NiceScale
{
    /// <summary>Liefert Minimum, Maximum und Schrittweite für etwa <paramref name="ticks"/> Teilstriche.</summary>
    public static (double Min, double Max, double Step) For(double min, double max, int ticks = 4)
    {
        if (double.IsNaN(min) || double.IsNaN(max))
        {
            return (0, 1, 0.25);
        }

        if (max < min)
        {
            (min, max) = (max, min);
        }

        if (Math.Abs(max - min) < 1e-9)
        {
            // Nur ein Wert: etwas Luft drumherum
            var pad = Math.Abs(max) > 1e-9 ? Math.Abs(max) * 0.1 : 1;
            min -= pad;
            max += pad;
        }

        var step = NiceNumber((max - min) / Math.Max(1, ticks), round: true);
        var niceMin = Math.Floor(min / step) * step;
        var niceMax = Math.Ceiling(max / step) * step;
        return (niceMin, niceMax, step);
    }

    private static double NiceNumber(double value, bool round)
    {
        var exponent = Math.Floor(Math.Log10(value));
        var fraction = value / Math.Pow(10, exponent);
        double nice = round
            ? fraction switch { < 1.5 => 1, < 3 => 2, < 7 => 5, _ => 10 }
            : fraction switch { <= 1 => 1, <= 2 => 2, <= 5 => 5, _ => 10 };
        return nice * Math.Pow(10, exponent);
    }
}
