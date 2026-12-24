using System;

namespace Uplink.Dashes;

/// <summary>
/// Which way the vehicle is leaning and which way you're being pushed. The game sends neither, so they're worked out: pitch
/// from the climb rate and speed, bank from how hard it's turning (as a turn and bank does), and the push from changes of
/// speed and heading. Where a real pitch and bank are known (Uplink's screen reader), those are used instead.
/// </summary>
public sealed class DashMotion
{
	/// <summary>Pitch and bank from where "up" is as you look at it: how far right, ahead and overhead it points.</summary>
	public static (double Pitch, double Bank)? FromUp(double right, double ahead, double above)
	{
		double n = Math.Sqrt(right * right + ahead * ahead + above * above);
		if (!(n > 1e-9) || !double.IsFinite(n)) return null;
		return (Math.Asin(Math.Clamp(ahead / n, -1, 1)) * 180 / Math.PI, Math.Atan2(-right, above) * 180 / Math.PI);
	}

	private const double Gravity = 9.80665, Rad = Math.PI / 180;
	private double _speed, _heading, _along, _turn, _pitch, _bank;
	private bool _fresh = true;

	/// <summary>Nose up, degrees.</summary>
	public double Pitch { get; private set; }
	/// <summary>Right wing down, degrees.</summary>
	public double Bank { get; private set; }
	/// <summary>False where there's no up or down to show: away from planets, or with nothing running. The OFF flag drops.</summary>
	public bool Level { get; private set; }
	/// <summary>0 to 1: how far the OFF flag is out.</summary>
	public double Flag { get; private set; } = 1;
	/// <summary>Pushed to the right, in G: what a left turn does.</summary>
	public double Side { get; private set; }
	/// <summary>Pushed forward, in G: what braking does. Speeding up pushes back.</summary>
	public double Ahead { get; private set; }
	/// <summary>The game's own G reading.</summary>
	public double Total { get; private set; }
	/// <summary>G at the edge of the ball's glass: less in ground vehicles, so it's worth watching there too.</summary>
	public double Full { get; private set; } = 8;

	/// <summary>A new frame from the game.</summary>
	public void Read(DashReadings r, double dt)
	{
		if (!r.Seated || r.Traveling || dt <= 0 || dt > .4)
		{
			// Nothing to compare with, or a jump: numbers that change by thousands of G mean nothing.
			(_speed, _heading, _fresh) = (r.Speed, r.Heading, !r.Seated || r.Traveling);
			if (_fresh) { _along = _turn = 0; Level = false; }
			Total = r.Seated && !r.Traveling ? r.G : 0;
			return;
		}
		if (_fresh) { (_speed, _heading, _fresh) = (r.Speed, r.Heading, false); }
		double along = Math.Clamp((r.Speed - _speed) / dt / Gravity, -20, 20), turn = (r.Heading - _heading) % 360;
		if (turn > 180) turn -= 360; else if (turn < -180) turn += 360;
		(_speed, _heading) = (r.Speed, r.Heading);
		// A heading that leaps is the compass changing its mind (straight up, or a new planet), not a turn.
		turn = Math.Abs(turn / dt) > 200 ? 0 : turn / dt * Rad;
		double soft = Math.Min(1, dt / .18);
		_along += (along - _along) * soft;
		_turn += (turn - _turn) * soft;
		double climb = r.Speed > 3 ? Math.Clamp(r.Climb / r.Speed, -1, 1) : 0, level = r.Speed * Math.Sqrt(1 - climb * climb), side = level * _turn / Gravity;
		Side = Math.Clamp(-side, -20, 20);
		Ahead = -_along;
		Total = r.G;
		Full = r.Ground ? 2 : 8;
		Level = r.Power && (r.NearPlanet || r.Pitch != null);
		_pitch = r.Pitch ?? Math.Asin(climb) / Rad;
		_bank = r.Bank ?? (r.Ground ? 0 : Math.Clamp(Math.Atan(side) / Rad, -75, 75));
	}

	/// <summary>Moves the instruments along. True when they've moved enough to draw.</summary>
	public bool Step(double dt)
	{
		double p = Pitch, b = Bank, f = Flag, k = Math.Min(1, dt / .14);
		Pitch += ((Level ? _pitch : 0) - Pitch) * k;
		double to = Level ? _bank : 0, turn = (to - Bank) % 360;                     // the short way round, so a roll goes over the top
		if (turn > 180) turn -= 360; else if (turn < -180) turn += 360;
		Bank += turn * k;
		if (Bank > 180) Bank -= 360; else if (Bank < -180) Bank += 360;
		Flag += ((Level ? 0 : 1) - Flag) * Math.Min(1, dt / .12);
		(double x, double y, double t) = (BallX, BallY, Ring);
		double g = Math.Min(1, dt / .10);
		BallX += (Math.Clamp(Side / Full, -1.2, 1.2) - BallX) * g;
		BallY += (Math.Clamp(Ahead / Full, -1.2, 1.2) - BallY) * g;
		double far = Math.Sqrt(BallX * BallX + BallY * BallY);
		if (far > 1) { BallX /= far; BallY /= far; }
		Ring += (Math.Clamp(Total / Full, 0, 1) - Ring) * g;
		return Math.Abs(p - Pitch) + Math.Abs(b - Bank) > .02 || Math.Abs(f - Flag) > .002 || Math.Abs(x - BallX) + Math.Abs(y - BallY) + Math.Abs(t - Ring) > .0006;
	}

	/// <summary>The ball, from the middle: 1 is the edge of the glass. It goes where you're pushed.</summary>
	public double BallX { get; private set; }
	public double BallY { get; private set; }
	/// <summary>All the G there is, 0 to 1 of the glass, whichever way it points.</summary>
	public double Ring { get; private set; }
}
