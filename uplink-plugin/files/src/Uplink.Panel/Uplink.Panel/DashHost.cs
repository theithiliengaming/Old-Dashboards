using System.IO;
using Uplink.Contracts;
using Uplink.Dashes;
using Uplink.Dashes.App;
using Uplink.Dashes.Views;
using Uplink.Telemetry;

namespace Uplink.Panel;

/// <summary>
/// The Dashes plugin inside Uplink: one running dash, read from Uplink's own telemetry connection, shown wherever its panel is
/// (on the game, in the app, in a window, on a custom tab). Made the first time it's shown. Local only, like all telemetry.
/// </summary>
public static class DashHost
{
	/// <summary>Size of the panel at scale 1.</summary>
	public const double Width = 720, Height = 246;

	private static DashSession? _session;

	public static DashSession Session => _session ??= Make();

	private static DashSession Make()
	{
		var feed = new DashTelemetry(
			() => GameTelemetryHub.Current?.Status ?? TelemetryStatus.Off,
			() => GameTelemetryHub.Current?.StatusText ?? "Game telemetry is off - switch it on in the Telemetry tab ▸ Connection",
			() => GameTelemetryHub.Current?.Latest,
			() => GameTelemetryHub.Current?.Fields() ?? System.Array.Empty<TelemetryField>()) { Attitude = Fresh, Speed = () => _moving.At(Seconds), Reconnect = () => GameTelemetryHub.Current?.Reconnect() };
		string own = UserData.In("dashes");
		try { Directory.CreateDirectory(own); } catch (System.Exception ex) when (ex is IOException or System.UnauthorizedAccessException) { }
		return new DashSession(UserData.In("dashes.json"), own, UserData.In("dash-sounds"), feed.Next) { Report = feed.Report, Reconnect = feed.Refresh };
	}

	private static readonly PositionSpeed _moving = new();
	private static double Seconds => System.Environment.TickCount64 / 1000.0;

	/// <summary>Where you are (kilometres), from Uplink's position reading: the game sends no speed for ground vehicles.</summary>
	public static void Moved(double x, double y, double z, string place, System.DateTime utc)
	{
		double age = (System.DateTime.UtcNow - utc).TotalSeconds;
		_moving.Add(x, y, z, place, Seconds - (age is > 0 and < 5 ? age : 0));
	}

	private static (double Pitch, double Bank)? _view;
	private static long _viewAt;

	/// <summary>The view's real pitch and bank, from Uplink's position reading, for the artificial horizon. Null when it isn't known.</summary>
	public static void View(double right, double ahead, double above) { _view = DashMotion.FromUp(right, ahead, above); _viewAt = System.Environment.TickCount64; }

	/// <summary>Only while position reading is fresh; after that the dash works pitch and bank out from telemetry again.</summary>
	private static (double Pitch, double Bank)? Fresh() => System.Environment.TickCount64 - _viewAt < 2500 ? _view : null;
}
