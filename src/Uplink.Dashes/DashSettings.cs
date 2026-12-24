using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;

namespace Uplink.Dashes;

/// <summary>What the player chose for one dash.</summary>
public sealed class DashSetup
{
	public string[] Gauges { get; set; } = Array.Empty<string>();
	public string Dial { get; set; } = "rpm";
	/// <summary>The center plate shows the G ball.</summary>
	public bool GBall { get; set; }
	/// <summary>Lamp id to source id; lamps not listed keep the dash's own.</summary>
	public Dictionary<string, string> Lamps { get; set; } = new();
	public string Color { get; set; } = "green";
}

/// <summary>Everything the player set, plus the odometer and the top speeds learned. Saved as dashes.json.</summary>
public sealed class DashSettings
{
	public string Dash { get; set; } = "";
	public Dictionary<string, DashSetup> Setups { get; set; } = new();
	public bool Light { get; set; } = true;
	public double Dim { get; set; } = .9;
	public double Cabin { get; set; } = .5;
	/// <summary>The backlight follows the vehicle's lights.</summary>
	public bool Follow { get; set; }
	/// <summary>Lamps, gauge icons and the shifter say what they read on the ship.</summary>
	public bool ShipNames { get; set; }
	/// <summary>auto (MPH on the ground, M/S in ships), ms or mph.</summary>
	public string Units { get; set; } = "auto";
	/// <summary>fit (numbers fit the ship) or step (0 to 90, x10, x20).</summary>
	public string Scale { get; set; } = "fit";
	/// <summary>peg (needles pinned and fluttering) or light (numbers change to light speed).</summary>
	public string Quantum { get; set; } = "peg";
	public int Display { get; set; }
	public bool Sound { get; set; }
	/// <summary>The standalone app has switched the sound on once; after that it's the player's choice.</summary>
	public bool SoundOffered { get; set; }
	public double Volume { get; set; } = .8;
	public double Turbo { get; set; } = .6;
	/// <summary>How the engine starts: cold (a diesel starts rough after a long rest), freezing (then with a first try that dies), once (always warm), always (rough every time) or off.</summary>
	public string StartUp { get; set; } = "cold";
	/// <summary>Heard beside the vehicle rather than in the cab.</summary>
	public bool Outside { get; set; }
	/// <summary>Hotkeys that work while the game is in front.</summary>
	public bool HotkeysOn { get; set; } = true;
	/// <summary>The player's own hotkeys by action (<see cref="DashKeys.Actions"/>); empty text means none, missing means the usual one.</summary>
	public Dictionary<string, string> Hotkeys { get; set; } = new();
	public int Fps { get; set; } = 60;
	/// <summary>Overall size in the standalone window, .3 to 1 of what fits. In Uplink the panel's own scale does this.</summary>
	public double Size { get; set; } = 1;
	/// <summary>bottom, center or top of the window.</summary>
	public string Edge { get; set; } = "center";
	/// <summary>Metres.</summary>
	public double Odometer { get; set; } = 123406.7e3;
	public double Trip { get; set; }
	/// <summary>auto (worked out from what the game sends) or seat (running whenever you're at the controls).</summary>
	public string Ignition { get; set; } = "auto";
	/// <summary>A vehicle left running keeps the dash on, idling, after you get out.</summary>
	public bool StayOn { get; set; } = true;
	/// <summary>Work out a rover's speed from the drive keys when nothing better is known.</summary>
	public bool Pedals { get; set; } = true;
	public string ForwardKey { get; set; } = "W";
	public string BackKey { get; set; } = "S";
	/// <summary>A stick, pedal or button besides the keys (<see cref="PedalBinding"/>), or empty.</summary>
	public string ForwardStick { get; set; } = "";
	public string BackStick { get; set; } = "";
	/// <summary>Top speed for that, metres per second.</summary>
	public double RoverTop { get; set; } = 30;
	/// <summary>What each model's power switches turned out to be worth (<see cref="Dashes.Ignition"/>).</summary>
	public Dictionary<string, string> Switches { get; set; } = new();
	/// <summary>Top speed seen (m/s) by vehicle model and mode.</summary>
	public Dictionary<string, double> TopSpeeds { get; set; } = new();
	// The standalone window.
	public bool OnTop { get; set; }
	public bool ClusterOnly { get; set; }
	public double? WindowX { get; set; }
	public double? WindowY { get; set; }
	public double? WindowW { get; set; }

