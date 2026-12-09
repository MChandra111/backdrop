using System.Media;

namespace Backdrop.Host;

/// <summary>The short sounds Backdrop plays. Each one is distinct on purpose.</summary>
internal enum Cue
{
    /// <summary>Kanban card moved to Done: bright, rising, feel-good.</summary>
    Done,

    /// <summary>Break reminder: slow, soft, pensive.</summary>
    Break,

    /// <summary>Pomodoro focus over → break: a calm descending "ding-dong".</summary>
    FocusEnd,

    /// <summary>Pomodoro break over → focus: a light rising call.</summary>
    BreakEnd,
}

/// <summary>
/// Plays the cues, synthesised in code into an in-memory WAV (no audio files, no network). Played
/// by the host rather than the wallpaper page so they are heard while a fullscreen app or game has
/// the page suspended. SoundPlayer wraps winmm's PlaySound: it mixes into the shared Windows audio
/// session like any app, starts in a few ms and needs no audio thread of ours while idle.
/// </summary>
internal sealed class Sounds : IDisposable
{
    private const int Rate = 44100;
    private readonly Dictionary<(Cue, int), byte[]> _cache = new();
    private SoundPlayer? _player; // kept referenced: PlaySound reads its buffer while it plays
    private AppearanceSettings _settings;

    public Sounds(AppearanceSettings settings) => _settings = settings;

    /// <summary>True when Settings → Look → Sounds is on with a volume above zero.</summary>
    public bool Enabled => _settings.Sounds && _settings.Volume > 0;

    public void Reconfigure(AppearanceSettings settings) => _settings = settings;

    /// <summary>Plays the cue if sounds are on, at the configured volume.</summary>
    public void Play(Cue cue)
    {
        if (Enabled)
        {
            Preview(cue, _settings.Volume);
        }
    }

    /// <summary>Plays the cue at volume 0–100 regardless of the setting (Settings → Look preview).</summary>
    public void Preview(Cue cue, int volume)
    {
        volume = Math.Clamp(volume, 0, 100);
        try
        {
            var key = (cue, volume);
            if (!_cache.TryGetValue(key, out var wav))
            {
                wav = Wav(Render(cue), volume / 100.0);
                _cache[key] = wav;
            }

            // A newer cue cuts off an older one still ringing (PlaySound plays one at a time).
            _player?.Dispose();
            _player = new SoundPlayer(new MemoryStream(wav, writable: false));
            _player.Play(); // async (SND_ASYNC): returns at once
            Log.Info($"Sound: {cue}.");
        }
        catch (Exception ex)
        {
            Log.Error($"Sound {cue} failed", ex);
        }
    }

    public void Dispose() => _player?.Dispose();

    // ------------------------------------------------------------------ synthesis

    /// <summary>A note: frequency (Hz), start (s), level, attack (s), decay time (s) and timbre.</summary>
    private readonly record struct Note(double Freq, double At, double Level, double Attack, double Decay, (double Ratio, double Level)[] Partials);

    // Timbres: partial ratios and levels. Bell = inharmonic (glassy), marimba = woody, warm = soft pad.
    private static readonly (double, double)[] Bell = [(1, 1), (2.0, 0.25), (2.76, 0.18), (5.4, 0.05)];
    private static readonly (double, double)[] Marimba = [(1, 1), (3.93, 0.12), (9.8, 0.03)];
    private static readonly (double, double)[] Warm = [(1, 1), (2, 0.22), (3, 0.06)];

    private static double Hz(string name) => name switch
    {
        "A3" => 220.00, "C4" => 261.63, "E4" => 329.63, "F4" => 349.23, "G4" => 392.00, "A4" => 440.00,
        "C5" => 523.25, "D5" => 587.33, "E5" => 659.25, "F#5" => 739.99, "G5" => 783.99, "A5" => 880.00,
        "C6" => 1046.50, "E6" => 1318.51, "G6" => 1567.98,
        _ => throw new ArgumentOutOfRangeException(nameof(name)),
    };

