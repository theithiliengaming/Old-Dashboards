using System;
using System.Collections.Generic;

namespace Uplink.Dashes;

/// <summary>
/// A running engine, one sample at a time. Nothing here loops: every firing is a new event with its own strength, timing and
/// tone, heard by each layer in its own way. A line-for-line twin of the Engine Sound Lab's engine.js, so a sound is the same in
/// both; change them together.
/// </summary>
internal sealed class EngineSynth
{
	private const int Rate = EngineSound.Rate, Block = 64;
	private const double Turn = 6.283185307;

	private EngineMix _mix;
	private readonly EngineBank? _bank;
	private Voice[] _layers;
	private readonly Biquad[] _b = Make(6);
	private readonly Comb[] _combs = Array.ConvertAll(new[] { 29.7, 37.1, 41.1, 43.7, 31.3, 38.9, 42.7, 45.1 }, ms => new Comb(ms));
	private readonly Comb[] _pass = Array.ConvertAll(new[] { 5, 1.7, 5.3, 1.9 }, ms => new Comb(ms));
	private Rng _rng = new(4711);
	private double _f, _next = .5, _hunt, _vol, _pull;
	private long _n;

	// What the layers read.
	private double _rpm, _load, _rev, _run, _gap, _swing;

	/// <summary>Where the revs and load are heading.</summary>
	public double Rpm, Load, Volume;
	public double Loudness => _vol;
	/// <summary>Times a runaway sum was caught and the layers started afresh.</summary>
	public int Resets { get; private set; }

	public EngineSynth(EngineMix mix, EngineBank? bank)
	{
		(_mix, _bank) = (mix, bank);
		_layers = Voices();
	}

	private Voice[] Voices()
	{
		var v = new Voice[_mix.Layers.Count];
		for (int i = 0; i < v.Length; i++) v[i] = new Voice(i + 1) { P = new Numbers(_mix.Layers[i]) };
		return v;
	}

	/// <summary>The same engine with other numbers, without missing a beat.</summary>
	public void Change(EngineMix mix)
	{
		_mix = mix;
		for (int i = 0; i < _layers.Length && i < mix.Layers.Count; i++) _layers[i].P = new Numbers(mix.Layers[i]);
	}

	public void Process(Span<float> left, Span<float> right)
	{
		for (int at = 0; at < left.Length; at += Block) { int n = Math.Min(Block, left.Length - at); Render(left.Slice(at, n), right.Slice(at, n)); }
	}

	private void Render(Span<float> left, Span<float> right)
	{
		EngineMix m = _mix;
		int n = left.Length;
		double dt = n / (double)Rate;
		double Near(double a, double b, double t) => a + (b - a) * (1 - Math.Exp(-dt / t));
		_hunt = Near(_hunt, _rng.Bell(), .35);
		_rpm = Near(_rpm, Rpm * (1 + m["hunt"] * .02 * _hunt), .05);
		_load = Near(_load, Load, .06);
		_rev = Math.Clamp((_rpm - m.Idle) / (m.Limit - m.Idle), 0, 1);
		_run = Near(_run, Math.Clamp((_rpm - m.Idle * .16) / (m.Idle * .58), 0, 1), .03);
		_vol = Near(_vol, Volume * Volume * _run, .03);
		double hz = Math.Max(_rpm, 40) / 60 * m.Cylinders / 2 * m["beat"];
		_gap = Rate / hz;
		(_swing, _pull) = (_pull, 0);
		foreach (Voice v in _layers) v.Prepare(this, n);
		double bass = m["bass"], mid = m["mid"], treble = m["treble"], room = m["room"], side = .5 - m["width"] / 2, jit = m["jit"];
		_b[0].Set(Shape.LowShelf, 110, .8, bass); _b[1].Set(Shape.Peak, 650, .6, mid); _b[2].Set(Shape.HighShelf, 3000, .8, treble);
		_b[3].Set(Shape.High, 38, .8); _b[4].Set(Shape.Low, 2600, .6); _b[5].Set(Shape.High, 90, .6);
		double drive = .6 + m["drive"] * 3, even = Math.Tanh(.5 * drive) * 2, step = hz / Rate;
		for (int i = 0; i < n; i++)
		{
			_f += step;
			if (_f >= _next)
			{
				int c = (int)(_n % m.Cylinders);
				foreach (Voice y in _layers) y.Cue(c == m.Cylinders - 1, c, m.Pattern[c].Strength);
				_n++;
				_next = _n + .5 + m.Pattern[(int)(_n % m.Cylinders)].Timing + _rng.Bell() * jit;
			}
			double v = 0;
			foreach (Voice y in _layers) v += y.Tick(this);
			v *= .2;
			if (!(v is < 50 and > -50)) { Restart(); v = 0; }
			v = _b[3].Run(v);
			if (bass != 0) v = _b[0].Run(v);
			if (mid != 0) v = _b[1].Run(v);
			if (treble != 0) v = _b[2].Run(v);
			v = Math.Tanh(v * drive) / even;
			// The space it's heard in: a small dull room, a little different in each ear.
			double l = v, r = v;
			if (room > .01)
			{
				double x = _b[5].Run(_b[4].Run(v)), a = 0, c = 0;
				for (int j = 0; j < 8; j++) { double y = _combs[j].Echo(x); if (j < 4) a += y; else c += y; }
				a = _pass[1].Pass(_pass[0].Pass(a)); c = _pass[3].Pass(_pass[2].Pass(c));
				l += (a + (c - a) * side) * room * .3;
				r += (c + (a - c) * side) * room * .3;
			}
			left[i] = (float)(Math.Tanh(l * _vol * 2) * .95);                                  // soft limit: never clips
			right[i] = (float)(Math.Tanh(r * _vol * 2) * .95);
		}
	}

