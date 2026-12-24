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
/// One control the player picked for forward or back: a key ("W"), a joystick or pedal button ("joy:231D:0200:0:B5"), or an
/// axis with where it rests and where it goes when pushed ("joy:231D:0200:0:Y:32767:0"). The device is remembered by its
/// maker and model, and which one of those it is (two of the same stick: 0 and 1), since Windows renumbers them.
/// </summary>
public sealed record PedalBinding(string Key, int Maker, int Model, int Which, int Axis, int Button, int Rest, int Far)
{
	public const string Axes = "XYZRUV";

	public static PedalBinding? Parse(string? text)
	{
		if (string.IsNullOrWhiteSpace(text)) return null;
		if (PedalReader.Keys.ContainsKey(text)) return new PedalBinding(text, 0, 0, 0, -1, -1, 0, 0);
		string[] p = text.Split(':');
		var ci = System.Globalization.CultureInfo.InvariantCulture;
		var hex = System.Globalization.NumberStyles.HexNumber;
		if (p.Length < 5 || p[0] != "joy" || !int.TryParse(p[1], hex, ci, out int maker) || !int.TryParse(p[2], hex, ci, out int model) || !int.TryParse(p[3], out int which)) return null;
		if (p.Length == 5 && p[4].StartsWith('B') && int.TryParse(p[4][1..], out int b) && b is >= 1 and <= 32) return new PedalBinding("", maker, model, which, -1, b, 0, 0);
		if (p.Length == 7 && p[4].Length == 1 && Axes.IndexOf(p[4][0]) is int a and >= 0 && int.TryParse(p[5], out int rest) && int.TryParse(p[6], out int far) && Math.Abs(far - rest) > 1000) return new PedalBinding("", maker, model, which, a, -1, rest, far);
		return null;
	}

	public override string ToString() => Key.Length > 0 ? Key : $"joy:{Maker:X4}:{Model:X4}:{Which}:" + (Button > 0 ? "B" + Button : $"{Axes[Axis]}:{Rest}:{Far}");

	/// <summary>How far it's pushed, 0 to 1, with a little slack at rest.</summary>
	public double Push(int at) => Math.Clamp(((at - Rest) / (double)(Far - Rest) - .06) / .9, 0, 1);

	/// <summary>The axis that moved, or null: pushed over a third of its travel from where it was.</summary>
	public static (int Axis, int From, int Far)? Moved(IReadOnlyList<int> before, IReadOnlyList<int> now)
	{
		int best = -1, most = 65535 * 35 / 100;
		for (int i = 0; i < Math.Min(before.Count, now.Count); i++) if (Math.Abs(now[i] - before[i]) > most) (best, most) = (i, Math.Abs(now[i] - before[i]));
		if (best < 0) return null;
		// A stick rests in the middle and a pedal at one end; take the true spot rather than a jittery reading.
		int was = before[best], rest = Math.Abs(was - 32767) < 8000 ? 32767 : was < 8000 ? 0 : was > 57535 ? 65535 : was;
		return (best, rest, now[best] > was ? 65535 : 0);
	}
}

/// <summary>
/// Looks at the controls the player picked for forward and back, Shift, and a gamepad's triggers and left stick, and only
/// those, while the game is in front. Nothing is kept or sent, and nothing is ever pressed for the player.
/// </summary>
public sealed class PedalReader
{
	/// <summary>Keys a player can pick, by name.</summary>
	public static readonly IReadOnlyDictionary<string, int> Keys = Enumerable.Range('A', 26).Concat(Enumerable.Range('0', 10)).Select(c => (((char)c).ToString(), c))
		.Concat(Enumerable.Range(0, 10).Select(n => ("Num " + n, 0x60 + n)))
		.Concat(new[] { ("Up", 0x26), ("Down", 0x28), ("Left", 0x25), ("Right", 0x27), ("Space", 0x20), ("Left Shift", 0xA0), ("Right Shift", 0xA1), ("Left Ctrl", 0xA2), ("Right Ctrl", 0xA3), ("Left Alt", 0xA4), ("Right Alt", 0xA5) })
		.ToDictionary(p => p.Item1, p => p.Item2);

