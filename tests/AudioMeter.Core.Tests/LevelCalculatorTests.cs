using AudioMeter.Core.Levels;

namespace AudioMeter.Core.Tests;

public class LevelCalculatorTests
{
    private const int SampleRate = 48000;

    private static float[] Tone(int sampleRate, double frequency, double seconds, float amplitude = 1)
    {
        return Enumerable.Range(0, (int)(sampleRate * seconds))
            .Select(i => amplitude * (float)Math.Sin(2 * Math.PI * frequency * i / sampleRate))
            .ToArray();
    }

    [Theory]
    [InlineData(44100, 100, -19.1)]
    [InlineData(48000, 100, -19.1)]
    [InlineData(44100, 1000, 0)]
    [InlineData(48000, 1000, 0)]
    [InlineData(44100, 4000, 1.0)]
    [InlineData(48000, 4000, 1.0)]
    [InlineData(96000, 10000, -2.49)]
    public void SteadySine_ApproximatesAWeightingCurve(int sampleRate, double frequency, double weightingDb)
    {
        var results = new List<double>();
        var calculator = new LevelCalculator(sampleRate, 125);

        calculator.Add(Tone(sampleRate, frequency, 3), 1, results.Add);

        double expected = 20 * Math.Log10(1 / Math.Sqrt(2)) + weightingDb;
        Assert.InRange(results[^1], expected - 0.3, expected + 0.3);
    }

    [Theory]
    [InlineData(125)]
    [InlineData(500)]
    [InlineData(1000)]
    public void SilenceAfterTone_DecaysWithSelectedTimeConstant(int milliseconds)
    {
        var results = new List<double>();
        var calculator = new LevelCalculator(SampleRate, milliseconds);
        calculator.Add(Tone(SampleRate, 1000, 3, 0.5f), 1, results.Add);
        double before = results[^1];

        calculator.Add(new float[SampleRate / 2], 1, results.Add);

        double expectedDecay = 10 / Math.Log(10) * 500.0 / milliseconds;
        Assert.InRange(before - results[^1], expectedDecay - 0.3, expectedDecay + 0.3);
    }

    [Fact]
    public void SwitchingTimeConstant_PreservesAccumulatedSignal()
    {
        var results = new List<double>();
        var calculator = new LevelCalculator(SampleRate, 1000);
        calculator.Add(Tone(SampleRate, 1000, 3, 0.5f), 1, results.Add);
        double before = results[^1];
        calculator.SetTimeWeighting(125);

        calculator.Add(new float[SampleRate / 2], 1, results.Add);

        double expectedDecay = 10 / Math.Log(10) * 4;
        Assert.InRange(before - results[^1], expectedDecay - 0.3, expectedDecay + 0.3);
    }

    [Fact]
    public void Stereo_IsMixedToMonoBeforeWeighting()
    {
        float[] tone = Tone(SampleRate, 1000, 3, 0.5f);
        float[] stereo = new float[tone.Length * 2];
        for (int i = 0; i < tone.Length; i++)
        {
            stereo[2 * i] = tone[i] * 2;
        }
        var monoResults = new List<double>();
        var stereoResults = new List<double>();
        new LevelCalculator(SampleRate).Add(tone, 1, monoResults.Add);
        new LevelCalculator(SampleRate).Add(stereo, 2, stereoResults.Add);

        Assert.Equal(monoResults[^1], stereoResults[^1], 6);
    }

    [Fact]
    public void ProcessingAcrossBuffers_MatchesSingleBuffer()
    {
        float[] tone = Tone(SampleRate, 1000, 1, 0.5f);
        var single = new List<double>();
        var split = new List<double>();
        new LevelCalculator(SampleRate).Add(tone, 1, single.Add);
        var calculator = new LevelCalculator(SampleRate);
        calculator.Add(tone.AsSpan(0, 12345), 1, split.Add);
        calculator.Add(tone.AsSpan(12345), 1, split.Add);

        Assert.Equal(single, split);
    }

    [Fact]
    public void Reset_ClearsFilterAndTimeWeightingState()
    {
        var calculator = new LevelCalculator(SampleRate);
        calculator.Add(Tone(SampleRate, 1000, 1), 1, _ => { });
        calculator.Reset();
        var results = new List<double>();

        calculator.Add(new float[SampleRate / 2], 1, results.Add);

        Assert.Equal(Constants.SilenceFloorDbfs, Assert.Single(results));
    }

    [Fact]
    public void Reporting_CompletesAfterExactlyHalfSecondOfFramesAcrossBuffers()
    {
        var calculator = new LevelCalculator(SampleRate);
        int count = 0;
        calculator.Add(new float[SampleRate / 2 - 1], 1, _ => count++);
        Assert.Equal(0, count);
        calculator.Add(new float[1], 1, _ => count++);
        Assert.Equal(1, count);
        calculator.Add(new float[SampleRate], 1, _ => count++);
        Assert.Equal(3, count);
    }
}
