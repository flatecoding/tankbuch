using SQLite;

namespace Tankbuch.Core.Models;

[Table("vehicles")]
public class Vehicle : ISyncEntity
{
    [PrimaryKey]
    public string Id { get; set; } = Guid.NewGuid().ToString("N");

    public string Name { get; set; } = string.Empty;

    public string? LicensePlate { get; set; }

    public EnergyType EnergyType { get; set; } = EnergyType.Diesel;

    public string? Notes { get; set; }

    /// <summary>Sortierung in der Fahrzeugliste (kleiner = weiter oben).</summary>
    public int SortOrder { get; set; }

    public long UpdatedAtUnixMs { get; set; }

    public bool IsDeleted { get; set; }

    [Ignore]
    public string UnitSymbol => EnergyType.UnitSymbol();
}
