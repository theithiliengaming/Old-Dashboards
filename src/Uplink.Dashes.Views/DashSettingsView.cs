using System;
using System.Collections.Generic;
using System.Linq;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Threading;

namespace Uplink.Dashes.Views;

/// <summary>Everything a player can set on a dash. The same page in Uplink and in the standalone app.</summary>
public sealed class DashSettingsView : UserControl
{
	private readonly DashSession _s;
	private readonly StackPanel _page = new() { Spacing = 8 };
	private readonly List<Action> _fill = new();
	private readonly DispatcherTimer _tick = new() { Interval = TimeSpan.FromMilliseconds(120) };
	private readonly bool _window;
	private bool _filling;
	private string _built = "";

	/// <param name="window">Adds the settings that belong to a window of its own (size and position).</param>
	/// <param name="more">Anything the host wants on top, such as its connection to the game.</param>
	public DashSettingsView(DashSession session, bool window = false, Control? more = null)
	{
		_s = session;
		_window = window;
		var all = new StackPanel { Spacing = 8 };
		if (more != null) all.Children.Add(more);
		all.Children.Add(_page);
		Content = all;
		Build();
		_tick.Tick += (_, _) => Live();
		AttachedToVisualTree += (_, _) => { _s.Changed += Refresh; Refresh(); _tick.Start(); };
		DetachedFromVisualTree += (_, _) => { _s.Changed -= Refresh; _tick.Stop(); };
	}

	private void Refresh()
	{
		if (_built != _s.Engine.Dash.Id + _s.Library.All.Count) Build();
		_filling = true;
		try { foreach (Action f in _fill) f(); }
		finally { _filling = false; }
	}

	private Action? _live;
	private void Live() => _live?.Invoke();

