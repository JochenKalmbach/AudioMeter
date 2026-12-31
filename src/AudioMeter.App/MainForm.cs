using AudioMeter.App.Audio;
using AudioMeter.App.Controls;
using AudioMeter.App.Dialogs;
using AudioMeter.Core;
using AudioMeter.Core.Calibration;
using AudioMeter.Core.History;
using AudioMeter.Core.Levels;
using AudioMeter.Core.Settings;
using System.Runtime.InteropServices;

namespace AudioMeter.App;

public sealed class MainForm : Form
{
    private static readonly TimeSpan StaleAfter = TimeSpan.FromSeconds(3);
    private static readonly TimeSpan RetryEvery = TimeSpan.FromSeconds(5);

    private readonly SettingsStore _store = new();
    private readonly AppSettings _settings;
    private readonly AudioCaptureService _capture = new();
    private readonly MeasurementHistory _history = new();
    private readonly MeterControl _meter = new() { Dock = DockStyle.Fill };
    private readonly HistoryChartControl _chart = new() { Dock = DockStyle.Fill };
    private readonly System.Windows.Forms.Timer _watchdog = new() { Interval = 500 };
    private readonly ToolStripMenuItem _inputMenu = new("&Audio input");
    private CalibrationTable _table = CalibrationTable.Default;
    private CalibrationTable? _storedCalibration;
    private LevelZones _zones;
    private InputLevelService? _inputLevelService;
    private CalibrationDialog? _calibrationDialog;
    private SinglePointCalibrationDialog? _singlePointDialog;
    private CalibrationTableDialog? _tableDialog;
    private DateTime _lastLevelAt = DateTime.MinValue;
    private DateTime _lastStartAttempt = DateTime.MinValue;
    private bool _noSignal = true;
    private bool _requireExactInputDevice;
    private bool _calibrationStale;

