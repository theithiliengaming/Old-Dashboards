using System;
using System.Collections.Generic;
using System.Globalization;
using System.Numerics;

namespace Uplink.Dashes;

/// <summary>
/// Draws a dash. The parts that rarely change (face, backlit print, housing) are handed over as layers with a key, so a host
/// can keep each as a picture and only draw needles, lamps and the display every frame: light on the game's PC.
/// The layers sit at different depths and shift against each other as the view moves, which is what makes it look solid.
/// </summary>
public sealed class DashRenderer
{
	/// <summary>One layer: draw <paramref name="paint"/> (again only when the key changes) shifted by dx, dy at this opacity.</summary>
	public interface IHost { void Layer(string name, string key, double dx, double dy, double opacity, Action<IDashCanvas> paint); IDashCanvas Canvas { get; } }

	private readonly Dictionary<string, DashPath> _shapes = new();

	/// <param name="lookX">Where the driver's head is, -1 to 1 (follows the pointer; 0 is straight on).</param>
	public void Draw(DashEngine e, IHost host, double lookX = 0, double lookY = 0)
	{
		DashDefinition d = e.Dash;
		double cabin = e.Settings.Cabin, lit = e.Lit * e.Settings.Dim;
		string look = d.Id + "|" + cabin.ToString("0.00", CultureInfo.InvariantCulture);
		string print = string.Join(',', e.Setup.Gauges) + e.Setup.Dial + e.SpeedStep.ToString(CultureInfo.InvariantCulture) + e.SpeedUnit + e.Settings.ShipNames;
		double sx = lookX * .16, sy = lookY * .08;
		IDashCanvas c = host.Canvas;

		host.Layer("face", look + print, 0, 0, 1, x => { Face(x, d, cabin); Print(x, e, false, cabin); });
		if (e.Lit > .003) host.Layer("print", d.Id + print + e.Setup.Color, 0, 0, Math.Min(1, lit * 1.1), x => { Spill(x, d, DashSources.Color(e.Setup.Color)); Print(x, e, true, cabin); });

		Moving(c, e, cabin, lit, sx, sy);

		host.Layer("housing", look, -sx * 1.7, -sy * 1.7, 1, x => Housing(x, d, cabin));
		host.Layer("rim", look, -sx * 3.1, -sy * 3.1, 1, x => Rim(x, d, cabin));
	}

	/// <summary>The control under a point (dash units), or null.</summary>
	public static string? Hit(DashDefinition d, double x, double y)
	{
		foreach (ControlSpec k in d.Controls) if (Math.Pow(x - k.X, 2) + Math.Pow(y - k.Y, 2) < Math.Pow(Math.Max(k.R * 1.3, .9), 2)) return k.Does;
		return null;
	}

	// ---- colour ----

	public static uint Hex(string s) => s.Length == 7 && uint.TryParse(s.AsSpan(1), NumberStyles.HexNumber, CultureInfo.InvariantCulture, out uint v) ? 0xFF000000 | v : 0xFF888888;
	private static uint Alpha(uint c, double a) => (c & 0xFFFFFF) | (uint)Math.Clamp(a * 255, 0, 255) << 24;
	private static uint Black(double a) => Alpha(0, a);
	private static uint White(double a) => Alpha(0xFFFFFF, a);
	private static uint Mix(uint a, uint b, double t)
	{
		uint o = 0;
		for (int s = 0; s < 32; s += 8) o |= (uint)Math.Clamp(Math.Round((a >> s & 255) + ((double)(b >> s & 255) - (a >> s & 255)) * t), 0, 255) << s;
		return o;
	}
	/// <summary>A surface under the cabin light: dark at night, slightly over at full.</summary>
	private static uint Under(uint c, double cabin, double k = 1)
	{
		double m = (.16 + cabin * 1.05) * k;
		uint o = c & 0xFF000000;
		for (int s = 0; s < 24; s += 8) o |= (uint)Math.Clamp((c >> s & 255) * m, 0, 255) << s;
		return o;
	}
	private static DashStop Stop(double at, uint c) => new(at, c);
	private DashPath Shape(string key, Action<DashPath> make) { if (!_shapes.TryGetValue(key, out DashPath? p)) { if (_shapes.Count > 400) _shapes.Clear(); p = new DashPath(); make(p); _shapes[key] = p; } return p; }

	// ---- face and print ----

