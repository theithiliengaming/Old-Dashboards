using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;

namespace Uplink.Dashes;

/// <summary>A made-up engine: the game sends no RPM, volts, oil pressure or coolant, so they're worked out from flight data.</summary>
public sealed class EngineSim
{
	/// <summary>Turns a minute.</summary>
	public double Rpm { get; private set; }
	public double Oil { get; private set; }
	public double Volt { get; private set; }
	public double Temp { get; private set; }
	/// <summary>How hard it's working, 0 to 1 (the sound uses it).</summary>
	public double Load { get; private set; }
	/// <summary>Gear of the automatic in a ground vehicle, 1 up.</summary>
	public int Gear { get; private set; } = 1;
	/// <summary>The starter is turning it over; it hasn't caught yet.</summary>
	public bool Cranking { get; private set; }
	/// <summary>A cold engine hammering just after it fires, 0 to 1.</summary>
	public double Rough { get; private set; }
	/// <summary>cold (rough after a long rest), freezing (then with a first try that dies), once (always warm), always (rough every time) or off.</summary>
	public string Starts { get; set; } = "cold";
	/// <summary>Seconds into starting, or below zero when it isn't.</summary>
	private double _starting = -1, _off = StartUp.CoolsAfter;
	private StartKind _kind;
	private StartKind Kind(bool cold) => !cold || Starts == "once" ? StartKind.Warm : Starts == "freezing" ? StartKind.Freezing : StartKind.Cold;
	private bool _ran;
	/// <summary>Sine of the angle being driven, + uphill, from the climb rate and speed.</summary>
	public double Slope { get; private set; }
	private bool _dropping;
	private double _falling, _dropFrom, _dropSpeed, _easy;
	private double _accel, _last, _pull, _signed, _sinceShift = 9;

	private static readonly double[] Shifts = { 0, .16, .4, .72, 1.15 };

	public void Step(DashReadings r, EngineSpec e, double dt)
	{
		if (dt <= 0) return;
		bool on = r.Seated && r.Power, run = on && (r.Engines || r.Speed > 1);
		double signed = (r.Speed - _last) / dt, a = Math.Abs(signed);
		_last = r.Speed;
		_accel += (Math.Min(a, 120) - _accel) * Math.Min(1, dt * 3);
		double load = Math.Clamp(_accel / (r.Ground ? 9 : 55) + r.BoostOutput * .5, 0, 1);
		double f = Math.Clamp(r.Speed / (r.Ground ? 45 : r.Mode == 1 ? 1200 : 260), 0, 1.15);
		int g = 0;
		while (g < 3 && f >= Shifts[g + 1]) g++;                                    // four forward gears
		double v = (f - Shifts[g]) / (Shifts[g + 1] - Shifts[g]) * (g > 0 ? 1.15 : 1.5) + (g > 0 ? .55 : 0) + load * .95;
		if (r.Ground) { v = Automatic(r, e, signed, dt); load = _pull; }
		else { Gear = 1; Slope = 0; }
		double rpm = run ? e.Idle + (e.Limit - e.Idle) * v / 3.4 : 0;
		// Slowing down, the revs only fall, in step with the speed: no blips from gears going down, no turbo picking up.
		_falling += (Math.Clamp(signed, -40, 40) - _falling) * Math.Min(1, dt * 4);
		bool driven = r.Ground ? _pull > .1 || Slope < -.08 : r.BoostOutput > .05;
		if (!_dropping && run && !driven && !r.Traveling && _falling < (r.Ground ? -.4 : -1.5)) (_dropping, _dropFrom, _dropSpeed, _easy) = (true, Math.Min(v, Math.Max(0, (Rpm - e.Idle) / (e.Limit - e.Idle) * 3.4)), Math.Max(r.Speed, .1), 0);
		else if (_dropping)
		{
			_easy = _falling > -.15 ? _easy + dt : 0;
			if (driven || !run || r.Traveling || _falling > (r.Ground ? .4 : 1.5) || _easy > 1.2) _dropping = false;
		}
		if (_dropping)
		{
			_dropFrom = Math.Min(_dropFrom, 3.4);
			rpm = Math.Min(Rpm, e.Idle + (e.Limit - e.Idle) * _dropFrom * Math.Min(1, r.Speed / _dropSpeed) / 3.4);
			rpm = Math.Max(rpm, e.Idle);
			load = 0;
		}
		if (r.Traveling && run) rpm = e.Limit;                                      // pinned in the red
		// From standstill the starter turns it over, then it catches, flares and settles. Already on the move, it was running.
		_off = run ? _off : _off + dt;
		if (run && !_ran)
		{
			_starting = Starts != "off" && Rpm < e.Idle * .4 && r.Speed < 2 && !r.Traveling ? 0 : -1;
			(_kind, _off) = (Kind(Starts == "always" || _off >= StartUp.CoolsAfter), 0);
		}
		if (!run || r.Speed > 2 || _starting > StartUp.Length(e, _kind)) _starting = -1;
		_ran = run;
		(Cranking, Rough) = (false, 0);
		bool starting = _starting >= 0;
		if (starting)
		{
			bool caught = _starting >= StartUp.Catches(e, _kind);
			(Cranking, double turn, double work, Rough) = StartUp.At(_starting, e, _kind);
			// Once it has caught, the pedal works.
			(rpm, load) = caught ? (Math.Max(rpm > e.Idle * 1.6 ? rpm : 0, turn), Math.Max(load, work)) : (turn, work);
			_starting += dt;
		}
		Load = run ? r.Traveling ? 1 : load : 0;
		Rpm = Ease(Rpm, Math.Clamp(rpm, 0, e.Limit * 1.02), Cranking ? .06 : starting ? .12 : r.Ground && _sinceShift < .5 ? .16 : .3, dt);              // shifts are quick
		Oil = Ease(Oil, run ? .34 + Rpm / e.Limit * .41 : 0, .6, dt);
		Volt = Ease(Volt, on ? (run ? .6 : .42) - load * .06 : 0, .6, dt);
		bool hot = r.Warnings.TryGetValue("cool", out int c) && c > 2;
		Temp = Ease(Temp, run ? .42 + load * .28 + (r.Boost > 0 ? (1 - r.Boost) * .14 : 0) + (hot ? .3 : 0) : 0, run ? 6 : 20, dt);
	}