	// Should any sum ever run away, start the layers afresh rather than fall silent.
	private void Restart()
	{
		Resets++;
		foreach (Biquad q in _b) q.Clear();
		_layers = Voices();
		foreach (Voice v in _layers) v.Prepare(this, Block);
	}

	private static Biquad[] Make(int n) { var b = new Biquad[n]; for (int i = 0; i < n; i++) b[i] = new Biquad(); return b; }

	/// <summary>A layer's settings as plain fields, so the audio thread never looks a name up.</summary>
	private sealed class Numbers(EngineMix.Layer l)
	{
		public readonly EngineMix.Kind Kind = l.Kind;
		public readonly int Part = l.Part;
		public readonly double Vol = l["vol"], Idle = l["idle"], High = l["high"], Load = l["load"], Bass = l["bass"], Mid = l["mid"], Treble = l["treble"], LowCut = l["lowcut"], HighCut = l["highcut"], Grit = l["grit"],
			Pitch = l["pitch"], Delay = l["delay"], VTime = l["vtime"], VPitch = l["vpitch"], Drift = l["drift"], DSpeed = l["dspeed"], Depth = l["depth"], Pipe = l["pipe"], Ring = l["ring"], Lope = l["lope"], Loose = l["loose"],
			Breath = l["breath"], Half = l["half"], Len = l["len"], Soft = l["soft"], Surge = l["surge"], Sharp = l["sharp"], Size = l["size"], Punch = l["punch"], Tone = l["tone"], Lag = l["lag"], Low = l["low"], Hang = l["hang"],
			Early = l["early"], Pure = l["pure"], Speed = l["speed"], Shuffle = l["mix"];
		public readonly int Cad = (int)l["cad"], Every = (int)Math.Floor(l["every"] + .5);
	}

	private sealed class Head { public double A, B, X, Left; }
	private struct Hit { public int In; public double Hard; public bool Last; public int Cylinder; }

	private sealed class Voice
	{
		public Numbers P = null!;
		private Rng _r;
		private readonly Biquad[] _b = Make(15);
		private readonly float[] _d = new float[(int)Math.Ceiling(Rate * .06)];
		private readonly List<Hit> _hits = new(96), _wait = new(64);
		private int _di, _skip, _si;
		private double _s1, _s2, _n1, _n2, _lp, _env = 1, _st, _gain, _rms = .05, _wob, _wobTo, _wt, _ph, _sp, _swell, _age = 1e9, _top, _long = 1, _thr, _bend = 1, _slow, _slowTo, _slowIn, _dNow, _sw, _sm, _imp, _g = 400, _tune = 1;
		private double _hiss, _to, _k, _tau, _dTo, _ed, _ik, _sd, _swellTo, _whistle, _speed, _ratio, _hit, _hitWide = 1;
		private bool _alt;
		private float[]? _sb;
		private IReadOnlyList<EngineLoop>? _loops;
		private Head?[] _heads = Array.Empty<Head?>();
		private int _one, _two;
		private double _oneLoud, _twoLoud;

