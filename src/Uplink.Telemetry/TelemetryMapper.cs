using System;
using System.Collections;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text;
using Google.Protobuf;
using Google.Protobuf.Reflection;
using Proto = Sc.Game.Telemetry.V1;

namespace Uplink.Telemetry;

/// <summary>Turns the game's frame (CIG's schema, sc.game.telemetry.v1) into Co-Driver's plain types.</summary>
internal static class TelemetryMapper
{
	public static TelemetrySnapshot Snapshot(Proto.TelemetryStreamResponse f, DateTime receivedUtc)
	{
		Proto.GameFrame? game = f.Game;
		Proto.ActorState? actor = f.Actor?.State;
		var location = new List<string>();
		if (actor?.Location is { } loc)
			foreach (Proto.LocationName n in loc.Hierarchy)
				location.Add(n.DisplayName.Length > 0 ? n.DisplayName : n.Id);
		return new TelemetrySnapshot(
			receivedUtc,
			f.Header?.Sequence ?? 0,
			f.Header?.GameTimeUnixMs ?? 0,
			game?.State switch
			{
				Proto.GameState.FrontEnd => TelemetryGameState.Menus,
				Proto.GameState.Loading => TelemetryGameState.Loading,
				Proto.GameState.InGame => TelemetryGameState.InGame,
				_ => TelemetryGameState.Unknown
			},
			game?.MenuOpen ?? false,
			game?.GameMode ?? "",
			f.Actor != null,
			actor?.Locomotion switch
			{
				Proto.ActorLocomotionState.OnFoot => TelemetryLocomotion.OnFoot,
				Proto.ActorLocomotionState.Eva => TelemetryLocomotion.Eva,
				Proto.ActorLocomotionState.Seated => TelemetryLocomotion.Seated,
				_ => TelemetryLocomotion.Unknown
			},
			actor?.CrewRole == Proto.ActorCrewRole.Pilot,
			actor?.PlayerName ?? "",
			location,
			Vehicle(f.Vehicle?.State));
	}

	private static TelemetryVehicle? Vehicle(Proto.VehicleState? v)
	{
		if (v == null) return null;
		Proto.VehicleFlightInstruments? i = v.Flight?.Instruments;
		return new TelemetryVehicle(
			v.Name,
			v.ClassName,
			v.Manufacturer,
			v.Type switch
			{
				Proto.VehicleType.Spaceship => TelemetryVehicleType.Spaceship,
				Proto.VehicleType.Ground => TelemetryVehicleType.Ground,
				Proto.VehicleType.Gravlev => TelemetryVehicleType.Gravlev,
				Proto.VehicleType.Boat => TelemetryVehicleType.Boat,
				_ => TelemetryVehicleType.Unknown
			},
			i == null ? null : Heading(i.Heading),
			i == null ? null : TelemetryText.Number(i.Speed),
			i != null && i.HasAltitude ? TelemetryText.Number(i.Altitude) : null,
			i == null ? null : TelemetryText.Number(i.RadarAltitude),
			i == null ? null : TelemetryText.Number(i.VerticalSpeedIndicator),
			v.Flight?.State?.IsLanded,
			v.HasHealth ? TelemetryText.Number(v.Health) : null);
	}

	private static double? Heading(float h) => TelemetryText.Number(h) is double d ? ((d % 360) + 360) % 360 : null;

	public static TelemetryEventKind? Event(Proto.GameEvent.Types.GameEventType t) => t switch
	{
		Proto.GameEvent.Types.GameEventType.ActorSpawn => TelemetryEventKind.Spawn,
		Proto.GameEvent.Types.GameEventType.ActorDead => TelemetryEventKind.Dead,
		Proto.GameEvent.Types.GameEventType.ActorEnterSeat => TelemetryEventKind.EnterSeat,
		Proto.GameEvent.Types.GameEventType.ActorLeaveSeat => TelemetryEventKind.LeaveSeat,
		Proto.GameEvent.Types.GameEventType.ActorRespawn => TelemetryEventKind.Respawn,
		Proto.GameEvent.Types.GameEventType.ActorDowned => TelemetryEventKind.Downed,
		_ => null
	};
}

/// <summary>One value of a frame for the telemetry viewer: where it is (game.state, vehicle.state.flight.instruments.speed) and its text.</summary>
public readonly record struct TelemetryField(string Path, string Text, double? Number = null)
{
	/// <summary>The top-level part (game, actor, vehicle, weapons…).</summary>
	public string Part => Path.IndexOf('.') is int i and > 0 ? Path[..i] : Path;
}

/// <summary>Lists every field a frame carries, by walking CIG's schema, so new fields in a game patch show up without a Co-Driver update.</summary>
public static class TelemetryFields
{
	public static IReadOnlyList<TelemetryField> Flatten(IMessage message)
	{
		var list = new List<TelemetryField>(160);
		Walk(message, "", list);
		return list;
	}