	private void Build()
	{
		_page.Children.Clear();
		_fill.Clear();
		DashSettings c = _s.Settings;
		DashEngine e = _s.Engine;
		_built = e.Dash.Id + _s.Library.All.Count;

		Head("Telemetry");
		Buttons(("Refresh Telemetry", _s.Refresh));
		TextBlock check = Note("");
		check.Opacity = .95;
		check.LineHeight = 18;

		Head("Dash");
		Pick("Which Dash", _s.Library.All.Select(d => (d.Id, d.Name + "  ·  " + d.Kind)), () => _s.Engine.Dash.Id, v => _s.Use(v));
		Note(e.Dash.About);
		foreach (string p in _s.Library.Problems) Note("Not loaded - " + p, warn: true);
		if (_s.Folder != null) Buttons(("Look for New Dashes", _s.Reload));

		Head("Lighting");
		Pick("Backlight Color", DashSources.Colors.Select(x => (x.Id, x.Name)), () => e.Setup.Color, v => e.Setup.Color = v);
		Switch("Backlight", () => e.LightOn, v => { c.Light = v; c.Follow = false; });
		Switch("Backlight Follows the Vehicle's Lights", () => c.Follow, v => c.Follow = v);
		Slide("Dimmer", .15, 1, () => c.Dim, v => c.Dim = v);
		Slide("Cabin Light", 0, 1, () => c.Cabin, v => c.Cabin = v);

		Head("What the Gauges Read");
		Buttons(DashSources.Presets.Select(p => (p.Name, (Action)(() => { e.Use(p); _s.Apply(); }))).ToArray());
		TextBlock preset = Note("");
		_fill.Add(() => preset.Text = e.Preset?.Note ?? "Your own mix.");
		Pick("Names on Lamps, Icons and Shifter", new[] { ("no", "The Vehicle's (check engine, brake, PRND21)"), ("yes", "The Ship's (thrusters, gear, SCM)") }, () => c.ShipNames ? "yes" : "no", v => c.ShipNames = v == "yes");
		for (int i = 0; i < e.Dash.Small.Count; i++)
		{
			int slot = i;
			Pick(e.Dash.Small[i].Name + " Gauge", DashSources.Gauges.Select(g => (g.Id, g.Name)), () => e.Setup.Gauges[slot], v => e.Setup.Gauges[slot] = v);
		}
		if (e.Dash.Dial.R > 0) Pick("Large Dial", e.Dials.Select(d => (d.Id, d.Name)), () => e.Setup.Dial, v => e.Setup.Dial = v);
		if (e.Dash.Center.W > 0) Pick("Center Plate", new[] { ("no", "Plain"), ("yes", "G ball") }, () => e.Setup.GBall ? "yes" : "no", v => e.Setup.GBall = v == "yes");
		TextBlock flying = Note("");
		_fill.Add(() => flying.IsVisible = e.ShowsHorizon || e.ShowsGBall);
		flying.Text = "The game doesn't send pitch, bank or the direction of G. Pitch comes from your climb and speed, and bank from how hard you're turning, so a roll without a turn doesn't show. In Uplink, the real angles of your view are used while its position reading is on. The horizon's OFF flag drops where there's no up or down, away from planets. The ball goes where you're pushed: back when you speed up, out in a turn. The circle's edge is 8 G in ships and 2 G on the ground.";
		Pick("Speed Units", new[] { ("auto", "MPH on the ground, M/S in ships"), ("ms", "Always M/S"), ("mph", "Always MPH") }, () => c.Units, v => c.Units = v);
		Pick("Speedometer Numbers", new[] { ("fit", "Fit each vehicle's top speed"), ("step", $"Always 0 to {e.Dash.Speed.Steps * 10}, with x10 and x20") }, () => c.Scale, v => c.Scale = v);
		Note("The game doesn't send a top speed, so the dash learns it for each vehicle as you drive.");
		Buttons(("Forget Learned Top Speeds", () => { e.ForgetTopSpeeds(); _s.Apply(); }));
		Pick("Starting the Engine", new[] { ("cold", "Diesels take two tries when cold"), ("freezing", "Below freezing: two tries, real length (25 s)"), ("always", "Diesels always take two tries"), ("once", "Catches on the first try"), ("off", "No starter") }, () => c.StartUp, v => c.StartUp = v);
		Buttons(("Hear a Cold Start", _s.ColdStartTest));
		Pick("Engine Runs", new[] { ("auto", "When the vehicle is on"), ("seat", "Whenever you're at the controls") }, () => c.Ignition, v => c.Ignition = v);
		Pick("When You Get Out", new[] { ("on", "Leave it running, if it was on"), ("off", "Turn the dash off") }, () => c.StayOn ? "on" : "off", v => c.StayOn = v == "on");
		TextBlock ignition = Note("");
		Head("Rovers and Reverse");
		Note("This version of the game sends no speed for ground vehicles. In Uplink the speed is measured from your position while position reading is on. Otherwise it's estimated from the drive keys, so hills, walls and mud don't show.");
		Switch("Use the Drive Controls (rover speed, and R on the shifter)", () => c.Pedals, v => c.Pedals = v);
		PedalRow("Forward Key", false, () => c.ForwardKey, v => c.ForwardKey = v);
		PedalRow("Forward Stick, Pedal or Button", true, () => c.ForwardStick, v => c.ForwardStick = v);
		PedalRow("Brake and Reverse Key", false, () => c.BackKey, v => c.BackKey = v);
		PedalRow("Brake and Reverse Stick, Pedal or Button", true, () => c.BackStick, v => c.BackStick = v);
		Note("Click a box, then press the key, or push the stick or pedal most of the way and hold it a moment. Esc leaves it as it was. The shifter shows R while a brake and reverse control is held, in ships too.");
		Pick("Rover's Top Speed", new[] { 10, 15, 20, 25, 30, 35, 40, 50, 60 }.Select(m => (m.ToString(), $"{m} m/s  ·  {m * 2.2369:0} MPH")), () => c.RoverTop.ToString("0"), v => c.RoverTop = int.Parse(v));
		Note("Only the controls picked here, Shift, and a gamepad's triggers and left stick are looked at, only while you're at the controls with the game in front. Nothing is kept or sent, and the dash never presses anything.");

		Head("Speedometer and Jumps");
		Pick("In Quantum Travel", new[] { ("peg", "Needles pinned and fluttering"), ("light", "Numbers change to light speed") }, () => c.Quantum, v => c.Quantum = v);
		Pick("Display (Select cycles this)", DashEngine.Displays.Select((n, i) => (i.ToString(), n)), () => c.Display.ToString(), v => c.Display = int.Parse(v));

		Head("Engine Sound");
		Switch(e.Dash.Engine.Sound.Length > 0 ? e.Dash.Engine.Sound + ", Follows the RPM" : "Follows the RPM", () => c.Sound, v => { if (v != c.Sound) _s.ToggleSound(); });
		Slide("Volume", 0, 1, () => c.Volume, v => c.Volume = v);
		if (e.Dash.Engine.Turbo > 0) Slide("Turbo Whistle", 0, 1, () => c.Turbo, v => c.Turbo = v);
		Pick("Heard From", new[] { ("in", "In the cab"), ("out", "Beside the vehicle") }, () => c.Outside ? "out" : "in", v => c.Outside = v == "out");
		TextBlock from = Note("");
		if (_s.RecordingsFolder != null)
		{
			Buttons(("Look for My Recordings", _s.ReadRecordings));
			Note("Your own recordings go in " + _s.RecordingsFolder + ": .gls engine samples, or .wav loops named for their revs (engine-750.wav, exhaust-2100.wav). start.wav plays when the engine starts. A sound copied from the Engine Sound Lab goes there too, saved as sound.json.");
		}
		var test = new Button { Content = "Test the Sound" };
		test.Click += (_, _) => _s.SoundTest();
		_page.Children.Add(test);
		var level = new ProgressBar { Minimum = 0, Maximum = 1, Height = 8, MinWidth = 100 };
		_page.Children.Add(level);
		TextBlock say = Note("");
		Note("The test runs about 10 seconds: idle, rev, let off, blip. The game doesn't need to be running.");

		Head("Warning Lamps");
		foreach (LampSpec l in e.Dash.Lamps)
			Pick(l.Name, DashSources.Lamps.Select(x => (x.Id, x.Name)), () => e.LampSourceOf(l), v => { if (v == l.Source) e.Setup.Lamps.Remove(l.Id); else e.Setup.Lamps[l.Id] = v; });
		Buttons(("Lamp Test", e.LampTest));

		Head("Screen");
		if (_window)
		{
			Slide("Dash Size", .3, 1, () => c.Size, v => c.Size = v);
			Pick("Position in the Window", new[] { ("bottom", "Bottom edge"), ("center", "Center"), ("top", "Top edge") }, () => c.Edge, v => c.Edge = v);
		}
		Pick("Frame Rate Cap", new[] { ("30", "30"), ("60", "60") }, () => c.Fps.ToString(), v => c.Fps = int.Parse(v));
		Buttons(("Restore Defaults", () => { c.Restore(); _s.Apply(); }));

		Head("Hotkeys");
		Switch("Hotkeys On (they work while you're in the game)", () => c.HotkeysOn, v => c.HotkeysOn = v);
		foreach (DashAction a in DashKeys.Actions) HotkeyRow(a);
		Note("Click a box and press the keys you want. Backspace leaves it empty. They only work the dash, never the game.");

		Head("Sample Drive");
		Switch("Show Sample Data Instead of the Game", () => _s.Demo, v => _s.Demo = v);
		Buttons(DashDemo.Parts.Select((p, i) => (p.Name, (Action)(() => _s.Jump(i)))).ToArray());
		TextBlock status = Note("");
		Note("While the game is sending a vehicle, the sample is a 20-second preview, then the dash goes back to the game. Telemetry is read and shown on this PC only and is never uploaded. RPM is always simulated: the game doesn't send it.");
		_live = () => { check.Text = _s.Check(); level.Value = _s.SoundLevel; say.Text = _s.SoundStatus; from.Text = _s.Recorded ? "Playing your own recordings." : "Playing the built-in engine, made without any recordings."; status.Text = ignition.Text = _s.Status; test.Content = _s.Engine.Testing ? "Stop the Test" : "Test the Sound"; };
	}

