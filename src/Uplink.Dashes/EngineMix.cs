using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;

namespace Uplink.Dashes;

/// <summary>
/// The settings of one engine sound: layers, each with its own numbers, and what's done to the whole. It's the same JSON the
/// Engine Sound Lab copies out, so a sound made there drops straight into a dash file ("mix") or a player's sound.json.
/// </summary>
public sealed class EngineMix
{
	public enum Kind { Exhaust, Sub, Throb, Knock, Tick, Gears, Air, Turbo, File }

	private readonly record struct Knob(string Name, double Low, double High, double Usual);

	private static readonly Knob[] Common =
	{
		new("vol", 0, 2, 1), new("idle", 0, 1.5, 1), new("high", 0, 1.5, 1), new("load", 0, 1.5, .3), new("bass", -18, 18, 0), new("mid", -18, 18, 0), new("treble", -18, 18, 0),
		new("lowcut", 10, 1500, 10), new("highcut", 100, 16000, 16000), new("grit", 0, 1, 0), new("pitch", -24, 24, 0), new("cad", -3, 3, 0), new("delay", 0, 1, 0),
		new("vtime", 0, 1, 0), new("vpitch", 0, 1, 0), new("drift", 0, 1, 0), new("dspeed", .05, 4, .4),
	};
	private static readonly Dictionary<Kind, Knob[]> Own = new()
	{
		[Kind.Exhaust] = new Knob[] { new("depth", .4, 3, 1.2), new("pipe", .5, 8, 3.1), new("ring", 0, .92, .6), new("lope", 0, 1.5, .6), new("loose", 0, 1, .4), new("breath", 0, 1, .35) },
		[Kind.Sub] = new Knob[] { new("depth", 25, 110, 52), new("lope", 0, 1.5, .6), new("loose", 0, 1, .3), new("half", 0, 1, .35) },
		[Kind.Throb] = new Knob[] { new("every", 2, 48, 16), new("len", .1, 1, .55), new("soft", 0, 1, .6), new("depth", 30, 160, 62), new("breath", 0, 1, .3), new("surge", 0, 1, .25), new("loose", 0, 1, .3) },
		[Kind.Knock] = new Knob[] { new("sharp", 0, 1, .4), new("size", .4, 2, 1), new("ring", 0, 1, .45), new("lope", 0, 1.5, .8), new("loose", 0, 1, .5), new("punch", 0, 1, .4) },
		[Kind.Tick] = new Knob[] { new("tone", 1500, 9000, 4200), new("sharp", 0, 1, .6), new("lope", 0, 1.5, .6), new("loose", 0, 1, .6) },
		[Kind.Gears] = new Knob[] { new("tone", 300, 5000, 1300), new("punch", 0, 1, .6) },
		[Kind.Air] = new Knob[] { new("tone", 150, 2500, 650), new("lag", 0, 2, .6) },
		[Kind.Turbo] = new Knob[] { new("low", 400, 6000, 2000), new("tone", 1500, 14000, 8000), new("lag", .05, 3, .35), new("hang", .05, 8, 1.57), new("early", 0, 1, .6), new("pure", 0, 1, .35) },
		[Kind.File] = new Knob[] { new("speed", .25, 3, 1), new("mix", 0, 1, 1) },
	};
	private static readonly Knob[] Whole =
	{
		new("vol", 0, 1, .8), new("bass", -12, 14, 0), new("mid", -12, 12, 0), new("treble", -18, 12, 0), new("drive", 0, 1, .2), new("room", 0, 1, .25), new("width", 0, 1, .5), new("hunt", 0, 1, .4),
		new("air", 0, 1, .15), new("pitch", -12, 12, 0), new("beat", .25, 2, 1), new("jit", 0, .2, .022),
	};
	/// <summary>How strong each cylinder is when the sound doesn't say: a V8's uneven beat.</summary>
	private static readonly double[] Uneven = { 1, .8, .95, 1.06, .76, .98, .86, 1.02 };

	/// <summary>One layer. Every number its kind uses is there, within range.</summary>
	public sealed class Layer
	{
		private readonly Dictionary<string, double> _v = new();
		public Kind Kind { get; }
		/// <summary>Which recording a File layer plays: 0 the engine, 1 the exhaust.</summary>
		public int Part { get; init; }