	/// <summary>Adds the fields of a message that sits at <paramref name="prefix"/> (for details the game sends only once).</summary>
	public static void Append(IMessage message, string prefix, List<TelemetryField> list) => Walk(message, prefix, list);

	private static void Walk(IMessage m, string prefix, List<TelemetryField> list)
	{
		foreach (FieldDescriptor f in m.Descriptor.Fields.InFieldNumberOrder())
		{
			string path = prefix.Length == 0 ? f.Name : prefix + "." + f.Name;
			if (f.IsRepeated)
			{
				if (f.Accessor.GetValue(m) is not IList items || items.Count == 0) continue;
				for (int i = 0; i < items.Count; i++)
				{
					object? item = items[i];
					string at = path + "[" + i + "]";
					if (item is IMessage sub) Walk(sub, at, list);
					else list.Add(new TelemetryField(at, Value(f, item), Number(f, item)));
				}
				continue;
			}
			if (f.FieldType == FieldType.Message)
			{
				if (f.Accessor.GetValue(m) is IMessage sub) Walk(sub, path, list);
				continue;
			}
			if (f.HasPresence && !f.Accessor.HasValue(m)) continue;
			object? v = f.Accessor.GetValue(m);
			list.Add(new TelemetryField(path, Value(f, v), Number(f, v)));
		}
	}

	/// <summary>The value as a number (bool 1/0, enum number), or null for text.</summary>
	private static double? Number(FieldDescriptor f, object? v)
	{
		if (v == null) return null;
		try
		{
			return f.FieldType switch
			{
				FieldType.String or FieldType.Bytes or FieldType.Message or FieldType.Group => null,
				FieldType.Bool => (bool)v ? 1 : 0,
				FieldType.Enum => Convert.ToInt32(v, CultureInfo.InvariantCulture),
				_ => TelemetryText.Number(Convert.ToDouble(v, CultureInfo.InvariantCulture))
			};
		}
		catch (Exception ex) when (ex is InvalidCastException or FormatException or OverflowException) { return null; }
	}

	private static string Value(FieldDescriptor f, object? v)
	{
		if (v == null) return "-";
		switch (f.FieldType)
		{
			case FieldType.Enum:
			{
				int n = Convert.ToInt32(v, CultureInfo.InvariantCulture);
				string? name = f.EnumType.FindValueByNumber(n)?.Name;
				return name == null ? n.ToString(CultureInfo.InvariantCulture) : TelemetryText.Words(name, Screaming(f.EnumType.Name) + "_");
			}
			case FieldType.Float:
			case FieldType.Double:
			{
				double d = Convert.ToDouble(v, CultureInfo.InvariantCulture);
				return TelemetryText.Number(d) is double ok ? ok.ToString(Math.Abs(ok) >= 1000 ? "0.#" : "0.###", CultureInfo.InvariantCulture) + Unit(f.Name) : "-";
			}
			case FieldType.Bool:
				return (bool)v ? "yes" : "no";
			case FieldType.Int64:
			case FieldType.SInt64:
			case FieldType.SFixed64:
				if (f.Name.EndsWith("_unix_ms", StringComparison.Ordinal))
				{
					long ms = Convert.ToInt64(v, CultureInfo.InvariantCulture);
					if (ms > 0 && ms < 253402300799000) return DateTimeOffset.FromUnixTimeMilliseconds(ms).UtcDateTime.ToString("yyyy-MM-dd HH:mm:ss.fff", CultureInfo.InvariantCulture) + " UTC";
				}
				return Convert.ToInt64(v, CultureInfo.InvariantCulture).ToString("N0", CultureInfo.InvariantCulture);
			case FieldType.String:
				return ((string)v).Length == 0 ? "-" : (string)v;
			default:
				return Convert.ToString(v, CultureInfo.InvariantCulture) ?? "-";
		}
	}

	/// <summary>Units the schema's comments give, by field name.</summary>
	private static string Unit(string name) => name switch
	{
		"speed" or "vertical_speed_indicator" => " m/s",
		"altitude" or "radar_altitude" or "remaining_distance_m" => " m",
		"heading" => "°",
		"atmospheric_density" => " kg/m³",
		"heart_rate" => " bpm",
		"gravity" => " G",
		"pressure" => " atm",
		"external_temperature" => " °C",
		"eta_seconds" => " s",
		"ping_ms" or "frame_time_ms" or "main_thread_ms" or "render_thread_ms" or "gpu_ms" or "min_frame_time_ms" or "max_frame_time_ms" => " ms",
		"packet_loss_percent" => " %",
		_ => ""
	};

	/// <summary>DoorOpenState → DOOR_OPEN_STATE (the prefix of the game's enum value names).</summary>
	private static string Screaming(string name)
	{
		var b = new StringBuilder(name.Length + 6);
		for (int i = 0; i < name.Length; i++)
		{
			if (i > 0 && char.IsUpper(name[i]) && char.IsLower(name[i - 1])) b.Append('_');
			b.Append(char.ToUpperInvariant(name[i]));
		}
		return b.ToString();
	}
}