	private static void Face(IDashCanvas c, DashDefinition d, double cabin)
	{
		BoxSpec p = d.Panel;
		DashPath box = new DashPath().Round(p.X - .3, p.Y - .3, p.W + .6, p.H + .6, p.R);
		uint face = Hex(d.Colors.Face);
		c.Fill(box, DashBrush.Along(p.X, p.Y + p.H, p.X + p.W, p.Y, Stop(0, Under(face, cabin, 1.25)), Stop(.45, Under(face, cabin, 1.05)), Stop(1, Under(face, cabin, .8))));
		// The rim shades the top of the panel, and its left side a little.
		c.Fill(box, DashBrush.Down(p.Y + p.H, p.Y + p.H - 1.5, Stop(0, Black(.82)), Stop(.42, Black(.6)), Stop(.6, Black(.16)), Stop(1, Black(0))));
		c.Fill(box, DashBrush.Along(p.X, 0, p.X + 1.6, 0, Stop(0, Black(.6)), Stop(1, Black(0))));
	}

	/// <summary>Green light spilling from the bulbs behind the panel.</summary>
	private static void Spill(IDashCanvas c, DashDefinition d, uint colour)
	{
		void At(double x, double y, double r) => c.Fill(new DashPath().Circle(x, y, r), DashBrush.Glow(x, y, r, Stop(0, Alpha(colour, .15)), Stop(.5, Alpha(colour, .05)), Stop(1, Alpha(colour, 0))));
		foreach (SmallSpec s in d.Small) At(s.X, s.Y + (s.Up ? s.R : -s.R), 3.4);
		At(d.Speed.X, d.Speed.Y, d.Speed.R * 1.2);
		At(d.Dial.X, d.Dial.Y, d.Dial.R * 1.2);
	}