	/// <summary>
	/// A ground vehicle's automatic. Slowing down on a climb bogs the engine, so it drops a gear and holds it: the revs jump
	/// and stay up. Downhill it holds a lower gear for engine braking. Returns revs above idle (3.4 = limit).
	/// </summary>
	private double Automatic(DashReadings r, EngineSpec e, double signed, double dt)
	{
		double slope = r.Speed > 1.5 ? Math.Clamp(r.Climb / r.Speed, -.6, .6) : 0;   // means nothing when nearly stopped
		Slope += (slope - Slope) * Math.Min(1, dt * 2.5);
		_signed += (Math.Clamp(signed, -12, 12) - _signed) * Math.Min(1, dt * 3);
		_pull = Math.Clamp(_signed / 6 + Slope * 4.2, 0, 1);
		double hold = Math.Clamp(-Slope * 4, 0, 1) * .7;
		Gear = Math.Clamp(Gear, 1, e.Gears.Length);
		double Revs(int g) => r.Speed / e.Gears[g - 1] * 3;
		_sinceShift += dt;
		double now = Revs(Gear);
		if (_sinceShift > .75)
		{
			if (Gear > 1 && now < 1.05 + Math.Max(_pull * .8, hold) && Revs(Gear - 1) < 3.35) { Gear--; _sinceShift = 0; }
			else if (Gear < e.Gears.Length && now > 1.95 + Math.Max(_pull * 1.15, hold * 1.4)) { Gear++; _sinceShift = 0; }
		}
		if (r.Speed < .6) Gear = 1;
		return Math.Max(Gear == 1 ? _pull * .7 : 0, Revs(Gear) + _pull * .22 - .72);
	}

