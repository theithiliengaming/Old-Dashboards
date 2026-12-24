using System;
using System.Collections.Generic;

namespace Uplink.Telemetry;

// Plain types for the game's telemetry, with no gRPC or protobuf in them, so the app and the checks can use them
// without the packages. Everything here describes the player's own game and stays on the player's PC: it is never sent
// to Uplink Core (CIG Developer Terms, section 5: telemetry stays on the player's device).

/// <summary>Where the connection to the game's telemetry service stands.</summary>
public enum TelemetryStatus
{
	/// <summary>Switched off in Settings.</summary>
	Off,
	/// <summary>Switched on, but no passphrase has been given.</summary>
	NoPassphrase,
	Connecting,
	/// <summary>Frames are arriving.</summary>
	Connected,
	/// <summary>Connected, but no frame for a few seconds.</summary>
	Stale,
	/// <summary>Nothing answers: the game isn't running, or Game Telemetry is off in its options.</summary>
	GameNotRunning,
	/// <summary>The game is running but has no passphrase yet (UNAVAILABLE).</summary>
	NoGamePassphrase,
	/// <summary>The game refused the passphrase (UNAUTHENTICATED). Retrying with the same one can't help.</summary>
	WrongPassphrase,
	/// <summary>The game refuses every call for up to a second after a burst of wrong passphrases (RESOURCE_EXHAUSTED).</summary>
	Locked,
	Error,
	/// <summary>Showing a made-up frame, not the game.</summary>
	Sample
}

public enum TelemetryGameState { Unknown, Menus, Loading, InGame }

public enum TelemetryLocomotion { Unknown, OnFoot, Eva, Seated }

public enum TelemetryVehicleType { Unknown, Spaceship, Ground, Gravlev, Boat }

/// <summary>A discrete event from the game (once, not a state).</summary>
public enum TelemetryEventKind { Spawn, Dead, EnterSeat, LeaveSeat, Respawn, Downed }

public readonly record struct TelemetryEvent(TelemetryEventKind Kind, DateTime ReceivedUtc);

/// <summary>The vehicle you control and its flight instruments. Instrument values are null when the game doesn't send them.</summary>
public sealed record TelemetryVehicle(
	string Name,
	string ClassName,
	string Manufacturer,
	TelemetryVehicleType Type,
	/// <summary>Compass heading, degrees 0-360.</summary>
	double? HeadingDeg,
	/// <summary>Metres per second.</summary>
	double? SpeedMs,
	/// <summary>Above sea level, metres (only near a planet).</summary>
	double? AltitudeM,
	/// <summary>Above the ground below, metres.</summary>
	double? RadarAltitudeM,
	/// <summary>Climb (+) or descent (-), metres per second.</summary>
	double? VerticalSpeedMs,
	bool? Landed,
	/// <summary>0-1, 1 = undamaged.</summary>
	double? Health);

/// <summary>One telemetry frame, reduced to what Co-Driver uses.</summary>
public sealed record TelemetrySnapshot(
	DateTime ReceivedUtc,
	ulong Sequence,
	/// <summary>The game's server-synced clock when the frame was built (UTC ms since 1970).</summary>
	long GameTimeUnixMs,
	TelemetryGameState GameState,
	bool MenuOpen,
	string GameMode,
	bool HasActor,
	TelemetryLocomotion Locomotion,
	/// <summary>Seated as pilot or driver.</summary>
	bool Pilot,
	string PlayerName,
	/// <summary>Place names, outermost first (system, planet, moon, local place). Empty while unknown.</summary>
	IReadOnlyList<string> Location,
	TelemetryVehicle? Vehicle)
{
	public double AgeMs(DateTime utc) => (utc - ReceivedUtc).TotalMilliseconds;

	/// <summary>Recent enough to steer by (default half a second).</summary>
	public bool Fresh(DateTime utc, double maxAgeMs = 500) => AgeMs(utc) <= maxAgeMs;

	/// <summary>The vehicle's compass heading when you're at the controls and it's fresh; else null.</summary>
	public double? DrivingHeading(DateTime utc) => Fresh(utc) && Vehicle?.HeadingDeg is double h ? h : null;
}

/// <summary>Words for the app.</summary>
public static class TelemetryText
{
	public const string DefaultAddress = "127.0.0.1:2942";
	public const int MaxPassphrase = 128;

	public static string Status(TelemetryStatus s, string? detail = null) => s switch
	{
		TelemetryStatus.Off => "Off",
		TelemetryStatus.NoPassphrase => "No passphrase - paste the one from the game's options",
		TelemetryStatus.Connecting => "Connecting to the game…",
		TelemetryStatus.Connected => "Connected",
		TelemetryStatus.Stale => "Connected, but no frames for a few seconds",
		TelemetryStatus.GameNotRunning => "Waiting for the game (not running, or Game Telemetry is off in its options)",
		TelemetryStatus.NoGamePassphrase => "The game has no passphrase yet - open Options ▸ Comms, FOIP, VR & Head Tracking in the game",
		TelemetryStatus.WrongPassphrase => "The game refused the passphrase - copy it again from the game's options and paste it here",
		TelemetryStatus.Locked => "Too many wrong passphrases - the game is waiting a second",
		TelemetryStatus.Sample => "Showing a made-up sample, not the game - Reconnect to read the game",
		_ => "Error" + (string.IsNullOrWhiteSpace(detail) ? "" : ": " + detail)
	};