	private static void Print(IDashCanvas c, DashEngine e, bool lit, double cabin)
	{
		DashDefinition d = e.Dash;
		// While lit, the paint itself darkens so the colour comes through clean.
		uint main = lit ? DashSources.Color(e.Setup.Color) : Under(Hex(d.Colors.Print), cabin, .92), second = lit ? 0xFFEEF2F0 : Under(Hex(d.Colors.Second), cabin, .92);
		uint tick = lit ? 0xFFFF7A2A : Under(Hex(d.Colors.Tick), cabin), red = lit ? 0xFFFF2F25 : Under(0xFFCF3328, cabin), yellow = lit ? 0xFFFFD92E : Under(0xFFD8B52C, cabin);

		// Everything goes through these two, so a lit line gets its halo first.
		void Line(DashPath p, uint col, double w) { if (lit) { c.Stroke(p, Alpha(col, .10), w + .34, true); c.Stroke(p, Alpha(col, .16), w + .14, true); } c.Stroke(p, col, w); }
		void Fill(DashPath p, uint col) { if (lit) { c.Stroke(p, Alpha(col, .07), .3, true); c.Stroke(p, Alpha(col, .12), .13, true); } c.Fill(p, DashBrush.Solid(col)); }
		void Text(string s, double x, double y, double size, uint col, int align = 0) => Fill(DashFont.Dial.Text(s, x, y, size, align), col);
		static (double X, double Y) At(double x, double y, double r, double a) => (x + r * Math.Cos(a * Math.PI / 180), y + r * Math.Sin(a * Math.PI / 180));
		DashPath Mark(double x, double y, double r0, double r1, double a) { var (ax, ay) = At(x, y, r0, a); var (bx, by) = At(x, y, r1, a); return new DashPath().Move(ax, ay).Line(bx, by); }

		void Scale(DialSpec s, double max, double step, double minor, Func<double, string> name, double gap, Func<string, double> size)
		{
			Line(new DashPath().Arc(s.X, s.Y, s.R, s.From, s.To), main, .055);
			DashPath small = new(), big = new();
			for (int i = 0; i * minor <= max + 1e-6; i++)
			{
				double v = i * minor, a = s.From + (s.To - s.From) * v / max;
				bool major = Math.Abs(v / step - Math.Round(v / step)) < 1e-6;
				(major ? big : small).Append(Mark(s.X, s.Y, s.R, s.R - (major ? .42 : .27), a), Matrix3x2.Identity);
				if (!major) continue;
				string t = name(v);
				var (x, y) = At(0, 0, s.R + gap, a);
				Text(t, s.X + x * (1.03 + t.Length * .015), s.Y + y, size(t), main);
			}
			Line(small, main, .06);
			Line(big, tick, .13);
		}

		// Speedometer, with km/h inside.
		DialSpec sp = d.Speed;
		double u = sp.R / 4.25, st = e.SpeedStep, top = st * 9;
		bool light = e.SpeedUnit == "C";
		Scale(sp, top, st, st / 2, v => light ? v == 0 ? "0" : v.ToString(".0", CultureInfo.InvariantCulture) : v.ToString("0", CultureInfo.InvariantCulture), .62 * u, t => (t.Length switch { <= 2 => .5, 3 => .42, 4 => .36, _ => .32 }) * u);
		if (!light)
		{
			double ratio = e.SpeedUnit == "MPH" ? 1.609344 : 3.6, inner = 20000;
			foreach (double q in new double[] { 10, 20, 50, 100, 200, 500, 1000, 2000, 5000, 10000 }) if (top * ratio / q <= 7.5) { inner = q; break; }
			DashPath marks = new();
			for (int i = 0; i * inner / 2 <= top * ratio; i++)
			{
				double v = i * inner / 2, a = sp.From + (sp.To - sp.From) * v / ratio / top;
				marks.Append(Mark(sp.X, sp.Y, 3.42 * u, 3.2 * u, a), Matrix3x2.Identity);
				if (i == 0 || i % 2 != 0 || v >= top * ratio - inner * .4) continue;
				var (x, y) = At(0, 0, 2.72 * u, a);
				Text(v.ToString("0", CultureInfo.InvariantCulture), sp.X + x * 1.03, sp.Y + y, (v >= 1000 ? .22 : .27) * u, second);
			}
			Line(marks, second, .06);
		}
		Text(e.SpeedUnit, sp.X, sp.Y + 1.75 * u, .48 * u, main);
		Text(light ? "x LIGHT" : "km/h", sp.X, sp.Y + 1.18 * u, (light ? .26 : .32) * u, second);

		// The big right-hand dial.
		DialSpec dl = d.Dial;
		DialSource src = e.Dial;
		double k = dl.R / 3.25;
		if (dl.R > 0)
		{
			double A(double v) => dl.From + (dl.To - dl.From) * v / src.Max;
			Scale(dl, src.Max, src.Step, src.Minor, v => v.ToString("0.#", CultureInfo.InvariantCulture), .5 * k, _ => .42 * k);
			Line(new DashPath().Arc(dl.X, dl.Y, dl.R - .2, A(src.Yellow.Item1), A(src.Yellow.Item2)), yellow, .16);
			Line(new DashPath().Arc(dl.X, dl.Y, dl.R - .2, A(src.Red.Item1), A(src.Red.Item2)), red, .16);
			Text(src.Title, dl.X, dl.Y + 1.35 * k, .36 * k, main);
			for (int i = 0; i < src.Lines.Length; i++) Text(src.Lines[i], dl.X, dl.Y - (1.75 + i * .46) * k, (i == 0 ? .34 : .27) * k, second);
		}

		// Small gauges.
		for (int i = 0; i < d.Small.Count; i++)
		{
			SmallSpec s = d.Small[i];
			GaugeSource g = e.Gauge(i);
			double z = s.R / 4.2, dir = s.Up ? 1 : -1, r = s.R;
			double A(double v) => DashEngine.Angle(s, v);
			DashPath M(double r0, double r1, double v) => Mark(s.X, s.Y, r0, r1, A(v));
			Line(new DashPath().Arc(s.X, s.Y, r, A(0), A(1)), main, .05);
			Line(M(r - .08 * z, r + .36 * z, 0), g.RedLow ? red : main, .3 * z);
			Line(M(r - .08 * z, r + .36 * z, 1), g.RedHigh ? red : main, .3 * z);
			if (g.Face is "oil" or "volt" or "temp")
			{
				Fill(DashFont.Dial.Curved("NORMAL", s.X, s.Y, r - .34 * z, s.Up ? 90 : 270, .3 * z, s.Up), main);
				foreach (double v in new[] { .2, .8 }) Line(M(r - .5 * z, r, v), main, .05);
			}
			else foreach (double v in new[] { .25, .5, .75 }) Line(M(r - (v == .5 ? .5 : .32) * z, r, v), main, .1 * z);
			double ly = s.Y + dir * 2.75 * z, iy = s.Y + dir * 2.6 * z;
			Text(g.Low, s.X - 2.38 * z, ly, .52 * z, main);
			Text(g.High, s.X + 2.38 * z, ly, .52 * z, main);
			if (g.Face != null && !e.Settings.ShipNames)
			{
				DashIcons.Icon ic = DashIcons.Get(g.Face);
				Matrix3x2 m = Matrix3x2.CreateScale((float)(.52 * z)) * Matrix3x2.CreateTranslation((float)s.X, (float)iy);
				c.Push(m);
				c.Fill(ic.Fill, DashBrush.Solid(second)); c.Stroke(ic.Lines, second, .16, true); c.Fill(ic.Second, DashBrush.Solid(tick));
				c.Pop();
			}
			else Text(g.Word, s.X, iy, .37 * z, second);
		}
		foreach (ControlSpec q in d.Controls) if (q.Label.Length > 0) Text(q.Label, q.X, q.LabelY, .27, q.Knob ? second : main);
	}