		private static readonly double[] Modes = { 330, 520, 790, 1130, 1560, 2150, 2850, 3700 };

		public Voice(int seed) => _r = new Rng(seed * 7919 + 13);

		private double Due()
		{
			double v = 0;
			for (int i = _hits.Count - 1; i >= 0; i--) { Hit q = _hits[i]; if (q.In-- <= 0) { v += q.Hard; _hits.RemoveAt(i); } else _hits[i] = q; }
			return v;
		}

		/// <summary>A cylinder fires: this layer may skip it, split it, shift it or land a little off.</summary>
		public void Cue(bool last, int c, double a)
		{
			if (P.Kind == EngineMix.Kind.Throb)
			{
				Fire(last, c, a);
				if (++_skip >= P.Every) { _skip = 0; _age = 0; _top = 1 + P.Loose * .35 * _r.Bell(); _long = 1 + P.Loose * .2 * _r.Bell(); }
				return;
			}
			int n = P.Cad > 0 ? P.Cad + 1 : 1;
			if (P.Cad < 0 && _skip++ % (1 - P.Cad) != 0) return;
			for (int i = 0; i < n; i++)
			{
				int w = (int)((i / (double)n + P.Delay + P.VTime * .6 * _r.Unit()) * _g);
				if (w < 1) Fire(last, c, a);
				else if (_wait.Count < 64) _wait.Add(new Hit { In = w, Hard = a, Last = last, Cylinder = c });
			}
		}

		private void Fire(bool last, int c, double a)
		{
			double ls = P.Loose;
			EngineMix.Kind kind = P.Kind;
			_bend = Math.Pow(2, P.VPitch * _r.Bell() * .35);
			_swell = _swell * .93 + _r.Bell() * .12;
			double h = Math.Pow(a, P.Lope);
			h *= 1 + ls * (.32 * _r.Bell() + .4 * _swell);
			if (last && kind == EngineMix.Kind.Knock) h *= 1 + .45 * P.Lope;                      // the last to fire knocks hardest: the 7.3's well-known number 8
			h = Math.Clamp(h, 0, 2.8);
			if (kind == EngineMix.Kind.Tick) _st += h * (1 + ls * .5 * _r.Bell());
			_hit = h;
			_hitWide = 1 + ls * .4 * _r.Bell();
			_alt = !_alt;
			if (kind == EngineMix.Kind.Knock)
			{
				_tune = 1 + .05 * Math.Sin(c * 2.4) + .02 * ls * _r.Bell();
				int m = 3 + (int)(_r.Unit() * 3);
				for (int i = 0; i < m; i++)
				{
					int when = i != 0 ? (int)(_r.Unit() * _g * (.10 + .22 * ls)) : 0;
					double hard = h * (i != 0 ? .25 + .55 * _r.Unit() : 1);
					_hits.Add(new Hit { In = when, Hard = hard * (_r.Unit() < .3 ? -1 : 1) });
				}
			}
			if (kind == EngineMix.Kind.Gears)
				for (int i = 0; i < 4; i++) { int when = (int)((i + .25 * _r.Wide()) * _g / 4 + _g * .1); _hits.Add(new Hit { In = when, Hard = (.45 + .55 * _r.Unit()) * ((i & 1) != 0 ? .7 : 1) }); }
		}