	/// <summary>Seconds the sound test runs: the starter, idle, rev up, hold, let off, blip, idle.</summary>
	public const double TestSeconds = DriveSeconds + 2.5;
	private const double DriveSeconds = 9.5;
	// Seconds, revs (0 idle to 1 limit), load.
	private static readonly (double T, double Revs, double Load)[] TestRun = { (0, 0, .05), (2, 0, .05), (3.8, .78, 1), (4.8, .81, .9), (6.4, .03, .05), (6.9, .01, .05), (7.4, .52, 1), (8.3, .01, .05), (DriveSeconds, 0, .05) };

	/// <summary>Puts the engine where the sound test has it at <paramref name="t"/> seconds; needs no vehicle.</summary>
	public void RunColdStart(double t, EngineSpec e) 
	{
		StartKind k = Starts == "freezing" ? StartKind.Freezing : StartKind.Cold;
		(_ran, _starting) = (true, -1);
		(Cranking, Rpm, Load, Rough) = t < StartUp.Length(e, k) ? StartUp.At(t, e, k) : new Starting(false, e.Idle, .05, 0);
	}
	public double ColdSeconds(EngineSpec e) => StartUp.Length(e, Starts == "freezing" ? StartKind.Freezing : StartKind.Cold) + 2;

	public void RunTest(double t, EngineSpec e)
	{
		(Cranking, Rough) = (false, 0);
		if (t >= TestSeconds) { Rpm = Load = 0; _ran = false; return; }
		(_ran, _starting) = (true, -1);
		double start = StartUp.Length(e, StartKind.Warm);
		if (t < start) { (Cranking, Rpm, Load, Rough) = StartUp.At(t, e, StartKind.Warm); return; }
		t = Math.Max(0, t - start);
		int i = 0;
		while (i < TestRun.Length - 2 && t > TestRun[i + 1].T) i++;
		var (a, b) = (TestRun[i], TestRun[i + 1]);
		double f = Math.Clamp((t - a.T) / (b.T - a.T), 0, 1);
		f = f * f * (3 - 2 * f);
		Rpm = e.Idle + (e.Limit - e.Idle) * (a.Revs + (b.Revs - a.Revs) * f);
		Load = a.Load + (b.Load - a.Load) * f;
	}

	private static double Ease(double from, double to, double seconds, double dt) => from + (to - from) * Math.Min(1, dt / seconds);
}

/// <summary>A needle with some weight to it.</summary>
public sealed class NeedleState
{
	private readonly double _spring, _damp;
	private double _speed;
	public double At { get; private set; }
	/// <summary>Degrees of quantum flutter to add when drawing.</summary>
	public double Shiver { get; internal set; }

	public NeedleState(bool big) { _spring = big ? 60 : 9; _damp = big ? 15 : 6; }

	public bool Step(double goal, double dt)
	{
		if (Math.Abs(goal - At) < 1e-4 && Math.Abs(_speed) < 1e-3) return false;
		int n = Math.Max(1, (int)Math.Ceiling(dt / .02));
		double h = dt / n;
		for (int i = 0; i < n; i++) { _speed += ((goal - At) * _spring - _speed * _damp) * h; At += _speed * h; }
		return true;
	}
}

/// <summary>
/// Runs one dash: takes readings, moves the needles, learns top speeds, works the lamps and the display. Knows nothing about
/// drawing. Use it from one thread.
/// </summary>
public sealed class DashEngine
{
	public static readonly IReadOnlyList<string> Displays = new[] { "Odometer", "Trip", "Speed", "Height Over Ground", "Heading", "Quantum Time Left", "Countermeasures", "Quantum Distance Left" };
	private const int DistancePage = 7;
	private const double Mph = 2.2369362921, LightSpeed = 299792458;
	private static readonly double[] Steps = { 5, 10, 15, 20, 25, 30, 40, 50, 60, 75, 100, 120, 150, 200, 250, 300, 400, 500, 750, 1000 };

	public DashDefinition Dash { get; private set; }
	public DashSettings Settings { get; }
	public DashSetup Setup { get; private set; }
	public DashReadings Now { get; private set; } = DashReadings.None;
	public EngineSim Sim { get; } = new();
	/// <summary>Whether the vehicle is running, and how that's known.</summary>
	public Ignition Ignition { get; } = new();
	/// <summary>Shown on the display in place of everything else (NO SIGNAL), or null.</summary>
	public string? Message { get; set; }