	/// <summary>Short word for the top bar, or null when it shouldn't show.</summary>
	public static string? GameWord(TelemetrySnapshot? s, DateTime utc)
	{
		if (s == null || s.AgeMs(utc) > 3000) return null;
		if (s.GameState == TelemetryGameState.InGame && s.MenuOpen) return "paused";
		return s.GameState switch
		{
			TelemetryGameState.Menus => "in menus",
			TelemetryGameState.Loading => "loading",
			TelemetryGameState.InGame => "in game",
			_ => null
		};
	}

	public static string Event(TelemetryEventKind k) => k switch
	{
		TelemetryEventKind.Spawn => "Spawned",
		TelemetryEventKind.Dead => "Died",
		TelemetryEventKind.EnterSeat => "Took a seat",
		TelemetryEventKind.LeaveSeat => "Left the seat",
		TelemetryEventKind.Respawn => "Respawned",
		TelemetryEventKind.Downed => "Downed",
		_ => k.ToString()
	};

	/// <summary>Why a practice run no longer counts after this event, or null when it doesn't matter.</summary>
	public static string? BreaksRun(TelemetryEventKind k) => k switch
	{
		TelemetryEventKind.Dead => "you died",
		TelemetryEventKind.Downed => "you were downed",
		TelemetryEventKind.LeaveSeat => "you left the seat",
		TelemetryEventKind.Respawn => "you respawned",
		_ => null
	};

	/// <summary>
	/// Checks a pasted passphrase the way the game does: trimmed, 1-128 printable ASCII characters.
	/// Returns the passphrase to use, or null with the problem.
	/// </summary>
	public static string? Passphrase(string? pasted, out string? problem)
	{
		problem = null;
		string p = (pasted ?? "").Trim();
		if (p.Length == 0) { problem = "empty"; return null; }
		if (p.Length > MaxPassphrase) { problem = $"longer than {MaxPassphrase} characters"; return null; }
		foreach (char c in p)
			if (c < 0x20 || c > 0x7E) { problem = "it has a character that isn't printable ASCII - copy it again from the game"; return null; }
		return p;
	}

	/// <summary>"127.0.0.1:2942" style host and port, or null with the problem.</summary>
	public static string? Address(string? text, out string? problem)
	{
		problem = null;
		string a = (text ?? "").Trim();
		if (a.Length == 0) return DefaultAddress;
		if (a.StartsWith("http://", StringComparison.OrdinalIgnoreCase)) a = a[7..];
		a = a.TrimEnd('/');
		int colon = a.LastIndexOf(':');
		if (colon <= 0 || !int.TryParse(a[(colon + 1)..], out int port) || port < 1024 || port > 65535)
		{
			problem = "use host:port, for example " + DefaultAddress + " (port 1024-65535)";
			return null;
		}
		return a;
	}

	/// <summary>Turns an enum value name from the game (VEHICLE_TYPE_GROUND, or GroundVehicle) into plain words.</summary>
	public static string Words(string name, string? prefix = null)
	{
		string s = name;
		if (prefix != null && s.StartsWith(prefix, StringComparison.Ordinal)) s = s[prefix.Length..];
		var b = new System.Text.StringBuilder(s.Length + 4);
		for (int i = 0; i < s.Length; i++)
		{
			char c = s[i];
			if (c == '_') { b.Append(' '); continue; }
			if (i > 0 && char.IsUpper(c) && char.IsLower(s[i - 1])) b.Append(' ');
			b.Append(c);
		}
		return b.ToString().ToUpperInvariant();
	}

	/// <summary>A number for display, or null for NaN, infinity and the game's "no value" giants.</summary>
	public static double? Number(double v) => double.IsFinite(v) && Math.Abs(v) < 1e12 ? v : null;
}

/// <summary>
/// Which status a failed call means, from its gRPC status code (as a number, so this needs no gRPC package):
/// 16 UNAUTHENTICATED, 8 RESOURCE_EXHAUSTED, 14 UNAVAILABLE, 1 CANCELLED.
/// <paramref name="unreachable"/>: the call never reached the game (connection refused, timeout).
/// </summary>
public static class TelemetryFailure
{
	public static TelemetryStatus Classify(int grpcStatusCode, bool unreachable) => grpcStatusCode switch
	{
		16 => TelemetryStatus.WrongPassphrase,
		8 => TelemetryStatus.Locked,
		14 => unreachable ? TelemetryStatus.GameNotRunning : TelemetryStatus.NoGamePassphrase,
		_ => unreachable ? TelemetryStatus.GameNotRunning : TelemetryStatus.Error
	};

	/// <summary>How long to wait before trying again, or null to stop (a wrong passphrase only gets worse).</summary>
	public static TimeSpan? RetryAfter(TelemetryStatus s, int failuresInARow) => s switch
	{
		TelemetryStatus.WrongPassphrase => null,
		TelemetryStatus.Locked => TimeSpan.FromSeconds(1.5),
		TelemetryStatus.GameNotRunning or TelemetryStatus.NoGamePassphrase => TimeSpan.FromSeconds(3),
		_ => TimeSpan.FromSeconds(Math.Min(10, 1 + failuresInARow * 2))
	};
}