    public MainForm()
    {
        _settings = _store.Load();
        if (_settings.SinglePointCalibration is { } singlePoint)
        {
            CalibrationTable.TryCreateSinglePoint(singlePoint, out _storedCalibration);
        }
        else
        {
            _storedCalibration = _settings.CalibrationSignalVersion == Constants.CalibrationSignalVersion
                && CalibrationTable.TryCreate(_settings.Calibration, out var table, out _) ? table : null;
        }
        _capture.SetTimeWeighting(_settings.TimeWeightingMilliseconds);
        _zones = LevelZones.TryCreate(_settings.GreenYellowLimit, _settings.YellowRedLimit, out var zones, out _)
            ? zones! : LevelZones.Default;

        Text = "AudioMeter";
        TopMost = true;
        MinimumSize = new Size(320, 240);
        Size = new Size(480, 360);
        StartPosition = FormStartPosition.WindowsDefaultLocation;
        RestoreWindow();

        var layout = new TableLayoutPanel { Dock = DockStyle.Fill, RowCount = 2, ColumnCount = 1 };
        layout.RowStyles.Add(new RowStyle(SizeType.Percent, 60));
        layout.RowStyles.Add(new RowStyle(SizeType.Percent, 40));
        layout.Controls.Add(_meter, 0, 0);
        layout.Controls.Add(_chart, 0, 1);

        var menu = new MenuStrip();
        var settingsMenu = new ToolStripMenuItem("&Settings");
        var timeWeighting = new ToolStripMenuItem("&Time weighting");
        foreach (var (milliseconds, label) in new[]
        {
            (125, "125 ms (Fast)"),
            (500, "500 ms"),
            (1000, "1 s (Slow)"),
        })
        {
            var item = new ToolStripMenuItem(label) { Checked = _settings.TimeWeightingMilliseconds == milliseconds };
            item.Click += (_, _) =>
            {
                _settings.TimeWeightingMilliseconds = milliseconds;
                _capture.SetTimeWeighting(milliseconds);
                foreach (ToolStripMenuItem option in timeWeighting.DropDownItems)
                {
                    option.Checked = option == item;
                }
                SaveSettings();
            };
            timeWeighting.DropDownItems.Add(item);
        }
        var limits = new ToolStripMenuItem("&Color limits…");
        var calibrate = new ToolStripMenuItem("C&alibration");
        var calibrateSinglePoint = new ToolStripMenuItem("&Single-point…");
        var calibrateSteps = new ToolStripMenuItem("&Step-by-step…");
        var calibrateTable = new ToolStripMenuItem("&Edit table…");
        calibrate.DropDownItems.AddRange(new ToolStripItem[] { calibrateSinglePoint, calibrateSteps, calibrateTable });
        _inputMenu.DropDownOpening += (_, _) => PopulateInputMenu();
        _inputMenu.DropDownItems.Add(new ToolStripMenuItem("(loading)") { Enabled = false });
        limits.Click += (_, _) => EditLimits();
        calibrateSinglePoint.Click += (_, _) => RunSinglePointCalibration();
        calibrateSteps.Click += (_, _) => RunCalibration();
        calibrateTable.Click += (_, _) => RunCalibrationTable();
        settingsMenu.DropDownItems.AddRange(new ToolStripItem[] { _inputMenu, timeWeighting, limits, calibrate });
        menu.Items.Add(settingsMenu);
        MainMenuStrip = menu;

        Controls.Add(layout);
        Controls.Add(menu);

        ApplyZonesAndCalibration();
        _meter.Dba = null;
        _capture.LevelMeasured += level => BeginInvokeSafe(() => OnLevel(level));
        _capture.Failed += message => BeginInvokeSafe(() => OnFailed(message));
        _watchdog.Tick += (_, _) => OnWatchdog();

        Shown += (_, _) =>
        {
            if (_store.LoadWarning is { } warning)
            {
                _meter.StatusText = warning;
            }
            bool canStartCapture = InitializeInputConfiguration();
            if (canStartCapture)
            {
                StartCapture();
            }
            _watchdog.Start();
        };
        FormClosing += (_, _) => SaveWindow();
        FormClosed += (_, _) => DisposeInputLevelService();
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            _watchdog.Dispose();
            _capture.Dispose();
            DisposeInputLevelService();
        }
        base.Dispose(disposing);
    }

    private void BeginInvokeSafe(Action action)
    {
        if (IsDisposed || !IsHandleCreated)
        {
            return;
        }
        try
        {
            BeginInvoke(action);
        }
        catch (InvalidOperationException)
        {
            // Form closed while a capture callback was in flight.
        }
    }

    private void ApplyZonesAndCalibration()
    {
        _meter.Zones = _zones;
        _chart.Zones = _zones;
        _meter.IsCalibrated = _table.IsCalibrated;
    }

    private void StartCapture()
    {
        _lastStartAttempt = DateTime.UtcNow;
        try
        {
            string? notice = _capture.Start(_settings.InputDeviceId, _requireExactInputDevice);
            _lastLevelAt = DateTime.UtcNow;
            if (_table.IsCalibrated)
            {
                _meter.StatusText = notice;
            }
            else if (notice is not null)
            {
                _meter.StatusText = notice;
            }
        }
        catch (Exception ex)
        {
            SetNoSignal($"Cannot open audio input: {ex.Message}");
        }
    }

    private void OnLevel(double levelDbfs)
    {
        _lastLevelAt = DateTime.UtcNow;
        _noSignal = false;
        double dba = _table.ToDba(levelDbfs);
        _history.Add(new Measurement(DateTimeOffset.Now, levelDbfs, dba));
        _meter.Dba = dba;
        if (_meter.StatusText is not null && _meter.StatusText.StartsWith("Cannot", StringComparison.Ordinal))
        {
            _meter.StatusText = null;
        }
        _chart.SetHistory(_history.Snapshot());
        _calibrationDialog?.UpdateLevel(levelDbfs);
        _singlePointDialog?.UpdateLevel(levelDbfs);
        _tableDialog?.UpdateLevel(levelDbfs);
    }

    private bool InitializeInputConfiguration()
    {
        bool hasCalibrationMetadata = _settings.CalibrationInputDeviceId is not null ||
            _settings.CalibrationInputLevel is not null;
        if (!string.IsNullOrWhiteSpace(_settings.CalibrationInputDeviceId))
        {
            _settings.InputDeviceId = _settings.CalibrationInputDeviceId;
            _requireExactInputDevice = true;
        }
        if (string.IsNullOrWhiteSpace(_settings.InputDeviceId))
        {
            try
            {
                _settings.InputDeviceId = InputDeviceService.List().FirstOrDefault(device => device.IsDefault)?.Id;
            }
            catch (Exception ex) when (ex is COMException or InvalidOperationException)
            {
                _meter.StatusText = $"Cannot identify the audio input: {ex.Message}";
            }
        }
        if (string.IsNullOrWhiteSpace(_settings.InputDeviceId))
        {
            if (hasCalibrationMetadata)
            {
                SetCalibrationStale("The saved calibration input is unavailable; its calibration was not applied.");
                return false;
            }
            RefreshCalibrationValidity();
            return true;
        }

        try
        {
            ReplaceInputLevelService(_settings.InputDeviceId);
            int? levelToRestore = hasCalibrationMetadata ? _settings.CalibrationInputLevel : _settings.InputLevel;
            if (hasCalibrationMetadata &&
                (string.IsNullOrWhiteSpace(_settings.CalibrationInputDeviceId) || _settings.CalibrationInputLevel is null))
            {
                SetCalibrationStale("The saved calibration input settings are incomplete; recalibration is required.");
            }
            if (levelToRestore is int savedLevel)
            {
                _inputLevelService!.SetLevel(savedLevel);
            }
            _settings.InputLevel = _inputLevelService!.CurrentLevel;
            RefreshCalibrationValidity();
            SaveSettings();
            return true;
        }
        catch (Exception ex) when (ex is COMException or InvalidOperationException or ArgumentException or NotSupportedException)
        {
            DisposeInputLevelService();
            if (hasCalibrationMetadata)
            {
                SetCalibrationStale($"The saved calibration input is unavailable: {ex.Message}");
                return true;
            }
            _meter.StatusText = $"Input level control is unavailable: {ex.Message}";
            RefreshCalibrationValidity();
            return true;
        }
    }

    private void ReplaceInputLevelService(string deviceId)
    {
        DisposeInputLevelService();
        var service = new InputLevelService(deviceId);
        service.LevelChanged += OnInputLevelChanged;
        _inputLevelService = service;
    }

    private void DisposeInputLevelService()
    {
        if (_inputLevelService is not { } service)
        {
            return;
        }
        service.LevelChanged -= OnInputLevelChanged;
        _inputLevelService = null;
        service.Dispose();
    }

    private void OnInputLevelChanged(string deviceId, int inputLevel)
    {
        BeginInvokeSafe(() =>
        {
            if (_inputLevelService?.DeviceId != deviceId)
            {
                return;
            }
            _settings.InputLevel = inputLevel;
            if (_calibrationDialog is { IsDisposed: false } dialog)
            {
                dialog.UpdateInputLevel(inputLevel);
            }
            _singlePointDialog?.UpdateInputLevel(inputLevel);
            RefreshCalibrationValidity();
        });
    }

    private void RefreshCalibrationValidity()
    {
        if (_tableDialog is { IsDisposed: false })
        {
            // Keep the live preview of the table being edited.
            return;
        }
        if (_settings.SinglePointCalibration is not null &&
            (_storedCalibration is null || string.IsNullOrWhiteSpace(_settings.CalibrationInputDeviceId) ||
             _settings.CalibrationInputLevel is null))
        {
            SetCalibrationStale("The single-point calibration is invalid or incomplete; recalibration is required.");
            ApplyZonesAndCalibration();
            return;
        }
        if (_settings.SinglePointCalibration is null && _settings.Calibration.Count > 0 &&
            _settings.CalibrationSignalVersion != Constants.CalibrationSignalVersion)
        {
            SetCalibrationStale("The measurement method changed; recalibration is required.");
            ApplyZonesAndCalibration();
            return;
        }
        bool hasMetadata = _settings.CalibrationInputDeviceId is not null ||
            _settings.CalibrationInputLevel is not null;
        if (!hasMetadata)
        {
            _table = _storedCalibration ?? CalibrationTable.Default;
            if (_calibrationStale && _storedCalibration is not null)
            {
                _meter.StatusText = null;
                _calibrationStale = false;
            }
            ApplyZonesAndCalibration();
            return;
        }

        bool matches;
        try
        {
            matches = _storedCalibration is not null &&
                _settings.CalibrationInputDeviceId == _inputLevelService?.DeviceId &&
                _settings.CalibrationInputLevel == _inputLevelService?.CurrentLevel;
        }
        catch (Exception ex) when (ex is COMException or InvalidOperationException or NotSupportedException)
        {
            SetCalibrationStale($"The calibration input level is unavailable: {ex.Message}");
            ApplyZonesAndCalibration();
            return;
        }
        if (matches)
        {
            _table = _storedCalibration!;
            if (_calibrationStale)
            {
                _meter.StatusText = null;
                _calibrationStale = false;
            }
        }
        else
        {
            SetCalibrationStale("Input device or input level differs from the saved calibration; recalibration is required.");
        }
        ApplyZonesAndCalibration();
    }

    private void SetCalibrationStale(string message)
    {
        _table = CalibrationTable.Default;
        _meter.IsCalibrated = false;
        _meter.StatusText = message;
        _calibrationStale = true;
    }

    private void OnFailed(string message)
    {
        _capture.Stop();
        SetNoSignal(message);
    }

    private void SetNoSignal(string message)
    {
        _noSignal = true;
        _meter.Dba = null;
        _meter.StatusText = message;
        _calibrationDialog?.ClearLevel();
        _singlePointDialog?.ClearLevel();
        _tableDialog?.ClearLevel();
    }

    private void OnWatchdog()
    {
        var now = DateTime.UtcNow;
        if (_capture.IsRunning && !_noSignal && now - _lastLevelAt > StaleAfter)
        {
            _capture.Stop();
            SetNoSignal("No audio data received from the input.");
        }
        if (_noSignal)
        {
            _history.Add(new Measurement(DateTimeOffset.Now, Constants.SilenceFloorDbfs, null));
            _chart.SetHistory(_history.Snapshot());
            if (!_capture.IsRunning && now - _lastStartAttempt > RetryEvery)
            {
                StartCapture();
            }
        }
    }

    private void PopulateInputMenu()
    {
        _inputMenu.DropDownItems.Clear();
        IReadOnlyList<InputDevice> devices;
        try
        {
            devices = InputDeviceService.List();
        }
        catch (Exception ex)
        {
            _inputMenu.DropDownItems.Add(new ToolStripMenuItem($"Cannot list inputs: {ex.Message}") { Enabled = false });
            return;
        }
        if (devices.Count == 0)
        {
            _inputMenu.DropDownItems.Add(new ToolStripMenuItem("No audio inputs found") { Enabled = false });
            return;
        }
        bool hasSelection = devices.Any(d => d.Id == _settings.InputDeviceId);
        foreach (var device in devices)
        {
            var item = new ToolStripMenuItem(device.IsDefault ? $"{device.Name} (default)" : device.Name)
            {
                Checked = hasSelection ? device.Id == _settings.InputDeviceId : device.IsDefault,
                Tag = device.Id,
            };
            item.Click += (_, _) => SelectInput(device.Id);
            _inputMenu.DropDownItems.Add(item);
        }
    }

    private void SelectInput(string deviceId)
    {
        _settings.InputDeviceId = deviceId;
        _requireExactInputDevice = true;
        try
        {
            ReplaceInputLevelService(deviceId);
            _settings.InputLevel = _inputLevelService!.CurrentLevel;
        }
        catch (Exception ex) when (ex is COMException or InvalidOperationException or ArgumentException or NotSupportedException)
        {
            DisposeInputLevelService();
            SetNoSignal($"Cannot control selected input: {ex.Message}");
        }
        RefreshCalibrationValidity();
        SaveSettings();
        _capture.Stop();
        _noSignal = true;
        StartCapture();
    }

    private void EditLimits()
    {
        using var dialog = new LimitsDialog(_zones);
        if (dialog.ShowDialog(this) == DialogResult.OK && dialog.Result is { } zones)
        {
            _zones = zones;
            _settings.GreenYellowLimit = zones.GreenYellowLimit;
            _settings.YellowRedLimit = zones.YellowRedLimit;
            SaveSettings();
            ApplyZonesAndCalibration();
        }
    }

    private void RunCalibration()
    {
        if (_inputLevelService is not { } inputLevelService)
        {
            MessageBox.Show(this, "Input-level control is unavailable for the selected audio input.",
                "AudioMeter", MessageBoxButtons.OK, MessageBoxIcon.Warning);
            return;
        }
        try
        {
            using var dialog = new CalibrationDialog(inputLevelService);
            _calibrationDialog = dialog;
            DialogResult dialogResult = dialog.ShowDialog(this);
            _settings.InputLevel = inputLevelService.CurrentLevel;
            if (dialogResult == DialogResult.OK && dialog.Result is { } table)
            {
                _table = table;
                _storedCalibration = table;
                _settings.Calibration = table.Points.ToList();
                _settings.CalibrationSignalVersion = Constants.CalibrationSignalVersion;
                _settings.SinglePointCalibration = null;
                _settings.InputDeviceId = inputLevelService.DeviceId;
                _settings.CalibrationInputDeviceId = inputLevelService.DeviceId;
                _settings.CalibrationInputLevel = dialog.CalibrationInputLevel;
            }
            RefreshCalibrationValidity();
            SaveSettings();
        }
        catch (Exception ex) when (ex is COMException or InvalidOperationException or ObjectDisposedException or NotSupportedException)
        {
            MessageBox.Show(this, $"Calibration could not use the selected input: {ex.Message}",
                "AudioMeter", MessageBoxButtons.OK, MessageBoxIcon.Warning);
        }
        finally
        {
            _calibrationDialog = null;
        }
    }

    private void RunSinglePointCalibration()
    {
        if (_inputLevelService is not { } inputLevelService)
        {
            MessageBox.Show(this, "Input-level control is unavailable for the selected audio input.",
                "AudioMeter", MessageBoxButtons.OK, MessageBoxIcon.Warning);
            return;
        }
        try
        {
            using var dialog = new SinglePointCalibrationDialog(inputLevelService);
            _singlePointDialog = dialog;
            if (dialog.ShowDialog(this) == DialogResult.OK && dialog.Result is { } calibration &&
                CalibrationTable.TryCreateSinglePoint(calibration, out var table))
            {
                _storedCalibration = table;
                _settings.SinglePointCalibration = calibration;
                _settings.InputDeviceId = inputLevelService.DeviceId;
                _settings.InputLevel = dialog.CalibrationInputLevel;
                _settings.CalibrationInputDeviceId = inputLevelService.DeviceId;
                _settings.CalibrationInputLevel = dialog.CalibrationInputLevel;
                RefreshCalibrationValidity();
                SaveSettings();
            }
        }
        catch (Exception ex) when (ex is COMException or InvalidOperationException or ObjectDisposedException or NotSupportedException)
        {
            MessageBox.Show(this, $"Calibration could not use the selected input: {ex.Message}",
                "AudioMeter", MessageBoxButtons.OK, MessageBoxIcon.Warning);
        }
        finally
        {
            _singlePointDialog = null;
        }
    }

    private void RunCalibrationTable()
    {
        try
        {
            bool singlePointActive = _settings.SinglePointCalibration is not null;
            CalibrationTable initialTable = _table;
            if (singlePointActive)
            {
                initialTable = _settings.CalibrationSignalVersion == Constants.CalibrationSignalVersion &&
                    CalibrationTable.TryCreate(_settings.Calibration, out var savedTable, out _)
                    ? savedTable! : CalibrationTable.Default;
            }
            using var dialog = new CalibrationTableDialog(initialTable, singlePointActive);
            _tableDialog = dialog;
            dialog.TableChanged += table =>
            {
                _table = table;
                ApplyZonesAndCalibration();
            };
            DialogResult dialogResult = dialog.ShowDialog(this);
            _tableDialog = null;
            if (dialogResult == DialogResult.OK && dialog.Result is { } table)
            {
                _storedCalibration = table;
                _settings.Calibration = table.Points.ToList();
                _settings.CalibrationSignalVersion = Constants.CalibrationSignalVersion;
                _settings.SinglePointCalibration = null;
                if (_inputLevelService is { } inputLevelService)
                {
                    _settings.InputDeviceId = inputLevelService.DeviceId;
                    _settings.CalibrationInputDeviceId = inputLevelService.DeviceId;
                    _settings.CalibrationInputLevel = inputLevelService.CurrentLevel;
                }
                else
                {
                    _settings.CalibrationInputDeviceId = null;
                    _settings.CalibrationInputLevel = null;
                }
                SaveSettings();
            }
        }
        catch (Exception ex) when (ex is COMException or InvalidOperationException or ObjectDisposedException or NotSupportedException)
        {
            MessageBox.Show(this, $"Calibration could not use the selected input: {ex.Message}",
                "AudioMeter", MessageBoxButtons.OK, MessageBoxIcon.Warning);
        }
        finally
        {
            _tableDialog = null;
            RefreshCalibrationValidity();
        }
    }

    private void SaveSettings()
    {
        try
        {
            _store.Save(_settings);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            MessageBox.Show(this, $"Settings could not be saved: {ex.Message}", "AudioMeter",
                MessageBoxButtons.OK, MessageBoxIcon.Warning);
        }
    }

    private void RestoreWindow()
    {
        if (_settings.Window is not { Width: > 0, Height: > 0 } w)
        {
            return;
        }
        var bounds = new Rectangle(w.X, w.Y, Math.Max(w.Width, MinimumSize.Width), Math.Max(w.Height, MinimumSize.Height));
        if (Screen.AllScreens.Any(s => s.WorkingArea.IntersectsWith(bounds)))
        {
            StartPosition = FormStartPosition.Manual;
            Bounds = bounds;
        }
    }

    private void SaveWindow()
    {
        var b = WindowState == FormWindowState.Normal ? Bounds : RestoreBounds;
        _settings.Window = new WindowSettings { X = b.X, Y = b.Y, Width = b.Width, Height = b.Height };
        try
        {
            _store.Save(_settings);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // Window bounds are not worth interrupting shutdown for.
        }
    }
}