		public Layer(Kind kind, params (string Name, double Value)[] set)
		{
			Kind = kind;
			foreach (Knob k in Common.Concat(Own[kind])) _v[k.Name] = k.Usual;
			foreach (var (n, v) in set) Set(n, v);
		}

		public double this[string name] => _v.GetValueOrDefault(name);
		public void Set(string name, double value)
		{
			foreach (Knob k in Common.Concat(Own[Kind])) if (k.Name == name && double.IsFinite(value)) _v[name] = Math.Clamp(value, k.Low, k.High);
		}
		internal Layer Copy() { var c = new Layer(Kind) { Part = Part }; foreach (var (n, v) in _v) c._v[n] = v; return c; }
		/// <summary>Past the usual range, for the player's own turbo and seat settings.</summary>
		internal void Scale(string name, double by) => _v[name] *= by;
	}

	public string Name { get; private init; } = "";
	public double Idle { get; private init; } = 700;
	public double Limit { get; private init; } = 3600;
	public int Cylinders { get; private init; } = 8;
	public List<Layer> Layers { get; private init; } = new();
	public (double Strength, double Timing)[] Pattern { get; private init; } = Array.Empty<(double, double)>();
	private readonly Dictionary<string, double> _whole = Whole.ToDictionary(k => k.Name, k => k.Usual);
	public double this[string name] { get => _whole[name]; internal set => _whole[name] = value; }

	/// <summary>Reads a sound, or null when it isn't one. Recording layers are left out: only the Sound Lab holds those.</summary>
	public static EngineMix? Read(JsonElement e)
	{
		if (e.ValueKind != JsonValueKind.Object || !e.TryGetProperty("layers", out JsonElement list) || list.ValueKind != JsonValueKind.Array || list.GetArrayLength() is < 1 or > 24) return null;
		var layers = new List<Layer>();
		foreach (JsonElement l in list.EnumerateArray())
		{
			if (l.ValueKind != JsonValueKind.Object || !l.TryGetProperty("kind", out JsonElement kind) || kind.ValueKind != JsonValueKind.String) return null;
			string word = kind.GetString() ?? "";
			if (!word.All(char.IsAsciiLetter) || !Enum.TryParse(word, true, out Kind k) || k == Kind.File) continue;
			if (l.TryGetProperty("on", out JsonElement on) && on.ValueKind == JsonValueKind.False) continue;
			var layer = new Layer(k);
			foreach (JsonProperty p in l.EnumerateObject()) if (p.Value.ValueKind == JsonValueKind.Number) layer.Set(p.Name, p.Value.GetDouble());
			layers.Add(layer);
		}
		if (layers.Count == 0) return null;
		int cylinders = (int)Math.Round(Num(e, "cylinders", 1, 16, 8));
		var pattern = new (double, double)[cylinders];
		bool own = e.TryGetProperty("pat", out JsonElement pat) && pat.ValueKind == JsonValueKind.Array;
		for (int i = 0; i < cylinders; i++) pattern[i] = own && i < pat.GetArrayLength() && pat[i].ValueKind == JsonValueKind.Object ? (Num(pat[i], "a", 0, 2, 1), Num(pat[i], "t", -.45, .45, 0)) : (Uneven[i & 7], 0);
		double idle = Num(e, "idle", 300, 3000, 700);
		var mix = new EngineMix
		{
			Name = e.TryGetProperty("name", out JsonElement n) && n.ValueKind == JsonValueKind.String ? n.GetString()! : "",
			Idle = idle, Limit = Math.Max(Num(e, "limit", 1000, 20000, 3600), idle + 500), Cylinders = cylinders, Layers = layers, Pattern = pattern,
		};
		if (e.TryGetProperty("master", out JsonElement m) && m.ValueKind == JsonValueKind.Object) foreach (Knob k in Whole) mix[k.Name] = Num(m, k.Name, k.Low, k.High, k.Usual);
		return mix;
	}

