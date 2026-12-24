using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Runtime.InteropServices;

namespace Uplink.Dashes;

/// <summary>How the player is driving: 0 to 1 each.</summary>
public readonly record struct Pedals(double Forward, double Back, bool Boost = false);

/// <summary>
/// A stand-in speed for ground vehicles. Game 5.0 sends no vehicle data at all for them (starcitizen-sdk issue 21), only
/// that you're in the driver's seat, so the speed is worked out from the pedals: an estimate that can't see hills or walls.
/// </summary>
public sealed class RoverDrive
{
	private double _v;
	/// <summary>Metres per second, never below zero.</summary>
	public double Speed => Math.Abs(_v);
	public bool Reversing => _v < -.3;

	public void Stop() => _v = 0;

	public void Step(Pedals p, double top, double dt)
	{
		dt = Math.Clamp(dt, 0, .5);
		top = Math.Clamp(top, 5, 120);
		double full = p.Boost ? top : top * .8, push = p.Forward - p.Back;
		double a;
		if (push > .02) a = _v < 0 ? 9 : 7 * push * Math.Clamp((full * push - _v) / (top * .35), -.3, 1);
		else if (push < -.02) a = _v > .2 ? -9 * -push : -4 * Math.Clamp((_v + top * .25) / (top * .1), 0, 1);
		else a = Math.Abs(_v) < .05 ? 0 : -Math.Sign(_v) * (1.1 + Math.Abs(_v) * .09);
		double was = _v;
		_v += a * dt;
		// Coasting ends at a stop, and braking doesn't jump straight into reverse.
		if ((was != 0 && Math.Sign(was) != Math.Sign(_v)) || (Math.Abs(push) <= .02 && Math.Abs(_v) < .06)) _v = 0;
	}
}

/// <summary>Speed from positions a second or so apart. One misread position doesn't show.</summary>
public sealed class PositionSpeed
{
	private readonly List<(double X, double Y, double Z, double T)> _at = new();
	private string _place = "";
	private double _last = -99;

	/// <param name="place">What the position is measured from; a change starts over.</param>
	/// <param name="t">Seconds.</param>
	public void Add(double x, double y, double z, string place, double t)
	{
		if (place != _place || (_at.Count > 0 && t - _at[^1].T > 3)) { _at.Clear(); _place = place; }
		if (_at.Count > 0 && t - _at[^1].T < .02) return;
		_at.Add((x, y, z, t));
		_last = t;
		_at.RemoveAll(p => t - p.T > 2);
	}

	/// <summary>Metres per second (positions in kilometres), or null when positions aren't coming.</summary>
	public double? At(double now)
	{
		if (now - _last > 2.5 || _at.Count < 3) return null;
		// The middle of the speeds between points half the window apart: a bad one ends up at an edge.
		int half = _at.Count / 2;
		var v = new List<double>();
		for (int i = 0; i + half < _at.Count; i++)
		{
			var (a, b) = (_at[i], _at[i + half]);
			if (b.T - a.T < .15) continue;
			double dx = b.X - a.X, dy = b.Y - a.Y, dz = b.Z - a.Z;
			v.Add(Math.Sqrt(dx * dx + dy * dy + dz * dz) * 1000 / (b.T - a.T));
		}
		if (v.Count == 0) return null;
		v.Sort();
		double mid = v[v.Count / 2];
		return mid > 200 ? null : mid < .4 ? 0 : mid;
	}
}

/// <summary>
/// Looks at the drive keys and a gamepad's right trigger and left stick, and only those, while the game is in front.
/// Nothing is kept or sent, and nothing is ever pressed for the player.
/// </summary>
public sealed class PedalReader
{
	/// <summary>Keys a player can pick, by name.</summary>
	public static readonly IReadOnlyDictionary<string, int> Keys = Enumerable.Range('A', 26).ToDictionary(c => ((char)c).ToString(), c => c)
		.Concat(new Dictionary<string, int> { ["Up"] = 0x26, ["Down"] = 0x28, ["Left"] = 0x25, ["Right"] = 0x27 }).ToDictionary(p => p.Key, p => p.Value);

	private long _looked;
	private bool _front;

	public Pedals Read(string forward, string back)
	{
		if (!OperatingSystem.IsWindows() || !GameInFront()) return default;
		bool Down(int key) => (GetAsyncKeyState(key) & 0x8000) != 0;
		double f = Keys.TryGetValue(forward, out int kf) && Down(kf) ? 1 : 0, b = Keys.TryGetValue(back, out int kb) && Down(kb) ? 1 : 0;
		try
		{
			if (!_noPad && XInputGetState(0, out Pad p) == 0)
			{
				double stick = p.LeftY / 32767.0;
				f = Math.Max(f, Math.Max(p.RightTrigger / 255.0, stick > .2 ? stick : 0));
				b = Math.Max(b, Math.Max(p.LeftTrigger / 255.0, stick < -.2 ? -stick : 0));
			}
		}
		catch (Exception ex) when (ex is DllNotFoundException or EntryPointNotFoundException) { _noPad = true; }
		return new Pedals(Math.Min(1, f), Math.Min(1, b), Down(0x10));
	}

	private bool _noPad;

	private bool GameInFront()
	{
		if (Stopwatch.GetElapsedTime(_looked).TotalSeconds < .5) return _front;
		_looked = Stopwatch.GetTimestamp();
		_front = false;
		try
		{
			GetWindowThreadProcessId(GetForegroundWindow(), out uint id);
			using Process p = Process.GetProcessById((int)id);
			_front = p.ProcessName.StartsWith("StarCitizen", StringComparison.OrdinalIgnoreCase);
		}
		catch (Exception ex) when (ex is ArgumentException or InvalidOperationException or System.ComponentModel.Win32Exception) { }
		return _front;
	}

	[StructLayout(LayoutKind.Sequential)]
	private struct Pad { public uint Packet; public ushort Buttons; public byte LeftTrigger, RightTrigger; public short LeftX, LeftY, RightX, RightY; }

	[DllImport("user32.dll")] private static extern short GetAsyncKeyState(int key);
	[DllImport("user32.dll")] private static extern IntPtr GetForegroundWindow();
	[DllImport("user32.dll")] private static extern uint GetWindowThreadProcessId(IntPtr window, out uint process);
	[DllImport("xinput1_4.dll")] private static extern uint XInputGetState(uint player, out Pad state);
}

/// <summary>Names a vehicle from its seat, the only thing the game sends about a rover: RSI_URSA_ROVER_SCITEM_SEAT_PILOT_123.</summary>
public static class SeatName
{
	public static string Vehicle(string seat)
	{
		int i = seat.IndexOf("_SCITEM", StringComparison.OrdinalIgnoreCase);
		if (i < 0) i = seat.IndexOf("_SEAT", StringComparison.OrdinalIgnoreCase);
		return i > 0 ? seat[..i] : "";
	}

	/// <summary>For people: "Ursa Rover".</summary>
	public static string Plain(string seat)
	{
		string[] words = Vehicle(seat).Split('_', StringSplitOptions.RemoveEmptyEntries);
		return string.Join(' ', words.Skip(words.Length > 1 ? 1 : 0).Select(w => w.Length > 1 ? char.ToUpperInvariant(w[0]) + w[1..].ToLowerInvariant() : w));
	}
}