	// ---- what moves ----

	private void Moving(IDashCanvas c, DashEngine e, double cabin, double lit, double sx, double sy)
	{
		DashDefinition d = e.Dash;
		uint back = DashSources.Color(e.Setup.Color);
		Display(c, e, cabin, lit, back);
		Shifter(c, e, cabin, lit, back);
		if (e.Note.Length > 0 && d.Note.W > 0) c.Fill(DashFont.Dial.Text(e.Note, d.Note.X, d.Note.Y, .31), DashBrush.Solid(0xFFFFA31A));
		foreach (LampSpec l in d.Lamps) Lamp(c, e, l, cabin, sx, sy);
		foreach (ControlSpec k in d.Controls) Control(c, e, k, cabin, lit, back, sx, sy);
		for (int i = 0; i < d.Small.Count; i++) { SmallSpec s = d.Small[i]; Needle(c, d, s.X, s.Y, s.R * .9, .095 * s.R / 3.44, .6 * s.R / 3.44, DashEngine.Angle(s, e.SmallNeedles[i].At) + e.SmallNeedles[i].Shiver, cabin, lit, sx, sy, back); }
		Needle(c, d, d.Speed.X, d.Speed.Y, d.Speed.R * .906, .13, .78 * d.Speed.R / 4.25, DashEngine.Angle(d.Speed, e.SpeedNeedle.At) + e.SpeedNeedle.Shiver, cabin, lit, sx, sy, back);
		if (d.Dial.R > 0) Needle(c, d, d.Dial.X, d.Dial.Y, d.Dial.R * .908, .12, .66 * d.Dial.R / 3.25, DashEngine.Angle(d.Dial, e.DialNeedle.At) + e.DialNeedle.Shiver, cabin, lit, sx, sy, back);
	}

	private void Needle(IDashCanvas c, DashDefinition d, double x, double y, double len, double w, double hub, double angle, double cabin, double lit, double sx, double sy, uint back)
	{
		DashPath arm = Shape($"n{len:0.###}|{w}", p => p.Poly(-len * .16, -w, len * .94, -w * .34, len, 0, len * .94, w * .34, -len * .16, w).Close());
		DashPath half = Shape($"h{len:0.###}|{w}", p => p.Poly(-len * .16, 0, len, 0, len * .94, w * .34, -len * .16, w).Close());
		Matrix3x2 At(double dx, double dy) => Matrix3x2.CreateRotation((float)(angle * Math.PI / 180)) * Matrix3x2.CreateTranslation((float)(x + dx), (float)(y + dy));
		// Shadow on the face, down and right of the arm; it slides as the view moves because the arm stands off the face.
		double depth = .10 + cabin * .5;
		c.Push(At(.17, -.24)); c.Stroke(arm, Black(depth * .35), .16, true); c.Fill(arm, DashBrush.Solid(Black(depth * .8))); c.Pop();
		c.Fill(new DashPath().Circle(x + .16, y - .24, hub * 1.1), DashBrush.Glow(x + .16, y - .24, hub * 1.35, Stop(0, Black(depth)), Stop(.6, Black(depth * .9)), Stop(1, Black(0))));
		double lx = -sx * .55, ly = -sy * .55;
		uint ink = Hex(d.Colors.Needle), body = Mix(Under(ink, cabin, .98), ink, Math.Min(1, lit * .55));
		c.Push(At(lx, ly)); c.Fill(arm, DashBrush.Solid(Mix(body, 0xFF000000, .16))); c.Fill(half, DashBrush.Solid(body)); c.Pop();
		// Hub: a dark dome with a soft highlight, and a little green from below when lit.
		double hx = x - sx * .95, hy = y - sy * .95;
		uint dome = Under(0xFF2C2E30, cabin, 1.25);
		c.Fill(new DashPath().Circle(hx, hy, hub), DashBrush.Glow(hx - hub * .3, hy + hub * .4, hub * 1.5, Stop(0, Mix(dome, 0xFFFFFFFF, .10 + cabin * .16)), Stop(.35, dome), Stop(1, Under(0xFF0A0B0B, cabin, 1.2))));
		if (lit > .02) c.Fill(new DashPath().Circle(hx, hy, hub * .8), DashBrush.Glow(hx, hy - hub * .1, hub * .8, Stop(0, Alpha(back, lit * .16)), Stop(1, Alpha(back, 0))));
		c.Stroke(new DashPath().Circle(hx, hy, hub), Black(.5), .04);
	}

