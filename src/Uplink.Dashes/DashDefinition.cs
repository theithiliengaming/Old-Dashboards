using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Text.Json;

namespace Uplink.Dashes;

/// <summary>
/// One dashboard, as a JSON file: where everything sits and how its engine behaves. No code, so a dash for another make or
/// model is a new file in Library/ (shipped) or in the player's dashes folder (added). See Library/README.md.
/// Positions are in the dash's own units with (0, 0) in the middle and y up; angles are degrees, 0 = right, 90 = up.
/// </summary>
public sealed record DashDefinition
{
	/// <summary>The file format this app reads.</summary>
	public const int CurrentFormat = 1;

	public int Format { get; init; }
	public string Id { get; init; } = "";
	public string Name { get; init; } = "";
	/// <summary>Groups the library: "Pickup", "Sport Coupe".</summary>
	public string Kind { get; init; } = "";
	public string About { get; init; } = "";
	public string By { get; init; } = "";
	/// <summary>Outer width and height, rim included.</summary>
	public double Width { get; init; }
	public double Height { get; init; }
	/// <summary>The opening in the bezel that shows the flat panel.</summary>
	public BoxSpec Panel { get; init; } = new();
	public BoxSpec Bezel { get; init; } = new();
	/// <summary>Separate openings side by side, each with its own frame, instead of one panel.</summary>
	public IReadOnlyList<BoxSpec> Pockets { get; init; } = Array.Empty<BoxSpec>();
	/// <summary>"slim" for tall, narrow lettering; otherwise wide.</summary>
	public string Lettering { get; init; } = "";
	/// <summary>How far the rim's top edge arches up in the middle.</summary>
	public double Arch { get; init; }
	public DashColors Colors { get; init; } = new();
	public DialSpec Speed { get; init; } = new();
	public DialSpec Dial { get; init; } = new();
	/// <summary>Up to four small gauges, in the order the presets fill them.</summary>
	public IReadOnlyList<SmallSpec> Small { get; init; } = Array.Empty<SmallSpec>();
	/// <summary>A square plate in the middle of the small gauges. It can hold the G ball.</summary>
	public BoxSpec Center { get; init; } = new();
	public BoxSpec Display { get; init; } = new();
	/// <summary>Extra digital lines that always show the same thing.</summary>
	public IReadOnlyList<ReadoutSpec> Readouts { get; init; } = Array.Empty<ReadoutSpec>();
	public BoxSpec Selector { get; init; } = new();
	/// <summary>Centre of the amber line (QUANTUM, SPEED x10).</summary>
	public BoxSpec Note { get; init; } = new();
	public IReadOnlyList<LampSpec> Lamps { get; init; } = Array.Empty<LampSpec>();
	public IReadOnlyList<ControlSpec> Controls { get; init; } = Array.Empty<ControlSpec>();
	public EngineSpec Engine { get; init; } = new();
	public string Preset { get; init; } = "mix";

	/// <summary>What is wrong with the file, or null.</summary>
	public string? Problem()
	{
		if (Format != CurrentFormat) return $"it's format {Format}, and this version reads format {CurrentFormat}";
		if (Id.Length == 0 || Id.Any(c => !(char.IsAsciiLetterOrDigit(c) || c == '-'))) return "its id needs to be letters, digits and dashes";
		if (Name.Length == 0) return "it has no name";
		if (!(Width is > 5 and < 500) || !(Height is > 2 and < 500)) return "its width or height is missing or out of range";
		if (Speed.R <= 0) return "it has no speedometer";
		if (Speed.Steps is < 4 or > 20 || Speed.Minors is < 1 or > 10) return "its speedometer needs 4 to 20 steps, with 1 to 10 marks each";
		if (Small.Count > 4) return "it has more than four small gauges";
		if (Lamps.Select(l => l.Id).Distinct().Count() != Lamps.Count) return "two lamps share an id";
		if (Engine.Redline <= 0 || Engine.Limit <= Engine.Idle || Engine.Step <= 0 || Engine.Minor <= 0) return "its engine numbers don't add up";
		if (Engine.Cylinders is < 1 or > 16) return "its engine needs 1 to 16 cylinders";
		if (Engine.Gears.Length == 0 || Engine.Gears.Any(g => g <= 0) || !Engine.Gears.SequenceEqual(Engine.Gears.Order())) return "its gears need speeds, lowest first";
		return null;
	}
}

