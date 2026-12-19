using System.Runtime.InteropServices;
using System.Text.Json;
using Microsoft.Web.WebView2.Core;

namespace AutoAudioAdjust.App.Services;

/// <summary>What the YouTube Music page is playing right now.</summary>
public sealed record NowPlaying(
    bool HasPlayer,
    bool IsPlaying,
    string Title,
    string Artist,
    string? ArtworkUrl,
    double? Volume,
    bool Muted,
    double? Position = null,
    double? Duration = null)
{
    public static readonly NowPlaying Empty = new(false, false, "", "", null, null, false);

    public bool HasTrack => !string.IsNullOrWhiteSpace(Title);
}

/// <summary>
/// Reads state from and sends commands to the YouTube Music page running in WebView2.
/// Uses the page's Media Session metadata, the YouTube player API on #movie_player, and the
/// player bar buttons, so behaviour matches clicking YouTube Music itself.
/// </summary>
public sealed class YouTubeMusicBridge(CoreWebView2 core)
{
    // Range inputs snap assigned values to their step before Spotify receives the event.
    // Keep the finer step on the live control, including after Spotify replaces it.
    private const string SpotifyVolumeInput = """
        (() => {
          const input = document.querySelector('[data-testid="volume-bar"] input[type=range]');
          if (!input) return null;
          const span = Number(input.max || 100) - Number(input.min || 0);
          if (span > 0 && input.step !== 'any' && Number(input.step || 1) > span / 100)
            input.step = String(span / 100);
          return input;
        })()
        """;

    private const string SpotifyState = $$"""
        (() => {
          const find = id => document.querySelector('[data-testid="' + id + '"]');
          const meta = navigator.mediaSession?.metadata;
          const play = find('control-button-playpause');
          const slider = {{SpotifyVolumeInput}};
          const min = Number(slider?.min || 0);
          const span = Number(slider?.max || 100) - min;
          const volume = slider && span > 0 ? 100 * (slider.valueAsNumber - min) / span : null;
          const seconds = id => {
            const value = find(id)?.textContent.trim();
            return value && /^\d+(:\d+)+$/.test(value)
              ? value.split(':').reduce((sum, n) => sum * 60 + Number(n), 0) : null;
          };
          return {
            hasPlayer: !!play,
            playing: navigator.mediaSession?.playbackState === 'playing' ||
              /pause|일시.?정지/i.test(play?.ariaLabel || ''),
            title: find('context-item-info-title')?.innerText || meta?.title || '',
            artist: find('context-item-info-artist')?.innerText || meta?.artist || '',
            art: meta?.artwork?.at(-1)?.src || find('cover-art-image')?.querySelector('img')?.src || null,
            volume, muted: volume === 0,
            position: seconds('playback-position'), duration: seconds('playback-duration')
          };
        })()
        """;

    private const string StateScript = """
        (() => {
          const p = document.getElementById('movie_player');
          const v = document.querySelector('video');
          const m = navigator.mediaSession && navigator.mediaSession.metadata;
          const art = m && m.artwork && m.artwork.length ? m.artwork[m.artwork.length - 1].src : null;
          const hasPlayer = !!(p && p.getVolume);
          const finite = x => (typeof x === 'number' && isFinite(x)) ? x : null;
          // Prefer the player bar's own progress bar: it is exactly what YouTube Music shows
          // (the player API has been seen reporting another length than the bar).
          const bar = document.querySelector('ytmusic-player-bar #progress-bar');
          const barMax = bar ? finite(Number(bar.max)) : null;
          const barValue = bar ? finite(Number(bar.value)) : null;
          const useBar = barMax !== null && barMax > 0 && barValue !== null;
          const pos = useBar ? barValue : finite(p && p.getCurrentTime ? p.getCurrentTime() : (v ? v.currentTime : null));
          const dur = useBar ? barMax : finite(p && p.getDuration ? p.getDuration() : (v ? v.duration : null));
          return {
            position: pos,
            duration: dur && dur > 0 ? dur : null,
            hasPlayer,
            playing: !!(v && !v.paused && !v.ended),
            title: m ? m.title : '',
            artist: m ? m.artist : '',
            art,
            volume: hasPlayer ? p.getVolume() : null,
            muted: hasPlayer ? p.isMuted() : false
          };
        })()
        """;

    private const string PlayPauseScript = """
        (() => {
          const b = document.querySelector('ytmusic-player-bar #play-pause-button');
          if (b) { b.click(); return true; }
          const v = document.querySelector('video');
          if (!v) return false;
          if (v.paused) v.play(); else v.pause();
          return true;
        })()
        """;

    private const string NextScript = """
        (() => {
          const b = document.querySelector('ytmusic-player-bar .next-button');
          if (b) { b.click(); return true; }
          const p = document.getElementById('movie_player');
          if (p && p.nextVideo) { p.nextVideo(); return true; }
          return false;
        })()
        """;

    private const string PreviousScript = """
        (() => {
          const b = document.querySelector('ytmusic-player-bar .previous-button');
          if (b) { b.click(); return true; }
          const p = document.getElementById('movie_player');
          if (p && p.previousVideo) { p.previousVideo(); return true; }
          return false;
        })()
        """;

