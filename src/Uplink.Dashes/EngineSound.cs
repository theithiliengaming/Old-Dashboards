using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;

namespace Uplink.Dashes;

/// <summary>One steady stretch of engine, and the revs it was made at.</summary>
public sealed record EngineLoop(double Rpm, float[] Samples);

/// <summary>
/// The player's own recordings of an engine: what you hear by the engine, what you hear at the tailpipe, and it starting up.
/// They stay on their PC. Without any, <see cref="EngineMix"/> makes the sound.
/// </summary>
public sealed class EngineBank
{
	public IReadOnlyList<EngineLoop> Bay { get; private init; } = Array.Empty<EngineLoop>();
	public IReadOnlyList<EngineLoop> Exhaust { get; private init; } = Array.Empty<EngineLoop>();
	public float[] Start { get; private init; } = Array.Empty<float>();
	/// <summary>From recordings rather than made up.</summary>
	public bool Recorded { get; private init; }

	// ---- the player's own recordings ----

	/// <summary>
	/// Reads recordings from a folder, or null when there are none it can use:
	/// .gls engine sample files (one with "exhaust" in its name is the tailpipe), or 16-bit .wav loops named for their revs, like
	/// engine-750.wav and exhaust-2100.wav. start.wav plays when the engine starts.
	/// </summary>
	public static EngineBank? Load(string folder)
	{
		if (!Directory.Exists(folder)) return null;
		List<EngineLoop> bay = new(), pipe = new();
		float[] start = Array.Empty<float>();
		foreach (string file in Directory.EnumerateFiles(folder).OrderBy(f => f, StringComparer.OrdinalIgnoreCase))
		{
			string name = Path.GetFileNameWithoutExtension(file).ToLowerInvariant();
			try
			{
				if (file.EndsWith(".gls", StringComparison.OrdinalIgnoreCase))
				{
					var (a, b) = ReadGls(File.ReadAllBytes(file));
					if (b.Count > 0) { if (bay.Count == 0) bay = a; if (pipe.Count == 0) pipe = b; }                       // both in one file
					else if (name.Contains("exhaust")) pipe = a;
					else bay = a;
				}
				else if (file.EndsWith(".wav", StringComparison.OrdinalIgnoreCase))
				{
					float[] w = ReadWav(File.ReadAllBytes(file));
					if (w.Length < 1000) continue;
					if (name.Contains("start")) { start = w; continue; }
					if (!double.TryParse(new string(name.Where(char.IsAsciiDigit).ToArray()), out double rpm) || rpm is < 200 or > 20000) continue;
					(name.Contains("exhaust") ? pipe : bay).Add(new EngineLoop(rpm, w));
				}
			}
			catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidDataException) { }
		}
		if (bay.Count + pipe.Count == 0) return null;
		return new EngineBank { Bay = bay.OrderBy(l => l.Rpm).ToList(), Exhaust = pipe.OrderBy(l => l.Rpm).ToList(), Start = start, Recorded = true };
	}

	/// <summary>The same recordings at an even level, each at the revs it really turns at: the tag in a file can be well off.</summary>
	internal EngineBank Ready()
	{
		static double Loud(float[] d) { double p = 0; foreach (float v in d) p += v * v; return Math.Sqrt(p / Math.Max(1, d.Length)); }
		double most = Bay.Concat(Exhaust).Select(l => Loud(l.Samples)).DefaultIfEmpty(0).Max(), start = Loud(Start);
		IReadOnlyList<EngineLoop> Even(IReadOnlyList<EngineLoop> set) => set.Select(l => new EngineLoop(TrueRpm(l.Samples, l.Rpm), Louder(l.Samples, .2 / Math.Max(most, 1e-6)))).OrderBy(l => l.Rpm).ToList();
		static float[] Louder(float[] d, double by) => Array.ConvertAll(d, v => (float)(v * by));
		return new EngineBank { Bay = Even(Bay), Exhaust = Even(Exhaust), Start = Louder(Start, .2 / Math.Max(start, 1e-6)), Recorded = Recorded };
	}

	/// <summary>The spacing at which one engine cycle best matches the next, looked for near what the file says.</summary>
	private static double TrueRpm(float[] d, double guess)
	{
		const int rate = EngineSound.Rate;
		int n = Math.Min(d.Length / 2, rate * 2), lo = (int)(rate * 120 / (guess * 1.2)), hi = Math.Min((int)(rate * 120 / (guess * .84)), d.Length - n - 1), at = 0;
		if (hi <= lo) return guess;
		double best = 0;
		double Match(int k, int step) { double c = 0, e = 1e-9; for (int i = 0; i < n; i += step) { c += d[i] * d[i + k]; e += d[i + k] * d[i + k]; } return c / Math.Sqrt(e); }
		for (int k = lo; k < hi; k += 4) { double c = Match(k, 7); if (c > best) (best, at) = (c, k); }
		if (at == 0) return guess;
		best = 0;
		int near = at;
		for (int k = Math.Max(1, near - 6); k <= near + 6; k++) { double c = Match(k, 2); if (c > best) (best, at) = (c, k); }
		return rate * 120.0 / at;
	}

	/// <summary>A .gls holds engine then exhaust loops: gain, lowest, highest and own revs, then 16-bit samples, each followed by tables this skips.</summary>
	public static (List<EngineLoop> First, List<EngineLoop> Second) ReadGls(byte[] b)
	{
		if (b.Length < 100 || Encoding.ASCII.GetString(b, 0, 4) != " slg") throw new InvalidDataException("not a .gls file");
		int rate = BitConverter.ToInt32(b, 12), first = BitConverter.ToInt32(b, 48), second = BitConverter.ToInt32(b, 52);
		if (rate is < 8000 or > 96000 || first is < 0 or > 64 || second is < 0 or > 64) throw new InvalidDataException("not a .gls file");
		List<EngineLoop> one = new(), two = new();
		int p = 56;
		for (int k = 0; k < first + second; k++)
		{
			while (p + 32 <= b.Length && !Head(p)) p++;
			if (p + 32 > b.Length) break;
			float gain = BitConverter.ToSingle(b, p), rpm = BitConverter.ToSingle(b, p + 12);
			int n = BitConverter.ToInt32(b, p + 24);
			var s = new float[n];
			for (int i = 0; i < n; i++) s[i] = BitConverter.ToInt16(b, p + 32 + i * 2) / 32768f * gain;
			(k < first ? one : two).Add(new EngineLoop(rpm * EngineSound.Rate / rate, s));
			p += 32 + n * 2;
		}
		return (one, two);

		bool Head(int q)
		{
			float g = BitConverter.ToSingle(b, q), lo = BitConverter.ToSingle(b, q + 4), hi = BitConverter.ToSingle(b, q + 8), own = BitConverter.ToSingle(b, q + 12);
			int n = BitConverter.ToInt32(b, q + 24);
			return g is > .05f and < 20 && lo is > 200 and < 20000 && hi >= lo && hi < 20000 && own >= lo - 1 && own <= hi + 1 && n > 1000 && BitConverter.ToInt32(b, q + 28) == n * 2 && q + 32L + n * 2L <= b.Length;
		}
	}

	private static float[] ReadWav(byte[] b)
	{
		if (b.Length < 44 || Encoding.ASCII.GetString(b, 0, 4) != "RIFF") throw new InvalidDataException("not a .wav file");
		int channels = 1, rate = EngineSound.Rate, bits = 16;
		for (int p = 12; p + 8 <= b.Length;)
		{
			string id = Encoding.ASCII.GetString(b, p, 4);
			int size = Math.Min(BitConverter.ToInt32(b, p + 4), b.Length - p - 8);
			if (size < 0) break;
			if (id == "fmt " && size >= 16) (channels, rate, bits) = (BitConverter.ToInt16(b, p + 10), BitConverter.ToInt32(b, p + 12), BitConverter.ToInt16(b, p + 22));
			if (id == "data")
			{
				if (bits != 16 || channels < 1 || rate < 8000) throw new InvalidDataException("only 16-bit .wav files work");
				int frames = size / (2 * channels), n = (int)((long)frames * EngineSound.Rate / rate);
				var s = new float[n];
				for (int i = 0; i < n; i++) { int f = (int)((long)i * rate / EngineSound.Rate); float v = 0; for (int c = 0; c < channels; c++) v += BitConverter.ToInt16(b, p + 8 + (f * channels + c) * 2); s[i] = v / channels / 32768f; }
				return s;
			}
			p += 8 + size + (size & 1);
		}
		throw new InvalidDataException("no sound in the file");
	}
}

