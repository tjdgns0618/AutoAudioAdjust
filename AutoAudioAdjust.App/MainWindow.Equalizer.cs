using AutoAudioAdjust.App.Audio;
using System.Runtime.InteropServices;
using Microsoft.Web.WebView2.Core;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using AutoAudioAdjust.App.Services;

namespace AutoAudioAdjust.App;

public partial class MainWindow
{
    private readonly List<Slider> _eqSliders = [];
    private readonly Dictionary<string, int[]> _curves = new()
    {
        ["기본"] = new int[11],
        ["저음 강화"] = [-7, 5, 6, 4, 2, 0, 0, 0, 0, 0, 0],
        ["보컬 강조"] = [-5, -3, -2, -1, 0, 2, 3, 4, 2, 0, -1],
        ["고음 강화"] = [-6, 0, 0, 0, 0, 0, 0, 1, 3, 4, 5],
        ["클래식"] = [-4, 2, 2, 1, 0, -1, -1, 0, 1, 2, 3],
        ["락"] = [-6, 4, 5, 3, 0, -2, -1, 2, 4, 3, 2]
    };
    private bool _settingCurve;
    private int _eqRevision;
    private int[]? _plottedLevels;

    private void Panel_Click(object sender, RoutedEventArgs e) => ShowPanel(sender == EqTab);

    private void ShowPanel(bool eq)
    {
        EqPanel.Visibility = eq ? Visibility.Visible : Visibility.Collapsed;
        VolumePanel.Visibility = eq ? Visibility.Collapsed : Visibility.Visible;
    }

