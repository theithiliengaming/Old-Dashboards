using System;
using System.Collections.Generic;
using System.Globalization;
using System.Numerics;
using System.Runtime.CompilerServices;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.Media.Immutable;

namespace Uplink.Dashes.Views;

/// <summary>
/// A dash on screen, at any size: it keeps its shape and fits the space. Everything outside the rim is see-through.
/// Its knobs and buttons work by mouse or touch.
/// </summary>
public sealed class DashView : Control, DashRenderer.IHost
{
	private readonly DashSession _session;
	private readonly Dictionary<string, (string Key, RenderTargetBitmap Picture)> _layers = new();
	private Painter? _painter;
	private double _unit = 10, _sharp = 1, _lookX, _lookY;

	/// <summary>Width it asks for when nothing else decides.</summary>
	public double NaturalWidth { get; init; } = 720;

	public DashView(DashSession session)
	{
		_session = session;
		ClipToBounds = true;
	}

	/// <summary>Width over height of the dash showing now.</summary>
	public double Shape => Outer(_session.Engine.Dash) is var (w, h) ? w / h : 3;
	private static (double W, double H) Outer(DashDefinition d) => (d.Width + .6, d.Height + d.Arch * 2 + .6);

	protected override Size MeasureOverride(Size available)
	{
		double w = double.IsInfinity(available.Width) ? NaturalWidth : available.Width, h = w / Shape;
		if (!double.IsInfinity(available.Height) && h > available.Height) { h = available.Height; w = h * Shape; }
		return new Size(w, h);
	}

	protected override void OnAttachedToVisualTree(VisualTreeAttachmentEventArgs e) { base.OnAttachedToVisualTree(e); _session.Attach(this); }

	protected override void OnDetachedFromVisualTree(VisualTreeAttachmentEventArgs e)
	{
		base.OnDetachedFromVisualTree(e);
		_session.Detach(this);
		foreach (var (_, p) in _layers.Values) p.Dispose();
		_layers.Clear();
	}

	// ---- drawing ----

	public override void Render(DrawingContext context)
	{
		if (Bounds.Width < 20 || Bounds.Height < 8) return;
		(double w, double h) = Outer(_session.Engine.Dash);
		_unit = Math.Min(Bounds.Width / w, Bounds.Height / h);
		// Real pixels per unit here, with the display's scaling and any zoom around this control.
		double zoom = TopLevel.GetTopLevel(this) is { } top ? (this.TransformToVisual(top) is { } m ? Math.Sqrt(Math.Abs(m.GetDeterminant())) : 1) * top.RenderScaling : 1;
		_sharp = Math.Clamp(Math.Round(zoom * 8) / 8, .25, 4);
		// Something to catch the pointer, so it can be pressed and dragged anywhere on the dash.
		context.DrawRectangle(Brushes.Transparent, null, new Rect(Bounds.Size));
		_painter = new Painter(context, Root(Bounds.Width, Bounds.Height, _unit));
		_session.Renderer.Draw(_session.Engine, this, _lookX, _lookY);
		_painter.Finish();
		_painter = null;
	}

	/// <summary>Dash units (0, 0 in the middle, y up) to this control.</summary>
	private static Matrix Root(double w, double h, double unit) => new(unit, 0, 0, -unit, w / 2, h / 2);

	IDashCanvas DashRenderer.IHost.Canvas => _painter!;

	void DashRenderer.IHost.Layer(string name, string key, double dx, double dy, double opacity, Action<IDashCanvas> paint)
	{
		var size = new PixelSize(Math.Max(1, (int)Math.Ceiling(Bounds.Width * _sharp)), Math.Max(1, (int)Math.Ceiling(Bounds.Height * _sharp)));
		key += "|" + size.Width.ToString(CultureInfo.InvariantCulture) + "x" + size.Height.ToString(CultureInfo.InvariantCulture);
		if (!_layers.TryGetValue(name, out var l) || l.Key != key)
		{
			// A new picture each time: the old one may still be on its way to the screen.
			var picture = new RenderTargetBitmap(size);
			using (DrawingContext c = picture.CreateDrawingContext())
			{
				var p = new Painter(c, Root(size.Width, size.Height, _unit * _sharp));
				paint(p);
				p.Finish();
			}
			l.Picture?.Dispose();
			_layers[name] = l = (key, picture);
		}
		_painter!.Picture(l.Picture, new Rect(dx * _unit, -dy * _unit, size.Width / _sharp, size.Height / _sharp), opacity);
	}

	// ---- pointer ----

	private string? At(PointerEventArgs e)
	{
		Point p = e.GetPosition(this);
		return DashRenderer.Hit(_session.Engine.Dash, (p.X - Bounds.Width / 2) / _unit, (Bounds.Height / 2 - p.Y) / _unit);
	}

	protected override void OnPointerPressed(PointerPressedEventArgs e)
	{
		base.OnPointerPressed(e);
		if (!e.GetCurrentPoint(this).Properties.IsLeftButtonPressed || At(e) is not { } what) return;   // a press elsewhere is the window's, to drag it
		_session.Press(what);
		e.Handled = true;
	}

