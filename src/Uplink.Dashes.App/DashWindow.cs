using System;
using System.Linq;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Threading;
using Uplink.Dashes.Views;

namespace Uplink.Dashes.App;

/// <summary>
/// The dash and nothing else: no title bar. Drag it by the panel, resize it by the corner, and move the mouse over it for
/// its buttons. Always on top and see-through round the edges when asked, to sit over a borderless game.
/// </summary>
public sealed class DashWindow : Window
{
	private readonly DashSession _s;
	private readonly DashView _view;
	private readonly StackPanel _bar;
	private readonly Border _grip;
	private readonly TextBlock _status = new() { FontSize = 12, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(6, 0) };
	private readonly DispatcherTimer _idle = new() { Interval = TimeSpan.FromSeconds(3) };
	private readonly Button _top, _clear, _sound;
	private SettingsWindow? _settings;
	private readonly Connection _connection;

	public DashWindow(DashSession session, Connection connection)
	{
		(_s, _connection) = (session, connection);
		Title = "Interstellar Dashes";
		SystemDecorations = SystemDecorations.None;
		TransparencyLevelHint = new[] { WindowTransparencyLevel.Transparent };
		MinWidth = 260;
		MinHeight = 90;
		_view = new DashView(session) { HorizontalAlignment = HorizontalAlignment.Center };
		Button B(string text, string tip, Action act) { var b = new Button { Content = text, FontSize = 12, Padding = new Thickness(10, 6), MinHeight = 32 }; ToolTip.SetTip(b, tip); b.Click += (_, _) => act(); return b; }
		_sound = B("Sound", "Engine sound on or off", session.ToggleSound);
		_top = B("On Top", "Keep the dash over the game (run the game borderless)", () => { _s.Settings.OnTop = !_s.Settings.OnTop; _s.Apply(); });
		_clear = B("Clear", "See through round the edges", () => { _s.Settings.ClusterOnly = !_s.Settings.ClusterOnly; _s.Apply(); });
		_bar = new StackPanel
		{
			Orientation = Orientation.Horizontal, Spacing = 4, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Top, Margin = new Thickness(6), IsVisible = false,
			Children = { B("Settings", "Pick a dash, change gauges, lamps, sound and size", Settings), _sound, _top, _clear, _status, B("–", "Minimize", () => WindowState = WindowState.Minimized), B("✕", "Close", Close) }
		};
		_grip = new Border { Width = 26, Height = 26, HorizontalAlignment = HorizontalAlignment.Right, VerticalAlignment = VerticalAlignment.Bottom, Background = new SolidColorBrush(Color.FromArgb(150, 120, 130, 126)), CornerRadius = new CornerRadius(8, 0, 0, 0), Cursor = new Cursor(StandardCursorType.BottomRightCorner), IsVisible = false };
		_grip.PointerPressed += (_, e) => { if (e.GetCurrentPoint(this).Properties.IsLeftButtonPressed) { BeginResizeDrag(WindowEdge.SouthEast, e); e.Handled = true; } };
		Content = new Avalonia.Controls.Panel { Children = { _view, _bar, _grip } };

		PointerPressed += (_, e) => { if (!e.Handled && e.GetCurrentPoint(this).Properties.IsLeftButtonPressed) BeginMoveDrag(e); };
		PointerMoved += (_, _) => Wake();
		PointerExited += (_, _) => { if (_settings == null) Sleep(); };
		_idle.Tick += (_, _) => Sleep();
		KeyDown += (_, e) => { if (Key(e.Key)) e.Handled = true; };
		SizeChanged += (_, _) => Fit();
		session.Changed += Fit;
		Closing += (_, _) =>
		{
			if (WindowState == WindowState.Normal) (_s.Settings.WindowX, _s.Settings.WindowY, _s.Settings.WindowW) = (Position.X, Position.Y, Width);
			_s.Settings.Save(System.IO.Path.Combine(Program.Folder, "dashes.json"));
			_settings?.Close();
		};
		Opened += (_, _) => { OnScreen(); if (Environment.GetCommandLineArgs().Contains("--settings")) Settings(); };
		double w = Math.Clamp(session.Settings.WindowW ?? 1100, 260, 8000);
		Width = w;
		Height = Math.Max(90, w / _view.Shape);
		if (session.Settings is { WindowX: double x, WindowY: double y }) { WindowStartupLocation = WindowStartupLocation.Manual; Position = new PixelPoint((int)x, (int)y); }
		else WindowStartupLocation = WindowStartupLocation.CenterScreen;
		Fit();
	}

	/// <summary>A monitor may have gone since last time: come back to one that's there.</summary>
	private void OnScreen()
	{
		if (Screens.All.Any(s => s.Bounds.Intersects(new PixelRect(Position, new PixelSize(200, 60)))) || Screens.Primary is not { } p) return;
		Position = new PixelPoint(p.WorkingArea.X + 40, p.WorkingArea.Y + 40);
	}