public sealed record BoxSpec { public double X { get; init; } public double Y { get; init; } public double W { get; init; } public double H { get; init; } public double R { get; init; } /// <summary>A display with lit digits on black glass.</summary>
	public bool Dark { get; init; } }

/// <summary>A fixed digital line, centred on X, Y: speed, clock, trip, odo, heading or climb.</summary>
public sealed record ReadoutSpec
{
	public string Shows { get; init; } = "";
	public double X { get; init; } public double Y { get; init; } public double W { get; init; } public double H { get; init; }
	/// <summary>"dial" shows it only while the large dial is a dial, "horizon" only while it's the horizon; empty is always.</summary>
	public string With { get; init; } = "";
}

public sealed record DashColors
{
	public string Face { get; init; } = "#141516";
	public string Print { get; init; } = "#dfe5e1";
	public string Second { get; init; } = "#b9bfbc";
	public string Tick { get; init; } = "#e0682a";
	public string Needle { get; init; } = "#f4f1ea";
	public string Bezel { get; init; } = "#2b2c2d";
	public string Rim { get; init; } = "#3a3d40";
	/// <summary>Metal frames around pockets, plates and the horizon.</summary>
	public string Trim { get; init; } = "#b4b9bd";
	/// <summary>Backlight the dash starts with (<see cref="DashSources.Colors"/>).</summary>
	public string Backlight { get; init; } = "green";
}

/// <summary>A big dial. From and To are the angles of zero and full.</summary>
public sealed record DialSpec
{
	public double X { get; init; } public double Y { get; init; } public double R { get; init; } public double From { get; init; } = 214; public double To { get; init; } = -25;
	/// <summary>Set for a square dial: the marks run around a box this wide and high. R is then how far the needle reaches.</summary>
	public double W { get; init; } public double H { get; init; }
	/// <summary>Speedometer: numbers from zero to full, and marks to each.</summary>
	public int Steps { get; init; } = 9; public int Minors { get; init; } = 2;
	/// <summary>Side of the square plate around the pivot, or 0. With one, the needle turns on a metal knob.</summary>
	public double Plate { get; init; }
	/// <summary>Where the horizon goes when this dial shows one; by default in the dial's own place.</summary>
	public BoxSpec? Horizon { get; init; }
	public bool Square => W > 0;
}

/// <summary>A small arc gauge. Up: the needle points up from a pivot at the bottom; otherwise it hangs from the top.</summary>
public sealed record SmallSpec { public string Name { get; init; } = ""; public double X { get; init; } public double Y { get; init; } public double R { get; init; } public bool Up { get; init; } public double Sweep { get; init; } = 31;
	/// <summary>Set for a gauge seen through a slot, its pivot hidden: which way it points from X, Y (top, right, bottom, left). R is how far out its scale is.</summary>
	public string Toward { get; init; } = "";
	/// <summary>The slot, centred on X, Y.</summary>
	public BoxSpec Slot { get; init; } = new();
	internal double Mid => Toward switch { "top" => 90, "left" => 180, "bottom" => 270, _ => 0 };
	internal bool Flip => Toward is "right" or "bottom"; }

public sealed record LampSpec
{
	public string Id { get; init; } = "";
	public string Name { get; init; } = "";
	/// <summary>Icon drawn on it (<see cref="DashIcons"/>), or empty for <see cref="Text"/>.</summary>
	public string Icon { get; init; } = "";
	/// <summary>One or two words, split over lines by "|".</summary>
	public string Text { get; init; } = "";
	public string Color { get; init; } = "#ffa31a";
	public string Source { get; init; } = "off";
	/// <summary>Flashes all through a quantum jump, whatever else it shows.</summary>
	public bool FlashInJump { get; init; }
	public double X { get; init; }
	public double Y { get; init; }
	public double Size { get; init; } = 1;
	/// <summary>Set for a square indicator that lights as a block.</summary>
	public double PadW { get; init; }
	public double PadH { get; init; }
}

/// <summary>Something to press: light, dim, trip or select.</summary>
public sealed record ControlSpec { public string Does { get; init; } = ""; public string Label { get; init; } = ""; public double LabelY { get; init; } public double X { get; init; } public double Y { get; init; } public double R { get; init; } = .5; public bool Knob { get; init; } }