	private static double Num(JsonElement e, string name, double low, double high, double usual) =>
		e.TryGetProperty(name, out JsonElement v) && v.ValueKind == JsonValueKind.Number ? Math.Clamp(v.GetDouble(), low, high) : usual;

	/// <summary>A player's own sound.json, or null when it's missing or no good.</summary>
	public static EngineMix? Load(string file)
	{
		try
		{
			if (!File.Exists(file) || new FileInfo(file).Length > 200_000) return null;
			using JsonDocument d = JsonDocument.Parse(File.ReadAllText(file));
			return Read(d.RootElement);
		}
		catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException) { return null; }
	}

	/// <summary>The sound a dash comes with: its own mix if it has one, or one worked out from the engine's numbers.</summary>
	public static EngineMix For(EngineSpec e) => (e.Mix is { } own ? Read(own) : null) ?? Make(e);

	private static EngineMix Make(EngineSpec e)
	{
		// A diesel is all knock and depth; a petrol engine is smoother, shorter in the pipe and breathes more.
		double d = Math.Clamp(e.Clatter, 0, 1);
		var layers = new List<Layer>
		{
			new(Kind.Sub, ("vol", .12 + .2 * d), ("depth", 60), ("lope", e.Lope), ("loose", .2 + .2 * d), ("half", .4 * e.Lope)),
			new(Kind.Exhaust, ("vol", 1.3), ("idle", .7), ("high", 1.15), ("load", .5), ("depth", .8 + .4 * d), ("pipe", 2.4 + 1.6 * d), ("ring", .55), ("lope", e.Lope), ("loose", .2 + .3 * d), ("breath", .22), ("grit", .25), ("mid", 3)),
			new(Kind.Gears, ("vol", .08), ("idle", .6), ("tone", 1500)),
			new(Kind.Air, ("vol", .7), ("idle", 0), ("tone", 700), ("lag", .15)),
		};
		if (d > .02) layers.Add(new(Kind.Knock, ("vol", .6 * d), ("lope", e.Lope), ("sharp", .5), ("size", .8 + .4 * d), ("loose", .6), ("load", .5)));
		if (e.Turbo > .02) layers.Add(new(Kind.Turbo, ("vol", .9 * e.Turbo), ("idle", .6), ("load", 0)));
		var mix = new EngineMix { Name = e.Sound, Idle = e.Idle, Limit = e.Limit, Cylinders = e.Cylinders, Layers = layers, Pattern = Enumerable.Range(0, e.Cylinders).Select(i => (1 + (Uneven[i & 7] - 1) * Math.Min(1, e.Lope), 0.0)).ToArray() };
		(mix["bass"], mix["treble"], mix["room"], mix["air"]) = (3, -5, .35, .08);
		return mix;
	}

	/// <summary>With the player's own recordings in place of the parts they cover: the bass, slow pulse, intake and turbo stay on top.</summary>
	internal EngineMix With(EngineBank bank)
	{
		List<Layer> layers = Layers.Where(l => l.Kind is Kind.Sub or Kind.Throb or Kind.Air or Kind.Turbo).ToList();
		if (bank.Bay.Count > 0) layers.Add(new Layer(Kind.File, ("vol", .7)));
		if (bank.Exhaust.Count > 0) layers.Add(new Layer(Kind.File, ("vol", 1), ("bass", 3)) { Part = 1 });
		return Copy(layers);
	}

	/// <summary>Laid over with where the player sits and how much whistle they want.</summary>
	internal EngineMix Heard(double turbo, bool outside)
	{
		EngineMix m = Copy(Layers.Select(l => l.Copy()).ToList());
		if (outside) { m["treble"] += 8; m["bass"] -= 2; m["room"] *= .5; }
		foreach (Layer l in m.Layers)
		{
			if (outside && l["highcut"] < 16000) l.Scale("highcut", 1.8);
			if (l.Kind == Kind.Turbo) l.Scale("vol", turbo / .6);
		}
		return m;
	}

	private EngineMix Copy(List<Layer> layers)
	{
		var m = new EngineMix { Name = Name, Idle = Idle, Limit = Limit, Cylinders = Cylinders, Layers = layers, Pattern = Pattern };
		foreach (var (k, v) in _whole) m[k] = v;
		return m;
	}
}
