using System;
using System.Collections.Generic;

namespace Uplink.Dashes;

/// <summary>
/// One look at the game, flattened to what a dash can show. Built from the telemetry fields by path
/// (sc.game.telemetry.v1), so it needs neither gRPC nor protobuf.
/// </summary>
public sealed record DashReadings
{
	public static readonly DashReadings None = new();

	public bool Seated { get; init; }
	/// <summary>Vehicle model (class name): top speeds are remembered per model.</summary>
	public string Ship { get; init; } = "";
	public bool Ground { get; init; }
	public bool Power { get; init; }
	public bool Engines { get; init; }
	/// <summary>A ground vehicle the game sends nothing about: only the speed and what follows from it mean anything.</summary>
	public bool Bare { get; init; }
	/// <summary>The back key, stick or pedal is held, or it's rolling backwards: the shifter shows R.</summary>
	public bool Backing { get; init; }
	/// <summary>The speed is worked out from the pedals.</summary>
	public bool Estimated { get; init; }
	/// <summary>What the game said about power, for <see cref="Ignition"/> to judge. Null for the sample drive.</summary>
	public PowerSignals? Signals { get; init; }
	/// <summary>Metres per second.</summary>
	public double Speed { get; init; }
	public double Hydrogen { get; init; }
	public double QuantumFuel { get; init; }
	public double G { get; init; }
	public double BoostOutput { get; init; }
	public double Boost { get; init; }
	public bool BoostOn { get; init; }
	/// <summary>Metres above the ground, or null when the game has no reading.</summary>
	public double? Height { get; init; }
	/// <summary>Climb (+) or descent, metres per second: with the speed it gives the slope.</summary>
	public double Climb { get; init; }
	/// <summary>Close enough to a planet for up and down to mean something.</summary>
	public bool NearPlanet { get; init; }
	/// <summary>Real pitch (nose up) and bank (right wing down) in degrees, when something other than the telemetry knows them.</summary>
	public double? Pitch { get; init; }
	public double? Bank { get; init; }
	public double Air { get; init; }
	public double Heading { get; init; }
	public double Hull { get; init; }
	public bool HasShield { get; init; }
	public double Shield { get; init; }
	/// <summary>Front, back, left, right on ships with four; fewer on others.</summary>
	public IReadOnlyList<double> Faces { get; init; } = Array.Empty<double>();
	public bool Landed { get; init; }
	/// <summary>1 retracted, 2 deploying, 3 deployed, 4 retracting.</summary>
	public int Gear { get; init; }
	public int Vtol { get; init; }
	public bool Coupled { get; init; } = true;
	public bool GSafe { get; init; } = true;
	public bool Lights { get; init; }
	public bool DoorsOpen { get; init; }
	/// <summary>1 NAV, 2 SCM, 3 stealth.</summary>
	public int Mode { get; init; }
	/// <summary>1 off, 2 idle, 3 aligning, 4 traveling, 5 cooldown.</summary>
	public int Quantum { get; init; }
	public double Spool { get; init; }
	public double? QuantumEta { get; init; }
	/// <summary>Metres left on this jump, while traveling.</summary>
	public double? QuantumLeft { get; init; }
	/// <summary>Annunciators by the game's short name (pwr, thr, hit…): 1 nominal, 2 off, 3/4 minor, 5/6 major.</summary>
	public IReadOnlyDictionary<string, int> Warnings { get; init; } = new Dictionary<string, int>();
	public double Health { get; init; }
	public double Oxygen { get; init; }
	public double Hunger { get; init; }
	public double Thirst { get; init; }
	public double BodyTemp { get; init; }
	public double Pulse { get; init; }
	public double OutsideTemp { get; init; }
	public double Fps { get; init; }
	public double Ping { get; init; }
	public int Countermeasures { get; init; }

	public bool Traveling => Quantum == 4;

	/// <summary>
	/// The vehicle as you left it, standing still: the game stops sending it when you leave the controls, so this is what the
	/// dash goes on showing. Null when it was off.
	/// </summary>
	public DashReadings? Parked() => !Seated || !Power ? null : this with { Speed = 0, Climb = 0, G = 1, BoostOutput = 0, BoostOn = false, Quantum = 1, Spool = 0, QuantumLeft = null, QuantumEta = null, Landed = true, Estimated = false, Backing = false, Signals = null, Pitch = null, Bank = null };

	private static readonly string[] Lamps = { "pwr", "wpn", "thr", "shld", "cool", "qdrv", "radr", "prox", "hit", "misl" };