	private readonly record struct Stick(uint Id, int Maker, int Model, int Which);
	private long _looked, _listed;
	private bool _front, _noPad;
	private List<Stick> _sticks = new();
	private readonly Dictionary<string, PedalBinding?> _known = new();
	private Dictionary<Stick, (int[] Axes, uint Buttons)>? _before;

	/// <summary>The controls now; all zero when the game isn't in front.</summary>
	public Pedals Read(params (string Forward, string Back)[] picked)
	{
		if (!OperatingSystem.IsWindows() || !GameInFront()) return default;
		double f = 0, b = 0;
		foreach (var (forward, back) in picked) { f = Math.Max(f, Value(forward)); b = Math.Max(b, Value(back)); }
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

	private static bool Down(int key) => (GetAsyncKeyState(key) & 0x8000) != 0;

	private double Value(string text)
	{
		if (!_known.TryGetValue(text, out PedalBinding? b)) _known[text] = b = PedalBinding.Parse(text);
		if (b == null) return 0;
		if (b.Key.Length > 0) return Down(Keys[b.Key]) ? 1 : 0;
		foreach (Stick s in Sticks())
			if (s.Maker == b.Maker && s.Model == b.Model && s.Which == b.Which && Look(s.Id) is { } at)
				return b.Button > 0 ? (at.Buttons >> (b.Button - 1) & 1) : b.Push(at.Axes[b.Axis]);
		return 0;
	}

	// ---- picking one in the settings ----

	/// <summary>Notes where everything rests, before <see cref="Picked"/> looks for what moves.</summary>
	public void StartPicking()
	{
		_listed = 0;
		_before = new();
		if (!OperatingSystem.IsWindows()) return;
		foreach (Stick s in Sticks()) if (Look(s.Id) is { } at) _before[s] = at;
	}

	/// <summary>The key, button or axis the player just used, or null when nothing yet.</summary>
	public string? Picked(bool keys, bool sticks)
	{
		if (!OperatingSystem.IsWindows() || _before == null) return null;
		if (keys) foreach (var (name, code) in Keys) if (Down(code)) return name;
		if (sticks) foreach (var (s, was) in _before)
		{
			if (Look(s.Id) is not { } at) continue;
			uint pressed = at.Buttons & ~was.Buttons;
			if (pressed != 0) return new PedalBinding("", s.Maker, s.Model, s.Which, -1, System.Numerics.BitOperations.TrailingZeroCount(pressed) + 1, 0, 0).ToString();
			if (PedalBinding.Moved(was.Axes, at.Axes) is var (axis, rest, far)) return new PedalBinding("", s.Maker, s.Model, s.Which, axis, -1, rest, far).ToString();
		}
		return null;
	}

	/// <summary>How many joysticks and pedals Windows shows now.</summary>
	public int Devices { get { if (!OperatingSystem.IsWindows()) return 0; _listed = 0; return Sticks().Count; } }

	/// <summary>In words: "W", or "Gladiator NXT, Y axis forward".</summary>
	public static string Words(string text)
	{
		if (PedalBinding.Parse(text) is not { } b) return "";
		if (b.Key.Length > 0) return b.Key;
		string name = OperatingSystem.IsWindows() ? DeviceName(b.Maker, b.Model) : "";
		if (name.Length == 0) name = "Controller";
		return name + (b.Which > 0 ? " #" + (b.Which + 1) : "") + ", " + (b.Button > 0 ? "button " + b.Button : PedalBinding.Axes[b.Axis] + " axis " + (b.Far > b.Rest ? "+" : "-"));
	}

	[System.Runtime.Versioning.SupportedOSPlatform("windows")]
	private static string DeviceName(int maker, int model)
	{
		try
		{
			string path = @"System\CurrentControlSet\Control\MediaProperties\PrivateProperties\Joystick\OEM\VID_" + maker.ToString("X4") + "&PID_" + model.ToString("X4");
			foreach (Microsoft.Win32.RegistryKey root in new[] { Microsoft.Win32.Registry.CurrentUser, Microsoft.Win32.Registry.LocalMachine })
			{
				using Microsoft.Win32.RegistryKey? k = root.OpenSubKey(path);
				if (k?.GetValue("OEMName") is string { Length: > 0 } n) return n.Trim();
			}
		}
		catch (Exception ex) when (ex is System.Security.SecurityException or UnauthorizedAccessException or System.IO.IOException) { }
		return "";
	}

	private List<Stick> Sticks()
	{
		if (_listed != 0 && Stopwatch.GetElapsedTime(_listed).TotalSeconds < 5) return _sticks;
		_listed = Stopwatch.GetTimestamp();
		var found = new List<Stick>();
		for (uint id = 0; id < 16; id++)
		{
			if (joyGetDevCapsW(id, out Caps c, Marshal.SizeOf<Caps>()) != 0 || Look(id) == null) continue;
			found.Add(new Stick(id, c.Maker, c.Model, found.Count(s => s.Maker == c.Maker && s.Model == c.Model)));
		}
		return _sticks = found;
	}

	private static (int[] Axes, uint Buttons)? Look(uint id)
	{
		var j = new JoyState { Size = Marshal.SizeOf<JoyState>(), Flags = 0xFF };
		return joyGetPosEx(id, ref j) != 0 ? null : (new[] { j.X, j.Y, j.Z, j.R, j.U, j.V }, j.Buttons);
	}

	private bool GameInFront()
	{
		if (_looked != 0 && Stopwatch.GetElapsedTime(_looked).TotalSeconds < .5) return _front;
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

	[StructLayout(LayoutKind.Sequential)]
	private struct JoyState { public int Size, Flags, X, Y, Z, R, U, V; public uint Buttons; public int ButtonNumber, Hat, Reserved1, Reserved2; }

	[StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
	private struct Caps
	{
		public ushort Maker, Model;
		[MarshalAs(UnmanagedType.ByValTStr, SizeConst = 32)] public string Name;
		public uint XMin, XMax, YMin, YMax, ZMin, ZMax, NumButtons, PeriodMin, PeriodMax, RMin, RMax, UMin, UMax, VMin, VMax, Has, MaxAxes, NumAxes, MaxButtons;
		[MarshalAs(UnmanagedType.ByValTStr, SizeConst = 32)] public string RegKey;
		[MarshalAs(UnmanagedType.ByValTStr, SizeConst = 260)] public string Driver;
	}

	[DllImport("user32.dll")] private static extern short GetAsyncKeyState(int key);
	[DllImport("user32.dll")] private static extern IntPtr GetForegroundWindow();
	[DllImport("user32.dll")] private static extern uint GetWindowThreadProcessId(IntPtr window, out uint process);
	[DllImport("xinput1_4.dll")] private static extern uint XInputGetState(uint player, out Pad state);
	[DllImport("winmm.dll")] private static extern uint joyGetPosEx(uint id, ref JoyState state);
	[DllImport("winmm.dll", CharSet = CharSet.Unicode)] private static extern uint joyGetDevCapsW(nuint id, out Caps caps, int size);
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

	/// <summary>The driver's or pilot's own seat, not the one beside it.</summary>
	public static bool Drives(string seat) => (seat.Contains("Driver", StringComparison.OrdinalIgnoreCase) || seat.Contains("Pilot", StringComparison.OrdinalIgnoreCase))
		&& !seat.Contains("CoDriver", StringComparison.OrdinalIgnoreCase) && !seat.Contains("CoPilot", StringComparison.OrdinalIgnoreCase) && !seat.Contains("Co_", StringComparison.OrdinalIgnoreCase);

	/// <summary>For people: "Ursa Rover".</summary>
	public static string Plain(string seat)
	{
		string[] words = Vehicle(seat).Split('_', StringSplitOptions.RemoveEmptyEntries);
		return string.Join(' ', words.Skip(words.Length > 1 ? 1 : 0).Select(w => w.Length > 1 ? char.ToUpperInvariant(w[0]) + w[1..].ToLowerInvariant() : w));
	}
}
