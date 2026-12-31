namespace AudioMeter.Core.Levels;

/// <summary>
/// A-weights the mono signal and reports its exponentially time-weighted RMS level in dBFS
/// every 0.5 seconds.
/// </summary>
public sealed class LevelCalculator
{
    private readonly int _windowFrames;
    private readonly int _sampleRate;
    private readonly AWeightingFilter _filter;
    private double _meanSquare;
    private double _decay;
    private int _frames;

    public LevelCalculator(int sampleRate, int timeWeightingMilliseconds = 500)
    {
        _filter = new AWeightingFilter(sampleRate);
        _sampleRate = sampleRate;
        _windowFrames = (int)Math.Round(sampleRate * Constants.MeasurementIntervalSeconds);
        SetTimeWeighting(timeWeightingMilliseconds);
    }

    public void SetTimeWeighting(int milliseconds)
    {
        if (milliseconds is not (125 or 500 or 1000))
        {
            throw new ArgumentOutOfRangeException(nameof(milliseconds));
        }
        _decay = Math.Exp(-1000.0 / (_sampleRate * milliseconds));
    }

    public void Add(ReadOnlySpan<float> interleaved, int channels, Action<double> onWindowCompleted)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(channels, 1);
        int frameCount = interleaved.Length / channels;
        for (int f = 0; f < frameCount; f++)
        {
            double mono = 0;
            for (int c = 0; c < channels; c++)
            {
                mono += interleaved[f * channels + c];
            }
            double weighted = _filter.Process(mono / channels);
            _meanSquare = _decay * _meanSquare + (1 - _decay) * weighted * weighted;
            if (++_frames == _windowFrames)
            {
                onWindowCompleted(ToDbfs(_meanSquare));
                _frames = 0;
            }
        }
    }

    public void Reset()
    {
        _filter.Reset();
        _meanSquare = 0;
        _frames = 0;
    }

    private static double ToDbfs(double meanSquare)
    {
        if (meanSquare <= 0 || double.IsNaN(meanSquare))
        {
            return Constants.SilenceFloorDbfs;
        }
        double db = 10 * Math.Log10(meanSquare);
        return Math.Max(db, Constants.SilenceFloorDbfs);
    }
}