	// ---- rows ----

	private void Head(string text) => _page.Children.Add(new TextBlock { Text = text, FontSize = 15, FontWeight = FontWeight.SemiBold, Margin = new Thickness(0, _page.Children.Count == 0 ? 0 : 14, 0, 2) });

	private TextBlock Note(string text, bool warn = false)
	{
		var t = new TextBlock { Text = text, FontSize = 12, Opacity = warn ? 1 : .75, TextWrapping = TextWrapping.Wrap };
		if (warn) t.Foreground = new SolidColorBrush(Color.FromRgb(255, 214, 102));
		_page.Children.Add(t);
		return t;
	}

	private void Row(string name, Control control)
	{
		var g = new Grid { ColumnDefinitions = new ColumnDefinitions("*,*") };
		g.Children.Add(new TextBlock { Text = name, TextWrapping = TextWrapping.Wrap, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 10, 0) });
		Grid.SetColumn(control, 1);
		g.Children.Add(control);
		_page.Children.Add(g);
	}

	private void Pick(string name, IEnumerable<(string Id, string Name)> options, Func<string> get, Action<string> set)
	{
		var box = new ComboBox { HorizontalAlignment = HorizontalAlignment.Stretch, MaxDropDownHeight = 420 };
		foreach (var (id, text) in options) box.Items.Add(new ComboBoxItem { Content = text, Tag = id });
		box.SelectionChanged += (_, _) => { if (!_filling && box.SelectedItem is ComboBoxItem { Tag: string id } && id != get()) { set(id); _s.Apply(); } };
		_fill.Add(() => box.SelectedItem = box.Items.OfType<ComboBoxItem>().FirstOrDefault(i => (string?)i.Tag == get()));
		Row(name, box);
	}

	private void Switch(string name, Func<bool> get, Action<bool> set)
	{
		var box = new CheckBox { Content = new TextBlock { Text = name, TextWrapping = TextWrapping.Wrap } };
		box.IsCheckedChanged += (_, _) => { if (!_filling && box.IsChecked is bool v && v != get()) { set(v); _s.Apply(); } };
		_fill.Add(() => box.IsChecked = get());
		_page.Children.Add(box);
	}

	private void Slide(string name, double min, double max, Func<double> get, Action<double> set)
	{
		var bar = new Slider { Minimum = min, Maximum = max, SmallChange = .01, LargeChange = .1 };
		bar.ValueChanged += (_, a) => { if (!_filling && Math.Abs(a.NewValue - get()) > .001) { set(a.NewValue); _s.Apply(); } };
		_fill.Add(() => { if (Math.Abs(bar.Value - get()) > .001) bar.Value = get(); });
		Row(name, bar);
	}

	/// <summary>A drive control: click, then use the key, stick, pedal or button.</summary>
	private void PedalRow(string name, bool stick, Func<string> get, Action<string> set)
	{
		var box = new Button { HorizontalAlignment = HorizontalAlignment.Stretch };
		var none = new Button { Content = "Clear" };
		var both = new Grid { ColumnDefinitions = new ColumnDefinitions("*,Auto"), Children = { box, none } };
		Grid.SetColumn(none, 1);
		none.Margin = new Thickness(6, 0, 0, 0);
		var wait = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(30) };
		int ticks = 0;
		void Show() => box.Content = PedalReader.Words(get()) is { Length: > 0 } w ? w : "None";
		void Stop() { wait.Stop(); Show(); }
		wait.Tick += (_, _) =>
		{
			// The mouse click or key that opened this has a moment to let go first.
			if (++ticks == 8) _s.Pedals.StartPicking();
			if (ticks <= 8) return;
			if (ticks > 400) { Stop(); return; }
			if (_s.Pedals.Picked(!stick, stick) is not { } got) return;
			wait.Stop();
			set(got);
			_s.Apply();
			Show();
		};
		box.Click += (_, _) =>
		{
			if (wait.IsEnabled) return;
			ticks = 0;
			box.Content = !stick ? "Press a key" : _s.Pedals.Devices == 0 ? "No stick or pedals found" : "Push it and hold";
			wait.Start();
		};
		box.AddHandler(KeyDownEvent, (_, k) => { if (!wait.IsEnabled) return; k.Handled = true; if (k.Key == Key.Escape) Stop(); }, RoutingStrategies.Tunnel);
		box.AddHandler(KeyUpEvent, (_, k) => { if (wait.IsEnabled || ticks > 8) k.Handled = true; ticks = 0; }, RoutingStrategies.Tunnel);
		box.DetachedFromVisualTree += (_, _) => wait.Stop();
		none.Click += (_, _) => { wait.Stop(); set(""); _s.Apply(); Show(); };
		_fill.Add(() => { if (!wait.IsEnabled) Show(); });
		Row(name, both);
	}

	private void HotkeyRow(DashAction a)
	{
		DashSettings c = _s.Settings;
		var box = new TextBox { IsReadOnly = true, Watermark = "None", MinWidth = 60 };
		var say = new TextBlock { FontSize = 12, TextWrapping = TextWrapping.Wrap, IsVisible = false, Foreground = new SolidColorBrush(Color.FromRgb(255, 214, 102)) };
		void Show()
		{
			box.Text = DashKeys.For(c, a);
			string? why = c.HotkeysOn ? _s.KeyProblems.GetValueOrDefault(a.Id) : null;
			say.Text = why == null ? "" : "Not working: " + why + ".";
			say.IsVisible = why != null;
		}
		box.GotFocus += (_, _) => { _s.PickingKey(true); box.Text = "Press the keys"; };
		box.LostFocus += (_, _) => { _s.PickingKey(false); Show(); };
		box.AddHandler(KeyDownEvent, (_, k) =>
		{
			if (k.Key == Key.Tab) return;
			k.Handled = true;
			string? text = k.Key is Key.Back && k.KeyModifiers == KeyModifiers.None ? "" : KeyText(k);
			if (text == null) return;                                                       // only Ctrl, Alt or Shift so far
			if (DashKeys.Parse(text, out string? problem) is not { } good) { say.Text = "Can't use that: " + problem + "."; say.IsVisible = true; return; }
			c.Hotkeys[a.Id] = good.Text;
			_s.PickingKey(false);
			_s.Apply();
			_s.PickingKey(true);
			Show();
		}, RoutingStrategies.Tunnel);
		_fill.Add(() => { if (!box.IsFocused) Show(); });
		Row(a.Name, new StackPanel { Spacing = 2, Children = { box, say } });
	}

	private static string? KeyText(KeyEventArgs k)
	{
		string? name = k.Key switch
		{
			>= Key.F1 and <= Key.F24 => "F" + (k.Key - Key.F1 + 1),
			>= Key.A and <= Key.Z => ((char)('A' + (k.Key - Key.A))).ToString(),
			>= Key.D0 and <= Key.D9 => (k.Key - Key.D0).ToString(),
			>= Key.NumPad0 and <= Key.NumPad9 => "Num" + (k.Key - Key.NumPad0),
			Key.PageUp => "PageUp", Key.PageDown => "PageDown", Key.Home => "Home", Key.End => "End", Key.Insert => "Insert", Key.Delete => "Delete",
			Key.Left => "Left", Key.Right => "Right", Key.Up => "Up", Key.Down => "Down",
			Key.LeftCtrl or Key.RightCtrl or Key.LeftAlt or Key.RightAlt or Key.LeftShift or Key.RightShift or Key.LWin or Key.RWin or Key.System => null,
			_ => "?"
		};
		return name == null ? null : (k.KeyModifiers.HasFlag(KeyModifiers.Control) ? "Ctrl+" : "") + (k.KeyModifiers.HasFlag(KeyModifiers.Alt) ? "Alt+" : "") + (k.KeyModifiers.HasFlag(KeyModifiers.Shift) ? "Shift+" : "") + name;
	}

	private void Buttons(params (string Name, Action Do)[] buttons)
	{
		var row = new WrapPanel { Orientation = Orientation.Horizontal };
		foreach (var (name, act) in buttons)
		{
			var b = new Button { Content = name, Margin = new Thickness(0, 0, 6, 6) };
			b.Click += (_, _) => act();
			row.Children.Add(b);
		}
		_page.Children.Add(row);
	}
}
