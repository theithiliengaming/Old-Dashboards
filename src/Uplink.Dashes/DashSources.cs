using System;
using System.Collections.Generic;
using System.Linq;

namespace Uplink.Dashes;

/// <summary>What a small gauge can read. <see cref="Value"/> gives 0-1 across the arc.</summary>
public sealed record GaugeSource(string Id, string Name, string Low, string High, Func<DashEngine, double> Value)
{
	/// <summary>A truck face (oil, volt, temp, fuel: icon and NORMAL band), or null for a word.</summary>
	public string? Face { get; init; }
	/// <summary>The ship's name for it, shown in place of the icon with ship names on.</summary>
	public string Word { get; init; } = "";
	public bool RedLow { get; init; }
	public bool RedHigh { get; init; }
	/// <summary>About the player, so it keeps reading outside a vehicle.</summary>
	public bool Player { get; init; }
	public bool Simulated { get; init; }
}

/// <summary>What the large right-hand dial can read. The numbers are printed again for each.</summary>
public sealed record DialSource(string Id, string Name, string Title, string[] Lines, double Max, double Step, double Minor, (double, double) Yellow, (double, double) Red, Func<DashEngine, double> Value)
{
	public bool Player { get; init; }
}

/// <summary>What a warning lamp can show: 0 off, 1 lit, 2 flashing.</summary>
/// <param name="Ship">Its ship name, split over lines by "|".</param>
public sealed record LampSource(string Id, string Name, string Ship, Func<DashReadings, int> Value);

/// <summary>A set of sources for every gauge at once.</summary>
public sealed record DashPreset(string Id, string Name, string Note, string[] Gauges, string Dial)
{
	/// <summary>Lamps, words and the shifter say what they read on the ship.</summary>
	public bool ShipNames { get; init; }
	/// <summary>The plate in the middle of the small gauges is the G ball.</summary>
	public bool GBall { get; init; }
}

/// <summary>Every source a dash can use. Add a line here to give every dash a new reading.</summary>
public static class DashSources
{
	public static readonly IReadOnlyList<GaugeSource> Gauges = new GaugeSource[]
	{
		new("oilHull", "Oil pressure, reads hull health", "L", "H", e => .12 + e.Now.Hull * .6) { Word = "HULL", Face = "oil", RedLow = true },
		new("voltShield", "Voltage, reads shields", "8", "18", e => e.Now.HasShield ? .1 + e.Now.Shield * .52 : e.Sim.Volt) { Word = "SHLD", Face = "volt", RedLow = true },
		new("tempBoost", "Coolant temp, reads boost heat", "C", "H", e => e.Now.Boost > 0 || e.Now.BoostOn ? .4 + (1 - e.Now.Boost) * .52 : e.Sim.Temp) { Word = "BOOST", Face = "temp", RedHigh = true },
		new("oilSim", "Oil pressure, simulated", "L", "H", e => e.Sim.Oil) { Word = "OIL", Face = "oil", RedLow = true, RedHigh = true, Simulated = true },
		new("voltSim", "Voltage, simulated", "8", "18", e => e.Sim.Volt) { Word = "VOLT", Face = "volt", RedLow = true, RedHigh = true, Simulated = true },
		new("tempSim", "Coolant temp, simulated", "C", "H", e => e.Sim.Temp) { Word = "TEMP", Face = "temp", RedHigh = true, Simulated = true },
		new("h2", "Fuel, reads hydrogen", "E", "F", e => e.Now.Hydrogen) { Word = "FUEL", Face = "fuel", RedLow = true },
		new("qf", "Quantum fuel", "E", "F", e => e.Now.QuantumFuel) { Word = "QTM", RedLow = true },
		new("hull", "Hull health", "0", "100", e => e.Now.Hull) { Word = "HULL", RedLow = true },
		new("shield", "Shields", "0", "100", e => e.Now.Shield) { Word = "SHLD", RedLow = true },
		new("boost", "Boost reserve", "E", "F", e => e.Now.Boost) { Word = "BOOST", RedLow = true },
		new("spool", "Quantum spool", "0", "100", e => e.Now.Spool) { Word = "SPOOL" },
		new("gs", "G-force (0 to 12)", "0", "12", e => e.Now.G / 12) { Word = "G", RedHigh = true },
		new("ralt", "Height over ground (0 to 1000 m)", "0", "1K", e => e.Now.Height is double h ? h / 1000 : 1) { Word = "ALT" },
		new("air", "Air density", "0", "1.5", e => e.Now.Air / 1.5) { Word = "ATMO" },
		new("hp", "Player health", "0", "100", e => e.Now.Health) { Word = "HP", RedLow = true, Player = true },
		new("o2", "Player oxygen", "0", "100", e => e.Now.Oxygen) { Word = "O2", RedLow = true, Player = true },
		new("food", "Player hunger", "E", "F", e => e.Now.Hunger) { Word = "FOOD", RedLow = true, Player = true },
		new("water", "Player thirst", "E", "F", e => e.Now.Thirst) { Word = "WATER", RedLow = true, Player = true },
		new("body", "Body temperature (32 to 42 °C)", "C", "H", e => (e.Now.BodyTemp - 32) / 10) { Word = "BODY", RedLow = true, RedHigh = true, Player = true },
		new("ext", "Outside temperature (-100 to 100 °C)", "C", "H", e => (e.Now.OutsideTemp + 100) / 200) { Word = "EXT", Player = true }
	};

