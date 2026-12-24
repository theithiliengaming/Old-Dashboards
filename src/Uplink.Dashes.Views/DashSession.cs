using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Threading.Tasks;
using Avalonia.Threading;

namespace Uplink.Dashes.Views;

/// <summary>
/// One running dash, however many places it shows: the engine, its settings, the library and the sound. The odometer and the
/// learned top speeds count once because there is only one of these. UI thread only.
/// </summary>
public sealed class DashSession : IDisposable
{
	private readonly string _file;
	private readonly string? _folder, _recordings;
	private readonly Func<DashFeed> _feed;
	private readonly DispatcherTimer _tick = new(DispatcherPriority.Render);
	private readonly HashSet<DashView> _views = new();
	private readonly SoundOut _out = new();
	private readonly DashDemo _demo = new();
	private EngineSound? _sound;
	private string? _soundProblem;
	private long _soundTried;
	private Task<EngineSound>? _making;
	private string _soundOf = "";
	private long _last, _lastFrame, _lastSave;

	public DashLibrary Library { get; private set; }
	public DashSettings Settings { get; }
	public DashEngine Engine { get; }
	public DashRenderer Renderer { get; } = new();
	/// <summary>Showing the made-up drive instead of the game.</summary>
	public bool Demo { get => _isDemo; set { _isDemo = value; _demo.Begin(); } }
	private bool _isDemo, _gameLive;
	public string Status { get; private set; } = "";
	/// <summary>Something the settings page shows has changed (from the dash's own knobs, or a new dash).</summary>
	public event Action? Changed;

	/// <param name="settingsFile">Where the player's choices are kept.</param>
	/// <param name="dashFolder">The player's own dash files, or null.</param>
	/// <param name="recordings">The player's own engine recordings, in a folder per dash id, or null.</param>
	/// <param name="feed">Asked every frame.</param>
	public DashSession(string settingsFile, string? dashFolder, string? recordings, Func<DashFeed> feed)
	{
		(_file, _folder, _recordings, _feed) = (settingsFile, dashFolder, recordings, feed);
		Library = DashLibrary.Load(dashFolder);
		Settings = DashSettings.Load(settingsFile);
		Engine = new DashEngine(Library.Find(Settings.Dash), Settings);
		_tick.Tick += (_, _) => Tick();
		_keys = new DashKeys(id => Dispatcher.UIThread.Post(() => Do(id)));
	}

	private readonly DashKeys _keys;
	private bool _pickingKey;

	/// <summary>Put away with the hotkey: nothing drawn, nothing heard, still counting distance.</summary>
	public bool Hidden { get; private set; }

	/// <summary>Hotkeys that couldn't be used, by action.</summary>
	public IReadOnlyDictionary<string, string> KeyProblems => _keys.Problems;

	/// <summary>Lets go of the hotkeys while the player presses a new one in the settings.</summary>
	public void PickingKey(bool on) { _pickingKey = on; if (on) _keys.Stop(); else Keys(); }

	private void Keys() { if (_tick.IsEnabled && !_pickingKey) _keys.Use(Settings); else if (!_tick.IsEnabled) _keys.Stop(); }

	/// <summary>Does what a hotkey asks (<see cref="DashKeys.Actions"/>).</summary>
	public void Do(string action)
	{
		switch (action)
		{
			case "sound": ToggleSound(); break;
			case "hide": Hidden = !Hidden; Apply(); break;
			case "next":
				int at = 0;
				for (int i = 0; i < Library.All.Count; i++) if (Library.All[i].Id == Engine.Dash.Id) at = i;
				Use(Library.All[(at + 1) % Library.All.Count].Id);
				break;
			default: Press(action); break;
		}
	}

	public string? Folder => _folder;

	internal void Attach(DashView v) { _views.Add(v); Run(); }
	internal void Detach(DashView v) { _views.Remove(v); Run(); }

	/// <summary>Runs only while a dash shows somewhere: nothing on screen costs nothing.</summary>
	private void Run()
	{
		bool want = _views.Count > 0;
		_tick.Interval = TimeSpan.FromMilliseconds(Settings.Fps == 30 ? 33 : 16);
		if (want && !_tick.IsEnabled) { _last = _lastFrame = Stopwatch.GetTimestamp(); _tick.Start(); }
		else if (!want && _tick.IsEnabled) { _tick.Stop(); _out.Stop(); Save(); }
		Keys();
	}