		/// <summary>The slow things, once a block.</summary>
		public void Prepare(EngineSynth e, int n)
		{
			Numbers p = P;
			Biquad[] b = _b;
			double g = _g = e._gap;
			_hiss = e._mix["air"];
			if ((_slowIn -= n / (double)Rate) <= 0) { _slowIn = (.5 + _r.Unit()) / p.DSpeed; _slowTo = Math.Clamp(_r.Bell(), -1.6, 1.6); }
			_slow += (_slowTo - _slow) * (1 - Math.Exp(-n / (double)Rate * p.DSpeed * 3));
			double dr = p.Drift * _slow, tone = Math.Pow(2, (p.Pitch + e._mix["pitch"] + dr * 2) / 12), pr = tone * _bend, rev = e._rev;
			// A turbo's loudness goes by how fast it spins, not by the engine's revs.
			double want = p.Vol * (p.Idle + (p.High - p.Idle) * (p.Kind == EngineMix.Kind.Turbo ? _sp : rev)) * (1 + p.Load * (e._load * 1.6 - .5 * p.Load * (1 - e._load))) * Math.Pow(10, dr * .3) * (p.Kind == EngineMix.Kind.Throb ? 1 : Math.Max(.05, 1 + e._swing));
			_to = Math.Max(0, want);
			if (_hits.Count > 80) _hits.Clear();
			_k = 1 - Math.Exp(-n / (double)Rate / .04);
			b[0].Set(Shape.High, p.LowCut, .7); b[1].Set(Shape.Low, p.HighCut, .7); b[2].Set(Shape.LowShelf, 130, 1, p.Bass); b[3].Set(Shape.Peak, 700, .6, p.Mid); b[4].Set(Shape.HighShelf, 2800, 1, p.Treble);
			if ((_wt -= n) <= 0) { _wt = g * (1 + _r.Unit()); _wobTo = _r.Bell(); }
			_wob += (_wobTo - _wob) * (1 - Math.Exp(-n / (g * .8)));
			switch (p.Kind)
			{
				case EngineMix.Kind.Exhaust:
					_tau = Math.Clamp(.2 * g, 40, 150) * p.Depth / pr;
					_dTo = Math.Clamp(Rate * p.Pipe * 2 / 450 / tone, 20, _d.Length - 3);
					_ed = Math.Exp(-1 / (g * .22));
					b[5].Set(Shape.Low, (500 + rev * 1300 + e._load * 700) * pr, .6); b[6].Set(Shape.High, 120 * pr, .6);
					break;
				case EngineMix.Kind.Throb:
				{
					double f = p.Depth * pr;
					b[5].Set(Shape.Low, f * 1.5, 1.1); b[6].Set(Shape.Low, f * 2.2, .7); b[7].Set(Shape.Peak, f, 1.6, 7); b[8].Set(Shape.High, 24, .7); b[9].Set(Shape.Low, f * 5, .7);
					_age += n;
					double x = _age / (Math.Max(1, p.Every) * g * p.Len * _long), rise = .06 + .38 * p.Soft;
					_swellTo = x >= 1 ? 0 : _top * (x < rise ? .5 - .5 * Math.Cos(Math.PI * x / rise) : .5 + .5 * Math.Cos(Math.PI * (x - rise) / (1 - rise)));
					e._pull += (_swellTo - p.Len * .5) * p.Surge * Math.Min(1, p.Vol * 2);
					break;
				}
				case EngineMix.Kind.Sub:
				{
					double f = p.Depth * pr;
					b[5].Set(Shape.Low, f * 1.25, .9); b[6].Set(Shape.Low, f * 1.25, .7); b[7].Set(Shape.Peak, f, 1.4, 8); b[8].Set(Shape.High, 20, .7);
					break;
				}
				case EngineMix.Kind.Knock:
					_ed = Math.Exp(-1 / (g * .14));
					_ik = 1 - Math.Exp(-1 / (Rate * (.0007 - .0006 * p.Sharp)));
					for (int i = 0; i < 8; i++) b[5 + i].Set(Shape.Band, Modes[i] * _tune * pr / p.Size, 4 + i * 1.5);
					b[13].Set(Shape.Low, 900 * pr / p.Size, .9); b[14].Set(Shape.Band, 1300 * pr / p.Size, .7);
					break;
				case EngineMix.Kind.Tick:
					_sd = Math.Exp(-1 / (Rate * (.0022 - .0018 * p.Sharp)));
					b[5].Set(Shape.Band, p.Tone * pr, 1.6); b[6].Set(Shape.Band, p.Tone * 1.55 * pr, 2.2);
					break;
				case EngineMix.Kind.Gears:
					_ed = Math.Exp(-1 / (g * .2));
					b[5].Set(Shape.Band, p.Tone * pr, 3.5); b[6].Set(Shape.Band, p.Tone * 2.13 * pr, 5); b[7].Set(Shape.Band, p.Tone * .47 * pr, 2.5);
					break;
				case EngineMix.Kind.Air:
				{
					double t = Math.Clamp((rev - .05) / .75, 0, 1) * (.25 + .75 * e._load), l = t > _sp ? p.Lag : p.Lag * .55;
					_sp += (t - _sp) * (l <= 0 ? 1 : 1 - Math.Exp(-n / (double)Rate / l));
					b[5].Set(Shape.Band, p.Tone * (.6 + _sp * 1.1) * tone, .6);
					break;
				}
				case EngineMix.Kind.Turbo:
				{
					// Spins up fast and coasts down slowly: the whistle hangs after the revs have gone.
					double t = Math.Pow(rev, 1.45 - 1.5 * Math.Min(.9, p.Early)) * (.3 + .7 * e._load);
					_sp += (t - _sp) * (1 - Math.Exp(-n / (double)Rate / (t > _sp ? p.Lag : p.Hang)));
					double f = _whistle = Math.Min((p.Low + (p.Tone - p.Low) * _sp) * (1 + .0025 * _wob) * tone, Rate * .28);
					b[5].Set(Shape.Band, f, 22); b[6].Set(Shape.Band, f * 1.503, 26); b[7].Set(Shape.Band, f * .8, 1.2);
					break;
				}
				case EngineMix.Kind.File:
				{
					double beat = e._mix["beat"];
					_speed = p.Speed * beat;
					_ratio = tone / _speed;
					IReadOnlyList<EngineLoop>? set = p.Part == 1 ? e._bank?.Exhaust : e._bank?.Bay;
					if (!ReferenceEquals(set, _loops)) { _loops = set; _heads = new Head?[set?.Count ?? 0]; }
					if (set is not { Count: > 0 }) { _loops = null; break; }
					int i = 0;
					while (i < set.Count - 2 && e._rpm > set[i + 1].Rpm) i++;
					(_one, _two) = (i, Math.Min(i + 1, set.Count - 1));
					double apart = set[_two].Rpm - set[_one].Rpm, x = set.Count < 2 ? 0 : Math.Clamp((e._rpm - set[_one].Rpm) / (apart == 0 ? 1 : apart), 0, 1);
					(_oneLoud, _twoLoud) = (Math.Cos(x * 1.5708), set.Count < 2 ? 0 : Math.Sin(x * 1.5708));
					break;
				}
			}
		}

