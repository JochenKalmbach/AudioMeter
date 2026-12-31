using System.Runtime.InteropServices;
using AudioMeter.App.Audio;
using AudioMeter.Core;
using AudioMeter.Core.Calibration;

namespace AudioMeter.App.Dialogs;

public sealed class SinglePointCalibrationDialog : Form
{
    private readonly InputLevelService _inputLevelService;
    private readonly NumericUpDown _reference = new()
    {
        Minimum = (decimal)Constants.ScaleMinDba,
        Maximum = (decimal)Constants.ScaleMaxDba,
        DecimalPlaces = 1,
        Increment = 0.1m,
        Value = 70,
        Width = 90,
    };
    private readonly Label _level = new() { AutoSize = true, Text = "Measured input: waiting for signal…" };
    private readonly Label _status = new() { AutoSize = true, MaximumSize = new Size(420, 0) };
    private readonly Button _measure = new() { Text = "Measure", AutoSize = true, Enabled = false };
    private readonly Button _save = new() { Text = "Save", AutoSize = true, Enabled = false };
    private SinglePointCalibrationSession? _session;
    private double? _lastLevel;
    private int? _measurementInputLevel;

    public SinglePointCalibrationDialog(InputLevelService inputLevelService)
    {
        _inputLevelService = inputLevelService;
        Text = "Single-point calibration";
        FormBorderStyle = FormBorderStyle.FixedDialog;
        StartPosition = FormStartPosition.CenterParent;
        MaximizeBox = false;
        MinimizeBox = false;
        ShowInTaskbar = false;
        TopMost = true;
        AutoSize = true;
        AutoSizeMode = AutoSizeMode.GrowAndShrink;
        Padding = new Padding(16);

        var instruction = new Label
        {
            AutoSize = true,
            MaximumSize = new Size(420, 0),
            Text = "Place a reference sound meter next to the microphone. Play a steady 1 kHz tone externally, " +
                "starting at a safe, comfortable volume. Wait for the readings to stabilize, enter the reference " +
                "meter's dBA reading, then measure. Disable automatic gain control, avoid input clipping, " +
                "and keep the input gain and sound level unchanged.",
        };
        var referenceRow = new FlowLayoutPanel { AutoSize = true, WrapContents = false };
        referenceRow.Controls.Add(new Label { AutoSize = true, Text = "Reference level (dBA):", Margin = new Padding(3, 7, 3, 0) });
        referenceRow.Controls.Add(_reference);
        _measure.Click += (_, _) => StartMeasurement();
        _save.Click += (_, _) => SaveMeasurement();
        var cancel = new Button { Text = "Cancel", DialogResult = DialogResult.Cancel, AutoSize = true };
        AcceptButton = _measure;
        CancelButton = cancel;
        var buttons = new FlowLayoutPanel { AutoSize = true, FlowDirection = FlowDirection.RightToLeft, Dock = DockStyle.Fill };
        buttons.Controls.Add(cancel);
        buttons.Controls.Add(_save);
        buttons.Controls.Add(_measure);
        var layout = new FlowLayoutPanel { AutoSize = true, FlowDirection = FlowDirection.TopDown, WrapContents = false };
        layout.Controls.Add(instruction);
        layout.Controls.Add(referenceRow);
        layout.Controls.Add(_level);
        layout.Controls.Add(_status);
        layout.Controls.Add(buttons);
        Controls.Add(layout);
    }

    public SinglePointCalibration? Result { get; private set; }
    public int? CalibrationInputLevel { get; private set; }

    public void UpdateLevel(double levelDbfs)
    {
        _lastLevel = levelDbfs;
        _level.Text = $"Measured input: {levelDbfs:0.0} dBFS";
        _measure.Enabled = double.IsFinite(levelDbfs) && levelDbfs > Constants.SilenceFloorDbfs;
        if (_session is null || _session.IsComplete)
        {
            return;
        }
        if (!TryReadInputLevel(out int inputLevel))
        {
            return;
        }
        if (inputLevel != _measurementInputLevel)
        {
            CancelMeasurement("The input level changed; measure again.");
            return;
        }
        if (!_session.TryAdd(levelDbfs))
        {
            CancelMeasurement("No usable input signal; measure again.");
            return;
        }
        _status.Text = _session.IsComplete
            ? $"Measurement complete: {_session.MeanDbfs:0.0} dBFS. Check the reference value and save."
            : $"Measuring: {_session.Count} of {SinglePointCalibrationSession.RequiredReadings} readings.";
        _save.Enabled = _session.IsComplete;
        _measure.Enabled = _session.IsComplete;
        if (_session.IsComplete)
        {
            AcceptButton = _save;
        }
    }

    public void ClearLevel()
    {
        _lastLevel = null;
        _level.Text = "Measured input: no signal";
        CancelMeasurement("The audio input was lost; measure again.");
        _measure.Enabled = false;
    }

    public void UpdateInputLevel(int inputLevel)
    {
        if (_session is not null && inputLevel != _measurementInputLevel)
        {
            CancelMeasurement("The input level changed; measure again.");
        }
    }

    private void StartMeasurement()
    {
        if (_lastLevel is not double level || !double.IsFinite(level) || level <= Constants.SilenceFloorDbfs ||
            !TryReadInputLevel(out int inputLevel))
        {
            return;
        }
        _measurementInputLevel = inputLevel;
        _session = new SinglePointCalibrationSession();
        _save.Enabled = false;
        _measure.Enabled = false;
        _status.Text = $"Measuring: 0 of {SinglePointCalibrationSession.RequiredReadings} readings (about 3 seconds).";
    }

    private void SaveMeasurement()
    {
        if (_session is not { IsComplete: true } || !TryReadInputLevel(out int inputLevel))
        {
            return;
        }
        if (inputLevel != _measurementInputLevel)
        {
            CancelMeasurement("The input level changed; measure again.");
            return;
        }
        var result = new SinglePointCalibration((double)_reference.Value, _session.MeanDbfs, Constants.CalibrationSignalVersion);
        if (!CalibrationTable.TryCreateSinglePoint(result, out _))
        {
            CancelMeasurement("The measured level cannot be used for calibration.");
            return;
        }
        Result = result;
        CalibrationInputLevel = inputLevel;
        DialogResult = DialogResult.OK;
    }

    private bool TryReadInputLevel(out int inputLevel)
    {
        try
        {
            inputLevel = _inputLevelService.CurrentLevel;
            return true;
        }
        catch (Exception ex) when (ex is COMException or InvalidOperationException or ObjectDisposedException or NotSupportedException)
        {
            inputLevel = 0;
            CancelMeasurement($"The input level is unavailable: {ex.Message}");
            _measure.Enabled = false;
            return false;
        }
    }

    private void CancelMeasurement(string message)
    {
        _session = null;
        _measurementInputLevel = null;
        _save.Enabled = false;
        _measure.Enabled = _lastLevel is double level && double.IsFinite(level) && level > Constants.SilenceFloorDbfs;
        _status.Text = message;
        AcceptButton = _measure;
    }
}