    private void InitializeEq()
    {
        LoadEqButton.IsEnabled = _settings.SavedEq != null;
        foreach (var (name, values) in _curves)
        {
            var button = new Button { Content = name, Margin = new Thickness(2), Padding = new Thickness(2, 8, 2, 8) };
            button.Click += (_, _) => ApplyCurve(values);
            EqPresets.Children.Add(button);
        }
        foreach (var label in new[] { "31", "63", "125", "250", "500", "1k", "2k", "4k", "8k", "16k" })
            EqAxis.Children.Add(new TextBlock { Text = label, FontSize = 10, TextAlignment = TextAlignment.Center });
        string[] labels = ["프리앰프", "31 Hz", "63 Hz", "125 Hz", "250 Hz", "500 Hz", "1 kHz", "2 kHz", "4 kHz", "8 kHz", "16 kHz"];
        foreach (var label in labels)
        {
            int index = _eqSliders.Count;
            var row = new Grid { Height = 24, Margin = new Thickness(0, 3, 0, 3) };
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(60) });
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(62) });
            var title = new TextBlock { Text = label, Width = 58, VerticalAlignment = VerticalAlignment.Center };
            var readout = new TextBlock { FontFamily = new System.Windows.Media.FontFamily("Consolas"), FontSize = 13, TextAlignment = TextAlignment.Right, VerticalAlignment = VerticalAlignment.Center };
            var valueBox = new Border
            {
                Child = readout, Margin = new Thickness(6, 1, 0, 1), Padding = new Thickness(0, 0, 5, 0),
                CornerRadius = new CornerRadius(5), BorderThickness = new Thickness(1),
                BorderBrush = (Brush)FindResource("CardBorder"), Background = (Brush)FindResource("Inset")
            };
            Grid.SetColumn(valueBox, 2);
            row.Children.Add(title);
            row.Children.Add(valueBox);
            var slider = new Slider { Minimum = -12, Maximum = 12, IsSnapToTickEnabled = true,
                TickFrequency = 1, SmallChange = 1, LargeChange = 2, Value = _settings.EqLevels[index] };
            System.Windows.Automation.AutomationProperties.SetName(slider, label);
            void Display() => readout.Text = $"{slider.Value:+0;-0;0} dB";
            Display();
            slider.ValueChanged += (_, _) =>
            {
                Display();
                _settings.EqLevels[index] = (int)Math.Round(slider.Value);
                if (!_settingCurve) EnableCurve();
            };
            _eqSliders.Add(slider);
            Grid.SetColumn(slider, 1);
            row.Children.Add(slider);
            EqRows.Children.Add(row);
            if (index == 0)
                EqRows.Children.Add(new Border { Height = 1, Background = (Brush)FindResource("CardBorder"), Margin = new Thickness(0, 4, 0, 4) });
        }
        RefreshEq();
    }

    private void EqPlot_SizeChanged(object sender, SizeChangedEventArgs e) => DrawEqCurve();

    // Draw the ten user-set gains at octave intervals. Preamp is a separate control.
    private void DrawEqCurve()
    {
        double width = EqPlot.ActualWidth, height = EqPlot.ActualHeight;
        if (width <= 0 || height <= 0) return;
        var gains = _settings.EqLevels;
        Point At(int i) => new(width * i / 9, height * (12 - gains[i + 1]) / 24);
        var figure = new PathFigure { StartPoint = At(0) };
        for (int i = 1; i < 10; i++)
        {
            var a = At(i - 1);
            var b = At(i);
            double mid = (a.X + b.X) / 2;
            figure.Segments.Add(new BezierSegment(new Point(mid, a.Y), new Point(mid, b.Y), b, true));
        }
        EqLine.Data = new PathGeometry([figure]);
        var area = figure.Clone();
        area.Segments.Add(new LineSegment(new Point(width, height), false));
        area.Segments.Add(new LineSegment(new Point(0, height), false));
        area.IsClosed = true;
        EqArea.Data = new PathGeometry([area]);
    }

    private void ApplyCurve(int[] values)
    {
        _settingCurve = true;
        for (int i = 0; i < values.Length; i++) _eqSliders[i].Value = values[i];
        _settingCurve = false;
        EnableCurve();
    }

    private void EnableCurve()
    {
        EqSwitch.IsChecked = true;
        CommitEq();
    }

    private void SaveEq(object sender, RoutedEventArgs e)
    {
        _settings.SavedEq = [.. _settings.EqLevels];
        LoadEqButton.IsEnabled = true;
        RequestSave();
        RefreshEq();
    }

    private void LoadEq(object sender, RoutedEventArgs e)
    {
        if (_settings.SavedEq is { } saved) ApplyCurve(saved);
    }

    private void EqChanged(object sender, RoutedEventArgs e) => CommitEq();

    private void CommitEq()
    {
        if (_settings.UseSpotify)
        {
            _settings.SpotifyEqEnabled = EqSwitch.IsChecked == true;
            _spotifyError = null;
            SyncSpotifyOutput();
        }
        else _settings.EqEnabled = EqSwitch.IsChecked == true;
        RequestSave();
        RefreshEq();
    }

    private SpotifyOutput? _spotifyOutput;
    private string? _spotifyError;

    private void ShowSpotifyStatus()
    {
        EqStatus.Text = _spotifyError ?? (!_settings.SpotifyEqEnabled ? "실험 기능 · 꺼짐" :
            _settings.EqLevels.All(x => x == 0) ? "원음 · 모든 대역이 0 dB입니다." :
            _spotifyOutput?.HasSignal == true ? "실험 기능 · Spotify EQ 적용 중" : "Spotify EQ · 신호 대기 중");
    }

    private void StopSpotifyOutput()
    {
        if (_meter != null) _meter.Output = null;
        _spotifyOutput?.Dispose();
        _spotifyOutput = null;
        try { _player.Attenuate(false); }
        catch (COMException) { _player.Invalidate(); }
    }

    private void SyncSpotifyOutput()
    {
        if (!_settings.UseSpotify) return;
        try
        {
            if (!_settings.SpotifyEqEnabled || _settings.EqLevels.All(x => x == 0)
                || !_appVolumeRestored || _meter is not { IsCapturing: true, Error: null }
                || !_player.HasSession || _player.OutputId is not { } device)
            {
                StopSpotifyOutput();
                return;
            }
            if (_spotifyOutput != null && _spotifyOutput.DeviceId != device) StopSpotifyOutput();
            if (_spotifyOutput == null)
            {
                _spotifyOutput = new SpotifyOutput(device);
                _player.Attenuate(true);
                _meter.Output = _spotifyOutput;
            }
            if (_spotifyOutput.Failed) throw new InvalidOperationException(_spotifyOutput.Failure);
            if (!_player.CorrectLevel) throw new InvalidOperationException("Windows 앱 볼륨이 변경됐습니다.");
            _spotifyOutput.Update(_player.Muted ? 0 : _player.Volume, _settings.EqLevels);
        }
        catch (Exception ex) when (ex is COMException or InvalidOperationException or ArgumentException
            or NotSupportedException or NAudio.MmException)
        {
            StopSpotifyOutput();
            _settings.SpotifyEqEnabled = false;
            EqSwitch.IsChecked = false;
            _spotifyError = $"원음 복귀 · {ex.Message}";
            RequestSave();
        }
        finally { ShowSpotifyStatus(); }
    }

    private readonly HashSet<CoreWebView2Frame> _eqFrames = [];

    private void TrackEqFrame(CoreWebView2Frame frame)
    {
        _eqFrames.Add(frame);
        frame.Destroyed += (_, _) => _eqFrames.Remove(frame);
        frame.FrameCreated += (_, e) => TrackEqFrame(e.Frame);
    }

    private static async Task<string> ReadEqAsync(Func<Task<string>> execute)
    {
        try { return await execute(); }
        catch (Exception ex) when (ex is InvalidOperationException or ArgumentException or System.Runtime.InteropServices.COMException)
        {
            return "null"; // A navigation can destroy the frame during script execution.
        }
    }

    private async void RefreshEq()
    {

        int revision = ++_eqRevision;
        var levels = _settings.EqLevels;
        var preset = _curves.FirstOrDefault(pair => levels.SequenceEqual(pair.Value)).Key ?? "직접 조절";
        foreach (Button button in EqPresets.Children)
            button.Tag = Equals(button.Content, preset) ? "Selected" : null;
        if (_plottedLevels == null || !levels.SequenceEqual(_plottedLevels))
        {
            _plottedLevels = [.. levels];
            DrawEqCurve();
        }
        var saved = _settings.SavedEq != null && levels.SequenceEqual(_settings.SavedEq);
        EqHint.Text = (saved ? $"{preset} · 내 설정에 저장됨" : preset) +
            (levels[0] + levels.Skip(1).Max() > 0 ? " · 소리가 찌그러지면 프리앰프를 낮춰 주세요." : "");
        if (_settings.UseSpotify)
        {
            ShowSpotifyStatus();
            return;
        }
        if (!_settings.EqEnabled) EqStatus.Text = "꺼짐 · 원음";
        if (Browser.CoreWebView2 is not { } core)
        {
            if (_settings.EqEnabled) EqStatus.Text = "플레이어 준비 중";
            return;
        }
        var script = Equalizer.Update(_settings.EqEnabled, levels);
        var calls = new List<Task<string>> { ReadEqAsync(() => core.ExecuteScriptAsync(script)) };
        foreach (var frame in _eqFrames.ToArray())
            calls.Add(ReadEqAsync(() => frame.ExecuteScriptAsync(script)));
        var results = await Task.WhenAll(calls);
        if (revision != _eqRevision || !_settings.EqEnabled) return;
        if (levels.All(x => x == 0))
        {
            EqStatus.Text = "원음 · 모든 대역이 0 dB입니다.";
            return;
        }
        var result = new[] { "1", "4", "5", "3", "2" }.FirstOrDefault(results.Contains);
        EqStatus.Text = result switch
        {
            "1" => "EQ 적용 중 · 출력 신호 감지",
            "4" => "보호된 재생 경로 · EQ 미적용",
            "5" => "EQ 출력 신호 대기 중",
            "2" => "이 음원에는 EQ를 적용할 수 없습니다.",
            "3" => "플레이어를 클릭하면 EQ가 시작됩니다.",
            _ => _nowPlaying.IsPlaying ? "이 재생 방식에서는 EQ를 사용할 수 없습니다." : "재생 대기 중"
        };
    }
}
