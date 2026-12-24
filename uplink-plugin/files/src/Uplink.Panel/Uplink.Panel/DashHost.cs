using System.IO;
using Uplink.Contracts;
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
			() => GameTelemetryHub.Current?.Fields() ?? System.Array.Empty<TelemetryField>());
		string own = UserData.In("dashes");
		try { Directory.CreateDirectory(own); } catch (System.Exception ex) when (ex is IOException or System.UnauthorizedAccessException) { }
		return new DashSession(UserData.In("dashes.json"), own, UserData.In("dash-sounds"), feed.Next);
	}
}