	/// <summary>The setup for a dash, made from its own defaults the first time.</summary>
	public DashSetup For(DashDefinition d)
	{
		if (!Setups.TryGetValue(d.Id, out DashSetup? s))
		{
			DashPreset p = DashSources.Presets.FirstOrDefault(x => x.Id == d.Preset) ?? DashSources.Presets[0];
			Setups[d.Id] = s = new DashSetup { Gauges = p.Gauges.ToArray(), Dial = p.Dial, GBall = p.GBall, Color = d.Colors.Backlight };
		}
		if (s.Gauges.Length != 4) s.Gauges = DashSources.Presets[0].Gauges.ToArray();
		return s;
	}

	/// <summary>Back to how it came, keeping the odometer and learned speeds.</summary>
	public void Restore()
	{
		var n = new DashSettings();
		Setups.Clear();
		(Light, Dim, Cabin, Follow, ShipNames, Units, Scale, Quantum, Display) = (n.Light, n.Dim, n.Cabin, n.Follow, n.ShipNames, n.Units, n.Scale, n.Quantum, n.Display);
		(Sound, Volume, Turbo, Outside, Fps, Size, Edge) = (n.Sound, n.Volume, n.Turbo, n.Outside, n.Fps, n.Size, n.Edge);
		HotkeysOn = true;
		Hotkeys.Clear();
		(Pedals, ForwardKey, BackKey, ForwardStick, BackStick, RoverTop) = (n.Pedals, n.ForwardKey, n.BackKey, "", "", n.RoverTop);
		StartUp = "cold";
		(Ignition, StayOn) = (n.Ignition, n.StayOn);
		Switches.Clear();
	}

	private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web) { WriteIndented = true };

	public static DashSettings Load(string file)
	{
		try
		{
			if (File.Exists(file) && JsonSerializer.Deserialize<DashSettings>(File.ReadAllText(file), Json) is { } s) return s.Clean();
		}
		catch (Exception ex) when (ex is IOException or JsonException or UnauthorizedAccessException) { }
		return new DashSettings();
	}

	public void Save(string file)
	{
		try
		{
			// Written beside it first, so a crash can't leave half a file.
			string tmp = file + ".new";
			File.WriteAllText(tmp, JsonSerializer.Serialize(this, Json));
			File.Move(tmp, file, overwrite: true);
		}
		catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
	}

	private DashSettings Clean()
	{
		double In(double v, double lo, double hi, double or) => double.IsFinite(v) ? Math.Clamp(v, lo, hi) : or;
		Setups ??= new();
		TopSpeeds ??= new(); Switches ??= new();
		Hotkeys ??= new();
		foreach (DashSetup s in Setups.Values) { s.Gauges ??= Array.Empty<string>(); s.Lamps ??= new(); }
		Dim = In(Dim, .15, 1, .9);
		Cabin = In(Cabin, 0, 1, .5);
		ForwardKey ??= ""; BackKey ??= ""; ForwardStick ??= ""; BackStick ??= "";
		if (StartUp is not ("freezing" or "once" or "always" or "off")) StartUp = "cold";
		RoverTop = In(RoverTop, 5, 120, 30);
		Volume = In(Volume, 0, 1, .8);
		Turbo = In(Turbo, 0, 1, .6);
		Size = In(Size, .3, 1, 1);
		if (Edge is not ("top" or "bottom")) Edge = "center";
		Fps = Fps == 30 ? 30 : 60;
		Display = Math.Clamp(Display, 0, DashEngine.Displays.Count - 1);
		return this;
	}
}