	private void Lamp(IDashCanvas c, DashEngine e, LampSpec l, double cabin, double sx, double sy)
	{
		double glow = e.LampGlow.GetValueOrDefault(l.Id), x = l.X, y = l.Y;
		uint colour = Hex(l.Color), dark = Under(0xFF4A4E52, cabin, .95);
		bool pad = l.PadW > 0;
		if (pad)
		{
			// A raised block: its front shifts more than its foot, so you see a side as the view moves.
			DashPath foot = Shape($"p{l.PadW}|{l.PadH}", p => p.Round(-l.PadW / 2, -l.PadH / 2, l.PadW, l.PadH, .28));
			DashPath front = Shape($"q{l.PadW}|{l.PadH}", p => p.Round(-l.PadW / 2 + .06, -l.PadH / 2 + .06, l.PadW - .12, l.PadH - .12, .24));
			void Put(double dx, double dy, DashPath p, DashBrush b) { c.Push(Matrix3x2.CreateTranslation((float)(x + dx), (float)(y + dy))); c.Fill(p, b); c.Pop(); }
			Put(.16, -.24, foot, DashBrush.Solid(Black(.35 + cabin * .2)));
			Put(.04, -.08, foot, DashBrush.Solid(Mix(Under(0xFF0E0F10, cabin, 1.2), colour, glow * .25)));
			x -= sx * .8; y -= sy * .8;
			uint hi = Mix(Under(0xFF303437, cabin, 1.15), Mix(colour, 0xFF000000, .32), glow), lo = Mix(Under(0xFF1D2022, cabin, 1.1), Mix(colour, 0xFF000000, .52), glow);
			Put(x - l.X, y - l.Y, front, DashBrush.Down(l.PadH / 2, -l.PadH / 2, Stop(0, Mix(hi, 0xFFFFFFFF, .08 * cabin)), Stop(.12, hi), Stop(1, lo)));
			c.Push(Matrix3x2.CreateTranslation((float)x, (float)y));
			c.Stroke(front, White(.05 + cabin * .06 + glow * .05), .04);
			if (glow > .01) c.Fill(front, DashBrush.Glow(0, 0, l.PadW * .62, Stop(0, Alpha(Mix(colour, 0xFFFFFFFF, .25), glow * .5)), Stop(1, Alpha(colour, 0))));
			c.Pop();
		}
		else if (glow > .01) c.Fill(new DashPath().Circle(x, y, l.Size * 1.05), DashBrush.Glow(x, y, l.Size * 1.05, Stop(0, Alpha(colour, glow * .26)), Stop(.45, Alpha(colour, glow * .09)), Stop(1, Alpha(colour, 0))));
		uint ink = Mix(dark, Mix(colour, 0xFFFFFFFF, pad ? .82 : .14), glow);
		string words = e.Settings.ShipNames ? DashSources.Lamp(e.LampSourceOf(l)).Ship : l.Text;
		c.Push(Matrix3x2.CreateScale((float)(l.Size * .375)) * Matrix3x2.CreateTranslation((float)x, (float)y));
		if (!e.Settings.ShipNames && l.Icon.Length > 0)
		{
			DashIcons.Icon ic = DashIcons.Get(l.Icon);
			c.Fill(ic.Fill, DashBrush.Solid(ink));
			c.Stroke(ic.Lines, ink, .16, true);
		}
		else c.Fill(Shape("w" + words, p =>
		{
			string[] lines = words.Split('|');
			double size = lines.Length > 1 ? 1.1 : 1.35;
			foreach (string s in lines) size = Math.Min(size, 3.95 / Math.Max(.01, DashFont.Lamp.Width(s, 1)));
			for (int i = 0; i < lines.Length; i++) p.Append(DashFont.Lamp.Text(lines[i], 0, ((lines.Length - 1) / 2.0 - i) * size * 1.0, size), Matrix3x2.Identity);
		}), DashBrush.Solid(ink));
		c.Pop();
	}