    public async Task<NowPlaying> GetStateAsync()
    {
        try
        {
            var json = await core.ExecuteScriptAsync($"location.hostname === 'open.spotify.com' ? ({SpotifyState}) : ({StateScript})");
            using var document = JsonDocument.Parse(json);
            var root = document.RootElement;
            if (root.ValueKind != JsonValueKind.Object)
            {
                return NowPlaying.Empty;
            }

            return new NowPlaying(
                root.GetProperty("hasPlayer").GetBoolean(),
                root.GetProperty("playing").GetBoolean(),
                root.GetProperty("title").GetString() ?? "",
                root.GetProperty("artist").GetString() ?? "",
                root.GetProperty("art").ValueKind == JsonValueKind.String ? root.GetProperty("art").GetString() : null,
                root.GetProperty("volume").ValueKind == JsonValueKind.Number ? root.GetProperty("volume").GetDouble() : null,
                root.GetProperty("muted").GetBoolean(),
                GetNumber(root, "position"),
                GetNumber(root, "duration"));
        }
        catch (Exception ex) when (ex is JsonException or InvalidOperationException or KeyNotFoundException or COMException)
        {
            // The page is navigating or not ready yet.
            return NowPlaying.Empty;
        }
    }

    private static double? GetNumber(JsonElement root, string name) =>
        root.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.Number ? value.GetDouble() : null;

    public Task PlayPauseAsync() => RunAsync(PlayPauseScript, """document.querySelector('[data-testid="control-button-playpause"]')?.click()""");

    /// <summary>
    /// Jumps to <paramref name="seconds"/> on the player bar's timeline (the one the position and
    /// length come from). If the player API reports another length, the target is scaled to it.
    /// </summary>
    public Task SeekAsync(double seconds) => RunAsync($$"""
        (() => {
          let t = {{Math.Max(0, seconds).ToString("0.###", System.Globalization.CultureInfo.InvariantCulture)}};
          const p = document.getElementById('movie_player');
          const bar = document.querySelector('ytmusic-player-bar #progress-bar');
          const barMax = bar ? Number(bar.max) : NaN;
          const apiMax = p && p.getDuration ? p.getDuration() : NaN;
          if (isFinite(barMax) && barMax > 0 && isFinite(apiMax) && apiMax > 0 && Math.abs(barMax - apiMax) > 2) {
            t = t * apiMax / barMax;
          }
          if (p && p.seekTo) { p.seekTo(t, true); return true; }
          const v = document.querySelector('video');
          if (!v) return false;
          v.currentTime = t;
          return true;
        })()
        """, SpotifySlider(Math.Max(0, seconds), true));

    public Task NextAsync() => RunAsync(NextScript, """document.querySelector('[data-testid="control-button-skip-forward"]')?.click()""");

    public Task PreviousAsync() => RunAsync(PreviousScript, """document.querySelector('[data-testid="control-button-skip-back"]')?.click()""");

    // The player bar's own slider is updated too, so YouTube Music keeps the value on the next song.
    public Task SetVolumeAsync(int volume) => RunAsync($$"""
        (() => {
          const p = document.getElementById('movie_player');
          if (!p || !p.setVolume) return false;
          p.setVolume({{volume}});
          if ({{volume}} > 0 && p.isMuted()) p.unMute();
          const s = document.querySelector('ytmusic-player-bar #volume-slider');
          if (s) s.value = {{volume}};
          return true;
        })()
        """, SpotifySlider(Math.Clamp(volume, 0, 100) / 100.0));

    public Task SetMutedAsync(bool muted) => RunAsync($$"""
        (() => {
          const p = document.getElementById('movie_player');
          if (!p || !p.mute) return false;
          {{(muted ? "p.mute();" : "p.unMute();")}}
          return true;
        })()
        """, $$"""
        (() => {
          const bar = document.querySelector('[data-testid="volume-bar"]');
          const slider = bar?.querySelector('input[type=range]');
          if (slider && (slider.valueAsNumber === 0) !== {{(muted ? "true" : "false")}})
            bar.querySelector('button')?.click();
        })()
        """);

    private static string SpotifySlider(double fraction, bool seek = false) => $$"""
        (() => {
          const input = {{(seek ? """document.querySelector('[data-testid="playback-progressbar"] input[type=range]')""" : SpotifyVolumeInput)}};
          if (!input) return;
          const value = {{fraction.ToString(System.Globalization.CultureInfo.InvariantCulture)}};
          const setter = Object.getOwnPropertyDescriptor(HTMLInputElement.prototype, 'value').set;
          const scale = Number(input.max || 100);
          const duration = document.querySelector('[data-testid="playback-duration"]')?.textContent
            .split(':').reduce((sum, n) => sum * 60 + Number(n), 0);
          const ratio = {{(seek ? "value / duration" : "value")}};
          if (!Number.isFinite(ratio)) return;
          const min = Number(input.min || 0);
          setter.call(input, min + ratio * (scale - min));
          for (const type of ['input', 'change'])
            input.dispatchEvent(new Event(type, { bubbles: true }));
        })()
        """;

    private async Task RunAsync(string script, string spotifyScript)
    {
        try
        {
            await core.ExecuteScriptAsync($"if (location.hostname === 'open.spotify.com') {{ {spotifyScript} }} else if (location.hostname === 'music.youtube.com') {{ {script} }}");
        }
        catch (Exception ex) when (ex is InvalidOperationException or COMException)
        {
            // Ignore: the page may be reloading.
        }
    }
}
