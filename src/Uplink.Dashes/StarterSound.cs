using System;

namespace Uplink.Dashes;

/// <summary>
/// The sounds of starting that the running engine doesn't make: the pinion clunking in, the starter's gears grinding louder
/// between compressions, and the hammering of a cold diesel just after it fires. Made from scratch to measurements of a real
/// 7.3L, no recording. Audio thread only.
/// </summary>
internal sealed class StarterSound
{
	private const double Rate = EngineSound.Rate, Tau = 2 * Math.PI;
	private readonly double _cylinders, _heavy;
	private readonly Random _dice = new(73);
	private readonly Ring[] _gears, _knocks;
	private double _t, _stroke, _spin, _level, _clunk, _tone, _hiss, _slow, _hit = 1, _cycle, _bang, _rough, _gain;
	private bool _on;

	/// <summary>A narrow band of noise.</summary>
	private sealed class Ring(double hz, double narrow, double gain)
	{
		private readonly double _a1 = 2 * Math.Exp(-Math.PI * hz / narrow / Rate) * Math.Cos(Tau * hz / Rate), _a2 = -Math.Exp(-2 * Math.PI * hz / narrow / Rate), _g = gain * Math.Sqrt(Math.PI * hz / narrow / Rate) * 2 * Math.Sin(Tau * hz / Rate);
		private double _y1, _y2;
		public double Next(double x) { double y = _g * x + _a1 * _y1 + _a2 * _y2; if (Math.Abs(y) < 1e-20) y = 0; (_y2, _y1) = (_y1, y); return y; }
	}

	/// <param name="heavy">0 a small petrol engine, 1 a big diesel.</param>
	public StarterSound(int cylinders, double heavy)
	{
		(_cylinders, _heavy) = (Math.Max(2, cylinders), Math.Clamp(heavy, 0, 1));
		double up = 1 + .22 * (1 - _heavy);
		_gears = new[] { new Ring(272 * up, 14, .26), new Ring(385 * up, 12, .30), new Ring(556 * up, 11, 1.0), new Ring(635 * up, 14, .45), new Ring(755 * up, 14, .36), new Ring(960 * up, 13, .62), new Ring(1150 * up, 15, .62), new Ring(1850 * up, 5, .50), new Ring(2640 * up, 6, 1.0), new Ring(3700 * up, 4, .45) };
		_knocks = new[] { new Ring(165, 5, .35), new Ring(560, 6, .45), new Ring(860, 7, .55), new Ring(1150, 9, 1.0), new Ring(1700, 5, .55), new Ring(2560, 6, .80) };
	}

	private static double Soft(double x) { double a = Math.Abs(x); return a < .6 ? x : Math.Sign(x) * (.6 + .39 * Math.Tanh((a - .6) / .39)); }

	public bool Sounding => _on || _level > 1e-4 || _rough > 1e-3;

	public void Mix(Span<float> left, Span<float> right, bool cranking, double rpm, double rough, double volume, bool outside)
	{
		if (cranking && !_on) (_t, _stroke, _spin, _clunk) = (0, 0, .3, 1);
		_on = cranking;
		if (!Sounding && rough <= 0) return;
		double loud = volume * volume * (outside ? 1 : .85);
		for (int i = 0; i < left.Length; i++)
		{
			_t += 1 / Rate;
			_gain += (loud - _gain) / (Rate * .02);
			_spin += ((_on ? 1 : .2) - _spin) / (Rate * (_on ? .05 : .16));
			_level += ((_on ? 1 : 0) - _level) / (Rate * (_on ? .006 : .09));
			_rough += (rough - _rough) / (Rate * .05);
			double hiss = _dice.NextDouble() * 2 - 1;

			// The starter: loud as it runs between compressions, choked at each one.
			_stroke = (_stroke + Math.Max(rpm, 60) / 60 * _cylinders / 2 * _spin / Rate) % 1;
			double open = .5 - .5 * Math.Cos(Tau * _stroke), push = .42 + 1.05 * open * open * open;
			_slow += (_dice.NextDouble() - .5 - _slow) / (Rate * .012);
			_tone = (_tone + 556 * (1 + .22 * (1 - _heavy)) * (.965 + .05 * open + _slow * .5) * _spin / Rate) % 1;
			double grind = 0;
			if (_level > 1e-4) foreach (Ring g in _gears) grind += g.Next(hiss);
			_hiss += .55 * (hiss - _hiss);
			double v = _level * push * (grind * .27 + .022 * (hiss - _hiss) + .024 * Math.Sin(Tau * _tone) + .008 * Math.Sin(2 * Tau * _tone));
			_clunk *= 1 - 1 / (Rate * .022);
			v += _clunk * (.9 * _hiss + .45 * Math.Sin(Tau * 185 * _t)) * .55;

			// The hammering: every firing knocks, and one cylinder much harder, once every two turns.
			if (_rough > 1e-3)
			{
				double was = _cycle;
				_cycle = (_cycle + Math.Max(rpm, 60) / 120 / Rate) % 1;
				int now = (int)(_cycle * _cylinders);
				if (now != (int)(was * _cylinders)) (_hit, _bang) = (1, now switch { 0 => 1, 1 => .55, 2 => .14, 5 => .16, _ => .07 } * (.8 + .4 * _dice.NextDouble()));
				_hit *= 1 - 1 / (Rate * .030);
				double k = 0;
				foreach (Ring g in _knocks) k += g.Next(hiss * _hit * _bang);
				v += k * _rough * 1.9;
			}
			v *= _gain;
			// The engine gives way a little so the hammering stands out, and nothing is cut off hard.
			double under = 1 - .45 * _rough;
			left[i] = (float)Soft(left[i] * under + v * 1.02);
			right[i] = (float)Soft(right[i] * under + v * .98);
		}
	}
}