	private void Control(IDashCanvas c, DashEngine e, ControlSpec k, double cabin, double lit, uint back, double sx, double sy)
	{
		bool isLight = k.Does == "light", pressed = e.Pressed.GetValueOrDefault(k.Does) > 0;
		double height = k.Knob ? isLight ? e.LightOn ? 2.2 : 1.0 : 1.6 : pressed ? .5 : 1.0, r = k.R;
		if (k.Knob)
		{
			uint metal = Under(0xFFA2A8AC, cabin, .95);
			c.Stroke(new DashPath().Circle(k.X, k.Y, r * 1.2), Under(0xFF4A4E51, cabin), .24);
			c.Stroke(new DashPath().Arc(k.X, k.Y, r * 1.2, 25, 165), metal, .1);
		}
		double x = k.X - sx * height, y = k.Y - sy * height, off = height * .11;
		c.Fill(new DashPath().Circle(k.X + off * 1.3, k.Y - off * 2, r * 1.12), DashBrush.Glow(k.X + off * 1.3, k.Y - off * 2, r * 1.12, Stop(0, Black(.65)), Stop(.7, Black(.5)), Stop(1, Black(0))));
		uint side = Under(0xFF121314, cabin, 1.2), cap = Under(0xFF2A2C2E, cabin, 1.2);
		c.Fill(new DashPath().Circle(k.X, k.Y, r), DashBrush.Solid(side));
		c.Fill(new DashPath().Circle(x, y, r), DashBrush.Along(x - r, y + r, x + r, y - r, Stop(0, Mix(cap, 0xFFFFFFFF, .06 + cabin * .16)), Stop(.4, cap), Stop(1, side)));
		c.Fill(new DashPath().Circle(x, y, r * .8), DashBrush.Along(x - r, y + r, x + r, y - r, Stop(0, side), Stop(.6, cap), Stop(1, Mix(cap, 0xFFFFFFFF, .05 + cabin * .06))));
		if (!k.Knob) return;
		uint ink = Mix(Under(0xFFE6EBE8, cabin, .9), 0xFFE6EBE8, lit * .5);
		if (isLight)
		{
			DashIcons.Icon ic = DashIcons.Get("beam");
			c.Push(Matrix3x2.CreateScale((float)(r * .5)) * Matrix3x2.CreateTranslation((float)x, (float)y)); c.Stroke(ic.Lines, ink, .17, true); c.Pop();
		}
		else if (k.Does == "dim")
		{
			double a = (90 + (.5 - e.Settings.Dim) * 252) * Math.PI / 180;
			c.Stroke(new DashPath().Move(x + r * .34 * Math.Cos(a), y + r * .34 * Math.Sin(a)).Line(x + r * .74 * Math.Cos(a), y + r * .74 * Math.Sin(a)), ink, .16, true);
		}
	}

	private static readonly Dictionary<char, string> Segments = new() { ['0'] = "abcdef", ['1'] = "bc", ['2'] = "abged", ['3'] = "abgcd", ['4'] = "fgbc", ['5'] = "afgcd", ['6'] = "afgedc", ['7'] = "abc", ['8'] = "abcdefg", ['9'] = "abcdfg", ['-'] = "g" };