	public NeedleState SpeedNeedle { get; } = new(true);
	public NeedleState DialNeedle { get; } = new(true);
	public IReadOnlyList<NeedleState> SmallNeedles { get; } = new[] { new NeedleState(false), new NeedleState(false), new NeedleState(false), new NeedleState(false) };
	/// <summary>Brightness of each lamp, 0 to 1, by lamp id.</summary>
	public Dictionary<string, double> LampGlow { get; } = new();
	/// <summary>Backlight, 0 to 1: it warms up and dies away like bulbs do.</summary>
	public double Lit { get; private set; }
	/// <summary>Printed between numbers on the speedometer (nine steps to full).</summary>
	public double SpeedStep { get; private set; } = 10;
	/// <summary>M/S, MPH or C.</summary>
	public string SpeedUnit { get; private set; } = "M/S";
	/// <summary>The amber line: QUANTUM, SPEED x10 or empty.</summary>
	public string Note { get; private set; } = "";
	/// <summary>Index into PRND21, or -1.</summary>
	public int Selector { get; private set; }
	/// <summary>Seconds a dash button stays pressed in, by what it does.</summary>
	public Dictionary<string, double> Pressed { get; } = new();
	/// <summary>Something changed since the last <see cref="Step"/>, so it needs drawing.</summary>
	public bool Changed { get; private set; } = true;
	/// <summary>Showing made-up data, so the dash says so.</summary>
	public bool Sample { get; set; }
	/// <summary>Leave the shivering out (the player asked for less motion).</summary>
	public bool Calm { get; set; }

	/// <summary>Pitch, bank and G for the horizon and the G ball.</summary>
	public DashMotion Motion { get; } = new();
	public bool ShowsHorizon => Setup.Dial == DashSources.Horizon && Dash.Dial.R > 0;
	public bool ShowsGBall => Setup.GBall && Dash.Center.W > 0;

	/// <summary>Sets every gauge at once.</summary>
	public void Use(DashPreset p)
	{
		(Setup.Gauges, Setup.Dial, Setup.GBall) = (p.Gauges.ToArray(), p.Dial, p.GBall);
		Settings.ShipNames = p.ShipNames;
		Touch();
	}

	/// <summary>The preset showing now, or null when the player has mixed their own.</summary>
	public DashPreset? Preset => DashSources.Presets.FirstOrDefault(p => p.Dial == Setup.Dial && p.Gauges.SequenceEqual(Setup.Gauges) && (Dash.Center.W <= 0 || p.GBall == Setup.GBall));

	private double _clock, _bulbCheck, _over, _held, _heldAt;
	private int _range = 1;
	private string _topKey = "", _drawn = "";
	private bool _skipDistance;
	private double _test = -1;

	public DashEngine(DashDefinition dash, DashSettings settings)
	{
		Settings = settings;
		Dash = dash;
		Setup = settings.For(dash);
	}

	/// <summary>Swaps the dash; needles carry on from where they are.</summary>
	public void Use(DashDefinition dash)
	{
		Dash = dash;
		Settings.Dash = dash.Id;
		Setup = Settings.For(dash);
		LampGlow.Clear();
		Touch();
	}

	/// <summary>Call after changing <see cref="Settings"/>.</summary>
	public void Touch() { Setup = Settings.For(Dash); Changed = true; }

	/// <summary>RPM (this dash's own engine) first, then every shared source.</summary>
	public IReadOnlyList<DialSource> Dials
	{
		get
		{
			EngineSpec e = Dash.Engine;
			var rpm = new DialSource("rpm", "RPM, simulated from thrust", e.Title, e.Lines, e.Max, e.Step, e.Minor, (e.Yellow / 1000, e.Redline / 1000), (e.Redline / 1000, e.Max), x => x.Sim.Rpm / 1000);
			return DashSources.Dials.Prepend(rpm).ToList();
		}
	}