		// Recordings: two read points that trade places at random, whole engine cycles apart, so the loop never shows.
		private double Play(int which, double rpm)
		{
			EngineLoop l = _loops![which];
			float[] d = l.Samples;
			int len = d.Length;
			double step = rpm / l.Rpm * _speed;
			Head h = _heads[which] ??= new Head { A = _r.Unit() * len * .5, Left = _r.Unit() * len * .4 + 2000 };
			double At(double q) { int i = (int)q; return d[i] + (d[i + 1 < len ? i + 1 : 0] - d[i]) * (q - i); }
			h.A += step;
			if (h.A >= len) h.A %= len;
			if (h.X > 0)
			{
				h.B += step;
				if (h.B >= len) h.B %= len;
				h.X -= 1 / 2600.0;
				if (h.X <= 0) { h.X = 0; h.A = h.B; h.Left = (.25 + _r.Unit() * .7) * Rate; }
				else return At(h.A) * Math.Sqrt(h.X) + At(h.B) * Math.Sqrt(1 - h.X);
			}
			else if (P.Shuffle > .01 && (h.Left -= 1) <= 0)
			{
				double cycle = 120 / l.Rpm * Rate;
				int k = Math.Max(1, (int)Math.Floor(len / cycle) - 1);
				if (k < 2) h.Left = 1e9;
				else { h.B = (h.A + Math.Floor(1 + _r.Unit() * (k - 1) + .5) * cycle) % len; h.X = 1; }
			}
			return At(h.A);
		}

		// Moves the pitch without moving the beat: two taps slide through a short delay and take turns.
		private double Shift(double v)
		{
			double q = _ratio, want = Math.Abs(q - 1) > .004 ? 1 : 0;
			if (want == 0 && _sm < .001) return v;
			float[] b = _sb ??= new float[(int)(Rate * .12)];
			int len = b.Length, w = len - 4;
			b[_si] = (float)v;
			_sw += (1 - q) / w;
			_sw -= Math.Floor(_sw);
			_sm += (want - _sm) * .0008;
			double o = 0;
			for (int k = 0; k < 2; k++)
			{
				double f = (_sw + k * .5) % 1, x = (_si - 1 - f * w + 2 * len) % len;
				int i = (int)x;
				o += (b[i] + (b[(i + 1) % len] - b[i]) * (x - i)) * Math.Sin(Math.PI * f);
			}
			_si = (_si + 1) % len;
			return v + (o - v) * _sm;
		}

