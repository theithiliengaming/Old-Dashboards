using System;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.InteropServices;
using System.Runtime.Versioning;
using System.Threading;

namespace Uplink.Dashes;

/// <summary>Something on the dash a hotkey can do. None of these touch the game or its controls.</summary>
public sealed record DashAction(string Id, string Name, string Usual);

/// <summary>
/// Hotkeys for the dash's own buttons that work while the game is in front. Windows tells this app when one is pressed; nothing
/// is read from the keyboard otherwise, and nothing is ever sent to the game.
/// </summary>
public sealed class DashKeys : IDisposable
{
	// Ctrl+Alt, because Uplink uses Ctrl+F6 and Ctrl+F8 to F11, and the game uses the plain F keys.
	public static readonly IReadOnlyList<DashAction> Actions = new DashAction[]
	{
		new("select", "SELECT: Odometer, Trip, Distance and More", "Ctrl+Alt+F8"),
		new("trip", "RESET: Zero the Trip", "Ctrl+Alt+F7"),
		new("light", "LIGHTS", "Ctrl+Alt+F9"),
		new("dim", "DIMMER", "Ctrl+Alt+F10"),
		new("sound", "Engine Sound", "Ctrl+Alt+F11"),
		new("next", "Next Dash", "Ctrl+Alt+F6"),
		new("hide", "Show or Hide the Dash", "Ctrl+Alt+F5"),
	};

	private static readonly Dictionary<string, uint> Named = Names();

	private static Dictionary<string, uint> Names()
	{
		var n = new Dictionary<string, uint>(StringComparer.OrdinalIgnoreCase)
		{
			["PageUp"] = 0x21, ["PageDown"] = 0x22, ["End"] = 0x23, ["Home"] = 0x24, ["Left"] = 0x25, ["Up"] = 0x26, ["Right"] = 0x27, ["Down"] = 0x28, ["Insert"] = 0x2D, ["Delete"] = 0x2E,
		};
		for (uint i = 1; i <= 24; i++) n["F" + i] = 0x6F + i;
		for (char c = 'A'; c <= 'Z'; c++) n[c.ToString()] = c;
		for (char c = '0'; c <= '9'; c++) { n[c.ToString()] = c; n["Num" + c] = (uint)(0x60 + c - '0'); }
		return n;
	}

	/// <summary>Reads "Ctrl+Alt+F8". Null with the reason when it can't be one; empty means no hotkey.</summary>
	public static (uint Modifiers, uint Key, string Text)? Parse(string? text, out string? problem)
	{
		problem = null;
		if (string.IsNullOrWhiteSpace(text)) return (0, 0, "");
		bool ctrl = false, alt = false, shift = false;
		string? key = null;
		foreach (string part in text.Split('+', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries))
		{
			switch (part.ToLowerInvariant())
			{
				case "ctrl" or "control": ctrl = true; break;
				case "alt": alt = true; break;
				case "shift": shift = true; break;
				default:
					key = key == null ? Named.Keys.FirstOrDefault(k => k.Equals(part, StringComparison.OrdinalIgnoreCase)) : null;
					if (key == null) { problem = "that isn't a key it can use"; return null; }
					break;
			}
		}
		if (key == null) { problem = "add a key, like F8"; return null; }
		uint code = Named[key];
		// A plain key would be taken away from the game. F13 and up aren't on keyboards the game reads.
		if (!ctrl && !alt && code is not (>= 0x7C and <= 0x87)) { problem = "add Ctrl or Alt, so the game keeps its own keys"; return null; }
		return ((ctrl ? 2u : 0) | (alt ? 1u : 0) | (shift ? 4u : 0), code, (ctrl ? "Ctrl+" : "") + (alt ? "Alt+" : "") + (shift ? "Shift+" : "") + key);
	}

	/// <summary>What an action's hotkey is now: the player's, or the usual one.</summary>
	public static string For(DashSettings s, DashAction a) => s.Hotkeys.TryGetValue(a.Id, out string? own) && own != null ? own : a.Usual;

	private readonly Action<string> _pressed;
	private readonly object _gate = new();
	private Thread? _thread;
	private uint _threadId;
	private string _set = "";
	private volatile IReadOnlyDictionary<string, string> _problems = new Dictionary<string, string>();

