using System;

namespace Uplink.Dashes;

/// <summary>
/// A starter motor turning an engine over: the pinion clunks in, the gears whine and sag against each compression, the
/// cylinders chuff, and it spins down once the engine catches. Made from scratch, no recording. Audio thread only.
/// </summary>
internal sealed class StarterSound
{
	private const double Rate = EngineSound.Rate, Tau = 2 * Math.PI;
	private readonly double _cylinders, _heavy;
	private readonly Random _dice = new(73);
	private double _t, _stroke, _a, _b, _c, _spin, _level, _thump, _thumpPhase, _puff, _band1, _band2, _low, _low2, _clunk, _wander;
	private bool _on;

	/// <param name="heavy">0 a small petrol engine, 1 a big diesel: slower, deeper, more compression.</param>
	public StarterSound(int cylinders, double heavy) => (_cylinders, _heavy) = (Math.Max(2, cylinders), Math.Clamp(heavy, 0, 1));

	public bool Sounding => _on || _level > 1e-4;

	public void Mix(Span<float> left, Span<float> right, bool cranking, double pace, double volume, bool outside)
	{
		if (cranking && !_on) (_t, _stroke, _spin, _thump, _puff, _clunk) = (0, 0, 0, 0, 0, 1);
		_on = cranking;
		if (!Sounding) return;
		double loud = volume * volume * (outside ? 1 : .85);
		for (int i = 0; i < left.Length; i++)
		{
			_t += 1 / Rate;
			// It labours at first, then turns faster as the oil gives.
			double want = _on ? pace * (.84 + .16 * Math.Min(1, _t / .9)) : .2;
			_spin += (want - _spin) / (Rate * (_on ? .035 : .16));
			_level += ((_on ? 1 : 0) - _level) / (Rate * (_on ? .006 : .13));
			double strokes = (_heavy * 185 + (1 - _heavy) * 230) / 60 * _cylinders / 2 * _spin;
			double was = _stroke;
			_stroke = (_stroke + strokes / Rate) % 1;
			if (_on && _stroke < was) { _thump = 1; _thumpPhase = 0; _puff = .7 + .5 * _dice.NextDouble(); }
			// Every compression drags the motor down, and it runs on again once past it.
			double press = Math.Pow(.5 + .5 * Math.Cos(Tau * (_stroke - .93)), 3), speed = _spin * (1 - (.10 + .10 * _heavy) * press) * (1 + _wander);
			// Worn gears never hold one note.
			_wander += (.05 * (_dice.NextDouble() - .5) * 6 - _wander) / (Rate * .004);
			double whine = 1290 - 60 * _heavy;
			_a = (_a + whine * speed / Rate) % 1;
			_b = (_b + whine * .765 * speed / Rate) % 1;
			_c = (_c + whine * .365 * speed / Rate) % 1;
			double gears = .30 * Math.Sin(Tau * _a) + .10 * Math.Sin(2 * Tau * _a) + .06 * Math.Sin(3 * Tau * _a) + .24 * Math.Sin(Tau * _b) + .09 * Math.Sin(2 * Tau * _b) + .30 * Math.Sin(Tau * _c) + .10 * Math.Sin(3 * Tau * _c);
			double open = (1 - press) * (1 - press) * (1 - press);
			double hiss = _dice.NextDouble() * 2 - 1;
			gears *= (.12 + 1.05 * open) * (1 + .7 * _band1);
			// Grinding, around 2.4 kHz.
			_band1 += .30 * (hiss - _band1 - _band2); _band2 += .30 * _band1;
			// The breath of each cylinder, low and soft.
			_low += .045 * (hiss - _low); _low2 += .045 * (_low - _low2);
			_puff *= 1 - 1 / (Rate * .028);
			_thump *= 1 - 1 / (Rate * .040);
			_thumpPhase += (52 + 40 * _thump) / Rate;
			_clunk *= 1 - 1 / (Rate * .014);
			double v = _level * (gears * .42 + _band1 * (.10 + .34 * open) + _low2 * 5.5 * _puff * (.5 + .5 * _heavy) + Math.Sin(Tau * _thumpPhase) * _thump * (.35 + .45 * _heavy))
				+ _clunk * (_low * 1.6 + .5 * Math.Sin(Tau * 165 * _t));
			v = Math.Tanh(v * 1.5) * .8 * loud;
			left[i] = (float)Math.Clamp(left[i] + v * 1.02, -1, 1);
			right[i] = (float)Math.Clamp(right[i] + v * .98, -1, 1);
		}
	}
}
