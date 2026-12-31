using System.Numerics;

namespace AudioMeter.Core.Levels;

/// <summary>Digital approximation of the IEC A-weighting curve, normalized at 1 kHz.</summary>
internal sealed class AWeightingFilter
{
    private readonly Biquad[] _sections;
    private readonly double _gain;

    public AWeightingFilter(int sampleRate)
    {
        ArgumentOutOfRangeException.ThrowIfLessThanOrEqual(sampleRate, 2000);

        double Pole(double frequency)
        {
            double k = Math.PI * frequency / sampleRate;
            return (1 - k) / (1 + k);
        }

        double low = Pole(20.598997);
        double middleLow = Pole(107.65265);
        double middleHigh = Pole(737.86223);
        double high = Pole(12194.217);
        _sections =
        [
            new Biquad(-2, 1, low, low),
            new Biquad(-2, 1, middleLow, middleHigh),
            new Biquad(2, 1, high, high),
        ];

        Complex z = Complex.FromPolarCoordinates(1, -2 * Math.PI * 1000 / sampleRate);
        Complex response = Complex.One;
        foreach (var section in _sections)
        {
            response *= section.Response(z);
        }
        _gain = 1 / response.Magnitude;
    }

    public double Process(double sample)
    {
        foreach (var section in _sections)
        {
            sample = section.Process(sample);
        }
        return sample * _gain;
    }

    public void Reset()
    {
        foreach (var section in _sections)
        {
            section.Reset();
        }
    }

    private sealed class Biquad(double b1, double b2, double pole1, double pole2)
    {
        private readonly double _a1 = -(pole1 + pole2);
        private readonly double _a2 = pole1 * pole2;
        private double _x1, _x2, _y1, _y2;

        public double Process(double x)
        {
            double y = x + b1 * _x1 + b2 * _x2 - _a1 * _y1 - _a2 * _y2;
            _x2 = _x1;
            _x1 = x;
            _y2 = _y1;
            _y1 = y;
            return y;
        }

        public Complex Response(Complex z) =>
            (1 + b1 * z + b2 * z * z) / (1 + _a1 * z + _a2 * z * z);

        public void Reset() => _x1 = _x2 = _y1 = _y2 = 0;
    }
}
