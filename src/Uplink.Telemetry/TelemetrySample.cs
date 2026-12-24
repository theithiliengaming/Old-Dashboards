using Proto = Sc.Game.Telemetry.V1;

namespace Uplink.Telemetry;

/// <summary>A made-up frame with most parts filled in: a Cutlass Black near Daymar, quantum spooling, a contract tracked.</summary>
internal static class TelemetrySample
{
	public static Proto.TelemetryStreamResponse Frame()
	{
		static Proto.Availability On() => new() { Enabled = true, Active = true };
		static Proto.Availability Off() => new() { Enabled = true, Active = false };
		long now = System.DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
		return new Proto.TelemetryStreamResponse
		{
			Header = new Proto.FrameHeader { Sequence = 48213, GameTimeUnixMs = now },
			Game = new Proto.GameFrame
			{
				State = Proto.GameState.InGame,
				GameMode = "SC_Default",
				Debug = new Proto.GameDebugInfo
				{
					Fps = 72, FrameTimeMs = 13.9f, MainThreadMs = 11.2f, RenderThreadMs = 9.8f, GpuMs = 12.4f,
					Vram = new Proto.VideoMemory { UsedMb = 9120, BudgetMb = 15800 },
					Network = new Proto.NetworkStats { PingMs = 48, PacketLossPercent = 0.2f, BitsPerSecondIn = 410000, BitsPerSecondOut = 52000 },
					Server = new Proto.ServerPerformance { Fps = 18, MinFrameTimeMs = 31, MaxFrameTimeMs = 140, HitchCount = 3 },
					UniverseTimeUnixMs = now, ShardId = "pub-use1b-sample", ShardName = "US East (sample)"
				}
			},
			Actor = new Proto.ActorFrame
			{
				Vitals = new Proto.ActorVitals
				{
					Health = new Proto.Gauge { Current = 92, Max = 100 },
					Oxygen = new Proto.Gauge { Current = 0.98f, Max = 1 },
					Hunger = new Proto.Gauge { Current = 64, Max = 100 },
					Thirst = new Proto.Gauge { Current = 41, Max = 100 },
					BodyTemperature = new Proto.Gauge { Current = 36.8f, Max = 42 },
					HeartRate = 96, Gravity = 0.36f, Pressure = 0.4f
				},
				State = new Proto.ActorState
				{
					Locomotion = Proto.ActorLocomotionState.Seated,
					CrewRole = Proto.ActorCrewRole.Pilot,
					SeatName = "Pilot seat",
					UecBalance = 1284550,
					OperatorMode = Proto.ActorOperatorMode.Flight,
					Location = new Proto.ActorLocation
					{
						Hierarchy =
						{
							new Proto.LocationName { Id = "Stanton", DisplayName = "Stanton" },
							new Proto.LocationName { Id = "Stanton2", DisplayName = "Crusader" },
							new Proto.LocationName { Id = "Stanton2b", DisplayName = "Daymar" }
						},
						Jurisdiction = new Proto.LocationName { Id = "Crusader", DisplayName = "Crusader Industries" }
					},
					TrackedContract = new Proto.ActorContract
					{
						Revision = 7,
						Details = new Proto.ContractDetails
						{
							Title = "Sample delivery",
							GiverName = "Covalex",
							CurrentObjective = new Proto.ContractObjective { Text = "Deliver 3/5 boxes to Shubin SMO-18" },
							ObjectivesCompleted = 2,
							ObjectivesTotal = 5,
							EndsAtUnixMs = now + 38 * 60 * 1000
						}
					},
					PlayerName = "Sample_Pilot"
				},
				Environment = new Proto.ActorEnvironment { ExternalTemperature = -48, AmbientRadiationRate = 0.02f, BreathableAtmosphere = false }
			},
			Vehicle = new Proto.VehicleFrame
			{
				State = new Proto.VehicleState
				{
					Name = "Drake Cutlass Black",
					ClassName = "DRAK_Cutlass_Black",
					Manufacturer = "Drake Interplanetary",
					Type = Proto.VehicleType.Spaceship,
					LightsEnabled = true,
					Doors = new Proto.VehicleDoorState { OpenState = Proto.VehicleDoorState.Types.DoorOpenState.Closed, LockState = Proto.VehicleDoorState.Types.DoorLockState.Locked },
					Annunciators = new Proto.VehicleAnnunciator
					{
						Pwr = Proto.VehicleAnnunciator.Types.AnnunciatorState.Nominal,
						Wpn = Proto.VehicleAnnunciator.Types.AnnunciatorState.Off,
						Thr = Proto.VehicleAnnunciator.Types.AnnunciatorState.Nominal,
						Shld = Proto.VehicleAnnunciator.Types.AnnunciatorState.MinorOn,
						Cool = Proto.VehicleAnnunciator.Types.AnnunciatorState.Nominal,
						Qdrv = Proto.VehicleAnnunciator.Types.AnnunciatorState.Nominal,
						Radr = Proto.VehicleAnnunciator.Types.AnnunciatorState.Nominal,
						Prox = Proto.VehicleAnnunciator.Types.AnnunciatorState.MinorFlashing,
						Hit = Proto.VehicleAnnunciator.Types.AnnunciatorState.Nominal,
						Misl = Proto.VehicleAnnunciator.Types.AnnunciatorState.Nominal
					},
					Flight = new Proto.VehicleFlight
					{
						State = new Proto.VehicleFlightState { IsLanded = false, Gear = Proto.VehicleComponentDeploymentState.Retracted, Vtol = Proto.VehicleComponentDeploymentState.Deployed },
						Settings = new Proto.VehicleFlightSettings
						{
							IfcsCoupled = On(), IfcsEsp = Off(), IfcsGravityCompensation = On(), IfcsGSafe = On(), IfcsCruiseMode = Off(),
							IfcsSpeedLimiter = On(), IfcsProximityAssist = On(), IfcsProximityAssistLanding = On(), IfcsStability = On(),
							IfcsCore = On(), IfcsWindCompensation = Off(), IfcsCommandBehaviour = Off()
						},
						Instruments = new Proto.VehicleFlightInstruments
						{
							Speed = 186.4f, HydrogenFuel = 0.71f, QuantumFuel = 0.88f,
							GMeter = new Proto.Gauge { Current = 1.4f, Max = 4.2f },
							Boost = new Proto.VehicleThrusterBoost { Engaged = false, Output = 0.0f, Reserves = 0.82f, Critical = false },
							Altitude = 1834f, RadarAltitude = 212.5f, VerticalSpeedIndicator = -4.6f, AtmosphericDensity = 0.42f, Heading = 247.3f
						}
					},
					Power = new Proto.VehiclePowerState { Powerplants = true, Engines = true, Weapons = false, Coolers = true, LifeSupport = true, GravityGenerators = true, Sensors = true, ShieldGenerators = true, ShieldEmitters = true },
					Shields = new Proto.VehicleShields { Level = 0.86f, Faces = { 0.92f, 0.78f } },
					Health = 0.94f,
					MasterMode = new Proto.VehicleMasterModeState { Mode = Proto.VehicleMasterMode.Navigation, Spooled = true },
					QuantumTravel = new Proto.VehicleQuantumTravel
					{
						State = Proto.QuantumTravelState.Aligning, SpoolRatio = 0.65f, CalibrationRatio = 0.4f,
						Destination = new Proto.LocationName { Id = "ArcCorp", DisplayName = "ArcCorp" }
					}
				}
			},
			Weapons = new Proto.WeaponsFrame
			{
				Settings = new Proto.WeaponsSettings { GimbalsLocked = false, StaggeredFire = true },
				PresetIndex = 0,
				PresetName = "All Weapons",
				Weapons =
				{
					new Proto.WeaponState { Name = "CF-337 Panther Repeater", IsPowered = false, ReadyToFire = false, ContainedInPreset = true },
					new Proto.WeaponState { Name = "CF-337 Panther Repeater", IsPowered = false, ReadyToFire = false, ContainedInPreset = true }
				},
				Countermeasures =
				{
					new Proto.Countermeasures { Type = Proto.Countermeasures.Types.CountermeasureType.Decoy, Amount = 24 },
					new Proto.Countermeasures { Type = Proto.Countermeasures.Types.CountermeasureType.Noise, Amount = 6 }
				}
			}
		};
	}
}