	private void Tick()
	{
		long now = Stopwatch.GetTimestamp();
		double dt = (now - _last) / (double)Stopwatch.Frequency, since = (now - _lastFrame) / (double)Stopwatch.Frequency;
		_last = now;
		Engine.Sample = Demo;
		if (Demo)
		{
			// The game is still listened to: once it sends a vehicle, the sample is only a short preview.
			DashFeed real = _feed();
			_gameLive = real.Message == null;
			if (_demo.GiveWay(_gameLive, dt)) { Demo = false; Apply(); return; }
			Status = _gameLive ? "Sample drive. It goes back to the game by itself." : "Sample drive, not the game";
			Engine.Message = null;
			if (since >= .05) { _lastFrame = now; Engine.Read(_demo.Next(Math.Min(since, .2)), since); }
		}
		else
		{
			DashFeed f = _feed();
			Status = f.Status;
			Engine.Message = f.Message;
			// No signal: the engine winds down and the needles fall, rather than holding the last frame.
			// At the controls with no vehicle in the frame: the engine idles all the same, the rest waits.
			bool sitting = f.Seat == DashSeat.Driver || (f.Seat == DashSeat.Seated && Settings.Ignition == "seat");
			// Out of the seat: what was left running goes on running. Menus, loading or a lost signal end it.
			bool out_ = f.Message is "NO VEHICLE" or "NOT DRIVING" && !sitting;
			if (f.Message != null && !f.Hold && !sitting && !out_) _left = null;
			bool parked = out_ && Settings.StayOn && _left != null;
			if (f.Message != null && f.Hold) { }
			else if (f.Message != null)
			{
				if (since >= .05)
				{
					_lastFrame = now;
					Engine.Read(sitting ? Rover(f, since) : parked ? _left! : DashReadings.None, since);
					if (sitting) _left = Engine.Now.Parked(); else _rover.Stop();
				}
			}
			else if (f.Readings != null) { _lastFrame = now; Engine.Read(f.Readings with { Backing = ReadPedals().Back > .15 }, since); _left = Engine.Now.Parked(); }
			if (sitting && !f.Hold)
			{
				Engine.Message = null;
				Status += f.Speed != null ? " Speed comes from Uplink's position reading." : Settings.Pedals ? " Speed is estimated from the drive controls." : " The drive controls are switched off, so there's no speed.";
			}
			if (parked)
			{
				Engine.Message = null;
				Status = "You got out and left it running. The game sends nothing more until you're back at the controls.";
			}
			// The game sends nothing about a vehicle you've left, so say how it was.
			else if (f.Message == "NO VEHICLE" && Engine.Ignition.LeftRunning is bool ran)
			{
				Engine.Message = ran ? "LEFT ON" : "LEFT OFF";
				Status += ran ? " You left the last one running." : " You left the last one switched off.";
			}
			else if (f.Message == null && Engine.Ignition.Why.Length > 0) Status += " " + Engine.Ignition.Why;
		}
		if (Engine.Step(dt)) foreach (DashView v in _views) v.InvalidateVisual();
		Sound();
		if ((now - _lastSave) / Stopwatch.Frequency >= 15) { _lastSave = now; Save(); }
	}

	private DashReadings? _left;
	private readonly RoverDrive _rover = new();
	/// <summary>The drive controls; the settings page uses it to pick them.</summary>
	public PedalReader Pedals { get; } = new();
	private Pedals ReadPedals() => Settings.Pedals ? Pedals.Read((Settings.ForwardKey, Settings.BackKey), (Settings.ForwardStick, Settings.BackStick)) : default;

	/// <summary>A rover: the game says you're driving and nothing else. The speed comes from Uplink's position reading when it has one, else from the pedals.</summary>
	private DashReadings Rover(DashFeed f, double dt)
	{
		bool real = f.Speed != null, est = !real && Settings.Pedals;
		Pedals feet = ReadPedals();
		if (est) _rover.Step(feet, Settings.RoverTop, dt); else _rover.Stop();
		string ship = SeatName.Vehicle(f.SeatName);
		return new DashReadings { Seated = true, Ground = true, Bare = true, Estimated = est, Backing = feet.Back > .15 || _rover.Reversing, Power = true, Engines = true, Ship = ship.Length > 0 ? ship : "rover", Speed = f.Speed ?? _rover.Speed, G = 1, Hull = 1, Hydrogen = 1, Boost = 1 };
	}

	/// <summary>What's arriving from the game, line by line; null when the host can't say.</summary>
	public Func<string>? Report { get; init; }
	/// <summary>Connects to the game again; null when the host can't.</summary>
	public Action? Reconnect { get; init; }