		public double Tick(EngineSynth e)
		{
			for (int j = _wait.Count - 1; j >= 0; j--)
			{
				Hit q = _wait[j];
				if (--q.In <= 0) { _wait.RemoveAt(j); Fire(q.Last, q.Cylinder, q.Hard); } else _wait[j] = q;
			}
			Numbers p = P;
			Biquad[] b = _b;
			double h = _hit, v = 0;
			_hit = 0;
			bool level = true;
			switch (p.Kind)
			{
				case EngineMix.Kind.Exhaust:
				{
					// The push of each firing, ringing down the pipe and losing its top each trip.
					double t = _tau * (_hitWide == 0 ? 1 : _hitWide), a = 1 / t, a2 = a / 2.6;
					_s1 += h * 2.7 - _s1 * a; _s2 += (_s1 - _s2) * a; _n1 += h * 2.7 - _n1 * a2; _n2 += (_n1 - _n2) * a2;
					double x = _s2 - .42 * _n2 / 2.6 * 1.6;
					_dNow += (_dTo - _dNow) * (_dNow != 0 ? .0008 : 1);
					int whole = (int)_dNow, len = _d.Length;
					double y0 = _d[(_di - whole + len) % len], y = y0 + (_d[(_di - whole - 1 + len) % len] - y0) * (_dNow - whole);
					_lp += (y - _lp) * .28;
					y = x - p.Ring * _lp;
					_d[_di] = (float)y;
					_di = (_di + 1) % len;
					_env = _env * _ed + h * .5;
					double w = b[6].Run(b[5].Run(_r.Wide())) * _env * (.25 + _hiss * 2.5);
					v = y * (1 - p.Breath) * .8 + w * p.Breath * 3.2;
					break;
				}
				case EngineMix.Kind.Sub:
					v = b[8].Run(b[7].Run(b[6].Run(b[5].Run(h * 60 * (1 - p.Half) + (_alt ? h * 110 * p.Half : 0)))));
					break;
				case EngineMix.Kind.Throb:
				{
					_thr += (_swellTo - _thr) * .004;
					double x = h * 55 + _r.Wide() * p.Breath * 2.2, low = b[8].Run(b[7].Run(b[6].Run(b[5].Run(x))));
					v = (low + b[9].Run(_r.Wide()) * p.Breath * .5) * .5;
					break;
				}
				case EngineMix.Kind.Knock:
				{
					_imp += (Due() * 40 - _imp) * _ik;
					_env = _env * _ed + h;
					double x = _imp, q = 0;
					for (int j = 5; j < 13; j++) q += b[j].Run(x);
					v = b[13].Run(x) * (1 - p.Ring) * (.5 + p.Punch) * .9 + q * p.Ring * 2.2 + b[14].Run(_r.Wide()) * _env * _hiss * 1.6;
					break;
				}
				case EngineMix.Kind.Tick:
				{
					_st *= _sd;
					double s = _r.Wide() * _st;
					v = b[5].Run(s) * 3 + b[6].Run(s) * 2;
					break;
				}
				case EngineMix.Kind.Gears:
				{
					_env = _env * _ed + h * .6;
					double x = Due() * 20 + _r.Wide() * _hiss * (1 - p.Punch + p.Punch * _env);
					v = b[5].Run(x) + b[6].Run(x) * .6 + b[7].Run(x) * .8;
					break;
				}
				case EngineMix.Kind.Air:
					level = false;
					v = b[5].Run(_r.Wide() * (1 + .3 * _wob)) * _sp * 3;
					break;
				case EngineMix.Kind.Turbo:
				{
					level = false;
					double w = _r.Wide();
					_ph += _whistle / Rate * (1 + .0025 * w);
					if (_ph > 1) _ph -= 1;
					v = ((b[5].Run(w) * 5 + b[6].Run(w) * .25 + b[7].Run(w) * .35) * (1 - p.Pure) + Math.Sin(Turn * _ph) * .5 * p.Pure) * e._run;
					break;
				}
				case EngineMix.Kind.File:
					level = false;
					if (_loops == null) break;
					if (_oneLoud > .003) v += Play(_one, e._rpm) * _oneLoud;
					if (_twoLoud > .003) v += Play(_two, e._rpm) * _twoLoud;
					v = Shift(v) * 5;
					break;
			}
			// Each source is kept at an even level, so its volume means the same for all of them. The turbo and intake come and go by themselves.
			if (level)
			{
				_rms += (v * v - _rms) * 4e-5;
				v /= Math.Sqrt(_rms + 1e-6);
				if (p.Kind == EngineMix.Kind.Throb) v *= _thr * 1.7;
			}
			v = b[1].Run(b[0].Run(v));
			if (p.Bass != 0) v = b[2].Run(v);
			if (p.Mid != 0) v = b[3].Run(v);
			if (p.Treble != 0) v = b[4].Run(v);
			if (p.Grit > .01) { double k = 1 + p.Grit * 9; v = Math.Tanh(v * k * .6) / (.6 * Math.Sqrt(k)); }
			_gain += (_to - _gain) * _k;
			return v * _gain;
		}
	}