	public DialSource Dial => Setup.Dial == "rpm" ? Dials[0] : DashSources.Dials.FirstOrDefault(d => d.Id == Setup.Dial) ?? Dials[0];
	public GaugeSource Gauge(int slot) => DashSources.Gauge(Setup.Gauges[slot]);
	public string LampSourceOf(LampSpec l) => Setup.Lamps.TryGetValue(l.Id, out string? s) ? s : l.Source;
	public bool UseMph => Settings.Units == "mph" || (Settings.Units == "auto" && Now.Ground);
	public bool LightOn => Settings.Follow && Now.Seated ? Now.Lights : Settings.Light;
	private bool Pinned => Now.Traveling && Settings.Quantum != "light";
	private bool LightDial => Now.Traveling && Settings.Quantum == "light";

	// ---- readings ----

	/// <summary>A new frame from the game, <paramref name="dt"/> seconds after the last.</summary>
	public void Read(DashReadings r, double dt)
	{
		bool had = Now.Power;
		Now = r = Ignition.Settle(r, Settings, Math.Clamp(dt, 0, .5));
		if (r.Power && !had) _bulbCheck = 2.2;                                      // every lamp lights when the key turns
		dt = Math.Clamp(dt, 0, .5);
		Sim.Starts = Settings.StartUp;
		Sim.Step(r, Dash.Engine, dt);
		Motion.Read(r, dt);
		if (r.Seated && !r.Traveling && r.Speed < 3e6) { Settings.Odometer += r.Speed * dt; Settings.Trip += r.Speed * dt; }
		Fit(dt);
	}

	/// <summary>
	/// Fits the printed numbers to the vehicle. The game sends no top speed, so it's learned for each model, with SCM and NAV
	/// apart: at once when it goes faster than the dial, or after four steady seconds when it's slower.
	/// </summary>
	private void Fit(double dt)
	{
		double u = UseMph ? Mph : 1, v = Now.Speed;
		string key = Now.Seated ? (Now.Ship.Length > 0 ? Now.Ship : "?") + "|" + (Now.Ground ? "G" : Now.Mode == 1 ? "NAV" : "SCM") : _topKey;
		double start = key.EndsWith("|G", StringComparison.Ordinal) ? 40 : key.EndsWith("NAV", StringComparison.Ordinal) ? 1350 : 270;
		bool known = Settings.TopSpeeds.TryGetValue(key, out double top);
		double Full() => Settings.Scale == "step" ? 10 : FitStep((Settings.TopSpeeds.TryGetValue(key, out double t) ? t * 1.03 : start) * u, Numbers);
		if (key != _topKey)
		{
			_topKey = key;
			_held = 0;
			_over = v * u > Full() * Numbers ? 12 : 0;                                      // slowing down out of NAV isn't SCM speed
		}
		if (_over > 0) _over = v * u <= Full() * Numbers ? 0 : _over - dt;
		else if (Now.Seated && Now.Quantum is not (4 or 5) && v < 5000)
		{
			if (v > (known ? top : start) * 1.002) Settings.TopSpeeds[key] = v;
			else if (!known)
			{
				_held = Math.Abs(v - _heldAt) < v * .004 && v > start * .5 ? _held + dt : 0;
				if (_held <= 0) _heldAt = v;
				if (_held > 4) Settings.TopSpeeds[key] = v;
			}
		}
		(double step, string unit) = LightDial ? (.9 / Numbers, "C") : (Full(), UseMph ? "MPH" : "M/S");
		if (step != SpeedStep || unit != SpeedUnit) { SpeedStep = step; SpeedUnit = unit; Changed = true; }
	}

	/// <summary>Numbers printed on this speedometer after zero.</summary>
	private int Numbers => Dash.Speed.Steps;
	private static double FitStep(double full, int numbers) => Array.Find(Steps, s => s * numbers >= full) is double s and > 0 ? s : Steps[^1];

	public void ForgetTopSpeeds() { Settings.TopSpeeds.Clear(); _topKey = ""; Touch(); }

	// ---- each drawn frame ----

