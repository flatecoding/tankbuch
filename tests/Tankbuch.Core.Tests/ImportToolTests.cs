using Tankbuch.Core.Models;
using Tankbuch.Import;

namespace Tankbuch.Core.Tests;

/// <summary>CSV-Import alter Einträge (tools/Tankbuch.Import), Beispiele aus dem Papierheft.</summary>
public class ImportToolTests
{
    private static readonly DateTime Today = new(2026, 12, 17);

    private const string Header = "Datum;km;Menge;Preis;Gesamt;Voll;Kostenlos;Notiz\n";

    private static List<ImportRow> Read(string lines) =>
        EntryImporter.Read(CsvTable.Parse(Header + lines), "v", Today);

    [Fact]
    public void Reads_paid_charge_and_keeps_billed_total()
    {
        var row = Read("26.11.25;20972;41,537;0,40;16,53;;;").Single();

        Assert.Equal(RowStatus.New, row.Status);
        Assert.Equal(new DateTime(2025, 11, 26), row.Entry!.Date);
        Assert.Equal(20972, row.Entry.OdometerKm);
        Assert.Equal(41.537, row.Entry.Amount);
        Assert.Equal(0.40, row.Entry.PricePerUnit);
        Assert.Equal(16.53, row.Entry.TotalPrice);
        Assert.True(row.Entry.IsFull);
        Assert.Empty(row.Warnings); // 8 Cent Abweichung ist normal
    }

    [Fact]
    public void Calculates_total_or_price_when_missing()
    {
        var rows = Read("""
            22.01.26;20700;35,5;0,42;;;;
            23.01.26;20800;20;;8,00;;;
            """);

        Assert.Equal(14.91, rows[0].Entry!.TotalPrice);
        Assert.Equal(0.40, rows[1].Entry!.PricePerUnit);
    }

    [Fact]
    public void Free_charge_needs_only_date_and_km()
    {
        var row = Read("24.12.25;21570;;;;;x;Familie").Single();

        Assert.True(row.Entry!.IsFree);
        Assert.Null(row.Entry.Amount);
        Assert.Null(row.Entry.PricePerUnit);
        Assert.Equal(0, row.Entry.TotalPrice);
        Assert.Equal("Familie", row.Entry.Notes);
        Assert.False(row.Entry.IsPricePending);
    }

    [Fact]
    public void Placeholders_and_approximate_values_are_understood()
    {
        var row = Read("28.3.26;23741;ca. 25;—;—;;x;Britta").Single();

        Assert.Equal(25, row.Entry!.Amount);
        Assert.True(row.Entry.IsFree);
        Assert.Contains(row.Warnings, w => w.Contains("Schätzwert"));
    }

    [Fact]
    public void Missing_total_is_imported_as_billing_pending()
    {
        var row = Read("29.01.26;22151;;0,50;;;;").Single();

        Assert.Equal(RowStatus.New, row.Status);
        Assert.True(row.Entry!.IsPricePending);
        Assert.Equal(0.50, row.Entry.PricePerUnit);
    }

    [Fact]
    public void Swapped_columns_produce_a_warning()
    {
        // Im Heft vertauscht: 15,51 kWh / 37,226 € statt 37,226 kWh / 15,51 €
        var row = Read("15.07.26;26624;15,51;0,42;37,226;;;").Single();

        Assert.Contains(row.Warnings, w => w.Contains("vertauscht"));
    }

    [Fact]
    public void Unreadable_values_make_the_row_invalid()
    {
        var rows = Read("""
            9.2.26;?;36,314;0,40;14,53;;;
            31.02.26;22500;30;0,40;;;;
            """);

        Assert.All(rows, r => Assert.Equal(RowStatus.Invalid, r.Status));
        Assert.Contains("km-Stand fehlt", rows[0].Errors);
        Assert.Contains(rows[1].Errors, e => e.StartsWith("Datum"));
    }

    [Fact]
    public void Existing_entries_are_skipped_and_falling_km_is_reported()
    {
        var existing = new List<FuelEntry> { new() { VehicleId = "v", Date = new DateTime(2026, 1, 20), OdometerKm = 21973 } };
        var rows = Read("""
            20.01.26;21973;35,983;0,40;14,04;;;
            25.01.26;21900;10;0,40;;;;
            """);

        EntryImporter.CheckAgainst(rows, existing);

        Assert.Equal(RowStatus.Duplicate, rows[0].Status);
        Assert.Equal(RowStatus.New, rows[1].Status);
        Assert.Contains(rows[1].Warnings, w => w.StartsWith("km-Stand kleiner"));
    }

    [Fact]
    public void Comma_separated_files_with_quotes_work()
    {
        var table = CsvTable.Parse("Date,Odometer,Amount,Price,Total,Full,Free,Notes\n2026-01-15,20500,40.2,0.40,15.98,,,\"Lidl, gratis Parken\"");
        var row = EntryImporter.Read(table, "v", Today).Single();

        Assert.Equal(',', table.Separator);
        Assert.Equal(15.98, row.Entry!.TotalPrice);
        Assert.Equal("Lidl, gratis Parken", row.Entry.Notes);
    }
}