	/// <summary>Everything but RPM, which belongs to the dash's own engine (<see cref="DashEngine.Dials"/>).</summary>
	public static readonly IReadOnlyList<DialSource> Dials = new DialSource[]
	{
		new("g", "G-force", "G", new[] { "G-FORCE" }, 12, 2, 1, (6, 8), (8, 12), e => e.Now.G),
		new("boost", "Boost output", "BOOST", new[] { "% OUTPUT" }, 100, 20, 10, (70, 85), (85, 100), e => e.Now.BoostOutput * 100),
		new("shield", "Shields", "SHLD", new[] { "% SHIELDS" }, 100, 20, 10, (25, 40), (0, 25), e => e.Now.Shield * 100),
		new("ralt", "Height over ground", "ALT", new[] { "x 100 M" }, 10, 2, 1, (1, 2), (0, 1), e => e.Now.Height is double h ? h / 100 : 10),
		new("pulse", "Heart rate", "BPM", new[] { "HEART RATE" }, 200, 40, 20, (120, 150), (150, 200), e => e.Now.Pulse) { Player = true },
		new("fps", "Frame rate (needs debug info)", "FPS", new[] { "FRAME RATE" }, 160, 40, 20, (30, 45), (0, 30), e => e.Now.Fps) { Player = true },
		new("ping", "Ping (needs debug info)", "MS", new[] { "PING" }, 300, 50, 25, (120, 200), (200, 300), e => e.Now.Ping) { Player = true },
		new(Horizon, "Artificial horizon", "", Array.Empty<string>(), 1, 1, 1, (0, 0), (0, 0), _ => 0)
	};

	/// <summary>The large dial as an artificial horizon.</summary>
	public const string Horizon = "horizon";

	private static int Warn(DashReadings r, string key) => r.Warnings.TryGetValue(key, out int s) ? s switch { 3 or 5 => 2, 4 or 6 => 1, _ => 0 } : 0;
	private static int Face(DashReadings r, int face) => r.Power && r.Faces.Count > 0 && (r.Faces.Count == 4 ? r.Faces[face] : r.Shield) < .5 ? 2 : 0;
	private static int Part(int state) => state == 3 ? 1 : state is 2 or 4 ? 2 : 0;
	private static int If(bool on) => on ? 1 : 0;