	/// <summary>Moves everything on. True when it needs drawing again.</summary>
	public bool Step(double dt)
	{
		dt = Math.Clamp(dt, 0, .1);
		_clock += dt;
		bool moved = Changed;
		Changed = false;
		if (_test >= 0)
		{
			_test += dt;
			Sim.Starts = Settings.StartUp;
			if (_coldTest) { Sim.RunColdStart(_test, Dash.Engine); if (_test >= Sim.ColdSeconds(Dash.Engine)) { _test = -1; Sim.RunTest(EngineSim.TestSeconds, Dash.Engine); } }
			else { Sim.RunTest(_test, Dash.Engine); if (_test >= EngineSim.TestSeconds) _test = -1; }
		}
		double to = LightOn ? 1 : 0;
		if (Math.Abs(to - Lit) > .002) { Lit += (to - Lit) * Math.Min(1, dt / (to > 0 ? .13 : .09)); moved = true; }
		else Lit = to;

		double v = Now.Speed * (UseMph ? Mph : 1);
		int[] ranges = { 1, 10, 20 };
		int i = Settings.Scale == "step" ? Math.Max(0, Array.IndexOf(ranges, _range)) : 0;
		if (Settings.Scale == "step")
		{
			while (i < 2 && v > 10 * Numbers * ranges[i]) i++;
			while (i > 0 && v < 10 * Numbers * ranges[i - 1] * .85) i--;
		}
		_range = ranges[i];
		Note = Sample ? "SAMPLE DRIVE" : Now.Estimated ? "EST. SPEED" : Now.Traveling ? "QUANTUM" : _range > 1 ? "SPEED x" + _range : "";
		Selector = !Now.Seated || !Now.Power || (Now.Landed && !Now.Backing) ? 0 : Now.Backing && !Now.Traveling ? 1 : Now.Traveling ? 3 : Now.Speed < .5 ? 2 : Now.Ground ? !Settings.ShipNames && Sim.Slope > .08 && Sim.Gear < 3 ? 6 - Sim.Gear : 3 : Now.Vtol == 3 ? 5 : Now.Mode == 1 ? 3 : 4;

		bool live = Now.Seated && Now.Power;
		for (int s = 0; s < SmallNeedles.Count; s++)
		{
			GaugeSource g = Gauge(s);
			// In a jump oil, volts and temperature go hard over to high. Fuel and the ship's own gauges stay honest.
			bool high = Pinned && live && (g.Id.StartsWith("oil", StringComparison.Ordinal) || g.Id.StartsWith("volt", StringComparison.Ordinal) || g.Id.StartsWith("temp", StringComparison.Ordinal));
			moved |= SmallNeedles[s].Step(high ? 1.02 : live || g.Player ? Safe(Now.Bare ? Alone(g) : g.Value(this)) : -.03, dt);
			double tremble = high && !Calm && SmallNeedles[s].At > .95 ? (Shake(43 + s * 5, 71 - s * 4) - .4) * 1.8 : 0;
			if (tremble != SmallNeedles[s].Shiver) { SmallNeedles[s].Shiver = tremble; moved = true; }
		}
		DialSource d = Dial;
		// An engine that redlines well short of the numbers still goes hard over in a jump.
		bool over = Pinned && live && d.Id == "rpm" && Dash.Engine.Limit / 1000 < Dash.Engine.Max * .8;
		moved |= DialNeedle.Step(over ? 1.02 : live || d.Player || (Testing && d.Id == "rpm") ? Safe(d.Value(this) / d.Max) : 0, dt);
		moved |= SpeedNeedle.Step(!Now.Seated ? 0 : Pinned ? 1.02 : Safe(LightDial ? Now.Speed / LightSpeed / .9 : v / (SpeedStep * Numbers * _range)), dt);

		// Quantum: hard against the top, shivering.
		double a = 0, b = 0;
		if (Pinned && !Calm)
		{
			if (SpeedNeedle.At > .97) a = Shake(41, 67) * 3.2;
			if (d.Id == "rpm" && DialNeedle.At > .9) b = (Shake(47, 73) - .4) * 4;
		}
		if (a != SpeedNeedle.Shiver || b != DialNeedle.Shiver) moved = true;
		(SpeedNeedle.Shiver, DialNeedle.Shiver) = (a, b);

		_bulbCheck = Math.Max(0, _bulbCheck - dt);
		bool flash = _clock % .76 < .4;
		foreach (LampSpec l in Dash.Lamps)
		{
			string source = LampSourceOf(l);
			int state = _bulbCheck > 0 && source != "off" ? 1 : !Now.Seated ? 0 : l.FlashInJump && Now.Traveling && source != "off" ? 2 : DashSources.Lamp(source).Value(Now);
			double goal = state == 2 ? flash ? 1 : 0 : state, glow = LampGlow.GetValueOrDefault(l.Id);
			if (glow == goal) continue;
			LampGlow[l.Id] = Math.Abs(goal - glow) < .01 ? goal : glow + (goal - glow) * Math.Min(1, dt / .06);
			moved = true;
		}
		foreach (string k in Pressed.Keys.ToList()) if (Pressed[k] > 0) { Pressed[k] = Math.Max(0, Pressed[k] - dt); moved = true; }
		if (!Now.Traveling) _skipDistance = false;
		if (Motion.Step(dt) && (ShowsHorizon || ShowsGBall)) moved = true;
		string words = string.Join('|', DisplayText()) + Note + Selector;
		foreach (ReadoutSpec q in Dash.Readouts) if (Shown(q)) words += '|' + Readout(q.Shows).Text;
		if (words != _drawn) { _drawn = words; moved = true; }
		return moved;
	}