	protected override void OnPointerMoved(PointerEventArgs e)
	{
		base.OnPointerMoved(e);
		Cursor = At(e) != null ? Hand : Cursor.Default;
		if (e.Pointer.Type != PointerType.Mouse || _session.Engine.Calm) return;
		Point p = e.GetPosition(this);
		Look(Math.Clamp(p.X / Bounds.Width * 2 - 1, -1, 1), Math.Clamp(1 - p.Y / Bounds.Height * 2, -1, 1));
	}

	protected override void OnPointerExited(PointerEventArgs e) { base.OnPointerExited(e); Look(0, 0); }

	private static readonly Cursor Hand = new(StandardCursorType.Hand);

	private void Look(double x, double y)
	{
		if (Math.Abs(x - _lookX) < .01 && Math.Abs(y - _lookY) < .01) return;
		(_lookX, _lookY) = (x, y);
		InvalidateVisual();
	}

	/// <summary>Turns the renderer's shapes into Avalonia drawing.</summary>
	private sealed class Painter : IDashCanvas
	{
		private static readonly ConditionalWeakTable<DashPath, Geometry> Shapes = new();
		private readonly DrawingContext _c;
		private readonly Matrix _root;
		private readonly Stack<DrawingContext.PushedState> _pushed = new();
		private DrawingContext.PushedState? _inRoot;

		public Painter(DrawingContext c, Matrix root) => (_c, _root) = (c, root);

		private void In() => _inRoot ??= _c.PushTransform(_root);
		private void Out() { _inRoot?.Dispose(); _inRoot = null; }
		public void Finish() { while (_pushed.Count > 0) _pushed.Pop().Dispose(); Out(); }

		public void Picture(RenderTargetBitmap b, Rect to, double opacity)
		{
			Out();
			using (_c.PushOpacity(opacity)) _c.DrawImage(b, to);
		}

		public void Push(Matrix3x2 m) { In(); _pushed.Push(_c.PushTransform(new Matrix(m.M11, m.M12, m.M21, m.M22, m.M31, m.M32))); }
		public void PushOpacity(double opacity) { In(); _pushed.Push(_c.PushOpacity(opacity)); }
		public void PushClip(DashPath path) { In(); _pushed.Push(_c.PushGeometryClip(Shape(path))); }
		public void Pop() => _pushed.Pop().Dispose();
		public void Fill(DashPath path, DashBrush brush) { if (path.Ops.Count == 0) return; In(); _c.DrawGeometry(Brush(brush), null, Shape(path)); }
		public void Stroke(DashPath path, uint argb, double width, bool round)
		{
			if (path.Ops.Count == 0) return;
			In();
			_c.DrawGeometry(null, new ImmutablePen(argb, width, null, round ? PenLineCap.Round : PenLineCap.Flat, round ? PenLineJoin.Round : PenLineJoin.Miter), Shape(path));
		}

		private static IBrush Brush(DashBrush b)
		{
			if (b.Flat) return new ImmutableSolidColorBrush(Color.FromUInt32(b.Stops[0].Argb));
			var stops = new ImmutableGradientStop[b.Stops.Length];
			for (int i = 0; i < stops.Length; i++) stops[i] = new ImmutableGradientStop(b.Stops[i].At, Color.FromUInt32(b.Stops[i].Argb));
			var from = new RelativePoint(b.X0, b.Y0, RelativeUnit.Absolute);
			if (b.R <= 0) return new ImmutableLinearGradientBrush(stops, startPoint: from, endPoint: new RelativePoint(b.X1, b.Y1, RelativeUnit.Absolute));
			var r = new RelativeScalar(b.R, RelativeUnit.Absolute);
			return new ImmutableRadialGradientBrush(stops, center: from, gradientOrigin: from, radiusX: r, radiusY: r);
		}

		private static Geometry Shape(DashPath p) => Shapes.GetValue(p, static p =>
		{
			var g = new StreamGeometry();
			using StreamGeometryContext c = g.Open();
			c.SetFillRule(FillRule.NonZero);
			List<float> v = p.P;
			int i = 0;
			bool open = false;
			Point Next() { var q = new Point(v[i], v[i + 1]); i += 2; return q; }
			foreach (PathOp op in p.Ops)
				switch (op)
				{
					case PathOp.Move: if (open) c.EndFigure(false); c.BeginFigure(Next(), true); open = true; break;
					case PathOp.Line: c.LineTo(Next()); break;
					case PathOp.Quad: { Point a = Next(); c.QuadraticBezierTo(a, Next()); break; }
					case PathOp.Cubic: { Point a = Next(), b = Next(); c.CubicBezierTo(a, b, Next()); break; }
					case PathOp.Close: if (open) c.EndFigure(true); open = false; break;
				}
			if (open) c.EndFigure(false);
			return g;
		});
	}
}