	private void Display(IDashCanvas c, DashEngine e, double cabin, double lit, uint back)
	{
		BoxSpec b = e.Dash.Display;
		if (b.W <= 0) return;
		double x0 = b.X - b.W / 2, y0 = b.Y - b.H / 2, h = b.H;
		c.Fill(Shape("d0" + e.Dash.Id, p => p.Round(x0 - .16, y0 - .14, b.W + .32, h + .28, .14)), DashBrush.Solid(Under(0xFF0C0D0E, cabin, 1.1)));
		uint glass = Mix(Under(0xFF8B9A86, cabin, .9), Mix(back, 0xFFFFFFFF, .14), Math.Min(1, lit * 1.05));
		DashPath box = Shape("d1" + e.Dash.Id, p => p.Rect(x0, y0, b.W, h));
		c.Fill(box, DashBrush.Solid(glass));
		c.Fill(box, DashBrush.Down(y0 + h, y0, Stop(0, Black(.26)), Stop(.3, Black(0)), Stop(1, Black(0))));
		uint ink = 0xFF0D1A14;
		string[] t = e.DisplayText();
		if (t[0].Length == 0) { c.Fill(DashFont.Dial.Text(t[1], b.X, b.Y, Math.Min(h * .36, b.W * .9 / Math.Max(1, DashFont.Dial.Width(t[1], 1)))), DashBrush.Solid(ink)); return; }
		c.Fill(DashFont.Dial.Text(t[0], x0 + h * .12, y0 + h * .83, h * .2, -1), DashBrush.Solid(ink));
		c.Fill(DashFont.Lamp.Text(t[2], x0 + b.W - h * .13, y0 + h * .31, h * (t[2].Length > 2 ? .32 : .42), 1), DashBrush.Solid(ink));
		// Seven-segment digits from the right, with the unlit segments just showing.
		DashPath on = new(), faint = new();
		double dh = h * .58, w = dh * .56, q = dh * .13, step = w + dh * .2, right = x0 + b.W - h * .95, yb = y0 + h * .15;
		for (int i = t[1].Length - 1; i >= 0; i--)
		{
			char ch = t[1][i];
			if (ch is '.' or ':')
			{
				right -= q * 1.5;
				on.Rect(right - q * .1, yb, q, q);
				if (ch == ':') on.Rect(right - q * .1, yb + dh * .57, q, q);
				right -= q * .4;
				continue;
			}
			right -= w;
			Segments.TryGetValue(ch, out string? seg);
			void Bar(char s, double x, double y, double bw, double bh) => (seg != null && seg.Contains(s) ? on : faint).Rect(right + x, yb + y, bw, bh);
			double hw = w - q * 1.2, hv = dh / 2 - q * .7;
			Bar('a', q * .6, dh - q, hw, q); Bar('g', q * .6, (dh - q) / 2, hw, q); Bar('d', q * .6, 0, hw, q);
			Bar('f', 0, dh / 2 + q * .2, q, hv); Bar('b', w - q, dh / 2 + q * .2, q, hv); Bar('e', 0, q * .5, q, hv); Bar('c', w - q, q * .5, q, hv);
			right -= step - w;
		}
		c.Fill(faint, DashBrush.Solid(Alpha(ink, .07)));
		c.Fill(on, DashBrush.Solid(ink));
	}

	private void Shifter(IDashCanvas c, DashEngine e, double cabin, double lit, uint back)
	{
		BoxSpec b = e.Dash.Selector;
		if (b.W <= 0) return;
		IReadOnlyList<string> names = e.SelectorNames;
		bool words = e.Settings.ShipNames;
		c.Fill(Shape("s" + e.Dash.Id, p => p.Round(b.X - b.W / 2, b.Y - b.H / 2, b.W, b.H, .1)), DashBrush.Solid(Under(0xFF0A0B0B, cabin, 1.1)));
		double cell = b.W / names.Count;
		for (int i = 0; i < names.Count; i++)
		{
			double x = b.X - b.W / 2 + cell * (i + .5);
			bool sel = i == e.SelectorPlace;
			if (sel)
			{
				double hw = words ? cell * .47 : b.H * .4;
				c.Fill(new DashPath().Round(x - hw, b.Y - b.H * .42, hw * 2, b.H * .84, .12), DashBrush.Solid(Mix(Under(0xFFFF7424, cabin, .95), 0xFFFF7424, e.Now.Power ? 1 : lit)));
			}
			uint ink = sel ? 0xFFFFF6EC : Mix(Under(0xFFCFD6D2, cabin, .92), back, Math.Min(1, lit * 1.1));
			c.Fill(words ? DashFont.Lamp.Text(names[i], x, b.Y, b.H * .44) : DashFont.Dial.Text(names[i], x, b.Y, b.H * .6), DashBrush.Solid(ink));
		}
	}

	// ---- housing ----