	/// <summary>What the shifter shows: letters, or with ship names what each place means.</summary>
	public IReadOnlyList<string> SelectorNames => Settings.ShipNames ? new[] { "LAND", Now.Backing && !Now.Traveling ? "REV" : "QTM", "HOLD", Now.Ground ? "DRIVE" : "NAV", "SCM", "VTOL" } : Letters;
	private static readonly string[] Letters = { "P", "R", "N", "D", "2", "1" };
	/// <summary>The lit place on the shifter.</summary>
	public int SelectorPlace => Settings.ShipNames && Now.Traveling ? 1 : Selector;

	/// <summary>With only a speed to go on, oil, volts and temperature are simulated and the ship's own gauges rest.</summary>
	private double Alone(GaugeSource g) => g.Id.StartsWith("oil", StringComparison.Ordinal) ? Sim.Oil : g.Id.StartsWith("volt", StringComparison.Ordinal) ? Sim.Volt : g.Id.StartsWith("temp", StringComparison.Ordinal) ? Sim.Temp : g.Player ? g.Value(this) : -.03;

	private double Shake(double f, double g) => Math.Abs(Math.Sin(_clock * f) * .6 + Math.Sin(_clock * g + 1) * .4);
	private static double Safe(double v) => double.IsFinite(v) ? Math.Clamp(v, -.06, 1.06) : 0;

	// ---- the display ----

	/// <summary>A jump brings the distance up by itself; Select puts something else there until the jump ends.</summary>
	public int Page => Now.Traveling && Now.QuantumLeft != null && !_skipDistance ? DistancePage : Settings.Display;

	public bool Shown(ReadoutSpec q) => q.With.Length == 0 || q.With == (ShowsHorizon ? "horizon" : "dial");

	/// <summary>What a fixed digital line says: its number, and a small word beside it.</summary>
	public (string Text, string Word) Readout(string shows)
	{
		CultureInfo ci = CultureInfo.InvariantCulture;
		bool on = Now.Seated && Now.Power;
		double per = UseMph ? 1609.344 : 1000;
		switch (shows)
		{
			case "clock": return (DateTime.Now.ToString("H:mm", ci), "");
			case "trip": return ((Settings.Trip / per % 1e5).ToString("00000.0", ci), UseMph ? "MI" : "KM");
			case "odo": return ((Settings.Odometer / per % 1e6).ToString("000000.0", ci), UseMph ? "MI" : "KM");
			case "speed": return !on ? ("--", "") : Now.Speed >= 3e6 ? ((Now.Speed / LightSpeed).ToString("0.00", ci), "C") : ((Now.Speed * (UseMph ? Mph : 1)).ToString("0", ci), UseMph ? "MPH" : "M/S");
			case "heading": return (on ? ((int)Math.Round(Now.Heading) % 360).ToString("000", ci) : "---", "HDG");
			case "climb": return (on && Motion.Level ? Math.Clamp(Now.Climb, -999, 999).ToString("+0;-0;0", ci) : "---", "CLIMB");
			default: return ("", "");
		}
	}

