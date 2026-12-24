using System;

namespace Uplink.Dashes;

/// <summary>How cold the engine is when the key turns.</summary>
public enum StartKind { Warm, Cold, Freezing }

/// <summary>One moment of starting: on the starter or not, revs, load, and how hard a cold engine is hammering (0 to 1).</summary>
public readonly record struct Starting(bool Cranking, double Rpm, double Load, double Rough);

/// <summary>
/// How an engine comes to life, second by second. Warm, one turn of the starter and it catches. A cold diesel cranks, coughs
/// and dies, rests while the glow plugs heat, then fires over on the second try and hammers until it smooths out. The shape
/// was measured from a 7.3L starting below freezing; Cold is the same with the waiting cut short.
/// </summary>
public static class StartUp
{
	/// <summary>Off this long, a diesel is cold again.</summary>
	public const double CoolsAfter = 600;
	private const double WarmSettle = .9, ColdSettle = 9;

	/// <summary>Two tries: only big diesels do that.</summary>
	public static bool TwoTries(EngineSpec e, StartKind k) => k != StartKind.Warm && e.Clatter > .5;

	private static double First(StartKind k) => k == StartKind.Freezing ? 11 : 4.2;
	private static double Rest(StartKind k) => k == StartKind.Freezing ? 12.2 : 2;
	private static double Second(EngineSpec e, StartKind k) => TwoTries(e, k) ? 2.2 : k != StartKind.Warm ? e.Crank * 1.4 : e.Crank;

	/// <summary>Seconds until it has caught.</summary>
	public static double Catches(EngineSpec e, StartKind k) => (TwoTries(e, k) ? First(k) + Rest(k) : 0) + Second(e, k);
	/// <summary>Seconds until it idles as usual.</summary>
	public static double Length(EngineSpec e, StartKind k) => Catches(e, k) + (TwoTries(e, k) ? ColdSettle : WarmSettle);

	/// <summary>The engine <paramref name="t"/> seconds after the key.</summary>
	public static Starting At(double t, EngineSpec e, StartKind kind)
	{
		bool two = TwoTries(e, kind);
		if (two)
		{
			// 120 a minute, and a cough two thirds of the way that comes to nothing.
			if (t < First(kind)) return new(true, e.Idle * (.167 + .010 * Math.Sin(t * 25) + .10 * Bump(t, First(kind) * .68, .35)), 0, .30 * Bump(t, First(kind) * .68, .35));
			t -= First(kind);
			if (t < Rest(kind)) return new(false, 0, 0, 0);
			t -= Rest(kind);
		}
		double second = Second(e, kind);
		if (t < second) return two
			? new(true, e.Idle * (.167 + .010 * Math.Sin(t * 25) + .07 * Math.Clamp((t - 1.1) / .4, 0, 1) + .12 * Bump(t, 1.65, .12)), 0, .45 * Bump(t, 1.65, .12))
			: new(true, e.Idle * (.24 * (.86 + .14 * Math.Min(1, t / 1.2)) + .02 * Math.Sin(t * 31)), 0, 0);
		t -= second;
		if (!two)
		{
			double k = t / WarmSettle;
			return new(false, e.Idle * (k < .55 ? 1.5 : 1.5 - .5 * (k - .55) / .45), k < .4 ? .4 : .05, 0);
		}
		// It jumps up as it catches, sags, picks up as all eight join in, and eases down to idle.
		double revs = Line(t, (0, .45), (.25, 1.52), (.9, 1.08), (1.7, 1.18), (3.2, 1.10), (6, 1.05), (ColdSettle, 1));
		return new(false, e.Idle * revs, Line(t, (0, .1), (.3, .35), (1, .1), (1.8, .32), (5, .12), (ColdSettle, .05)), Line(t, (0, .05), (.9, .12), (1.9, 1), (2.8, .85), (4.5, .45), (7, .15), (ColdSettle, 0)));
	}

	private static double Bump(double t, double at, double wide) => Math.Exp(-(t - at) * (t - at) / (wide * wide));

	private static double Line(double t, params ReadOnlySpan<(double T, double V)> p)
	{
		for (int i = 1; i < p.Length; i++) if (t < p[i].T) { double k = Math.Clamp((t - p[i - 1].T) / (p[i].T - p[i - 1].T), 0, 1); return p[i - 1].V + (p[i].V - p[i - 1].V) * k * k * (3 - 2 * k); }
		return p[^1].V;
	}
}
