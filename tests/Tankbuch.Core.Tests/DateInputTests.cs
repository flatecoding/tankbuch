using System.Globalization;

namespace Tankbuch.Core.Tests;

public sealed class DateInputTests
{
    private static readonly DateTime Today = new(2026, 12, 12);

    [Theory]
    [InlineData("de-DE", "15.01.2026", "2026-01-15")]
    [InlineData("de-DE", "15.1.26", "2026-01-15")]
    [InlineData("de-DE", "15.1.", "2026-01-15")]
    [InlineData("de-DE", "1501", "2026-01-15")]
    [InlineData("de-DE", "150125", "2025-01-15")]
    [InlineData("de-DE", "15012025", "2025-01-15")]
    [InlineData("de-DE", "2025-01-15", "2025-01-15")]
    [InlineData("de-DE", "24.12.", "2025-12-24")] // ohne Jahr nie in der Zukunft
    [InlineData("en-US", "1/15/2026", "2026-01-15")]
    [InlineData("ja-JP", "2026/1/15", "2026-01-15")]
    public void Reads_typed_dates(string culture, string text, string expected)
    {
        Assert.True(DateInput.TryParse(text, CultureInfo.GetCultureInfo(culture), Today, out var date));
        Assert.Equal(expected, date.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture));
    }

    [Theory]
    [InlineData("")]
    [InlineData("15")]
    [InlineData("31.2.2026")]
    [InlineData("15.13.2026")]
    [InlineData("15.1.202")]
    [InlineData("abc")]
    public void Rejects_incomplete_or_impossible_dates(string text)
    {
        Assert.False(DateInput.TryParse(text, CultureInfo.GetCultureInfo("de-DE"), Today, out _));
    }
}