public sealed record EngineSpec
{
	/// <summary>Turns a minute.</summary>
	/// <summary>Seconds the starter turns it over before it catches; 0 starts at once.</summary>
	public double Crank { get; init; } = 1;
	public double Idle { get; init; } = 720;
	/// <summary>Where the needle pins in quantum.</summary>
	public double Limit { get; init; } = 4120;
	public double Redline { get; init; } = 3650;
	public double Yellow { get; init; } = 3200;
	/// <summary>Printed scale, in thousands.</summary>
	public double Max { get; init; } = 4.3;
	public double Step { get; init; } = 1;
	public double Minor { get; init; } = .25;
	public string[] Lines { get; init; } = { "x 1000" };
	public string Title { get; init; } = "RPM";
	/// <summary>What the printed numbers are multiplied by: 10 for a face marked RPM/100.</summary>
	public double Print { get; init; } = 1;
	/// <summary>Ground vehicles: metres per second in each gear at about 70% of full revs. An automatic with this many gears.</summary>
	public double[] Gears { get; init; } = { 7, 13, 22, 34, 52 };
	public int Cylinders { get; init; } = 8;
	/// <summary>1 = full diesel clatter, 0 = a smooth petrol engine.</summary>
	public double Clatter { get; init; }
	public double Turbo { get; init; }
	/// <summary>Uneven firing, 0 to 1: a V8's lope.</summary>
	public double Lope { get; init; } = .5;
	public string Sound { get; init; } = "";
	/// <summary>The sound itself, as copied out of the Engine Sound Lab. Without one, it's worked out from the numbers above.</summary>
	public JsonElement? Mix { get; init; }
}

/// <summary>Every dash there is: the ones shipped in the app, then the player's own files.</summary>
public sealed class DashLibrary
{
	private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web) { ReadCommentHandling = JsonCommentHandling.Skip, AllowTrailingCommas = true };

	public IReadOnlyList<DashDefinition> All { get; }
	/// <summary>Files that couldn't be used, each with its reason.</summary>
	public IReadOnlyList<string> Problems { get; }

	private DashLibrary(List<DashDefinition> all, List<string> problems) { All = all; Problems = problems; }

	/// <summary>The dash everyone starts on.</summary>
	public const string First = "nineties-diesel-pickup";

	public DashDefinition Find(string? id) => All.FirstOrDefault(d => d.Id == id) ?? All.FirstOrDefault(d => d.Id == First) ?? All[0];

	/// <param name="folder">The player's dashes folder, or null. One of their files can replace a shipped dash with the same id.</param>
	public static DashLibrary Load(string? folder = null)
	{
		var all = new List<DashDefinition>();
		var problems = new List<string>();
		Assembly a = typeof(DashLibrary).Assembly;
		foreach (string name in a.GetManifestResourceNames().Where(n => n.StartsWith("dash/", StringComparison.Ordinal)).OrderBy(n => n, StringComparer.Ordinal))
		{
			using Stream s = a.GetManifestResourceStream(name)!;
			using var r = new StreamReader(s);
			Add(r.ReadToEnd(), name[5..]);
		}
		if (folder != null && Directory.Exists(folder))
			foreach (string file in Directory.EnumerateFiles(folder, "*.json").OrderBy(f => f, StringComparer.OrdinalIgnoreCase))
			{
				try { Add(File.ReadAllText(file), Path.GetFileName(file)); }
				catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { problems.Add(Path.GetFileName(file) + ": " + ex.Message); }
			}
		return new DashLibrary(all, problems);

		void Add(string text, string from)
		{
			DashDefinition? d = Parse(text, out string? problem);
			if (d == null) { problems.Add(from + ": " + problem); return; }
			all.RemoveAll(x => x.Id == d.Id);
			all.Add(d);
		}
	}

	public static DashDefinition? Parse(string json, out string? problem)
	{
		try
		{
			DashDefinition? d = JsonSerializer.Deserialize<DashDefinition>(json, Json);
			problem = d == null ? "it's empty" : d.Problem();
			return problem == null ? d : null;
		}
		catch (JsonException ex) { problem = "it isn't valid JSON (" + ex.Message + ")"; return null; }
	}
}