	private static void Housing(IDashCanvas c, DashDefinition d, double cabin)
	{
		BoxSpec o = d.Bezel, p = d.Panel;
		uint col = Hex(d.Colors.Bezel);
		// The glass: a faint streak of reflected light.
		DashPath glass = new DashPath().Round(p.X, p.Y, p.W, p.H, p.R);
		double a = .02 + cabin * .05;
		c.Fill(glass, DashBrush.Along(p.X + p.W * .1, p.Y + p.H, p.X + p.W * .42, p.Y, Stop(0, White(0)), Stop(.2, White(a)), Stop(.34, White(a * .25)), Stop(.36, White(a * .7)), Stop(.5, White(0)), Stop(1, White(0))));
		// Inner wall of the opening: dark on top, catching light on the lower edge.
		DashPath wall = new DashPath().Round(p.X - .1, p.Y - .1, p.W + .2, p.H + .2, p.R).Round(p.X + .22, p.Y + .16, p.W - .44, p.H - .5, p.R * .8, 0, true);
		c.Fill(wall, DashBrush.Down(p.Y + p.H, p.Y, Stop(0, Under(0xFF050606, cabin)), Stop(.7, Under(0xFF101112, cabin, 1.1)), Stop(1, Under(0xFF34373A, cabin, 1.1))));
		DashPath ring = new DashPath().Round(o.X, o.Y, o.W, o.H, o.R).Round(p.X, p.Y, p.W, p.H, p.R, 0, true);
		c.Fill(ring, DashBrush.Down(o.Y + o.H, o.Y, Stop(0, Under(col, cabin, .55)), Stop(.12, Under(col, cabin, .95)), Stop(1, Under(col, cabin, 1.15))));
		c.Stroke(new DashPath().Round(p.X - .05, p.Y - .05, p.W + .1, p.H + .1, p.R), White(.03 + cabin * .10), .07);
		c.Stroke(new DashPath().Round(p.X + .02, p.Y + .02, p.W - .04, p.H - .04, p.R), Black(.6), .06);
	}

	private static void Rim(IDashCanvas c, DashDefinition d, double cabin)
	{
		BoxSpec o = d.Bezel;
		uint col = Hex(d.Colors.Rim);
		double w = d.Width, h = d.Height - d.Arch, x = o.X + o.W / 2 - w / 2, y = o.Y + o.H / 2 - h / 2, t = Math.Min(o.X - x, o.Y - y) + .12, r = o.R + t * .7;
		// Shadow the rim drops onto the bezel.
		for (int i = 0; i < 6; i++) { double q = t + i * .16; c.Fill(new DashPath().Round(x + .3, y + .3, w - .6, h - .6, r, d.Arch).Round(x + q, y + q * .8, w - 2 * q, h - q * .8 - q - i * .05, r - t * .5, d.Arch * .9, true), DashBrush.Solid(Black(.13))); }
		DashPath ring = new DashPath().Round(x, y, w, h, r, d.Arch).Round(x + t, y + t, w - 2 * t, h - 2 * t, r - t * .5, d.Arch * .9, true);
		c.Fill(ring, DashBrush.Down(y + h + d.Arch, y, Stop(0, Under(col, cabin, 1.22)), Stop(.10, Under(col, cabin, 1.0)), Stop(.5, Under(col, cabin, .72)), Stop(.93, Under(col, cabin, .85)), Stop(1, Under(col, cabin, .5))));
		// Vinyl grain: the same scatter every time.
		var rnd = new Random(1994);
		DashPath up = new(), down = new();
		c.PushClip(ring);
		for (int i = 0; i < 1500; i++)
		{
			bool side = rnd.NextDouble() < h / (w + h);
			double gx = side ? (rnd.Next(2) == 0 ? x + rnd.NextDouble() * t : x + w - rnd.NextDouble() * t) : x + rnd.NextDouble() * w;
			double gy = side ? y + rnd.NextDouble() * h : rnd.Next(2) == 0 ? y + rnd.NextDouble() * t : y + h + d.Arch - rnd.NextDouble() * (t + d.Arch);
			double g = .04 + rnd.NextDouble() * .05;
			up.Circle(gx, gy, g); down.Circle(gx + .025, gy - .035, g);
		}
		c.Fill(down, DashBrush.Solid(Black(.20)));
		c.Fill(up, DashBrush.Solid(White(.012 + cabin * .03)));
		c.Pop();
		// Rounded edges: light along the top, dark underneath and inside.
		c.Stroke(new DashPath().Round(x + .1, y + .1, w - .2, h - .2, r - .1, d.Arch), White(.02 + cabin * .07), .16);
		c.Stroke(new DashPath().Round(x + t + .02, y + t + .02, w - 2 * t - .04, h - 2 * t - .04, r - t * .5, d.Arch * .9), Black(.55), .12);
	}
}
