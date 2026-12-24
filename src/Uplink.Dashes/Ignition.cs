using System;
using System.Collections.Generic;

namespace Uplink.Dashes;

/// <summary>What the game says about a vehicle's power, unjudged. Null means the frame doesn't carry it.</summary>
/// <param name="Plant">The power plant switch.</param>
/// <param name="Engines">The main engines switch. It's about a ship's thrusters: a parked rover can say off while it runs.</param>
/// <param name="Others">Any other system switched on; null when no switches are sent.</param>
/// <param name="Light">The power warning light: 0 nothing said, 1 normal, 2 off, 3 to 6 a fault (so there is power).</param>
public sealed record PowerSignals(bool? Plant, bool? Engines, bool? Others, int Light);

/// <summary>
/// Works out whether the vehicle you're in is running, from the very first frame: the app can start, or you can climb in,
/// with the engine already on. The game sends a vehicle only while you're at its controls, and not every vehicle reports
/// every switch, so what a model's switches are worth is learned as you drive and kept.
/// </summary>
public sealed class Ignition
{
	/// <summary>Its power plant switch has been seen on, so off means off.</summary>
	public const string Tells = "tells";
	/// <summary>It drove while its switches said off, so they mean nothing.</summary>
	public const string Blind = "blind";

	private double _driving;
	private string _ship = "";
	private bool _seated;

	/// <summary>One line for the settings page: running or not, and how that's known.</summary>
	public string Why { get; private set; } = "";
	/// <summary>How the last vehicle was when you got out, or null when you're in one or none has been seen.</summary>
	public bool? LeftRunning { get; private set; }
	private bool _running;

	/// <summary>The reading with <see cref="DashReadings.Power"/> and <see cref="DashReadings.Engines"/> settled.</summary>
	public DashReadings Settle(DashReadings r, DashSettings s, double dt)
	{
		if (!r.Seated)
		{
			if (_seated) LeftRunning = _running;
			_seated = false;
			_driving = 0;
			Why = "";
			return r;
		}
		if (!_seated || r.Ship != _ship) (_seated, _ship, _driving, LeftRunning) = (true, r.Ship, 0, null);
		if (r.Signals is not { } g) { _running = r.Engines; Why = r.Bare ? "Running: you're at the controls." : ""; return r; }              // the sample drive says it outright
		bool moving = r.Speed > 1, light = g.Light is 1 or >= 3;
		string known = s.Switches.GetValueOrDefault(r.Ship, "");

		// Learn what this model's switches are worth.
		if (g.Plant == true && known.Length == 0) s.Switches[r.Ship] = known = Tells;
		bool silent = g.Plant != true && g.Others != true && !light;
		_driving = r.Speed > 3 && silent ? _driving + dt : 0;
		// Rolling downhill switched off is possible, so it takes a while, and real switches are never overruled.
		if (_driving > 5 && known.Length == 0) s.Switches[r.Ship] = known = Blind;

		(bool power, string why) =
			s.Ignition == "seat" ? (true, "set to run whenever you're in the seat")
			: moving ? (true, "it's moving")
			: g.Plant == true ? (true, "the power plant is on")
			: light ? (true, "the power light is on")
			: known == Tells ? (false, "the power plant is off")
			: known == Blind ? (true, "this one doesn't report its switches")
			: g.Others == true ? (true, "its systems are on")
			: g.Plant == null && g.Others == null ? (true, "it doesn't report its switches")
			: g.Light == 2 ? (false, "everything is off")
			: r.Ground ? (true, "nothing says it's off") : (false, "everything is off");
		// On the ground power means the engine runs. A ship can have power with its engines off.
		bool engines = power && (r.Ground || s.Ignition == "seat" || moving || g.Engines != false || known == Blind || r.Engines);
		_running = engines;
		Why = !power ? "Off: " + why + "." : engines ? "Running: " + why + "." : "Power on, engines off.";
		return r with { Power = power, Engines = engines };
	}
}
