using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Numerics;
using System.Text.Json;

namespace Uplink.Dashes;

public enum PathOp : byte { Move, Line, Quad, Cubic, Close }

/// <summary>A shape. Y is up. Built once and drawn many times, so a host can keep its own copy per object.</summary>
public sealed class DashPath
{
	public List<PathOp> Ops { get; } = new();
	public List<float> P { get; } = new();

	public DashPath Move(double x, double y) => Add(PathOp.Move, x, y);
	public DashPath Line(double x, double y) => Add(PathOp.Line, x, y);
	public DashPath Quad(double a, double b, double x, double y) => Add(PathOp.Quad, a, b, x, y);
	public DashPath Cubic(double a, double b, double c, double d, double x, double y) => Add(PathOp.Cubic, a, b, c, d, x, y);
	public DashPath Close() => Add(PathOp.Close);
	private DashPath Add(PathOp op, params ReadOnlySpan<double> v) { Ops.Add(op); foreach (double d in v) P.Add((float)d); return this; }

	public DashPath Poly(params ReadOnlySpan<double> xy) { Move(xy[0], xy[1]); for (int i = 2; i < xy.Length; i += 2) Line(xy[i], xy[i + 1]); return this; }
	public DashPath Rect(double x, double y, double w, double h) => Poly(x, y, x + w, y, x + w, y + h, x, y + h).Close();

	/// <summary>Rounded rectangle; <paramref name="arch"/> lifts the middle of the top edge. Reversed makes it a hole.</summary>
	public DashPath Round(double x, double y, double w, double h, double r, double arch = 0, bool hole = false)
	{
		r = Math.Min(r, Math.Min(w, h) / 2);
		double k = r * .4477, x2 = x + w, y2 = y + h;
		if (!hole)
		{
			Move(x + r, y).Line(x2 - r, y).Cubic(x2 - k, y, x2, y + k, x2, y + r).Line(x2, y2 - r).Cubic(x2, y2 - k, x2 - k, y2, x2 - r, y2);
			Quad(x + w / 2, y2 + 2 * arch, x + r, y2).Cubic(x + k, y2, x, y2 - k, x, y2 - r).Line(x, y + r).Cubic(x, y + k, x + k, y, x + r, y);
		}
		else
		{
			Move(x + r, y).Cubic(x + k, y, x, y + k, x, y + r).Line(x, y2 - r).Cubic(x, y2 - k, x + k, y2, x + r, y2);
			Quad(x + w / 2, y2 + 2 * arch, x2 - r, y2).Cubic(x2 - k, y2, x2, y2 - k, x2, y2 - r).Line(x2, y + r).Cubic(x2, y + k, x2 - k, y, x2 - r, y);
		}
		return Close();
	}

	public DashPath Circle(double x, double y, double r, bool hole = false)
	{
		double k = r * .5523, s = hole ? -1 : 1;
		return Move(x + r, y).Cubic(x + r, y + s * k, x + k, y + s * r, x, y + s * r).Cubic(x - k, y + s * r, x - r, y + s * k, x - r, y)
			.Cubic(x - r, y - s * k, x - k, y - s * r, x, y - s * r).Cubic(x + k, y - s * r, x + r, y - s * k, x + r, y).Close();
	}

	/// <summary>An open arc, degrees.</summary>
	public DashPath Arc(double x, double y, double r, double from, double to)
	{
		int n = Math.Max(1, (int)Math.Ceiling(Math.Abs(to - from) / 45));
		double step = (to - from) / n * Math.PI / 180, a = from * Math.PI / 180, k = 4 / 3.0 * Math.Tan(step / 4) * r;
		Move(x + r * Math.Cos(a), y + r * Math.Sin(a));
		for (int i = 0; i < n; i++, a += step)
		{
			(double s0, double c0) = Math.SinCos(a);
			(double s1, double c1) = Math.SinCos(a + step);
			Cubic(x + r * c0 - k * s0, y + r * s0 + k * c0, x + r * c1 + k * s1, y + r * s1 - k * c1, x + r * c1, y + r * s1);
		}
		return this;
	}

	/// <summary>Adds another shape, moved, turned and scaled.</summary>
	public DashPath Append(DashPath o, Matrix3x2 m)
	{
		Ops.AddRange(o.Ops);
		for (int i = 0; i < o.P.Count; i += 2) { Vector2 v = Vector2.Transform(new Vector2(o.P[i], o.P[i + 1]), m); P.Add(v.X); P.Add(v.Y); }
		return this;
	}
}

public readonly record struct DashStop(double At, uint Argb);

/// <summary>A fill: one colour, or a gradient along a line (R 0) or out from a point.</summary>
public sealed record DashBrush(double X0, double Y0, double X1, double Y1, double R, DashStop[] Stops)
{
	public static DashBrush Solid(uint argb) => new(0, 0, 0, 0, 0, new[] { new DashStop(0, argb) });
	public static DashBrush Down(double top, double bottom, params DashStop[] stops) => new(0, top, 0, bottom, 0, stops);
	public static DashBrush Along(double x0, double y0, double x1, double y1, params DashStop[] stops) => new(x0, y0, x1, y1, 0, stops);
	public static DashBrush Glow(double x, double y, double r, params DashStop[] stops) => new(x, y, x, y, r, stops);
	public bool Flat => Stops.Length == 1;
}

