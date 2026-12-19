namespace AutoAudioAdjust.App.Models;

public sealed class AppSettings
{
    /// <summary>
    /// Version 1 measured Windows session peak readings, which ignore the app volume.
    /// Version 2 measures the true RMS of the audio the app actually plays. The old target is
    /// shifted so the old default (-18) lands on the new default (-28).
    /// </summary>
    public const int CurrentLevelScaleVersion = 2;
    private const double PeakToTrueRmsOffsetDb = 10;

    public double TargetLevelDb { get; set; } = -28;
    public int MinimumVolumePercent { get; set; } = 10;
    public int MaximumVolumePercent { get; set; } = 85;
    public bool AutoAdjustEnabled { get; set; } = true;

    /// <summary>What the window's X button does: ask each time, hide to the tray, or exit.</summary>
    public CloseAction CloseAction { get; set; } = CloseAction.Ask;

    /// <summary>The "still playing in the tray" balloon is shown only once.</summary>
    public bool TrayHintShown { get; set; }

    /// <summary>YouTube Music's own volume (0-100) and mute, restored when the player loads.</summary>
    public int? YouTubeMusicVolume { get; set; }
    public bool YouTubeMusicMuted { get; set; }
    public bool SpotifyEqEnabled { get; set; }
    public bool EqEnabled { get; set; }
    public int[] EqLevels { get; set; } = new int[11];
    public int[]? SavedEq { get; set; }
    public bool UseSpotify { get; set; }

    /// <summary>App (Windows session) volume and mute, restored when the player's sound starts.</summary>
    public int? AppVolumePercent { get; set; }
    public bool AppMuted { get; set; }

    /// <summary>Main window size and position (normal bounds) and whether it was maximized.</summary>
    public WindowPlacement? Window { get; set; }

    /// <summary>0 for files written before this property existed (version 1 scale).</summary>
    public int LevelScaleVersion { get; set; } = CurrentLevelScaleVersion;

    public void MigrateLevelScale()
    {
        if (LevelScaleVersion < CurrentLevelScaleVersion)
        {
            TargetLevelDb -= PeakToTrueRmsOffsetDb;
            LevelScaleVersion = CurrentLevelScaleVersion;
        }
    }

    public void Validate()
    {
        if (EqLevels is not { Length: 11 }) EqLevels = new int[11];
        if (SavedEq is not { Length: 11 }) SavedEq = null;
        for (int i = 0; i < 11; i++)
        {
            EqLevels[i] = Math.Clamp(EqLevels[i], -12, 12);
            if (SavedEq != null) SavedEq[i] = Math.Clamp(SavedEq[i], -12, 12);
        }
        TargetLevelDb = Math.Clamp(TargetLevelDb, Audio.Loudness.MinDb, Audio.Loudness.MaxDb);
        MinimumVolumePercent = Math.Clamp(MinimumVolumePercent, 0, 80);
        MaximumVolumePercent = Math.Clamp(MaximumVolumePercent, 20, 100);
        if (MaximumVolumePercent < MinimumVolumePercent + 5)
        {
            MaximumVolumePercent = Math.Min(100, MinimumVolumePercent + 5);
        }

        if (YouTubeMusicVolume is { } ytm)
        {
            YouTubeMusicVolume = Math.Clamp(ytm, 0, 100);
        }

        if (AppVolumePercent is { } app)
        {
            AppVolumePercent = Math.Clamp(app, 0, 100);
        }

        if (Window is { } w && (w.Width < 200 || w.Height < 200
            || !double.IsFinite(w.Left) || !double.IsFinite(w.Top)))
        {
            Window = null;
        }
    }
}

public enum CloseAction
{
    Ask,
    Tray,
    Exit
}

public sealed class WindowPlacement
{
    public double Left { get; set; }
    public double Top { get; set; }
    public double Width { get; set; }
    public double Height { get; set; }
    public bool Maximized { get; set; }
}