/// <summary>
/// An engine you can hear, at any revs. The Fill methods run on the audio thread, <see cref="Set"/> on any.
/// </summary>
public sealed class EngineSound
{
	public const int Rate = 44100;

	private readonly EngineSpec _e;
	private readonly EngineBank? _bank;
	private readonly EngineMix _mix;
	private readonly EngineSynth _synth;
	private readonly StarterSound _starter;
	private volatile Target _to = new(0, 0, 0, .6, false);
	private double _turbo = .6;
	private bool _outside, _wasRunning;
	private int _start = -1;

	private sealed record Target(double Rpm, double Load, double Volume, double Turbo, bool Outside, bool Cranking = false, double Rough = 0);

	/// <summary>The dash's own sound, or the player's: <paramref name="mix"/> from a sound.json, <paramref name="bank"/> from recordings.</summary>
	public EngineSound(EngineSpec e, EngineBank? bank = null, EngineMix? mix = null)
	{
		(_e, _bank) = (e, bank?.Ready());
		_mix = mix ?? EngineMix.For(e);
		if (_bank != null) _mix = _mix.With(_bank);
		_synth = new EngineSynth(_mix, _bank);
		_starter = new StarterSound(e.Cylinders, e.Clatter);
	}

	public bool Recorded => _bank != null;
	public string Name => _mix.Name;

