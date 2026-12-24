using System;

namespace Uplink.Dashes;

/// <summary>
/// How an engine comes to life, second by second. Warm, one turn of the starter and it catches. A cold diesel cranks and
/// stumbles without catching, rests, then fires over on the second try and runs rough and fast until it smooths out.
/// </summary>
public static class StartUp
{
	/// <summary>Off this long, a diesel is cold again.</summary>
	public const double CoolsAfter = 600;
	private const double Rest = 1.1, WarmSettle = .9, ColdSettle = 6;

	/// <summary>Two tries: only big diesels do that.</summary>
	public static bool TwoTries(EngineSpec e, bool cold) => cold && e.Clatter > .5;

	private static double First(EngineSpec e) => e.Crank * 1.65;
	private static double Second(EngineSpec e, bool cold) => TwoTries(e, cold) ? e.Crank * 1.3 : cold ? e.Crank * 1.4 : e.Crank;

	/// <summary>Seconds until it has caught.</summary>
	public static double Catches(EngineSpec e, bool cold) => (TwoTries(e, cold) ? First(e) + Rest : 0) + Second(e, cold);
	/// <summary>Seconds until it idles as usual.</summary>
	public static double Length(EngineSpec e, bool cold) => Catches(e, cold) + (TwoTries(e, cold) ? ColdSettle : WarmSettle);

	/// <summary>The engine <paramref name="t"/> seconds after the key.</summary>
	public static (bool Cranking, double Rpm, double Load) At(double t, EngineSpec e, bool cold)
	{
		bool two = TwoTries(e, cold);
		if (two)
		{
			if (t < First(e)) return (true, Turning(t, First(e), e, .20, .42), 0);
			t -= First(e);
			if (t < Rest) return (false, 0, 0);
			t -= Rest;
		}
		double second = Second(e, cold);
		if (t < second) return (true, Turning(t, second, e, two ? .22 : .24, two ? .55 : 0), 0);
		t -= second;
		if (!two)
		{
			double k = t / WarmSettle;
			return (false, e.Idle * (k < .55 ? 1.5 : 1.5 - .5 * (k - .55) / .45), k < .4 ? .4 : .05);
		}
		// Cold: a few cylinders at first, then the rest join in, and it hunts at a fast idle before it settles.
		double all = Math.Clamp(t / 1.1, 0, 1), calm = Math.Clamp((t - 2) / (ColdSettle - 2), 0, 1), hunt = (1 - calm) * (.05 * Math.Sin(t * 9.1) + .035 * Math.Sin(t * 14.7 + 1));
		return (false, e.Idle * (.52 + .76 * all * all * (3 - 2 * all) - .28 * calm + hunt), .30 * (1 - calm) + .05);
	}

	/// <summary>Revs on the starter: slow, nodding at each compression. Towards the end a cylinder or two may fire.</summary>
	private static double Turning(double t, double length, EngineSpec e, double pace, double stumble)
	{
		double v = pace * (.86 + .14 * Math.Min(1, t / 1.2)) + .02 * Math.Sin(t * 31), late = (t - length * .55) / (length * .45);
		if (stumble > 0 && late > 0) { double kick = Math.Sin(t * 13.3) * Math.Sin(t * 5.1 + .6); if (kick > .35) v += (stumble - pace) * (.4 + .6 * late); }
		return e.Idle * v;
	}
}
