namespace Uplink.Dashes;

/// <summary>Where the player sits when the game sends no vehicle.</summary>
public enum DashSeat { None, Seated, Driver }

/// <summary>What the host has to say right now: a new frame (null when there's none since last time), and why there's no signal.</summary>
/// <param name="Readings">A frame the dash hasn't had yet, or null.</param>
/// <param name="Message">Shown on the dash's display when the game isn't sending, or null.</param>
/// <param name="Status">One line for the settings page.</param>
/// <param name="Hold">The trouble is short or in the connection: leave the needles where they are.</param>
/// <param name="Seat">With no vehicle in the frame, whether the player is at the controls anyway.</param>
/// <param name="SeatName">The game's name for the seat: it names the vehicle.</param>
/// <param name="Speed">With no vehicle in the frame, a real speed known some other way (Uplink's position reading), metres per second.</param>
public readonly record struct DashFeed(DashReadings? Readings, string? Message, string Status, bool Hold = false, DashSeat Seat = DashSeat.None, string SeatName = "", double? Speed = null);