	/// <summary>Label, number, unit. With a <see cref="Message"/>, that alone in the middle.</summary>
	public string[] DisplayText()
	{
		if (Message != null) return new[] { "", Message, "" };
		CultureInfo ci = CultureInfo.InvariantCulture;
		double per = UseMph ? 1609.344 : 1000;
		string far = UseMph ? "MI" : "KM";
		switch (Page)
		{
			case 1: return new[] { "TRIP", (Settings.Trip / per % 1e5).ToString("0.0", ci), far };
			case 2: return Now.Speed >= 3e6 ? new[] { "SPD", (Now.Speed / LightSpeed).ToString("0.000", ci), "C" } : new[] { "SPD", (Now.Speed * (UseMph ? Mph : 1)).ToString("0", ci), UseMph ? "MPH" : "M/S" };
			case 3: return new[] { "ALT", Now.Height is double h ? h.ToString("0", ci) : "----", "M" };
			case 4: return new[] { "HDG", ((int)Math.Round(Now.Heading) % 360).ToString("000", ci), "DEG" };
			case 5: return new[] { "QTM", Now.QuantumEta is double t ? $"{(int)(t / 60)}:{(int)(t % 60):00}" : "-:--", "" };
			case 6: return new[] { "CM", Now.Countermeasures.ToString(ci), "" };
			case DistancePage:
				if (Now.QuantumLeft is not double m) return new[] { "DIST", "----", "" };
				(string n, string unit) = Distance(m);
				return new[] { "DIST", n, unit };
			default: return new[] { "ODO", (Settings.Odometer / per % 1e6).ToString("000000.0", ci), far };
		}
	}

	/// <summary>A distance in the unit that keeps it readable: km, Mm (1,000 km) or Gm (1,000,000 km).</summary>
	public static (string Number, string Unit) Distance(double metres)
	{
		(double per, string unit) = metres >= 999.95e6 ? (1e9, "Gm") : metres >= 999.95e3 ? (1e6, "Mm") : (1e3, "km");
		double v = metres / per;
		return (v.ToString(v < 9.9995 ? "0.000" : v < 99.995 ? "0.00" : "0.0", CultureInfo.InvariantCulture), unit);
	}

	// ---- controls ----

	/// <summary>Presses a control: light, dim, trip or select.</summary>
	public void Press(string what)
	{
		switch (what)
		{
			case "light": Settings.Light = !LightOn; Settings.Follow = false; break;
			case "dim":
				double[] levels = { .25, .5, .75, 1 };
				Settings.Dim = Array.Find(levels, l => l > Settings.Dim + .02) is double n and > 0 ? n : levels[0];
				break;
			case "trip": Settings.Trip = 0; Settings.Display = 1; Pressed["trip"] = .18; break;
			case "select": Settings.Display = (Page + 1) % Displays.Count; if (Now.Traveling) _skipDistance = true; Pressed["select"] = .18; break;
			default: return;
		}
		Changed = true;
	}

	/// <summary>The sound test is running.</summary>
	public bool Testing => _test >= 0;
	/// <summary>Starts the sound test, or stops it.</summary>
	public void ColdStartTest() { SoundTest(); _coldTest = Testing; }
	private bool _coldTest;
	public void SoundTest() { _coldTest = false; if (Testing) { _test = -1; Sim.RunTest(EngineSim.TestSeconds, Dash.Engine); } else { _test = 0; Settings.Sound = true; } Changed = true; }

	public void LampTest() { _bulbCheck = 3; Changed = true; }

	/// <summary>Where a needle points, in degrees.</summary>
	public static double Angle(DialSpec d, double at) => d.From + (d.To - d.From) * Math.Clamp(at, -.012, 1.02);
	public static double Angle(SmallSpec s, double at) => s.Toward.Length > 0 ? s.Mid + (s.Flip ? -1 : 1) * (s.Sweep - 2 * s.Sweep * at) : s.Up ? 90 + s.Sweep - 2 * s.Sweep * at : 270 - s.Sweep + 2 * s.Sweep * at;
}