	/// <summary>What it should sound like now. Volume 0 is silence.</summary>
	public void Set(double rpm, double load, double volume, double turbo, bool outside, bool cranking = false, double rough = 0) => _to = new Target(rpm, load, volume, turbo, outside, cranking, rough);

	/// <summary>Faded right out?</summary>
	public bool Silent => _to.Volume <= 0 && _synth.Loudness < 1e-4 && !_starter.Sounding;

	/// <summary>The next stretch, one side per ear.</summary>
	public void Fill(Span<float> left, Span<float> right)
	{
		Target g = _to;
		if (g.Turbo != _turbo || g.Outside != _outside) { (_turbo, _outside) = (g.Turbo, g.Outside); _synth.Change(_mix.Heard(_turbo, _outside)); }
		(_synth.Rpm, _synth.Load, _synth.Volume) = (g.Rpm, g.Load, g.Volume);
		_synth.Process(left, right);
		if (_bank is not { Start.Length: > 0 } b) { _starter.Mix(left, right, g.Cranking && g.Volume > 0, g.Rpm, g.Rough, g.Volume, g.Outside); return; }
		// A recorded start plays once as the engine catches, then hands over.
		bool running = g.Cranking || g.Rpm > _e.Idle * .3;
		if (running && !_wasRunning) _start = 0;
		if (!running) _start = -1;
		_wasRunning = running;
		int len = (int)Math.Min(b.Start.Length, 3.2 * Rate);
		for (int i = 0; i < left.Length && _start >= 0; i++)
		{
			if (_start >= len) { _start = -1; break; }
			double k = Math.Clamp((len - _start) / (double)Rate / 1.2, 0, 1), s = Math.Tanh(b.Start[_start++] * g.Volume * g.Volume * 2) * .95 * k;
			left[i] = (float)(left[i] * (1 - k) + s);
			right[i] = (float)(right[i] * (1 - k) + s);
		}
	}

	/// <summary>Both ears in one.</summary>
	public void Fill(Span<float> to)
	{
		Span<float> right = to.Length <= 4096 ? stackalloc float[to.Length] : new float[to.Length];
		Fill(to, right);
		for (int i = 0; i < to.Length; i++) to[i] = (to[i] + right[i]) / 2;
	}
}