	private static readonly string[] Switches = { "powerplants", "engines", "weapons", "coolers", "life_support", "gravity_generators", "sensors", "shield_generators", "shield_emitters" };

	/// <summary>Reads a frame. <paramref name="number"/> gives a field by path, or null when the frame doesn't carry it.</summary>
	public static DashReadings From(Func<string, double?> number, string? className)
	{
		const string V = "vehicle.state.", I = V + "flight.instruments.", Q = V + "quantum_travel.", A = "actor.vitals.";
		// The game sends the largest float for "no reading".
		double? N(string p) => number(p) is double d && double.IsFinite(d) && Math.Abs(d) < 3e38 ? d : null;
		double Z(string p) => N(p) ?? 0;
		double F(string p) => Math.Clamp(Z(p), 0, 1);
		bool B(string p) => Z(p) != 0;
		double Part(string p) => N(p + ".current") is double c ? Math.Clamp(c / (N(p + ".max") is double m && m > 0 ? m : 1), 0, 1) : 0;

		int type = (int)Z(V + "type");
		bool seated = N(V + "type") != null || !string.IsNullOrEmpty(className);
		var faces = new List<double>(4);
		for (int i = 0; i < 4 && N(V + "shields.faces[" + i + "]") is double f; i++) faces.Add(f);
		var warn = new Dictionary<string, int>(Lamps.Length);
		foreach (string l in Lamps) if (N(V + "annunciators." + l) is double w) warn[l] = (int)w;
		int cm = 0;
		for (int i = 0; i < 8 && N("weapons.countermeasures[" + i + "].amount") is double n; i++) cm += (int)n;
		// Not every vehicle reports its power switches, or all of them. The dash goes dark only when the game says everything is
		// off and nothing else shows it running.
		bool moving = Math.Abs(Z(I + "speed")) > 1, any = false, told = false;
		foreach (string p in Switches) if (N(V + "power." + p) is double on) { told = true; any |= on != 0; }
		bool power = seated && (!told || any || moving || Z(V + "annunciators.pwr") == 1);
		bool engines = power && (N(V + "power.engines") is not double e || e != 0 || moving || (!B(V + "power.powerplants") && Z(V + "annunciators.thr") == 1));
		return new DashReadings
		{
			Seated = seated, Ship = className ?? "", Ground = type is 2 or 3 or 4,
			Power = power, Engines = engines,
			Signals = new PowerSignals(N(V + "power.powerplants") is double plant ? plant != 0 : null, N(V + "power.engines") is double main ? main != 0 : null, told ? any : null, (int)Z(V + "annunciators.pwr")),
			Speed = Math.Abs(Z(I + "speed")), Hydrogen = F(I + "hydrogen_fuel"), QuantumFuel = F(I + "quantum_fuel"), G = Math.Abs(Z(I + "g_meter.current")),
			BoostOutput = F(I + "boost.output"), Boost = F(I + "boost.reserves"), BoostOn = B(I + "boost.engaged"),
			Height = N(I + "radar_altitude"), Climb = Z(I + "vertical_speed_indicator"), NearPlanet = N(I + "altitude") != null, Air = Z(I + "atmospheric_density"), Heading = Z(I + "heading"),
			Hull = seated ? Math.Clamp(N(V + "health") ?? 1, 0, 1) : 0, HasShield = N(V + "shields.level") != null, Shield = F(V + "shields.level"), Faces = faces,
			Landed = B(V + "flight.state.is_landed"), Gear = (int)Z(V + "flight.state.gear"), Vtol = (int)Z(V + "flight.state.vtol"),
			Coupled = N(V + "flight.settings.ifcs_coupled.enabled") != 0, GSafe = N(V + "flight.settings.ifcs_g_safe.enabled") != 0,
			Lights = B(V + "lights_enabled"), DoorsOpen = Z(V + "doors.open_state") == 1, Mode = (int)Z(V + "master_mode.mode"),
			Quantum = (int)Z(Q + "state"), Spool = F(Q + "spool_ratio"), QuantumEta = N(Q + "eta_seconds"), QuantumLeft = N(Q + "remaining_distance_m"),
			Warnings = warn,
			Health = Part(A + "health"), Oxygen = Part(A + "oxygen"), Hunger = Part(A + "hunger"), Thirst = Part(A + "thirst"),
			BodyTemp = Z(A + "body_temperature.current"), Pulse = Z(A + "heart_rate"), OutsideTemp = Z("actor.environment.external_temperature"),
			Fps = Z("game.debug.fps"), Ping = Z("game.debug.network.ping_ms"), Countermeasures = cm
		};
	}
}