	public static readonly IReadOnlyList<LampSource> Lamps = new LampSource[]
	{
		new("off", "Not used", "", _ => 0),
		new("lights", "Vehicle lights on", "LIGHTS", r => If(r.Lights)),
		new("pwr", "Power fault or power off", "PWR", r => r.Power ? Warn(r, "pwr") : 1),
		new("thr", "Engine or thruster fault", "THR", r => r.Engines ? Warn(r, "thr") : 1),
		new("gear", "Landing gear down", "GEAR", r => Part(r.Gear)),
		new("gsafe", "G-safe off", "G-SAFE|OFF", r => If(!r.GSafe)),
		new("prox", "Proximity warning", "PROX", r => Warn(r, "prox")),
		new("hit", "Taking hits", "HIT", r => Warn(r, "hit")),
		new("misl", "Missile warning", "MISSILE", r => Warn(r, "misl")),
		new("scm", "SCM mode", "SCM", r => If(r.Mode == 2)),
		new("nav", "NAV mode", "NAV", r => If(r.Mode == 1)),
		new("decoup", "Decoupled flight, or ground vehicle", "DECOUP", r => If(r.Ground || !r.Coupled)),
		new("vtol", "VTOL deployed", "VTOL", r => Part(r.Vtol)),
		new("left", "Left shield below half", "SHIELD|LEFT", r => Face(r, 2)),
		new("right", "Right shield below half", "SHIELD|RIGHT", r => Face(r, 3)),
		new("front", "Front shield below half", "SHIELD|FRONT", r => Face(r, 0)),
		new("back", "Rear shield below half", "SHIELD|REAR", r => Face(r, 1)),
		new("wpn", "Weapon fault", "WPN", r => Warn(r, "wpn")),
		new("shld", "Shield fault", "SHLD", r => Warn(r, "shld")),
		new("cool", "Cooler fault", "COOL", r => Warn(r, "cool")),
		new("radr", "Radar fault", "RADAR", r => Warn(r, "radr")),
		new("qdrv", "Quantum drive fault", "QDRV", r => Warn(r, "qdrv")),
		new("qalign", "Quantum aligning or traveling", "QTM", r => r.Quantum == 3 ? 2 : If(r.Quantum == 4)),
		new("overdrive", "Overdrive: flashes in a quantum jump", "QTM|DRIVE", r => r.Traveling ? 2 : 0),
		new("boostLow", "Boost nearly empty", "BOOST|LOW", r => r.Power && !r.Ground && r.Boost < .2 ? 2 : 0),
		new("hullLow", "Hull below half", "HULL|LOW", r => If(r.Hull < .5)),
		new("door", "Doors open", "DOOR", r => If(r.DoorsOpen))
	};

	public static readonly IReadOnlyList<DashPreset> Presets = new DashPreset[]
	{
		new("mix", "Truck Face, Ship Data", "The dials keep their own markings but move with your ship. Oil is hull, volts are shields, coolant is boost heat. RPM is simulated.", new[] { "oilHull", "voltShield", "tempBoost", "h2" }, "rpm"),
		new("truck", "Engine Simulation", "Oil, volts, coolant and RPM are simulated from acceleration, boost and power. Fuel and speed are real.", new[] { "oilSim", "voltSim", "tempSim", "h2" }, "rpm"),
		new("ship", "Ship Labels", "The faces are reprinted: hull, shields, boost and hydrogen, with G-force on the big dial. Nothing is simulated.", new[] { "hull", "shield", "boost", "h2" }, "g") { ShipNames = true },
		new("flight", "Flight Controls", "An artificial horizon in place of the tachometer, and a G ball on dashes with a center plate.", new[] { "boost", "shield", "hull", "h2" }, Horizon) { ShipNames = true, GBall = true }
	};

	public static readonly IReadOnlyList<(string Id, string Name, uint Argb)> Colors = new (string, string, uint)[]
	{
		("green", "Factory Green", 0xFF0FD890), ("ice", "Ice Blue", 0xFF4FC3FF), ("white", "White", 0xFFF2F5FF),
		("red", "Red", 0xFFFF3B30), ("amber", "Amber", 0xFFFFAB2E), ("purple", "Purple", 0xFFB07BFF), ("lime", "Seventies Yellow", 0xFFE6F03C)
	};

	public static GaugeSource Gauge(string id) => Gauges.FirstOrDefault(g => g.Id == id) ?? Gauges[0];
	public static LampSource Lamp(string id) => Lamps.FirstOrDefault(l => l.Id == id) ?? Lamps[0];
	public static uint Color(string id) => Colors.FirstOrDefault(c => c.Id == id) is { Argb: not 0 } c ? c.Argb : Colors[0].Argb;
}