	/// <summary>Everything the dash is getting and making of it.</summary>
	public string Check() => (Report?.Invoke() ?? Status) + Environment.NewLine + "Dash: " + (Demo ? "showing the sample drive" : Engine.Message is { } m ? "says " + m + (Engine.Now.Engines ? ", engine idling" : "") : Engine.Ignition.Why.Length > 0 ? Engine.Ignition.Why : "nothing to show") + Environment.NewLine + "Sound: " + SoundStatus;

	/// <summary>Starts over with the game: a new connection, no sample, needles from zero.</summary>
	public void Refresh()
	{
		Demo = false;
		_left = null;
		Engine.Read(DashReadings.None, .05);
		Reconnect?.Invoke();
		Apply();
	}

	private void Sound()
	{
		if (!Settings.Sound && !_out.Playing) return;
		if (_soundOf != Engine.Dash.Id)
		{
			// Making an engine takes a moment, so it's done off the UI thread; the old one plays on until it's ready.
			(_soundOf, DashDefinition d, string? own) = (Engine.Dash.Id, Engine.Dash, RecordingsFolder);
			_making = Task.Run(() => own == null ? new EngineSound(d.Engine) : new EngineSound(d.Engine, EngineBank.Load(own), EngineMix.Load(Path.Combine(own, "sound.json"))));
		}
		if (_making is { IsCompleted: true } done)
		{
			_making = null;
			if (done.IsCompletedSuccessfully) { _sound = done.Result; _soundProblem = null; if (_out.Playing) _out.Start(_sound); }
			else _soundProblem = "The engine sound could not be made: " + (done.Exception?.InnerException?.Message ?? "unknown") + ".";
		}
		if (_sound == null) return;
		_sound.Set(Engine.Sim.Rpm, Engine.Sim.Load, Settings.Sound && !Hidden ? Settings.Volume : 0, Settings.Turbo, Settings.Outside, Engine.Sim.Cranking, Engine.Sim.Rough);
		// Windows can refuse for a moment (a headset waking up, another app holding the output): keep trying.
		if (Settings.Sound && !_out.Playing && (_out.Problem == null || Stopwatch.GetElapsedTime(_soundTried).TotalSeconds > 3)) { _soundTried = Stopwatch.GetTimestamp(); _out.Start(_sound); }
		else if (!Settings.Sound && _sound.Silent) _out.Stop();
	}

	/// <summary>Where recordings for the dash showing now go, or null when the host has no place for them.</summary>
	public string? RecordingsFolder => _recordings == null ? null : Path.Combine(_recordings, Engine.Dash.Id);
	/// <summary>Playing the player's own recordings.</summary>
	public bool Recorded => _sound?.Recorded == true;
	/// <summary>Makes the recordings folder if it's missing, and reads it again.</summary>
	public void ReadRecordings()
	{
		try { if (RecordingsFolder is { } f) Directory.CreateDirectory(f); }
		catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
		_soundOf = "";
	}

	public double SoundLevel => _out.Level;
	/// <summary>What the sound is doing, in words, so silence is never a mystery.</summary>
	public string SoundStatus => _soundProblem ?? _out.Problem ?? (!Settings.Sound ? "Sound is off." : Settings.Volume < .02 ? "The volume is at zero." : _out.Level > .01 ? "Playing. If you hear nothing, check the app's volume in the Windows mixer and which speakers are chosen." : "Ready, but the engine isn't running. " + Status);

	public void ToggleSound() { Settings.Sound = !Settings.Sound; if (!Settings.Sound) _out.Stop(); Apply(); }
	public void ColdStartTest() { _out.Stop(); Engine.ColdStartTest(); Apply(); }
	public void SoundTest() { _out.Stop(); Engine.SoundTest(); Apply(); }
	public void Jump(int part) { Demo = true; _demo.Jump(part); Apply(); }

	/// <summary>A knob or button on the dash.</summary>
	public void Press(string what) { Engine.Press(what); Apply(); }

	public void Use(string dashId) { Engine.Use(Library.Find(dashId)); foreach (DashView v in _views) v.InvalidateMeasure(); Apply(); }

	/// <summary>Reads the player's dashes folder again.</summary>
	public void Reload() { Library = DashLibrary.Load(_folder); Use(Engine.Dash.Id); }

	/// <summary>After any change to <see cref="Settings"/>: shows it and saves it.</summary>
	public void Apply()
	{
		Engine.Touch();
		_tick.Interval = TimeSpan.FromMilliseconds(Settings.Fps == 30 ? 33 : 16);
		foreach (DashView v in _views) { v.IsVisible = !Hidden; v.InvalidateVisual(); }
		Keys();
		Save();
		Changed?.Invoke();
	}

	private void Save() => Settings.Save(_file);

	public void Dispose() { _tick.Stop(); _keys.Dispose(); _out.Dispose(); Save(); }
}
