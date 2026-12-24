using System;
using System.Collections.Generic;
using System.Diagnostics;
using Uplink.Dashes;
using Uplink.Dashes.Views;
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
	private long _sampled;
	private string _said = "";

	public DashTelemetry(Func<TelemetryStatus> status, Func<string> words, Func<TelemetrySnapshot?> latest, Func<IReadOnlyList<TelemetryField>> fields) =>
		(_status, _words, _latest, _fields) = (status, words, latest, fields);

	public DashFeed Next()
	{
		TelemetryStatus s = _status();
		string? message = s switch
		{
			TelemetryStatus.Connected or TelemetryStatus.Sample => null,
			TelemetryStatus.WrongPassphrase or TelemetryStatus.NoPassphrase => "PASSPHRASE",
			TelemetryStatus.Off => "TELEMETRY OFF",
			_ => "NO SIGNAL"
		};
		if (message != null || _latest() is not { } now) return new DashFeed(null, message ?? "NO SIGNAL", _words());
		// The game sends a vehicle only while you're at its controls. Say so, rather than sit there dark.
		if (now.Vehicle == null)
		{
			(string shown, string words) = now.GameState switch
			{
				TelemetryGameState.Menus => ("IN MENUS", "Connected. The game is in its menus."),
				TelemetryGameState.Loading => ("LOADING", "Connected. The game is loading."),
				_ when now.Locomotion == TelemetryLocomotion.Seated => ("NOT DRIVING", "Connected, but the game sends vehicle readings only to the pilot or driver, and this seat isn't one."),
				_ => ("NO VEHICLE", "Connected. Sit in the pilot's or driver's seat: the game sends vehicle readings only from there.")
			};
			return new DashFeed(null, shown, words);
		}
		if (s == TelemetryStatus.Sample)
		{
			// The sample is one frame that never changes: give it again now and then so the needles settle on it.
			long t = Stopwatch.GetTimestamp();
			if ((t - _sampled) / (double)Stopwatch.Frequency < .1) return new DashFeed(null, null, _words());
			_sampled = t;
		}
		else if (ReferenceEquals(now, _seen)) return new DashFeed(null, null, _said);
		_seen = now;
		DashReadings r = Read(_fields());
		// Away from a planet there's no up or down, whatever the camera says.
		if (r.NearPlanet && Attitude?.Invoke() is var (pitch, bank)) r = r with { Pitch = pitch, Bank = bank };
		_said = _words() + $". {(now.Vehicle.Name.Length > 0 ? now.Vehicle.Name : "Vehicle")}: {r.Speed:0} m/s, power {(r.Power ? "on" : "off")}, engines {(r.Engines ? "on" : "off")}.";
		return new DashFeed(r, null, _said);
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
