using System;
using System.Collections.Generic;
using System.Linq;

namespace Uplink.Dashes;

/// <summary>A made-up drive and flight, so a dash can be seen working without the game. Clearly labelled as sample data wherever it shows.</summary>
public sealed class DashDemo
{
	public static readonly IReadOnlyList<(string Name, double Seconds)> Parts = new (string, double)[]
	{
		("Rover", 26), ("Cold Start", 9), ("Takeoff", 11), ("SCM", 13), ("Combat", 22), ("NAV", 15), ("Quantum", 19), ("Landing", 22)
	};
	private static readonly double[] StartSpeed = { 0, 0, 0, 60, 200, 220, 900, 240 };
	private static readonly double Total = Parts.Sum(p => p.Seconds);

	private double _t = 46, _speed = 180, _fuel = .86, _boost = 1, _hull = 1;
	private readonly double[] _shield = { 1, 1, 1, 1 };

	public void Jump(int part)
	{
		_t = Parts.Take(part).Sum(p => p.Seconds);
		_speed = StartSpeed[part];
	}

	/// <summary>Goes straight to a moment (seconds from the start), for pictures and checks.</summary>
	public void At(double seconds, double speed) { _t = seconds; _speed = speed; }

	public DashReadings Next(double dt)
	{
		_t += dt;
		double t = _t % Total;
		int p = 0;
		while (t >= Parts[p].Seconds) t -= Parts[p++].Seconds;
		bool rover = p == 0, start = p == 1, takeoff = p == 2, fight = p == 4, nav = p == 5, jump = p == 6, land = p == 7;
		bool on = !start || t > 3, engines = !start || t > 5;
		if ((rover || start) && t < 1) { _fuel = .93; _hull = 1; _boost = 1; Array.Fill(_shield, 1); if (t < .2) _speed = 0; }
		double goal = 0, accel = 30;
		bool boost = false;
		int mode = 2, quantum = 2, hit = 1, missile = 1;
		double hill = !rover ? 0 : t is > 8 and < 17 ? .24 : t is >= 17 and < 19 ? -.12 : 0;
		if (rover) { goal = t < 2 ? 0 : t < 8 ? 26 : t < 17 ? 8 : t < 22 ? 34 : 0; accel = t > 22 ? 11 : hill > 0 ? 1.9 : 6; }
		if (takeoff) goal = t < 3 ? 0 : t < 7 ? 14 : 70;
		if (p == 3) goal = t < 6 ? 205 : t < 9 ? 150 : 215;
		if (fight)
		{
			double w = t % 7;
			boost = w is > 1.5 and < 4.6;
			goal = boost ? 430 : 170 + 60 * Math.Sin(t);
			accel = boost ? 85 : 60;
			missile = t is > 9 and < 15 ? 5 : 1;
			hit = t is > 3 and < 6 or > 13 and < 15 ? 5 : 1;
			if (t is > 3 and < 7) Drop(2, .3);
			if (t is > 13 and < 16) { Drop(3, .35); Drop(1, .2); _hull = Math.Max(.3, _hull - dt * .09); }
		}
		if (nav) { mode = 1; goal = t < 3 ? 230 : 1080; accel = 130; }
		if (jump) { mode = 1; quantum = t < 5 ? 3 : t < 15 ? 4 : 5; goal = t < 5 ? 160 : t < 15 ? 1.6e8 : 240; accel = quantum == 4 ? 8e7 : quantum == 5 ? 1.6e8 : 160; }
		if (land) { goal = t < 6 ? 110 : t < 11 ? 28 : t < 16 ? 5 : 0; accel = 60; }
		void Drop(int f, double rate) => _shield[f] = Math.Max(0, _shield[f] - dt * rate);
		_speed += Math.Clamp(goal - _speed, -accel * dt, accel * dt);
		_boost = Math.Clamp(_boost + (boost ? -.24 : .09) * dt, 0, 1);
		_fuel = Math.Max(.05, _fuel - dt * (boost ? .004 : .0012));
		if (!fight || t < 3 || t is > 8 and < 13 || t > 17) for (int i = 0; i < 4; i++) _shield[i] = Math.Min(1, _shield[i] + dt * .12);
		int gear = rover ? 0 : start || (takeoff && t < 4) || (land && t > 11) ? 3 : takeoff && t < 6 ? 4 : land && t > 9 ? 2 : 1;
		bool travel = quantum == 4;
		return new DashReadings
		{
			Seated = true, Ship = rover ? "DEMO_ROVER" : "DEMO_SHIP", Ground = rover, Power = on, Engines = engines, Speed = _speed,
			Hydrogen = engines ? _fuel : 0, QuantumFuel = .71, G = fight ? 1 + 4.5 * Math.Abs(Math.Sin(t * 1.1)) + (boost ? 2.5 : 0) : 1,
			BoostOutput = boost ? 1 : 0, BoostOn = boost, Boost = engines && !rover ? _boost : 0,
			Height = rover || start ? 1.4 : takeoff ? 1.4 + t * t * 4 : land ? Math.Max(1.4, (17 - t) * 40) : null,
			Climb = _speed * hill, Air = p < 3 || land ? 1.1 : 0, Heading = _t * 3 % 360, Hull = _hull, HasShield = true, Shield = on ? _shield.Average() : 0, Faces = on ? (double[])_shield.Clone() : new double[4],
			Landed = start || (takeoff && t < 2.5) || (land && t > 17), Gear = gear, Vtol = (takeoff && t > 2) || (land && t > 8) ? 3 : 1,
			Coupled = !(fight && t is > 6 and < 12), GSafe = !(fight && t > 10), Lights = !start && !land, Mode = rover ? 0 : mode, Quantum = quantum, Spool = jump ? 1 : nav ? t / 15 : 0,
			QuantumEta = travel ? 15 - t : null, QuantumLeft = travel ? 1.35e9 * Math.Pow((15 - t) / 10, 3) : null,
			Warnings = new Dictionary<string, int> { ["pwr"] = 1, ["thr"] = engines ? 1 : 2, ["hit"] = hit, ["misl"] = missile, ["prox"] = land && t is > 12 and < 17 ? 3 : 1, ["cool"] = 1 },
			Health = 1, Oxygen = 1, Hunger = .72, Thirst = .41, BodyTemp = 36.6, Pulse = fight ? 118 : 66, OutsideTemp = 21, Fps = 72, Ping = 41, Countermeasures = 53
		};
	}
}
