namespace AudioMeter.Core.Calibration;

public sealed record SinglePointCalibration(double ReferenceDba, double LevelDbfs, int SignalVersion);

/// <summary>Collects six successive half-second readings for a one-point calibration.</summary>
public sealed class SinglePointCalibrationSession
{
    public const int RequiredReadings = 6;
    private double _powerSum;

    public int Count { get; private set; }
    public bool IsComplete => Count == RequiredReadings;

    public bool TryAdd(double levelDbfs)
    {
        if (IsComplete)
        {
            throw new InvalidOperationException("The calibration measurement is complete.");
        }
        double power = Math.Pow(10, levelDbfs / 10);
        if (!double.IsFinite(levelDbfs) || levelDbfs <= Constants.SilenceFloorDbfs ||
            !double.IsFinite(power) || !double.IsFinite(_powerSum + power))
        {
            return false;
        }
        _powerSum += power;
        Count++;
        return true;
    }

    public double MeanDbfs => IsComplete
        ? 10 * Math.Log10(_powerSum / Count)
        : throw new InvalidOperationException("The calibration measurement is not complete.");
}
