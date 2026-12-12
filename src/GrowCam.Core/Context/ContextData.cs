namespace GrowCam.Core.Context;

// The property names match the columns of the queries, and of the cache files, in snake_case.

public sealed record SensorSample(double Ts, double? Ph, double? Ec, double? WaterTempF, double? AirTempF,
    double? AirHumidity);

public sealed record Dose(double Ts, string? PumpId, double? VolumeMl, string? GrowStage, double? PhBefore);

public sealed record GrowEvent(double Ts, string? Type, string? TentId, string? Data, string? Note);

/// <summary>What happened around one light day. Events is null before grow records exist.</summary>
public sealed record ContextData(
    string Day,
    IReadOnlyList<SensorSample> Sensors,
    IReadOnlyList<Dose> Doses,
    IReadOnlyList<GrowEvent>? Events);