	private struct Rng(int seed)
	{
		private uint _s = seed == 0 ? 1u : (uint)seed;
		public double Unit() { _s ^= _s << 13; _s ^= _s >> 17; _s ^= _s << 5; return _s / 4294967296.0; }
		public double Wide() => Unit() * 2 - 1;
		public double Bell() => (Unit() + Unit() + Unit() + Unit() - 2) * 1.73;
	}

	private sealed class Comb(double ms)
	{
		private readonly float[] _d = new float[(int)(Rate * ms / 1000)];
		private int _i;
		private double _l;
		public double Echo(double x) { double y = _d[_i]; _l += (y - _l) * .45; _d[_i] = (float)(x + _l * .72); _i = (_i + 1) % _d.Length; return y; }
		public double Pass(double x) { double y = _d[_i]; _d[_i] = (float)(x + y * .5); _i = (_i + 1) % _d.Length; return y - x * .5; }
	}

	private enum Shape { None, Low, High, Band, Peak, LowShelf, HighShelf }

	private sealed class Biquad
	{
		private Shape _t;
		private int _f;
		private double _q, _g, _a = 1, _b, _c, _d, _e, _x, _y;

		public void Clear() => _x = _y = 0;
		public double Run(double v) { double o = _a * v + _x; _x = _b * v - _d * o + _y; _y = _c * v - _e * o; return o; }

		public void Set(Shape t, double f, double q, double g = 0)
		{
			if (t == _t && (int)f == _f && q == _q && g == _g) return;
			(_t, _f, _q, _g) = (t, (int)f, q, g);
			double w = Turn * Math.Clamp(f, 8, Rate * .45) / Rate, s = Math.Sin(w), c = Math.Cos(w), A = Math.Pow(10, g / 40), al = s / (2 * q), b0, b1, b2, a0, a1, a2;
			switch (t)
			{
				case Shape.Low: b0 = b2 = (1 - c) / 2; b1 = 1 - c; a0 = 1 + al; a1 = -2 * c; a2 = 1 - al; break;
				case Shape.High: b0 = b2 = (1 + c) / 2; b1 = -1 - c; a0 = 1 + al; a1 = -2 * c; a2 = 1 - al; break;
				case Shape.Band: b0 = al; b1 = 0; b2 = -al; a0 = 1 + al; a1 = -2 * c; a2 = 1 - al; break;
				case Shape.Peak: b0 = 1 + al * A; b1 = -2 * c; b2 = 1 - al * A; a0 = 1 + al / A; a1 = -2 * c; a2 = 1 - al / A; break;
				default:
					double r = 2 * Math.Sqrt(A) * s * .7071, p = t == Shape.LowShelf ? 1 : -1;
					b0 = A * (A + 1 - p * (A - 1) * c + r); b1 = p * 2 * A * (A - 1 - p * (A + 1) * c); b2 = A * (A + 1 - p * (A - 1) * c - r);
					a0 = A + 1 + p * (A - 1) * c + r; a1 = -p * 2 * (A - 1 + p * (A + 1) * c); a2 = A + 1 + p * (A - 1) * c - r;
					break;
			}
			(_a, _b, _c, _d, _e) = (b0 / a0, b1 / a0, b2 / a0, a1 / a0, a2 / a0);
		}
	}
}
