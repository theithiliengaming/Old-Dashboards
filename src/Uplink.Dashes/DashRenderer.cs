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
		string print = string.Join(',', e.Setup.Gauges) + e.Setup.Dial + e.SpeedStep.ToString(CultureInfo.InvariantCulture) + e.SpeedUnit + e.Settings.ShipNames + e.ShowsGBall;
		double sx = lookX * .16, sy = lookY * .08;
		IDashCanvas c = host.Canvas;

		host.Layer("face", look + print, 0, 0, 1, x => { Face(x, e, cabin); Print(x, e, false, cabin); });
		if (e.Lit > .003) host.Layer("print", d.Id + print + e.Setup.Color, 0, 0, Math.Min(1, lit * 1.1), x => { Spill(x, d, DashSources.Color(e.Setup.Color)); Print(x, e, true, cabin); });

		Moving(c, e, cabin, lit, sx, sy);

		host.Layer("housing", look, -sx * 1.7, -sy * 1.7, 1, x => Housing(x, d, cabin));
		// What's mounted on the housing itself, beside the pockets.
		foreach (LampSpec l in d.Lamps) if (!Inside(d, l.X, l.Y)) Lamp(c, e, l, cabin, sx * 1.7, sy * 1.7);
		foreach (ControlSpec k in d.Controls) if (!Inside(d, k.X, k.Y)) Control(c, e, k, cabin, lit, DashSources.Color(e.Setup.Color), sx, sy);
		host.Layer("rim", look, -sx * 3.1, -sy * 3.1, 1, x => Rim(x, d, cabin));
	}

	private static bool Inside(DashDefinition d, double x, double y)
	{
		foreach (BoxSpec p in Openings(d)) if (x >= p.X && x <= p.X + p.W && y >= p.Y && y <= p.Y + p.H) return true;
		return false;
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

	/// <summary>The openings you look through: the pockets, or the one panel.</summary>
	private static IEnumerable<BoxSpec> Openings(DashDefinition d) => d.Pockets.Count > 0 ? d.Pockets : new[] { d.Panel };
	private static DashFont Font(DashDefinition d) => d.Lettering == "slim" ? DashFont.Slim : DashFont.Dial;

	private static void Face(IDashCanvas c, DashEngine e, double cabin)
	{
		DashDefinition d = e.Dash;
		foreach (BoxSpec p in Openings(d)) Backing(c, d, p, cabin);
		uint face = Hex(d.Colors.Face), trim = Under(Hex(d.Colors.Trim), cabin, .95);
		// A sunk slot: dark, shaded by its top edge, catching a little light below.
		void Slot(double x, double y, double w, double h, double r)
		{
			c.Fill(new DashPath().Round(x - w / 2, y - h / 2, w, h, r), DashBrush.Down(y + h / 2, y - h / 2, Stop(0, Under(0xFF030303, cabin)), Stop(.3, Under(face, cabin, .55)), Stop(1, Under(face, cabin, .75))));
			c.Stroke(new DashPath().Round(x - w / 2, y - h / 2, w, h, r), Black(.55), .07);
			c.Stroke(new DashPath().Move(x - w / 2 + r, y - h / 2 - .03).Line(x + w / 2 - r, y - h / 2 - .03), White(.03 + cabin * .1), .05);
		}
		foreach (SmallSpec s in d.Small) if (s.Slot.W > 0) Slot(s.Slot.X, s.Slot.Y, s.Slot.W, s.Slot.H, s.Slot.R);
		void Plate(double x, double y, double w, double h, double r)
		{
			c.Fill(new DashPath().Round(x - w / 2 + .1, y - h / 2 - .18, w, h, r), DashBrush.Solid(Black(.5)));
			c.Fill(new DashPath().Round(x - w / 2, y - h / 2, w, h, r), DashBrush.Along(x - w / 2, y + h / 2, x + w / 2, y - h / 2, Stop(0, Under(face, cabin, 1.7)), Stop(1, Under(face, cabin, 1.1))));
			Trim(c, x, y, w, h, r, .17, trim);
		}
		if (d.Speed.Plate > 0) Plate(d.Speed.X, d.Speed.Y, d.Speed.Plate, d.Speed.Plate, .3);
		if (d.Dial.Plate > 0 && d.Dial.R > 0 && !e.ShowsHorizon) Plate(d.Dial.X, d.Dial.Y, d.Dial.Plate, d.Dial.Plate, .3);
		if (d.Center.W > 0)
		{
			Plate(d.Center.X, d.Center.Y, d.Center.W, d.Center.H, d.Center.R);
			if (!e.ShowsGBall) c.Stroke(new DashPath().Circle(d.Center.X, d.Center.Y, d.Center.W * .2), trim, .16);
		}
	}

	/// <summary>A metal frame: bright on top, darker below, with a dark line inside it.</summary>
	private static void Trim(IDashCanvas c, double x, double y, double w, double h, double r, double t, uint metal)
	{
		DashPath ring = new DashPath().Round(x - w / 2, y - h / 2, w, h, r).Round(x - w / 2 + t, y - h / 2 + t, w - 2 * t, h - 2 * t, Math.Max(.05, r - t), 0, true);
		c.Fill(ring, DashBrush.Along(x - w / 2, y + h / 2, x + w / 2, y - h / 2, Stop(0, Mix(metal, 0xFFFFFFFF, .18)), Stop(.35, metal), Stop(.6, Mix(metal, 0xFF000000, .35)), Stop(1, Mix(metal, 0xFFFFFFFF, .05))));
		c.Stroke(new DashPath().Round(x - w / 2 + t, y - h / 2 + t, w - 2 * t, h - 2 * t, Math.Max(.05, r - t)), Black(.5), .05);
	}

	private static void Backing(IDashCanvas c, DashDefinition d, BoxSpec p, double cabin)
	{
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
		foreach (SmallSpec s in d.Small) if (s.Slot.W > 0) At(s.Slot.X, s.Slot.Y, 2.6); else At(s.X, s.Y + (s.Up ? s.R : -s.R), 3.4);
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
		DashFont font = Font(d);
		void Text(string s, double x, double y, double size, uint col, int align = 0) => Fill(font.Text(s, x, y, size, align), col);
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

		// A square dial: the marks point at the needle's pivot but line up on a box around it.
		void Boxed(DialSpec s, double max, double step, double minor, Func<double, string> name, string title, string[] more, (double From, double To) yellowAt, (double From, double To) redAt)
		{
			DashPath plain = new(), heavy = new(), warm = new(), hot = new();
			for (int i = 0; i * minor <= max + 1e-6; i++)
			{
				double v = i * minor, a = s.From + (s.To - s.From) * v / max;
				bool major = Math.Abs(v / step - Math.Round(v / step)) < 1e-6;
				double far = Edge(s, a, 0), near = Edge(s, a, major ? -.72 : -.52);
				DashPath into = v >= redAt.From - 1e-6 && redAt.To > redAt.From ? hot : v >= yellowAt.From - 1e-6 && yellowAt.To > yellowAt.From ? warm : major ? heavy : plain;
				into.Append(Mark(s.X, s.Y, near, far, a), Matrix3x2.Identity);
				if (!major) continue;
				string t = name(v);
				double size = t.Length switch { <= 2 => 1.14, 3 => 1.04, _ => .88 }, wide = font.Width(t, size) / 2;
				// Numbers stand clear of the marks by the same gap, whatever their width.
				double ca = Math.Cos(a * Math.PI / 180), sa = Math.Sin(a * Math.PI / 180), hw = s.W / 2 + .34 + wide, hh = s.H / 2 + .34 + size * .42;
				double r = Math.Min(Math.Abs(ca) < 1e-6 ? 1e9 : hw / Math.Abs(ca), Math.Abs(sa) < 1e-6 ? 1e9 : hh / Math.Abs(sa));
				Text(t, s.X + r * ca, s.Y + r * sa, size, main);
			}
			Line(plain, main, .10); Line(heavy, main, .17); Line(warm, yellow, .14); Line(hot, red, .14);
			Text(title, s.X, s.Y + s.H / 2 - 1.34, .72, main);
			for (int i = 0; i < more.Length; i++) Text(more[i], s.X, s.Y + s.H / 2 - 2.05 - i * .6, .46, second);
		}

		string Plain(double v) => v.ToString("0", CultureInfo.InvariantCulture);
		string Number(double v) => e.SpeedUnit != "C" ? Plain(v) : v < 1e-9 ? "0" : v.ToString(".0#", CultureInfo.InvariantCulture);

		// Speedometer, with km/h inside.
		DialSpec sp = d.Speed;
		double u = sp.R / 4.25, st = e.SpeedStep, top = st * sp.Steps;
		bool light = e.SpeedUnit == "C";
		if (sp.Square) Boxed(sp, top, st, st / sp.Minors, Number, light ? "x LIGHT" : e.SpeedUnit, Array.Empty<string>(), (0, 0), (0, 0));
		else Scale(sp, top, st, st / sp.Minors, v => light ? v == 0 ? "0" : v.ToString(".0", CultureInfo.InvariantCulture) : v.ToString("0", CultureInfo.InvariantCulture), .62 * u, t => (t.Length switch { <= 2 => .5, 3 => .42, 4 => .36, _ => .32 }) * u);
		if (!light && !sp.Square)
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
		if (!sp.Square) Text(e.SpeedUnit, sp.X, sp.Y + 1.75 * u, .48 * u, main);
		if (!sp.Square) Text(light ? "x LIGHT" : "km/h", sp.X, sp.Y + 1.18 * u, (light ? .26 : .32) * u, second);

		// The big right-hand dial.
		DialSpec dl = d.Dial;
		DialSource src = e.Dial;
		double k = dl.R / 3.25;
		if (e.ShowsHorizon) HorizonPrint(d, main, Line);
		else if (dl.R > 0 && dl.Square)
		{
			double by = e.Setup.Dial == "rpm" ? d.Engine.Print : 1;
			Boxed(dl, src.Max, src.Step, src.Minor, v => (v * by).ToString("0.#", CultureInfo.InvariantCulture), src.Title, src.Lines, src.Yellow, src.Red);
		}
		else if (dl.R > 0)
		{
			double A(double v) => dl.From + (dl.To - dl.From) * v / src.Max;
			Scale(dl, src.Max, src.Step, src.Minor, v => v.ToString("0.#", CultureInfo.InvariantCulture), .5 * k, _ => .42 * k);
			Line(new DashPath().Arc(dl.X, dl.Y, dl.R - .2, A(src.Yellow.Item1), A(src.Yellow.Item2)), yellow, .16);
			Line(new DashPath().Arc(dl.X, dl.Y, dl.R - .2, A(src.Red.Item1), A(src.Red.Item2)), red, .16);
			Text(src.Title, dl.X, dl.Y + 1.35 * k, .36 * k, main);
			for (int i = 0; i < src.Lines.Length; i++) Text(src.Lines[i], dl.X, dl.Y - (1.75 + i * .46) * k, (i == 0 ? .34 : .27) * k, second);
		}

		// A gauge in a slot: its marks sit on a straight line across it, with the word between the ends.
		void Slotted(SmallSpec s, GaugeSource g)
		{
			double mid = s.Mid * Math.PI / 180, nx = Math.Cos(mid), ny = Math.Sin(mid);
			(double X, double Y) On(double v, double out_) { double off = (DashEngine.Angle(s, v) - s.Mid) * Math.PI / 180, w = out_ * Math.Tan(off); return (s.X + nx * out_ - ny * w, s.Y + ny * out_ + nx * w); }
			DashPath Out(double v, double r0, double r1) { var (ax, ay) = On(v, r0); var (bx, by) = On(v, r1); return new DashPath().Move(ax, ay).Line(bx, by); }
			var (lx, ly) = On(0, s.R); var (hx, hy) = On(1, s.R);
			Line(new DashPath().Move(lx, ly).Line(hx, hy), main, .06);
			Line(Out(0, s.R - .3, s.R + .72), g.RedLow ? red : main, .17);
			Line(Out(1, s.R - .3, s.R + .72), g.RedHigh ? red : main, .17);
			DashPath marks = new();
			foreach (double v in new[] { .25, .5, .75 }) marks.Append(Out(v, s.R, s.R + (v == .5 ? .5 : .34)), Matrix3x2.Identity);
			Line(marks, main, .09);
			bool side = s.Toward is "left" or "right";
			// The letters stand at the outer edge of the slot.
			double far = s.R + (side ? 1.42 : 1.18);
			var (ax, ay) = On(0, s.R + .5); var (bx, by) = On(1, s.R + .5); var (mx, my) = On(.5, far);
			if (side) { Text(g.Low, mx, ay, .66, main); Text(g.High, mx, by, .66, main); Text(g.Word, mx, my, Math.Min(.54, 1.45 / Math.Max(.01, font.Width(g.Word, 1))), second); }
			else { Text(g.Low, ax * .82 + mx * .18, my, .66, main); Text(g.High, bx * .82 + mx * .18, my, .66, main); Text(g.Word, mx, my, .54, second); }
		}

		// Small gauges.
		for (int i = 0; i < d.Small.Count; i++)
		{
			SmallSpec s = d.Small[i];
			GaugeSource g = e.Gauge(i);
			if (s.Toward.Length > 0) { Slotted(s, g); continue; }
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
		if (e.ShowsGBall)
		{
			var (gx, gy, gr) = Ball(d);
			uint faint = Mix(second, Under(Hex(d.Colors.Face), cabin), .5);
			foreach (double q in new[] { .25, .5, .75 }) c.Stroke(new DashPath().Circle(gx, gy, gr * q), faint, .04);
			DashPath cross = new();
			foreach (int q in new[] { 0, 90, 180, 270 }) cross.Append(Mark(gx, gy, gr * .1, gr, q), Matrix3x2.Identity);
			c.Stroke(cross, faint, .04);
			Line(new DashPath().Circle(gx, gy, gr), main, .08);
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
		foreach (ReadoutSpec q in d.Readouts) if (e.Shown(q)) { var (t, w) = e.Readout(q.Shows); Dark(c, d, q.X, q.Y, q.W, q.H, t, w, cabin, lit, back); }
		if (e.ShowsHorizon) Horizon(c, e, cabin, lit, sx, sy);
		if (e.ShowsGBall) GBall(c, e, cabin, lit, sx, sy, back);
		foreach (LampSpec l in d.Lamps) if (Inside(d, l.X, l.Y)) Lamp(c, e, l, cabin, sx, sy);
		foreach (ControlSpec k in d.Controls) if (Inside(d, k.X, k.Y)) Control(c, e, k, cabin, lit, back, sx, sy);
		for (int i = 0; i < d.Small.Count; i++) { SmallSpec s = d.Small[i]; if (s.Toward.Length > 0) { Pointer(c, d, s, DashEngine.Angle(s, e.SmallNeedles[i].At) + e.SmallNeedles[i].Shiver, cabin, lit, sx, sy); continue; } Needle(c, d, s.X, s.Y, s.R * .9, .095 * s.R / 3.44, .6 * s.R / 3.44, DashEngine.Angle(s, e.SmallNeedles[i].At) + e.SmallNeedles[i].Shiver, cabin, lit, sx, sy, back); }
		Needle(c, d, d.Speed.X, d.Speed.Y, d.Speed.Square ? d.Speed.R : d.Speed.R * .906, .13, d.Speed.Plate > 0 ? d.Speed.Plate * .2 : .78 * d.Speed.R / 4.25, DashEngine.Angle(d.Speed, e.SpeedNeedle.At) + e.SpeedNeedle.Shiver, cabin, lit, sx, sy, back);
		if (d.Dial.R > 0 && !e.ShowsHorizon) Needle(c, d, d.Dial.X, d.Dial.Y, d.Dial.Square ? d.Dial.R : d.Dial.R * .908, .12, d.Dial.Plate > 0 ? d.Dial.Plate * .2 : .66 * d.Dial.R / 3.25, DashEngine.Angle(d.Dial, e.DialNeedle.At) + e.DialNeedle.Shiver, cabin, lit, sx, sy, back);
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
		if (d.Speed.Plate > 0) { Knob(c, d, x - sx * .95, y - sy * .95, hub, cabin); return; }
		// Hub: a dark dome with a soft highlight, and a little green from below when lit.
		double hx = x - sx * .95, hy = y - sy * .95;
		uint dome = Under(0xFF2C2E30, cabin, 1.25);
		c.Fill(new DashPath().Circle(hx, hy, hub), DashBrush.Glow(hx - hub * .3, hy + hub * .4, hub * 1.5, Stop(0, Mix(dome, 0xFFFFFFFF, .10 + cabin * .16)), Stop(.35, dome), Stop(1, Under(0xFF0A0B0B, cabin, 1.2))));
		if (lit > .02) c.Fill(new DashPath().Circle(hx, hy, hub * .8), DashBrush.Glow(hx, hy - hub * .1, hub * .8, Stop(0, Alpha(back, lit * .16)), Stop(1, Alpha(back, 0))));
		c.Stroke(new DashPath().Circle(hx, hy, hub), Black(.5), .04);
	}

	/// <summary>A turned metal knob: light fans out from its middle, as on brushed aluminium.</summary>
	private void Knob(IDashCanvas c, DashDefinition d, double x, double y, double r, double cabin)
	{
		uint metal = Under(Hex(d.Colors.Trim), cabin, 1.0);
		c.Fill(new DashPath().Circle(x, y, r), DashBrush.Along(x - r, y + r, x + r, y - r, Stop(0, Mix(metal, 0xFFFFFFFF, .3)), Stop(1, Mix(metal, 0xFF000000, .4))));
		c.Push(Matrix3x2.CreateTranslation((float)x, (float)y));
		DashPath fan = Shape($"fan{r:0.00}", p => { foreach (int a in new[] { 20, 110, 200, 290 }) { double q = a * Math.PI / 180, w = .5; p.Move(0, 0).Line(r * .84 * Math.Cos(q - w), r * .84 * Math.Sin(q - w)).Line(r * .84 * Math.Cos(q), r * .84 * Math.Sin(q)).Line(r * .84 * Math.Cos(q + w), r * .84 * Math.Sin(q + w)).Close(); } });
		c.Fill(new DashPath().Circle(0, 0, r * .84), DashBrush.Solid(metal));
		c.Fill(fan, DashBrush.Solid(White(.10 + cabin * .16)));
		c.Pop();
		c.Stroke(new DashPath().Circle(x, y, r), Black(.55), .05);
	}

	/// <summary>The needle of a gauge in a slot: only what shows through the slot, its pivot hidden behind the plate.</summary>
	private void Pointer(IDashCanvas c, DashDefinition d, SmallSpec s, double angle, double cabin, double lit, double sx, double sy)
	{
		BoxSpec b = s.Slot;
		c.PushClip(Shape($"slot{b.X}|{b.Y}", p => p.Round(b.X - b.W / 2, b.Y - b.H / 2, b.W, b.H, b.R)));
		double len = s.R + 1.05;
		DashPath arm = Shape($"ptr{len:0.00}", p => p.Poly(0, -.1, len, -.07, len, .07, 0, .1).Close());
		Matrix3x2 At(double dx, double dy) => Matrix3x2.CreateRotation((float)(angle * Math.PI / 180)) * Matrix3x2.CreateTranslation((float)(s.X + dx), (float)(s.Y + dy));
		uint ink = Hex(d.Colors.Needle);
		c.Push(At(.14, -.18)); c.Fill(arm, DashBrush.Solid(Black(.25 + cabin * .4))); c.Pop();
		c.Push(At(-sx * .4, -sy * .4)); c.Fill(arm, DashBrush.Solid(Mix(Under(ink, cabin, .98), ink, Math.Min(1, lit * .8)))); c.Pop();
		c.Pop();
	}

	/// <summary>Lit digits on black glass.</summary>
	private void Dark(IDashCanvas c, DashDefinition d, double x, double y, double w, double h, string text, string word, double cabin, double lit, uint back)
	{
		c.Fill(Shape($"dk{x}|{y}", p => p.Round(x - w / 2, y - h / 2, w, h, .12)), DashBrush.Solid(Under(0xFF040505, cabin)));
		c.Stroke(Shape($"dk{x}|{y}", p => p.Round(x - w / 2, y - h / 2, w, h, .12)), White(.03 + cabin * .05), .04);
		// White by day, the backlight's colour at night. They stay readable with the lights off.
		uint ink = Mix(Under(0xFFE8EDEE, Math.Max(cabin, .55), .95), back, Math.Min(1, lit * 1.1));
		double tag = word.Length > 0 ? Math.Min(h * .3, .42) : 0, room = w - .3 - (tag > 0 ? DashFont.Lamp.Width(word, tag) + .2 : 0);
		double size = Math.Min(h * .66, room / Math.Max(.1, DashFont.Dial.Width(text, 1))), wide = DashFont.Dial.Width(text, size), all = wide + (tag > 0 ? DashFont.Lamp.Width(word, tag) + .2 : 0);
		c.Fill(DashFont.Dial.Text(text, x - all / 2, y, size, -1), DashBrush.Solid(ink));
		if (tag > 0) c.Fill(DashFont.Lamp.Text(word, x + all / 2, y - size * .38 + tag * .36, tag, 1), DashBrush.Solid(0xFFFF7A2A));
	}

	// ---- the horizon ----

	private static (double X, double Y, double R) HorizonAt(DashDefinition d) => d.Dial.Horizon is { } h ? (h.X, h.Y, h.R) : (d.Dial.X, d.Dial.Y, d.Dial.R * 1.06);
	private static (double X, double Y, double R) Ball(DashDefinition d) => (d.Center.X, d.Center.Y, Math.Min(d.Center.W, d.Center.H) * .42);

	/// <summary>The bank marks around the horizon: 10, 20, 30, 45 and 60 degrees each way.</summary>
	private static void HorizonPrint(DashDefinition d, uint main, Action<DashPath, uint, double> line)
	{
		var (x, y, r) = HorizonAt(d);
		DashPath big = new(), small = new();
		foreach (int a in new[] { -90, -60, -45, -30, -20, -10, 0, 10, 20, 30, 45, 60, 90 })
		{
			double q = (90 - a) * Math.PI / 180;
			bool major = a % 30 == 0;
			(major ? big : small).Move(x + r * 1.015 * Math.Cos(q), y + r * 1.015 * Math.Sin(q)).Line(x + r * (major ? 1.11 : 1.075) * Math.Cos(q), y + r * (major ? 1.11 : 1.075) * Math.Sin(q));
		}
		line(big, main, .12); line(small, main, .07);
	}

	private void Horizon(IDashCanvas c, DashEngine e, double cabin, double lit, double sx, double sy)
	{
		var (x, y, r) = HorizonAt(e.Dash);
		DashMotion m = e.Motion;
		// The card is painted, so it's seen by the cabin light and, at night, by the bulbs.
		uint Paint(uint col) => Mix(Under(col, cabin, 1.02), Mix(col, 0xFF000000, .28), Math.Min(.8, lit * .6));
		double per = r / 40, drop = -Math.Clamp(m.Pitch, -89, 89) * per;                    // 40 degrees from the middle to the edge
		c.PushClip(Shape($"hz{x}|{y}|{r}", p => p.Circle(x, y, r)));
		c.Push(Matrix3x2.CreateRotation((float)(m.Bank * Math.PI / 180)) * Matrix3x2.CreateTranslation((float)x, (float)y));
		c.Push(Matrix3x2.CreateTranslation(0, (float)drop));
		double far = r * 4.2;
		uint white = Paint(0xFFF2EFE4), sky = Paint(0xFF6F9DBA), low = Paint(0xFFB4C9CE), earth = Paint(0xFF5B4028), deep = Paint(0xFF241910);
		c.Fill(Shape($"sky{r}", p => p.Rect(-r * 2, 0, r * 4, far)), DashBrush.Down(r * 2.2, 0, Stop(0, Paint(0xFF3C6C92)), Stop(.6, sky), Stop(1, low)));
		c.Fill(Shape($"gnd{r}", p => p.Rect(-r * 2, -far, r * 4, far)), DashBrush.Down(0, -r * 2.2, Stop(0, earth), Stop(.5, Paint(0xFF3B291A)), Stop(1, deep)));
		// Lines running away to the horizon, as on the old drums.
		c.Stroke(Shape($"run{r}", p => { foreach (double q in new[] { -1.5, -.95, -.55, -.25, 0, .25, .55, .95, 1.5 }) p.Move(q * r * .16, 0).Line(q * r * 2.4, -r * 1.15); }), Alpha(white, .17), .05);
		c.Stroke(Shape($"line{r}", p => p.Move(-r * 2, 0).Line(r * 2, 0)), white, .13);
		c.Stroke(Shape($"ladder{r}", p =>
		{
			for (int a = -80; a <= 80; a += 5)
			{
				if (a == 0) continue;
				double w = a % 10 != 0 ? .1 : a % 20 != 0 ? .19 : .28;
				p.Move(-r * w, a * per).Line(r * w, a * per);
			}
		}), white, .07);
		c.Fill(Shape($"ladnum{r}", p => { for (int a = -80; a <= 80; a += 20) if (a != 0) foreach (int q in new[] { -1, 1 }) p.Append(DashFont.Slim.Text(Math.Abs(a).ToString(CultureInfo.InvariantCulture), q * r * .37, a * per, r * .115), Matrix3x2.Identity); }), DashBrush.Solid(white));
		c.Pop();
		// The pointer turns with the card and reads against the marks around it.
		c.Fill(Shape($"tri{r}", p => p.Poly(0, r * .985, -r * .055, r * .87, r * .055, r * .87).Close()), DashBrush.Solid(white));
		c.Pop();
		// A ball seen through glass: darker towards its edge, with a soft light on top.
		DashPath disc = Shape($"disc{x}|{y}|{r}", p => p.Circle(x, y, r));
		c.Fill(disc, DashBrush.Glow(x, y + r * .1, r * 1.05, Stop(0, Black(0)), Stop(.62, Black(.05)), Stop(.86, Black(.34)), Stop(1, Black(.72))));
		c.Fill(disc, DashBrush.Glow(x - r * .3 - sx * 2, y + r * .55 - sy * 2, r * .8, Stop(0, White(.05 + cabin * .10)), Stop(1, White(0))));
		// OFF: a red flag that swings out when there's no up or down to show.
		if (m.Flag > .01)
		{
			double slide = (1 - m.Flag) * r * .9;
			uint flag = Mix(Under(0xFFD8301F, cabin, 1), 0xFFD8301F, Math.Min(1, lit * .7));
			c.Push(Matrix3x2.CreateRotation(-.32f) * Matrix3x2.CreateTranslation((float)(x + r * .5 + slide), (float)(y - r * .5 - slide * .5)));
			c.Fill(Shape($"flagsh{r}", p => p.Rect(-r * .27 + .1, -r * .115 - .14, r * .54, r * .23)), DashBrush.Solid(Black(.45)));
			c.Fill(Shape($"flag{r}", p => p.Rect(-r * .27, -r * .115, r * .54, r * .23)), DashBrush.Solid(flag));
			c.Fill(Shape($"flagt{r}", p => p.Append(DashFont.Lamp.Text("OFF", 0, 0, r * .19), Matrix3x2.Identity)), DashBrush.Solid(Under(0xFFFFFFFF, Math.Max(cabin, lit * .8), 1)));
			c.Pop();
		}
		c.Pop();
		// The little aeroplane is fixed to the glass.
		double px = x - sx * 1.1, py = y - sy * 1.1;
		uint wing = Hex(e.Dash.Colors.Needle);
		DashPath plane = Shape($"plane{r}", p => p.Move(-r * .56, 0).Line(-r * .2, 0).Line(-r * .2, -r * .09).Move(r * .56, 0).Line(r * .2, 0).Line(r * .2, -r * .09));
		c.Push(Matrix3x2.CreateTranslation((float)(px + .1), (float)(py - .16))); c.Stroke(plane, Black(.45), .2); c.Pop();
		c.Push(Matrix3x2.CreateTranslation((float)px, (float)py));
		c.Stroke(plane, Mix(Under(wing, cabin, 1), wing, Math.Min(1, lit * .8)), .19);
		c.Fill(new DashPath().Circle(0, 0, r * .035), DashBrush.Solid(Mix(Under(wing, cabin, 1), wing, Math.Min(1, lit * .8))));
		c.Pop();
		c.Stroke(disc, Under(0xFF0A0B0B, cabin, 1.1), .2);
	}

	// ---- the G ball ----

	private void GBall(IDashCanvas c, DashEngine e, double cabin, double lit, double sx, double sy, uint back)
	{
		var (x, y, r) = Ball(e.Dash);
		DashMotion m = e.Motion;
		bool on = e.Now.Seated && e.Now.Power;
		// The ring is all the G there is; the ball is the part whose direction is known.
		double hot = m.Full > 4 ? m.Total : m.Total * 3.2;
		uint colour = hot > 7 ? 0xFFFF3B2A : hot > 4.5 ? 0xFFFFB02E : 0xFF3BE07C;
		if (on && m.Ring > .02) { c.Stroke(new DashPath().Circle(x, y, r * m.Ring), Alpha(colour, .22), .3); c.Stroke(new DashPath().Circle(x, y, r * m.Ring), Mix(Under(colour, cabin, 1), colour, Math.Max(.35, lit)), .11); }
		double b = r * .15, bx = x + m.BallX * (r - b * .7), by = y + m.BallY * (r - b * .7);
		c.Fill(new DashPath().Circle(bx + .1, by - .16, b), DashBrush.Glow(bx + .1, by - .16, b * 1.15, Stop(0, Black(.6)), Stop(.6, Black(.45)), Stop(1, Black(0))));
		uint ink = Hex(e.Dash.Colors.Needle);
		ink = Mix(Under(ink, cabin, 1), ink, Math.Min(1, lit * .8));
		bx -= sx * .5; by -= sy * .5;
		c.Fill(new DashPath().Circle(bx, by, b), DashBrush.Glow(bx - b * .35, by + b * .4, b * 1.5, Stop(0, Mix(ink, 0xFFFFFFFF, .6)), Stop(.3, ink), Stop(1, Mix(ink, 0xFF000000, .6))));
		// How much, and what the edge of the glass stands for.
		double corner = e.Dash.Center.W * .5 - .3;
		c.Fill(DashFont.Slim.Text(on ? m.Total.ToString("0.0", CultureInfo.InvariantCulture) + "G" : "-.-G", e.Dash.Center.X - corner, e.Dash.Center.Y - e.Dash.Center.H / 2 + .56, .5, -1), DashBrush.Solid(Mix(Under(0xFFE8EDEE, cabin, .95), colour, hot > 4.5 ? 1 : .8)));
		c.Fill(DashFont.Slim.Text(m.Full.ToString("0", CultureInfo.InvariantCulture), e.Dash.Center.X + corner, e.Dash.Center.Y + e.Dash.Center.H / 2 - .56, .42, 1), DashBrush.Solid(Mix(Under(0xFFB9BFBC, cabin, .9), back, Math.Min(.8, lit))));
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
		if (b.Dark) { string[] say = e.DisplayText(); Dark(c, e.Dash, b.X, b.Y, b.W, h, say[1], say[0].Length == 0 ? "" : say[0] == "ODO" ? say[2] : say[0] + " " + say[2], cabin, lit, back); return; }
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
		BoxSpec o = d.Bezel;
		uint col = Hex(d.Colors.Bezel);
		foreach (BoxSpec p in Openings(d)) Opening(c, d, p, cabin);
		DashPath ring = new DashPath().Round(o.X, o.Y, o.W, o.H, o.R);
		foreach (BoxSpec p in Openings(d)) ring.Round(p.X, p.Y, p.W, p.H, p.R, 0, true);
		c.Fill(ring, DashBrush.Down(o.Y + o.H, o.Y, Stop(0, Under(col, cabin, .55)), Stop(.12, Under(col, cabin, .95)), Stop(1, Under(col, cabin, 1.15))));
		foreach (BoxSpec p in Openings(d))
		{
			c.Stroke(new DashPath().Round(p.X - .05, p.Y - .05, p.W + .1, p.H + .1, p.R), White(.03 + cabin * .10), .07);
			c.Stroke(new DashPath().Round(p.X + .02, p.Y + .02, p.W - .04, p.H - .04, p.R), Black(.6), .06);
		}
		// Posts between pockets stand proud: light down one side, shade down the other.
		for (int i = 1; i < d.Pockets.Count; i++)
		{
			double x0 = d.Pockets[i - 1].X + d.Pockets[i - 1].W, x1 = d.Pockets[i].X, y0 = o.Y + .1, h = o.H - .2;
			c.Fill(new DashPath().Rect(x0 + .12, y0, x1 - x0 - .24, h), DashBrush.Along(x0, 0, x1, 0, Stop(0, White(.03 + cabin * .07)), Stop(.2, White(.01)), Stop(.8, Black(.08)), Stop(1, Black(.35))));
		}
	}

	private static void Opening(IDashCanvas c, DashDefinition d, BoxSpec p, double cabin)
	{
		// The glass: a faint streak of reflected light.
		DashPath glass = new DashPath().Round(p.X, p.Y, p.W, p.H, p.R);
		double a = .02 + cabin * .05;
		c.Fill(glass, DashBrush.Along(p.X + p.W * .1, p.Y + p.H, p.X + p.W * .42, p.Y, Stop(0, White(0)), Stop(.2, White(a)), Stop(.34, White(a * .25)), Stop(.36, White(a * .7)), Stop(.5, White(0)), Stop(1, White(0))));
		// Inner wall of the opening: dark on top, catching light on the lower edge.
		DashPath wall = new DashPath().Round(p.X - .1, p.Y - .1, p.W + .2, p.H + .2, p.R).Round(p.X + .22, p.Y + .16, p.W - .44, p.H - .5, p.R * .8, 0, true);
		c.Fill(wall, DashBrush.Down(p.Y + p.H, p.Y, Stop(0, Under(0xFF050606, cabin)), Stop(.7, Under(0xFF101112, cabin, 1.1)), Stop(1, Under(0xFF34373A, cabin, 1.1))));
		if (d.Pockets.Count > 0) Trim(c, p.X + p.W / 2, p.Y + p.H / 2, p.W - .5, p.H - .5, p.R, .22, Under(Hex(d.Colors.Trim), cabin, .95));
	}

	/// <summary>How far a square dial's box is from its middle along an angle, grown by some amount.</summary>
	private static double Edge(DialSpec s, double angle, double grow)
	{
		double ca = Math.Abs(Math.Cos(angle * Math.PI / 180)), sa = Math.Abs(Math.Sin(angle * Math.PI / 180));
		return Math.Min(ca < 1e-6 ? 1e9 : (s.W / 2 + grow) / ca, sa < 1e-6 ? 1e9 : (s.H / 2 + grow) / sa);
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
