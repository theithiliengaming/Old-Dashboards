using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using Uplink.Dashes;
using Uplink.Telemetry;

namespace Uplink.Dashes.App;

/// <summary>
/// Hands the game's telemetry to a dash, one new frame at a time. Shared by the standalone app and Uplink (linked into
/// Uplink.Panel). Read only, and local: nothing here is sent anywhere (CIG Developer Terms, section 5).
/// </summary>
public sealed class DashTelemetry
{
	private readonly Func<TelemetryStatus> _status;
	private readonly Func<string> _words;
	private readonly Func<TelemetrySnapshot?> _latest;
	private readonly Func<IReadOnlyList<TelemetryField>> _fields;
	private TelemetrySnapshot? _seen;
	/// <summary>Real pitch and bank, when the host has them (Uplink's screen reader).</summary>
	public Func<(double Pitch, double Bank)?>? Attitude { get; init; }
	/// <summary>A ground vehicle's real speed, when the host can measure it (Uplink's position reading), metres per second.</summary>
	public Func<double?>? Speed { get; init; }
	/// <summary>Drops the connection to the game and opens it again.</summary>
	public Action? Reconnect { get; init; }
	/// <summary>Seconds, from any start. The checks bring their own.</summary>
	public Func<double> Clock { get; init; } = () => Stopwatch.GetTimestamp() / (double)Stopwatch.Frequency;

	private bool _retried;
	private double _sampled = -9, _arrived = -9, _advanced = -9, _tried = -99, _wait = FirstWait, _noVehicle = -1, _second = -9;
	private int _count, _rate;
	private ulong _sequence;
	private string _said = "", _note = "";
	private const double FirstWait = 10, LongestWait = 60;

	public DashTelemetry(Func<TelemetryStatus> status, Func<string> words, Func<TelemetrySnapshot?> latest, Func<IReadOnlyList<TelemetryField>> fields) =>
		(_status, _words, _latest, _fields) = (status, words, latest, fields);

	/// <summary>The player asked: connect again and read everything afresh.</summary>
	public void Refresh()
	{
		_wait = FirstWait;
		_note = "Refreshed at " + DateTime.Now.ToString("H:mm:ss", CultureInfo.InvariantCulture) + ".";
		Again(Clock());
	}

	private void Again(double t)
	{
		(_tried, _seen, _sequence, _advanced, _noVehicle) = (t, null, 0, t, -1);
		Reconnect?.Invoke();
	}

	/// <summary>Connects again by itself when that might help, less often each time it doesn't.</summary>
	private void Heal(double t)
	{
		if (Reconnect == null || t - _tried < _wait) return;
		_wait = Math.Min(LongestWait, _wait * 2);
		_note = "Connected again by itself at " + DateTime.Now.ToString("H:mm:ss", CultureInfo.InvariantCulture) + ".";
		Again(t);
	}

	public DashFeed Next()
	{
		double t = Clock();
		TelemetryStatus s = _status();
		string? message = s switch
		{
			TelemetryStatus.Connected or TelemetryStatus.Sample => null,
			TelemetryStatus.WrongPassphrase or TelemetryStatus.NoPassphrase => "PASSPHRASE",
			TelemetryStatus.Off => "TELEMETRY OFF",
			_ => "NO SIGNAL"
		};
		TelemetrySnapshot? now = _latest();
		if (message != null || now == null)
			return message is null or "NO SIGNAL" && t - _tried < 3 ? new DashFeed(null, "REFRESHING", _words(), Hold: true) : new DashFeed(null, message ?? "NO SIGNAL", _words());

		bool fresh = !ReferenceEquals(now, _seen);
		if (fresh)
		{
			_arrived = t;
			_count++;
			if (now.Sequence == 0 || now.Sequence != _sequence) (_sequence, _advanced) = (now.Sequence, t);
		}
		if (t - _second >= 1) (_rate, _count, _second) = (_count, 0, t);
		// The game numbers its frames. The same number over and over is one old frame, sent again.
		if (s == TelemetryStatus.Connected && t - _advanced > 3)
		{
			Heal(t);
			return new DashFeed(null, "FROZEN", "Connected, but the game keeps sending the same frame. Trying again.", Hold: true);
		}

		// The game sends a vehicle only while you're at its controls. Say so, rather than sit there dark.
		if (now.Vehicle == null)
		{
			_seen = now;
			if (now.GameState == TelemetryGameState.Menus) return new DashFeed(null, "IN MENUS", "Connected. The game is in its menus.");
			if (now.GameState == TelemetryGameState.Loading) return new DashFeed(null, "LOADING", "Connected. The game is loading.");
			if (now.Locomotion != TelemetryLocomotion.Seated) { _noVehicle = -1; _retried = false; return new DashFeed(null, "NO VEHICLE", "Connected. Sit in the pilot's or driver's seat: the game sends vehicle readings only from there."); }
			string seat = "";
			foreach (TelemetryField f in _fields()) if (f.Path == "actor.state.seat_name") { seat = f.Text; break; }
			if (!now.Pilot && !SeatName.Drives(seat)) return new DashFeed(null, "NOT DRIVING", "Connected, and you're seated, but the game doesn't say you're the pilot or driver and sends no vehicle readings.", Seat: DashSeat.Seated);
			// At the controls with no vehicle in the frame. For ground vehicles game 5.0 always does this (starcitizen-sdk issue 21).
			// One new connection, in case it's a ship whose frame went missing, and then it's taken as a rover.
			if (_noVehicle < 0) _noVehicle = t;
			if (t - _noVehicle > 3 && !_retried) { _retried = true; _wait = FirstWait; Heal(t); }
			string name = SeatName.Plain(seat);
			return new DashFeed(null, "NO DATA", "Connected. You're driving" + (name.Length > 0 ? " (" + name + ")" : "") + ". The game sends no speed or other readings for ground vehicles.", Seat: DashSeat.Driver, SeatName: seat, Speed: Speed?.Invoke());
		}
		(_noVehicle, _wait, _retried) = (-1, FirstWait, false);
		if (s == TelemetryStatus.Sample)
		{
			// The sample is one frame that never changes: give it again now and then so the needles settle on it.
			if (t - _sampled < .1) return new DashFeed(null, null, _words());
			_sampled = t;
		}
		else if (!fresh) return new DashFeed(null, null, _said);
		_seen = now;
		DashReadings r = Read(_fields());
		// Away from a planet there's no up or down, whatever the camera says.
		if (r.NearPlanet && Attitude?.Invoke() is var (pitch, bank)) r = r with { Pitch = pitch, Bank = bank };
		_said = _words() + $". {(now.Vehicle.Name.Length > 0 ? now.Vehicle.Name : "Vehicle")}: {r.Speed:0} m/s.";
		return new DashFeed(r, null, _said);
	}