	/// <param name="pressed">Told the action's id, on another thread.</param>
	public DashKeys(Action<string> pressed) => _pressed = pressed;

	/// <summary>Hotkeys that couldn't be used, by action, with why.</summary>
	public IReadOnlyDictionary<string, string> Problems => _problems;

	/// <summary>Starts listening for the player's hotkeys, or changes them. Does nothing when they're the same.</summary>
	public void Use(DashSettings s)
	{
		if (!OperatingSystem.IsWindows()) return;
		var want = new List<(int Id, uint Mod, uint Key)>();
		var bad = new Dictionary<string, string>();
		if (s.HotkeysOn)
			for (int i = 0; i < Actions.Count; i++)
			{
				if (Parse(For(s, Actions[i]), out string? problem) is not { } k) bad[Actions[i].Id] = problem!;
				else if (k.Key != 0)
				{
					if (want.Any(w => w.Mod == k.Modifiers && w.Key == k.Key)) bad[Actions[i].Id] = "another button here already uses it";
					else want.Add((i, k.Modifiers, k.Key));
				}
			}
		string now = string.Join(";", want) + "|" + string.Join(";", bad.Keys);
		lock (_gate)
		{
			if (now == _set && (want.Count == 0 || _thread is { IsAlive: true })) return;
			StopThread();
			_set = now;
			_problems = bad;
			if (want.Count == 0) return;
			using var ready = new ManualResetEventSlim();
			_thread = new Thread(() => Listen(want, bad, ready)) { IsBackground = true, Name = "Dash hotkeys" };
			_thread.Start();
			ready.Wait(1000);
		}
	}

	public void Stop() { lock (_gate) { StopThread(); _set = ""; } }

	private void StopThread()
	{
		if (_thread is not { } t) return;
		if (OperatingSystem.IsWindows() && t.IsAlive) { PostThreadMessageW(_threadId, 0x0012, IntPtr.Zero, IntPtr.Zero); t.Join(1000); }   // WM_QUIT
		_thread = null;
	}

	[SupportedOSPlatform("windows")]
	private void Listen(List<(int Id, uint Mod, uint Key)> want, Dictionary<string, string> bad, ManualResetEventSlim ready)
	{
		_threadId = GetCurrentThreadId();
		PeekMessageW(out _, IntPtr.Zero, 0, 0, 0);                                        // makes this thread's message queue
		var mine = new List<int>();
		var problems = new Dictionary<string, string>(bad);
		foreach (var (id, mod, key) in want)
		{
			if (RegisterHotKey(IntPtr.Zero, id, mod | 0x4000, key)) mine.Add(id);              // no repeats while it's held
			else problems[Actions[id].Id] = "another program already uses it";
		}
		_problems = problems;
		ready.Set();
		try
		{
			while (GetMessageW(out Message m, IntPtr.Zero, 0, 0) > 0)
				if (m.What == 0x0312 && (int)m.W is >= 0 and var i && i < Actions.Count) _pressed(Actions[i].Id);   // WM_HOTKEY
		}
		finally { foreach (int id in mine) UnregisterHotKey(IntPtr.Zero, id); }
	}

	public void Dispose() => Stop();

	[StructLayout(LayoutKind.Sequential)]
	private struct Message { public IntPtr Window; public uint What; public IntPtr W, L; public uint Time; public int X, Y; public uint Private; }

	[DllImport("user32.dll", SetLastError = true)] private static extern bool RegisterHotKey(IntPtr window, int id, uint modifiers, uint key);
	[DllImport("user32.dll")] private static extern bool UnregisterHotKey(IntPtr window, int id);
	[DllImport("user32.dll")] private static extern int GetMessageW(out Message m, IntPtr window, uint low, uint high);
	[DllImport("user32.dll")] private static extern bool PeekMessageW(out Message m, IntPtr window, uint low, uint high, uint remove);
	[DllImport("user32.dll")] private static extern bool PostThreadMessageW(uint thread, uint what, IntPtr w, IntPtr l);
	[DllImport("kernel32.dll")] private static extern uint GetCurrentThreadId();
}