/// <summary>What a UI toolkit has to be able to do to draw a dash. Uplink and the standalone app draw through Avalonia.</summary>
public interface IDashCanvas
{
	void Push(Matrix3x2 transform);
	void PushOpacity(double opacity);
	void PushClip(DashPath path);
	void Pop();
	void Fill(DashPath path, DashBrush brush);
	void Stroke(DashPath path, uint argb, double width, bool round = false);
}

/// <summary>Lettering kept as outlines, so a dash looks the same everywhere with no font installed.</summary>
public sealed class DashFont
{
	/// <summary>Michroma: dial numbers and labels.</summary>
	public static readonly DashFont Dial = Load("dial");
	/// <summary>Barlow SemiBold: warning lamps.</summary>
	public static readonly DashFont Lamp = Load("lamp");
	/// <summary>Antonio SemiBold: the tall, narrow numbers of seventies dials.</summary>
	public static readonly DashFont Slim = Load("slim");

	private readonly Dictionary<char, (double Advance, DashPath Path)> _glyphs = new();
	private readonly double _cap;
	private readonly ConcurrentDictionary<(string, double, double, double, int), DashPath> _cache = new();

	private DashFont(double cap) => _cap = cap;

	private static DashFont Load(string name)
	{
		using Stream s = typeof(DashFont).Assembly.GetManifestResourceStream("font/" + name + ".json")!;
		using JsonDocument d = JsonDocument.Parse(s);
		var f = new DashFont(d.RootElement.GetProperty("cap").GetDouble() / 1000);
		foreach (JsonProperty g in d.RootElement.GetProperty("glyphs").EnumerateObject()) f._glyphs[g.Name[0]] = (g.Value[0].GetDouble() / 1000, Outline(g.Value[1].GetString()!));
		return f;
	}

	private static DashPath Outline(string svg)
	{
		var p = new DashPath();
		int i = 0;
		Span<double> v = stackalloc double[6];
		while (i < svg.Length)
		{
			char op = svg[i++];
			int j = i;
			while (j < svg.Length && !char.IsAsciiLetterUpper(svg[j])) j++;
			int n = 0;
			foreach (Range r in svg.AsSpan(i, j - i).Split(' ')) { ReadOnlySpan<char> t = svg.AsSpan(i, j - i)[r]; if (t.Length > 0) v[n++] = double.Parse(t, CultureInfo.InvariantCulture) / 1000; }
			i = j;
			switch (op) { case 'M': p.Move(v[0], v[1]); break; case 'L': p.Line(v[0], v[1]); break; case 'Q': p.Quad(v[0], v[1], v[2], v[3]); break; case 'C': p.Cubic(v[0], v[1], v[2], v[3], v[4], v[5]); break; case 'Z': p.Close(); break; }
		}
		return p;
	}

	public double Width(string text, double size) { double w = 0; foreach (char c in text) w += Advance(c); return w * size; }
	private double Advance(char c) => _glyphs.TryGetValue(c, out var g) ? g.Advance : .4;

	/// <summary>Text with its capitals centred on y. Align -1 starts at x, 0 centres, 1 ends at x.</summary>
	public DashPath Text(string text, double x, double y, double size, int align = 0) => _cache.GetOrAdd((text, x, y, size, align), k =>
	{
		if (_cache.Count > 600) _cache.Clear();                                       // changing numbers mustn't pile up
		var p = new DashPath();
		double at = k.Item2 - Width(k.Item1, k.Item4) * (k.Item5 + 1) / 2;
		foreach (char c in k.Item1)
		{
			if (_glyphs.TryGetValue(c, out var g)) p.Append(g.Path, Matrix3x2.CreateScale((float)k.Item4) * Matrix3x2.CreateTranslation((float)at, (float)(k.Item3 - _cap * k.Item4 / 2)));
			at += Advance(c) * k.Item4;
		}
		return p;
	});

	/// <summary>Text along an arc, reading left to right, centred on <paramref name="mid"/> degrees.</summary>
	public DashPath Curved(string text, double x, double y, double r, double mid, double size, bool over)
	{
		var p = new DashPath();
		const double gap = .045;
		double total = 0;
		foreach (char c in text) total += Advance(c) * size + gap;
		double u = -total / 2;
		foreach (char c in text)
		{
			double w = Advance(c) * size + gap, off = (u + w / 2) / r * 180 / Math.PI, a = (over ? mid - off : mid + off) * Math.PI / 180;
			u += w;
			if (!_glyphs.TryGetValue(c, out var g)) continue;
			double turn = over ? a - Math.PI / 2 : a + Math.PI / 2;
			p.Append(g.Path, Matrix3x2.CreateTranslation((float)(-Advance(c) / 2), (float)(-_cap / 2)) * Matrix3x2.CreateScale((float)size) * Matrix3x2.CreateRotation((float)turn)
				* Matrix3x2.CreateTranslation((float)(x + r * Math.Cos(a)), (float)(y + r * Math.Sin(a))));
		}
		return p;
	}
}