	/// <summary>What's arriving from the game right now, line by line, for the settings page. Shown on this PC only.</summary>
	public string Report()
	{
		double t = Clock();
		var by = new Dictionary<string, TelemetryField>(StringComparer.Ordinal);
		foreach (TelemetryField f in _fields()) by[f.Path] = f;
		double? N(string p) => by.TryGetValue(p, out TelemetryField f) ? f.Number : null;
		string W(string p) => by.TryGetValue(p, out TelemetryField f) ? f.Text : "";
		string On(string p) => N(p) is double d ? d != 0 ? "on" : "off" : "not sent";
		string Num(string p, string unit) => N(p) is double d && Math.Abs(d) < 3e38 ? d.ToString("0.0", CultureInfo.InvariantCulture) + unit : "not sent";
		var o = new List<string> { "Connection: " + _words() };
		if (_latest() is { } now)
		{
			bool stuck = t - _advanced > 3, quiet = t - _arrived > 2;
			o.Add("Updating: " + (quiet ? "NO, nothing new for " + (int)(t - _arrived) + " s" : stuck ? "NO, the same frame is sent again and again" : "yes, " + _rate + " a second") + " (frame " + now.Sequence + ")");
			o.Add("Game: " + now.GameState switch { TelemetryGameState.Menus => "in menus", TelemetryGameState.Loading => "loading", TelemetryGameState.InGame => "in game", _ => "not said" } + (now.MenuOpen ? ", menu open" : ""));
			string role = N("actor.state.crew_role") switch { 1 => "pilot or driver", 2 => "gunner", 3 => "other crew", _ => "role not said" }, seat = W("actor.state.seat_name");
			o.Add("You: " + (!now.HasActor ? "not sent" : now.Locomotion switch { TelemetryLocomotion.Seated => "seated, " + role + (seat.Length > 0 ? " (" + seat + ")" : ""), TelemetryLocomotion.OnFoot => "on foot", TelemetryLocomotion.Eva => "in EVA", _ => "not said" }));
			if (now.Vehicle is { } v)
			{
				o.Add("Vehicle: " + (v.Name.Length > 0 ? v.Name : v.ClassName.Length > 0 ? v.ClassName : "no name") + ", " + v.Type.ToString().ToLowerInvariant());
				o.Add("Speed: " + Num("vehicle.state.flight.instruments.speed", " m/s"));
				o.Add("Power plant: " + On("vehicle.state.power.powerplants") + ". Engines: " + On("vehicle.state.power.engines") + ". Power light: " + (N("vehicle.state.annunciators.pwr") switch { null => "not sent", 0 => "nothing said", 1 => "normal", 2 => "off", _ => "warning" }));
			}
			else o.Add("Vehicle: NONE in what the game sends" + (now.Pilot ? ". Normal for ground vehicles: this version of the game leaves them out" : ""));
		}
		else o.Add("Updating: NO, nothing has arrived");
		if (_note.Length > 0) o.Add(_note);
		return string.Join(Environment.NewLine, o);
	}

	public static DashReadings Read(IReadOnlyList<TelemetryField> fields)
	{
		var by = new Dictionary<string, double>(fields.Count, StringComparer.Ordinal);
		string? ship = null;
		foreach (TelemetryField f in fields)
		{
			if (f.Number is double n) by[f.Path] = n;
			else if (f.Path == "vehicle.state.class_name") ship = f.Text;
		}
		return DashReadings.From(p => by.TryGetValue(p, out double v) ? v : null, ship);
	}
}
