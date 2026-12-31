# AudioMeter

AudioMeter is a small, always-on-top Windows sound-level monitor for churches,
events, and other venues. It listens to a selected audio input, converts its
measured level to an estimated dBA value using a calibration table, and displays
the current level in green, yellow, or red. A 90-minute chart helps you see how
the level changes over time.

Use it as a practical visual aid for spotting potentially loud sound levels. It
is not a substitute for a certified sound-level meter or professional acoustic
measurement.

## Features

- Live level display updated every 0.5 seconds.
- A-weighted input and selectable exponential time weighting: 125 ms (Fast),
  500 ms, or 1 s (Slow).
- Green, yellow, and red level zones with configurable thresholds (defaults:
  green through 70 dBA, yellow through 85 dBA, red above 85 dBA).
- A scrolling chart of recent readings covering up to 90 minutes.
- Selection of active Windows audio capture devices.
- Single-point calibration, guided calibration from 40 to 105 dBA in 5 dBA
  steps, or direct editing of the calibration table.
- Saved calibration associated with its audio input and input gain; the app
  indicates when a device or gain change makes recalibration necessary.
- Automatic saving of display settings and selected input.

## Screenshots

### Main meter

![AudioMeter main window showing the live level meter and history chart](AudioMeterMain.jpg)

### Color limits

![Color limits dialog for setting the green/yellow and yellow/red thresholds](AudioMeterColorLimits.jpg)

### Calibration

![Calibration dialog for measuring reference sound levels](AudioMeterCalibrate.jpg)

## Requirements

- Windows 10 or later to run the app.
- An active Windows audio capture input, such as a microphone or audio interface.
- For meaningful dBA estimates, a stable reference sound source and a separate,
  trusted sound-level reference for calibration.

## Build and run

Building the app from source requires the .NET 10 SDK. You do not need the SDK
just to run the app on Windows 10 or later.

From the repository root, run these commands in PowerShell:

```powershell
dotnet restore AudioMeter.sln
dotnet build AudioMeter.sln
dotnet run --project src\AudioMeter.App\AudioMeter.App.csproj
```

Run the core tests with:

```powershell
dotnet test tests\AudioMeter.Core.Tests\AudioMeter.Core.Tests.csproj
```

## Using the meter

1. Start AudioMeter. It opens as an always-on-top window and uses the selected
   input, or the Windows default capture input if none has been selected.
2. Open **Settings → Audio input** to choose an active capture device.
3. Use **Settings → Time weighting** to select the meter's response time.
   The selected time is a time constant, not the display refresh interval:
   older samples contribute with exponentially decreasing weight.
4. For a simple calibration, open **Settings → Calibration → Single-point…**.
   Place a trusted reference meter next to the microphone, play a steady 1 kHz
   tone externally at a safe, comfortable volume, wait for both readings to
   stabilize, and enter the reference meter's dBA reading. Select **Measure**;
   the app averages six consecutive live readings (about 3 seconds) in the
   power domain. Keep the sound and input gain stable until the measurement is
   complete, then save. This applies a constant dB offset and assumes a linear
   input; it does not correct the microphone's frequency response. Disable
   automatic gain control and avoid input clipping. The app does not detect
   either condition.

   Alternatively, open **Settings → Calibration → Step-by-step…** and follow the prompts using
   known reference levels. Calibration samples are taken at 40, 45, …, 105 dBA.
   Alternatively, use **Settings → Calibration → Edit table…** to type the dBFS
   value for each dBA row (-120 to 0, strictly increasing). The dialog shows the
   live dBFS and the resulting dBA for the edited table; valid edits apply to the
   meter immediately, **Save** stores them and **Cancel** reverts.
   Only one calibration mode is active at a time. Single-point calibration keeps
   the previous multi-point table; when editing it later, verify that its values
   apply to the current input and gain before saving.
5. Use **Settings → Color limits…** to adjust the green/yellow and yellow/red
   thresholds. Limits must be between 40 and 105 dBA, with the red threshold
   higher than the green threshold.
6. Monitor the current reading in the meter and use the chart to review recent
   changes. If input is unavailable or stops producing data, the app displays a
   status message and retries capture.

Until calibration is completed, the app displays an **Uncalibrated** warning and
the dBA values are approximate. AudioMeter mixes the input to mono, applies an
approximation of the A-weighting filter, exponentially averages the squared
signal with the selected time constant and maps the resulting RMS level through
the calibration table every half second. The history contains these live
readings, not an LAeq measurement. The resulting estimate depends on the microphone or input device,
placement, room, and input gain. Keep those conditions consistent with the
calibration setup. Changing the input device or its gain invalidates the saved
calibration until you recalibrate.
Calibrations saved before A-weighting and RMS measurement were introduced cannot
be reused and are marked invalid until a new calibration is saved. The filter
and complete microphone/input chain have not been certified to IEC 61672.
The digital filter approximates the A-weighting curve using a bilinear transform;
its high-frequency response depends on the capture sample rate. For example, at
48 kHz it attenuates a 16 kHz tone by about 13.1 dB relative to 1 kHz, versus
about 6.7 dB for the reference curve. A 96 kHz input reduces this discrepancy.

## Settings and data

AudioMeter saves settings, calibration points, selected input, and window
position in:

```text
%APPDATA%\AudioMeter\settings.json
```

## Continuous integration and releases

- **Pull requests to `main`** run the `PR Build` workflow, which builds the
  solution in Release configuration and runs the unit tests. Test results are
  uploaded as an artifact.
- **Every commit on `main`** runs the `Release` workflow: it builds, runs the
  tests, publishes the app, zips it as `AudioMeter-v1.0.<run number>-win.zip`,
  and publishes a GitHub release with the same version tag. The ZIP is also
  kept as a workflow run artifact.
- To get the app, download the ZIP from the latest
  [release](../../releases), extract it, and run `AudioMeter.App.exe` (the
  .NET 10 Desktop Runtime is required).
## Continuous integration and releases

- **Pull requests to `main`** run the `PR Build` workflow, which builds the
  solution in Release configuration and runs the unit tests. Test results are
  uploaded as an artifact.
- **Every commit on `main`** runs the `Release` workflow: it builds, runs the
  tests, publishes the app, zips it as `AudioMeter-v1.0.<run number>-win.zip`,
  and publishes a GitHub release with the same version tag. The ZIP is also
  kept as a workflow run artifact.
- To get the app, download the ZIP from the latest
  [release](../../releases), extract it, and run `AudioMeter.App.exe` (the
  .NET 10 Desktop Runtime is required).
## Dependency updates

[Renovate](https://docs.renovatebot.com/) keeps NuGet packages and GitHub
Actions up to date. It is configured in `.github/renovate.json` and requires the
Renovate GitHub App to be installed on the repository (one-time, by the owner).

- Updates are only proposed once a week, on Monday before 06:00 (Europe/Berlin).
- Renovate opens pull requests automatically; they run the `PR Build` workflow
  and are never merged automatically.
- Minor and patch updates are grouped into one pull request, major updates get
  their own labeled pull request, and at most 5 pull requests are open at once.
- To change the schedule, edit `schedule` and `timezone` in
  `.github/renovate.json`. To pause updates, set `"enabled": false` there or
  uninstall the app.

## Project layout

- `src\AudioMeter.App` — Windows Forms UI, audio capture, device selection, and
  calibration dialogs.
- `src\AudioMeter.Core` — level conversion, calibration, history, and settings
  logic.
- `tests\AudioMeter.Core.Tests` — core unit tests.