/// <summary>The small pictures on gauges and lamps. Each fits a box two units high.</summary>
public static class DashIcons
{
	/// <summary>Filled parts, lines (drawn .16 wide), and parts in the second colour.</summary>
	public sealed record Icon(DashPath Fill, DashPath Lines, DashPath Second);

	private static readonly ConcurrentDictionary<string, Icon> Cache = new();
	public static Icon Get(string name) => Cache.GetOrAdd(name, Make);

	private static Icon Make(string name)
	{
		DashPath f = new(), l = new(), s = new();
		const double k = .02;                                                         // drawn on a 100 grid with y down
		DashPath L(params double[] p) { l.Move(p[0] * k, -p[1] * k); for (int i = 2; i < p.Length; i += 2) l.Line(p[i] * k, -p[i + 1] * k); return l; }
		DashPath F(DashPath to, params double[] p) { to.Move(p[0] * k, -p[1] * k); for (int i = 2; i < p.Length; i += 2) to.Line(p[i] * k, -p[i + 1] * k); return to.Close(); }
		void Dot(double x, double y, double r) => f.Circle(x * k, -y * k, r * k);
		void Ring(double x, double y, double r) => l.Circle(x * k, -y * k, r * k);
		void Ears(double y, double r) { l.Arc(0, -y * k, r * k, 137, 223); l.Arc(0, -y * k, r * k, -43, 43); }
		switch (name)
		{
			case "oil": F(f, -42, -10, -30, 26, 28, 26, 70, -16, 58, -20, 28, -2, -20, -10); L(-42, -10, -62, -18, -58, 8, -36, 14); L(-4, -12, -4, -24); L(-18, -26, 10, -26); Dot(74, 8, 6); break;
			case "volt": L(-55, -24, 55, -24, 55, 34, -55, 34, -55, -24); L(-40, -26, -40, -38, -22, -38, -22, -26); L(40, -26, 40, -38, 22, -38, 22, -26); L(-38, 4, -16, 4); L(16, 4, 38, 4); L(27, -7, 27, 15); break;
			case "temp":
				L(0, -46, 0, 14); Dot(0, 20, 10); L(4, -36, 20, -36); L(4, -18, 20, -18);
				foreach (int d in new[] { -1, 1 }) l.Move(d * 24 * k, -20 * k).Quad(d * 36 * k, -8 * k, d * 48 * k, -20 * k).Quad(d * 58 * k, -30 * k, d * 68 * k, -20 * k);
				L(-60, 44, -30, 44); L(-14, 44, 14, 44); L(30, 44, 60, 44); break;
			case "fuel":
				f.Rect(-26 * k, -44 * k, 46 * k, 88 * k).Move(-18 * k, 34 * k).Line(-18 * k, 10 * k).Line(12 * k, 10 * k).Line(12 * k, 34 * k).Close();
				// The window is cut out: wind it the other way.
				f.Ops.RemoveRange(f.Ops.Count - 5, 5); f.P.RemoveRange(f.P.Count - 8, 8);
				f.Move(-18 * k, 34 * k).Line(12 * k, 34 * k).Line(12 * k, 10 * k).Line(-18 * k, 10 * k).Close();
				L(22, -18, 38, -6, 38, 26, 48, 26, 48, -14, 34, -34); F(s, -40, -22, -76, 2, -40, 26); break;
			case "beam":
				l.Move(4 * k, 36 * k).Quad(58 * k, 30 * k, 58 * k, 0).Quad(58 * k, -30 * k, 4 * k, -36 * k).Close();
				foreach (int y in new[] { -27, -9, 9, 27 }) L(-60, y, -14, y); break;
			case "belt": Dot(0, -34, 12); F(f, -20, -14, 14, -14, -24, 32); F(f, 21, -6, 26, 46, -18, 46); L(36, -30, -40, 60); break;
			case "brake": f.Append(DashFont.Lamp.Text("BRAKE", 0, 34 * k, .8), Matrix3x2.Identity); Ring(0, 16, 22); L(0, 5, 0, 18); Dot(0, 27, 4); Ears(16, 34); break;
			case "abs": Ring(0, 0, 36); Ears(0, 50); f.Append(DashFont.Lamp.Text("ABS", 0, 0, .6), Matrix3x2.Identity); break;
			case "left": F(f, -52, 0, -4, -40, -4, -17, 46, -17, 46, 17, -4, 17, -4, 40); break;
			case "right": F(f, 52, 0, 4, 40, 4, 17, -46, 17, -46, -17, 4, -17, 4, -40); break;
		}
		return new Icon(f, l, s);
	}
}