	private void Fit()
	{
		DashSettings c = _s.Settings;
		Background = c.ClusterOnly || _s.Hidden ? Brushes.Transparent : new SolidColorBrush(Color.FromRgb(18, 19, 20));
		if (Topmost != c.OnTop) Topmost = c.OnTop;
		double w = Math.Max(1, ClientSize.Width), h = Math.Max(1, ClientSize.Height), fit = Math.Min(w, h * _view.Shape) * c.Size;
		_view.Width = fit;
		_view.Height = fit / _view.Shape;
		_view.VerticalAlignment = c.Edge switch { "top" => VerticalAlignment.Top, "bottom" => VerticalAlignment.Bottom, _ => VerticalAlignment.Center };
		void Lit(Button b, bool on) => b.FontWeight = on ? FontWeight.Bold : FontWeight.Normal;
		Lit(_sound, c.Sound);
		_sound.Content = c.Sound ? "Sound: On" : "Sound: Off";
		Lit(_top, c.OnTop);
		Lit(_clear, c.ClusterOnly);
	}

	private void Wake() { _status.Text = _s.Status; _bar.IsVisible = _grip.IsVisible = true; _idle.Stop(); _idle.Start(); }
	private void Sleep() { _idle.Stop(); if (!_bar.IsPointerOver) _bar.IsVisible = _grip.IsVisible = false; }

	private bool Key(Key k)
	{
		switch (k)
		{
			case Avalonia.Input.Key.L: _s.Press("light"); return true;
			case Avalonia.Input.Key.M: _s.Press("select"); return true;
			case Avalonia.Input.Key.T: _s.Press("trip"); return true;
			case Avalonia.Input.Key.E: _s.ToggleSound(); return true;
			case Avalonia.Input.Key.R: _s.SoundTest(); return true;
			case Avalonia.Input.Key.S: Settings(); return true;
			case Avalonia.Input.Key.F: WindowState = WindowState == WindowState.FullScreen ? WindowState.Normal : WindowState.FullScreen; return true;
			default: return false;
		}
	}

	private void Settings()
	{
		if (_settings != null) { _settings.Activate(); return; }
		_settings = new SettingsWindow(_s, _connection) { Topmost = Topmost };
		_settings.Closed += (_, _) => _settings = null;
		_settings.Show(this);
	}
}

/// <summary>Settings beside the dash, so changes show as they're made.</summary>
public sealed class SettingsWindow : Window
{
	public SettingsWindow(DashSession session, Connection connection)
	{
		Title = "Interstellar Dashes · Settings";
		Width = 520;
		Height = 760;
		MinWidth = 380;
		var pass = new TextBox { PasswordChar = '•', Watermark = connection.HasPassphrase ? "Saved. Paste a new one to replace it" : "Paste the passphrase from the game" };
		var say = new TextBlock { FontSize = 12, TextWrapping = TextWrapping.Wrap, Opacity = .85 };
		var use = new Button { Content = "Connect" };
		var forget = new Button { Content = "Forget It" };
		use.Click += (_, _) =>
		{
			if (string.IsNullOrWhiteSpace(pass.Text) && connection.HasPassphrase) { connection.Connect(); session.Demo = false; session.Apply(); return; }
			if (connection.Use(pass.Text) is { } problem) { say.Text = "That passphrase can't be right: " + problem + "."; return; }
			pass.Text = "";
			session.Demo = false;
			session.Apply();
		};
		forget.Click += (_, _) => connection.Forget();
		var tick = new DispatcherTimer { Interval = TimeSpan.FromSeconds(1) };
		tick.Tick += (_, _) => say.Text = connection.Words;
		Opened += (_, _) => { say.Text = connection.Words; tick.Start(); };
		Closed += (_, _) => tick.Stop();
		TextBlock T(string s, double size = 12, double o = .8) => new() { Text = s, FontSize = size, Opacity = o, TextWrapping = TextWrapping.Wrap };
		var game = new StackPanel
		{
			Spacing = 8, Margin = new Thickness(0, 0, 0, 10),
			Children =
			{
				new TextBlock { Text = "Star Citizen", FontSize = 15, FontWeight = FontWeight.SemiBold },
				T("In the game: Options ▸ Comms, FOIP, VR & Head Tracking ▸ Game Telemetry = Yes, then click Game Telemetry Passphrase to copy it."),
				pass,
				new StackPanel { Orientation = Orientation.Horizontal, Spacing = 6, Children = { use, forget } },
				say
			}
		};
		var about = T("Interstellar Dashes is made by Interstellar eSports. It is unofficial and independent, neither endorsed nor supported by Roberts Space Industries or Cloud Imperium Games. Compatible with the Star Citizen SDK. Your own dashes go in " + System.IO.Path.Combine(Program.Folder, "dashes") + ".", 11, .7);
		about.Margin = new Thickness(0, 16, 0, 0);
		var page = new StackPanel { Margin = new Thickness(18), Children = { new DashSettingsView(session, window: true, more: game), about } };
		Content = new ScrollViewer { Content = page };
	}
}
