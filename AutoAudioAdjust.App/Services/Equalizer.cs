using System.Text.Json;

namespace AutoAudioAdjust.App.Services;

internal static class Equalizer
{
    public static string Update(bool enabled, int[] levels) =>
        $"window.aaaEqualizer?.({(enabled ? JsonSerializer.Serialize(levels) : "null")})";

    public const string Install = """
        (() => {
          if (location.hostname !== 'music.youtube.com') return;
          const frequencies = [31,63,125,250,500,1000,2000,4000,8000,16000];
          const sources = new WeakMap();
          let context, meter, samples, input, dry, wet, preamp, bands, current, curve = null;

          // A player may use a detached Audio element that never enters the DOM.
          const originalPlay = HTMLMediaElement.prototype.play;
          HTMLMediaElement.prototype.play = function(...args) {
            const result = originalPlay.apply(this, args);
            current = this;
            return result;
          };
          document.addEventListener('playing', e => {
            if (e.target instanceof HTMLMediaElement) current = e.target;
          }, true);
          const resume = () => {
            if (context?.state === 'suspended') context.resume().catch(() => {});
          };
          document.addEventListener('pointerdown', resume, true);
          document.addEventListener('keydown', resume, true);

          function build() {
            context = new AudioContext();
            input = context.createGain();
            dry = context.createGain();
            wet = context.createGain();
            wet.gain.value = 0;
            meter = context.createAnalyser();
            meter.fftSize = 4096;
            samples = new Float32Array(meter.fftSize);
            input.connect(dry).connect(context.destination);
            preamp = context.createGain();
            input.connect(preamp);
            let tail = preamp;
            bands = frequencies.map(hz => {
              const band = context.createBiquadFilter();
              band.type = 'peaking';
              band.frequency.value = Math.min(hz, context.sampleRate * .48);
              band.Q.value = 1.41;
              tail.connect(band);
              tail = band;
              return band;
            });
            // Preserve the linear range below 90% and smoothly limit boosted peaks.
            const limiter = context.createWaveShaper();
            const shape = new Float32Array(32769);
            for (let i = 0; i < shape.length; i++) {
              const x = 16 * (2 * i / (shape.length - 1) - 1);
              shape[i] = Math.abs(x) <= .9 ? x :
                Math.sign(x) * (.9 + .1 * Math.tanh((Math.abs(x) - .9) * 10));
            }
            limiter.curve = shape;
            const scale = context.createGain();
            scale.gain.value = 1 / 16;
            tail.connect(scale).connect(limiter).connect(wet).connect(meter).connect(context.destination);
          }

          function tune(values) {
            if (!preamp) return;
            const now = context.currentTime;
            const active = values?.some(v => v !== 0);
            dry.gain.setTargetAtTime(active ? 0 : 1, now, .012);
            wet.gain.setTargetAtTime(active ? 1 : 0, now, .012);
            preamp.gain.setTargetAtTime(10 ** ((values?.[0] ?? 0) / 20), now, .012);
            bands.forEach((band, i) => band.gain.setTargetAtTime(values?.[i+1] ?? 0, now, .012));
          }

          window.aaaEqualizer = values => {
            if (JSON.stringify(curve) !== JSON.stringify(values)) {
              curve = values;
              tune(curve);
            }
            if (!curve || !curve.some(v => v !== 0)) return 0;
            const media = current && !current.paused && !current.ended ? current :
              [...document.querySelectorAll('video,audio')].find(m => !m.paused && !m.ended);
            if (!media || !media.currentSrc) return 0;
            // Never reroute protected or opaque cross-origin audio: Web Audio can output silence.
            const url = new URL(media.currentSrc, location.href);
            if (media.mediaKeys) return 4;
            if (url.origin !== location.origin && !media.crossOrigin) return 2;
            try {
              if (!context) {
                build();
                tune(curve);
              }
              if (context.state !== 'running') {
                resume();
                return 3;
              }
              if (!sources.has(media)) {
                const source = context.createMediaElementSource(media);
                source.connect(input);
                sources.set(media, source);
              }
              meter.getFloatTimeDomainData(samples);
              return samples.some(v => Math.abs(v) > 0.00001) ? 1 : 5;
            } catch {
              return 2;
            }
          };
        })();
        """;
}