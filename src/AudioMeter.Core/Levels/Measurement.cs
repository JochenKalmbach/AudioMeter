namespace AudioMeter.Core.Levels;

/// <summary>One time-weighted measurement, reported every 0.5 s. Dba is null when there is no signal (gap).</summary>
public sealed record Measurement(DateTimeOffset Timestamp, double LevelDbfs, double? Dba);