    private static double[] Render(Cue cue)
    {
        var notes = new List<Note>();
        double reverb;
        switch (cue)
        {
            case Cue.Done:
                // Quick rising C-major arpeggio, then a full chord with a low root and a high sparkle.
                string[] run = ["C5", "E5", "G5", "C6"];
                for (int i = 0; i < run.Length; i++)
                {
                    notes.Add(new(Hz(run[i]), i * 0.075, 0.55, 0.004, 0.9, Bell));
                }

                double chord = 0.32;
                notes.Add(new(Hz("C4"), chord, 0.45, 0.02, 2.6, Warm));
                notes.Add(new(Hz("G4"), chord, 0.30, 0.02, 2.4, Warm));
                notes.Add(new(Hz("E5"), chord, 0.35, 0.006, 2.2, Bell));
                notes.Add(new(Hz("G5"), chord, 0.30, 0.006, 2.2, Bell));
                notes.Add(new(Hz("C6"), chord, 0.40, 0.006, 2.4, Bell));
                notes.Add(new(Hz("E6"), chord + 0.06, 0.18, 0.004, 1.6, Bell));
                notes.Add(new(Hz("G6"), chord + 0.12, 0.12, 0.004, 1.4, Bell));
                reverb = 0.30;
                break;

            case Cue.Break:
                // Slow falling A-minor line with soft attacks over a low A: reflective, unhurried.
                notes.Add(new(Hz("A3"), 0.0, 0.35, 0.25, 3.4, Warm));
                notes.Add(new(Hz("E5"), 0.0, 0.40, 0.06, 1.8, Warm));
                notes.Add(new(Hz("C5"), 0.55, 0.40, 0.06, 1.8, Warm));
                notes.Add(new(Hz("A4"), 1.10, 0.45, 0.08, 2.6, Warm));
                notes.Add(new(Hz("E4"), 1.10, 0.20, 0.15, 2.6, Warm));
                reverb = 0.40;
                break;

            case Cue.FocusEnd:
                // Calm "ding-dong" falling a fifth: time to rest.
                notes.Add(new(Hz("G5"), 0.0, 0.55, 0.004, 1.6, Marimba));
                notes.Add(new(Hz("C5"), 0.38, 0.60, 0.004, 2.0, Marimba));
                notes.Add(new(Hz("C4"), 0.38, 0.25, 0.03, 2.0, Warm));
                reverb = 0.25;
                break;

            default: // Cue.BreakEnd
                // Light rising D-major call: back to it.
                notes.Add(new(Hz("D5"), 0.0, 0.50, 0.004, 0.9, Marimba));
                notes.Add(new(Hz("F#5"), 0.14, 0.50, 0.004, 0.9, Marimba));
                notes.Add(new(Hz("A5"), 0.28, 0.60, 0.004, 1.5, Marimba));
                reverb = 0.20;
                break;
        }

        double length = notes.Max(n => n.At + n.Attack + n.Decay) + 0.4;
        var buf = new double[(int)(length * Rate)];
        foreach (var n in notes)
        {
            AddNote(buf, n);
        }

        AddReverb(buf, reverb);
        Normalize(buf, 0.85);
        FadeOut(buf, 0.08);
        return buf;
    }

    private static void AddNote(double[] buf, Note n)
    {
        int start = (int)(n.At * Rate);
        int count = Math.Min(buf.Length - start, (int)((n.Attack + n.Decay) * Rate));
        foreach (var (ratio, level) in n.Partials)
        {
            double f = n.Freq * ratio;
            if (f > Rate / 2.5)
            {
                continue; // too close to Nyquist: would alias
            }

            // Higher partials die out sooner, as in a real bell or bar.
            double tau = n.Decay / 5 / Math.Sqrt(ratio);
            double w = 2 * Math.PI * f / Rate;
            for (int i = 0; i < count; i++)
            {
                double t = (double)i / Rate;
                double env = t < n.Attack ? t / n.Attack : Math.Exp(-(t - n.Attack) / tau);
                buf[start + i] += n.Level * level * env * Math.Sin(w * i);
            }
        }
    }

    /// <summary>A small room: a few feedback comb filters at prime-ish delays, mixed in.</summary>
    private static void AddReverb(double[] buf, double mix)
    {
        var wet = new double[buf.Length];
        foreach (double ms in new[] { 29.7, 37.1, 41.1, 43.7 })
        {
            int d = (int)(ms / 1000 * Rate);
            var comb = new double[buf.Length];
            for (int i = 0; i < buf.Length; i++)
            {
                comb[i] = buf[i] + (i >= d ? 0.72 * comb[i - d] : 0);
            }

            for (int i = 0; i < buf.Length; i++)
            {
                wet[i] += comb[i] * 0.25;
            }
        }

        for (int i = 0; i < buf.Length; i++)
        {
            buf[i] = buf[i] * (1 - mix) + wet[i] * mix * 0.5;
        }
    }

    private static void Normalize(double[] buf, double peak)
    {
        double max = buf.Max(Math.Abs);
        if (max > 0)
        {
            for (int i = 0; i < buf.Length; i++)
            {
                buf[i] *= peak / max;
            }
        }
    }

    private static void FadeOut(double[] buf, double secs)
    {
        int n = Math.Min(buf.Length, (int)(secs * Rate));
        for (int i = 0; i < n; i++)
        {
            buf[buf.Length - 1 - i] *= (double)i / n;
        }
    }

    /// <summary>16-bit mono PCM WAV (RIFF) in memory, scaled by volume 0…1 (PlaySound has no volume).</summary>
    private static byte[] Wav(double[] samples, double volume)
    {
        // Perceived loudness is roughly logarithmic: square the slider so 50% sounds about half.
        double gain = volume * volume;
        using var ms = new MemoryStream(44 + samples.Length * 2);
        using var w = new BinaryWriter(ms);
        w.Write("RIFF"u8);
        w.Write(36 + samples.Length * 2);
        w.Write("WAVEfmt "u8);
        w.Write(16);               // fmt chunk size
        w.Write((short)1);         // PCM
        w.Write((short)1);         // mono
        w.Write(Rate);
        w.Write(Rate * 2);         // bytes per second
        w.Write((short)2);         // block align
        w.Write((short)16);        // bits per sample
        w.Write("data"u8);
        w.Write(samples.Length * 2);
        foreach (double s in samples)
        {
            w.Write((short)Math.Clamp(s * gain * short.MaxValue, short.MinValue, short.MaxValue));
        }

        w.Flush();
        return ms.ToArray();
    }
}
