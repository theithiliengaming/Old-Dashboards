using System;
using System.IO;
using System.Text.Json;
using Avalonia;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Styling;
using Avalonia.Themes.Fluent;
using Uplink.Dashes.Views;
using Uplink.Panel;
using Uplink.Telemetry;

namespace Uplink.Dashes.App;

internal static class Program
{
	[STAThread]
	public static void Main(string[] args)
	{
		AppDomain.CurrentDomain.UnhandledException += (_, e) => Log(e.ExceptionObject as Exception);
		if (args.Length == 2 && args[0] == "--sound-check") { SoundCheck(args[1]); return; }
		try { BuildAvaloniaApp().StartWithClassicDesktopLifetime(args); }
		catch (Exception ex) { Log(ex); throw; }
	}

	/// <summary>Plays the first dash's engine for a few seconds and writes how it went: for the build's own test.</summary>
	private static void SoundCheck(string file)
	{
		using var o = new SoundOut();
		var s = new EngineSound(DashLibrary.Load(null).Find(null).Engine);
		s.Set(1500, .5, .8, .6, false);
		o.Start(s);
		double top = 0;
		for (int i = 0; i < 40; i++) { System.Threading.Thread.Sleep(100); top = Math.Max(top, o.Level); }
		File.WriteAllText(file, o.Problem ?? $"played, level {top:0.00}, blocks {o.Blocks}");
	}

	public static AppBuilder BuildAvaloniaApp() => AppBuilder.Configure<DashApp>().UsePlatformDetect().WithInterFont();

	/// <summary>The player's folder: settings, crash log, and dashes\ for their own dash files.</summary>
	public static string Folder { get; } = MakeFolder();

	private static string MakeFolder()
	{
		string beside = AppContext.BaseDirectory;
		try
		{
			string local = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
			// portable.txt beside the program keeps everything beside it, as in Uplink.
			string f = File.Exists(Path.Combine(beside, "portable.txt")) || local.Length == 0 ? beside : Path.Combine(local, "Interstellar", "Dashes");
			Directory.CreateDirectory(Path.Combine(f, "dashes"));
			return f;
		}
		catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { return beside; }
	}

	private static void Log(Exception? ex)
	{
		try { File.AppendAllText(Path.Combine(Folder, "crash.log"), $"==== {DateTime.Now:yyyy-MM-dd HH:mm:ss}{Environment.NewLine}{ex}{Environment.NewLine}{Environment.NewLine}"); }
		catch (Exception) { }
	}
}

/// <summary>Connection to the game, kept in connection.json with the passphrase encrypted for this Windows user (DPAPI).</summary>
public sealed class Connection : IDisposable
{
	private sealed record Saved(string Address, string Passphrase);

	private static string FilePath => Path.Combine(Program.Folder, "connection.json");
	private Saved _saved = new(TelemetryText.DefaultAddress, "");

	public GameTelemetryClient Client { get; } = new();
	public string Address => _saved.Address;
	public bool HasPassphrase => ProtectedSecret.Reveal(_saved.Passphrase).Length > 0;
	public string Words => TelemetryText.Status(Client.Status, Client.Detail);

	public Connection()
	{
		try { if (File.Exists(FilePath) && JsonSerializer.Deserialize<Saved>(File.ReadAllText(FilePath)) is { } s) _saved = s; }
		catch (Exception ex) when (ex is IOException or JsonException or UnauthorizedAccessException) { }
		Connect();
	}

	/// <summary>Uses a pasted passphrase and remembers it. Returns the problem, or null.</summary>
	public string? Use(string? pasted)
	{
		string? pass = TelemetryText.Passphrase(pasted, out string? problem);
		if (pass == null) return problem;
		string kept = ProtectedSecret.Protect(pass);
		// Never written in plain text: if Windows can't encrypt it, it lasts until the app closes.
		_saved = _saved with { Passphrase = kept };
		if (ProtectedSecret.IsProtected(kept)) Save();
		Connect();
		return null;
	}

	public void Forget() { _saved = _saved with { Passphrase = "" }; Save(); Connect(); }

	public void Connect()
	{
		string? pass = TelemetryText.Passphrase(ProtectedSecret.Reveal(_saved.Passphrase), out _);
		if (pass == null) Client.Stop(TelemetryStatus.NoPassphrase);
		else Client.Start(TelemetryText.Address(_saved.Address, out _) ?? TelemetryText.DefaultAddress, pass);
	}

	private void Save()
	{
		try { File.WriteAllText(FilePath, JsonSerializer.Serialize(_saved)); }
		catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
	}

	public void Dispose() => Client.Dispose();
}

public sealed class DashApp : Application
{
	public override void Initialize()
	{
		RequestedThemeVariant = ThemeVariant.Dark;
		Styles.Add(new FluentTheme());
	}

	public override void OnFrameworkInitializationCompleted()
	{
		if (ApplicationLifetime is IClassicDesktopStyleApplicationLifetime desktop)
		{
			var connection = new Connection();
			var feed = new DashTelemetry(() => connection.Client.Status, () => connection.Words, () => connection.Client.Latest, connection.Client.LatestFields) { Reconnect = connection.Connect };
			var session = new DashSession(Path.Combine(Program.Folder, "dashes.json"), Path.Combine(Program.Folder, "dashes"), Path.Combine(Program.Folder, "dash-sounds"), feed.Next)
			{
				// With nothing to connect to yet, open on the sample drive so there's something to see.
				Demo = !connection.HasPassphrase,
				Report = feed.Report,
				Reconnect = feed.Refresh
			};
			if (!session.Settings.SoundOffered) { session.Settings.SoundOffered = session.Settings.Sound = true; session.Apply(); }
			desktop.MainWindow = new DashWindow(session, connection);
			desktop.Exit += (_, _) => { session.Dispose(); connection.Dispose(); };
		}
		base.OnFrameworkInitializationCompleted();
	}
}
