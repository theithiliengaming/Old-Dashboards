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
	private ulong _seen;
	private long _sampled;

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
		if (s == TelemetryStatus.Sample)
		{
			// The sample is one frame that never changes: give it again now and then so the needles settle on it.
			long t = Stopwatch.GetTimestamp();
			if ((t - _sampled) / (double)Stopwatch.Frequency < .1) return new DashFeed(null, null, _words());
			_sampled = t;
		}
		else if (now.Sequence == _seen) return new DashFeed(null, null, _words());
		_seen = now.Sequence;
		return new DashFeed(Read(_fields()), null, _words());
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
