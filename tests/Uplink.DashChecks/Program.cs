using Uplink.Dashes.App;
using Uplink.Telemetry;
using System.Text.Json;
using System.Numerics;
using Uplink.Dashes;

int passed = 0, failed = 0;
void Check(bool ok, string what) { if (ok) passed++; else { failed++; Console.WriteLine("FAILED: " + what); } }
void Near(double a, double b, double by, string what) => Check(Math.Abs(a - b) <= by, $"{what} (got {a:0.###}, wanted {b:0.###})");

DashLibrary library = DashLibrary.Load();
DashDefinition truck = library.Find("nineties-diesel-pickup");
Check(library.Problems.Count == 0, "every shipped dash loads: " + string.Join("; ", library.Problems));
Check(library.All.Count >= 2, "the library has more than one dash");

// ---- every dash draws, in every preset, with every source, and nothing is out of range ----
foreach (DashDefinition d in library.All)
{
	foreach (string colour in DashSources.Colors.Select(c => c.Id)) Check(DashSources.Color(colour) >> 24 == 255, colour + " is solid");
	Check(DashSources.Colors.Any(c => c.Id == d.Colors.Backlight), d.Id + " starts with a known backlight");
	Check(DashSources.Presets.Any(p => p.Id == d.Preset), d.Id + " starts with a known preset");
	foreach (LampSpec l in d.Lamps)
	{
		Check(DashSources.Lamps.Any(x => x.Id == l.Source), $"{d.Id}: lamp {l.Id} has a known source");
		Check(l.Icon.Length > 0 ? DashIcons.Get(l.Icon) is var i && i.Fill.Ops.Count + i.Lines.Ops.Count > 0 : l.Text.Length > 0, $"{d.Id}: lamp {l.Id} has a picture or words");
		Check(Math.Abs(l.X) < d.Width / 2 && Math.Abs(l.Y) < d.Height / 2, $"{d.Id}: lamp {l.Id} is on the dash");
	}
	foreach (string does in new[] { "light", "dim", "trip", "select" })
		Check(d.Controls.Any(c => c.Does == does && DashRenderer.Hit(d, c.X, c.Y) == does), $"{d.Id}: {does} can be pressed");
	var e = new DashEngine(d, new DashSettings());
	var demo = new DashDemo();
	var ink = new Counter();
	var pen = new DashRenderer();
	for (int part = 0; part < DashDemo.Parts.Count; part++)
	{
		demo.Jump(part);
		for (int k = 0; k < 200; k++) { e.Read(demo.Next(.05), .05); e.Step(.05); }
		e.Settings.ShipNames = part % 2 == 1;
		e.Setup.Gauges = Enumerable.Range(0, 4).Select(k => DashSources.Gauges[(part * 4 + k) % DashSources.Gauges.Count].Id).ToArray();
		e.Setup.Dial = e.Dials[part % e.Dials.Count].Id;
		e.Touch();
		pen.Draw(e, ink, part % 3 - 1, 0);
	}
	Check(ink.Shapes > 1000 && ink.Bad == 0, $"{d.Id}: draws, with no broken numbers ({ink.Shapes} shapes, {ink.Bad} bad)");
	Check(ink.Depth == 0, d.Id + ": every push has its pop");
	double lowest = DashEngine.Angle(d.Speed, 0), highest = DashEngine.Angle(d.Speed, 1);
	Check(lowest == d.Speed.From && highest == d.Speed.To, d.Id + ": the needle spans its scale");
}

// ---- a bad file is refused with a reason, and never takes the others down ----
Check(DashLibrary.Parse("{ nope", out string? why) == null && why != null, "broken JSON is refused");
Check(DashLibrary.Parse("{\"format\":2,\"id\":\"x\",\"name\":\"x\"}", out why) == null && why!.Contains("format 2"), "a newer format is refused");
Check(DashLibrary.Parse("{\"format\":1,\"id\":\"../x\",\"name\":\"x\"}", out why) == null, "an id can't be a path");
string folder = Path.Combine(Path.GetTempPath(), "dash-checks-" + Guid.NewGuid().ToString("N"));
Directory.CreateDirectory(folder);
File.WriteAllText(Path.Combine(folder, "bad.json"), "nonsense");
Stream own = typeof(DashLibrary).Assembly.GetManifestResourceStream("dash/eighties-sport-coupe.json")!;
File.WriteAllText(Path.Combine(folder, "mine.json"), new StreamReader(own).ReadToEnd().Replace("eighties-sport-coupe", "my-coupe").Replace("Eighties Sport Coupe", "My Coupe"));
DashLibrary mine = DashLibrary.Load(folder);
Check(mine.All.Any(d => d.Id == "my-coupe") && mine.All.Count == library.All.Count + 1, "a player's own dash joins the library");
Check(mine.Problems.Count == 1 && mine.Problems[0].StartsWith("bad.json"), "and a bad one is named");

// ---- readings from the telemetry fields ----
var f = new Dictionary<string, double>
{
	["vehicle.state.type"] = 1, ["vehicle.state.power.powerplants"] = 1, ["vehicle.state.power.engines"] = 1, ["vehicle.state.flight.instruments.speed"] = 200,
	["vehicle.state.flight.instruments.radar_altitude"] = 3.4028234663852886e38, ["vehicle.state.shields.level"] = .9, ["vehicle.state.shields.faces[0]"] = 1, ["vehicle.state.shields.faces[1]"] = 1,
	["vehicle.state.shields.faces[2]"] = .3, ["vehicle.state.shields.faces[3]"] = 1, ["vehicle.state.annunciators.misl"] = 5, ["actor.vitals.health.current"] = 50, ["actor.vitals.health.max"] = 100, ["vehicle.state.flight.settings.ifcs_coupled.enabled"] = 0
};
DashReadings r = DashReadings.From(p => f.TryGetValue(p, out double v) ? v : null, "TEST_SHIP");
Check(r is { Seated: true, Power: true, Speed: 200, Ship: "TEST_SHIP", Height: null, Coupled: false, GSafe: true, Hull: 1 } && r.Health == .5, "a frame is read as it should be, and the largest float means no reading");
Check(DashSources.Lamp("left").Value(r) == 2 && DashSources.Lamp("right").Value(r) == 0, "the left turn signal is the third shield face");
Check(DashSources.Lamp("misl").Value(r) == 2, "a flashing annunciator flashes");
Check(!DashReadings.From(_ => null, null).Seated, "nothing sent means nobody's driving");
{
	DashReadings Of(params (string Path, double Value)[] sent) => DashReadings.From(p => { foreach (var (k, v) in sent) if (p == "vehicle.state." + k) return v; return null; }, "TEST_SHIP");
	Check(Of(("type", 1)) is { Power: true, Engines: true }, "a vehicle that doesn't report its power is taken as on");
	Check(Of(("type", 1), ("power.powerplants", 0), ("power.engines", 0), ("power.sensors", 0)) is { Power: false, Engines: false }, "everything switched off is off");
	Check(Of(("type", 1), ("power.powerplants", 0), ("power.engines", 1)) is { Power: true, Engines: true }, "engines on means there's power");
	Check(Of(("type", 2), ("power.powerplants", 0), ("power.engines", 0), ("flight.instruments.speed", 12)) is { Power: true, Engines: true }, "so does moving");
	Check(Of(("type", 1), ("power.powerplants", 1), ("power.engines", 0)) is { Power: true, Engines: false }, "engines off with the power on stays that way");
	var idle = new EngineSim { Starts = "off" };
	for (int i = 0; i < 60; i++) idle.Step(Of(("type", 1)), DashLibrary.Load(null).Find(null).Engine, .05);
	Check(idle.Rpm > 600, "and the engine idles, so there's something to hear");
}

// ---- top speeds ----
DashEngine New() => new(truck, new DashSettings());
void Drive(DashEngine e, DashReadings x, double seconds) { for (double t = 0; t < seconds; t += .05) { e.Read(x, .05); e.Step(.05); } }
DashReadings ship = new() { Seated = true, Ship = "A", Power = true, Engines = true, Mode = 2, Speed = 200, HasShield = true, Shield = 1, Hull = 1 };
DashEngine q = New();
Drive(q, ship with { Speed = 100 }, 1);
Near(q.SpeedStep * 9, 270, 0, "a new ship starts at 270 in SCM");
Drive(q, ship with { Speed = 420 }, 1);
Near(q.SpeedStep * 9, 450, 0, "faster than the dial: it grows at once");
Drive(q, ship with { Mode = 1, Speed = 900 }, 1);
Near(q.SpeedStep * 9, 1350, 0, "NAV has a scale of its own");
Drive(q, ship with { Speed = 900 }, 2);
Near(q.SpeedStep * 9, 450, 0, "slowing out of NAV isn't learned as SCM speed");
Drive(q, ship with { Ship = "B", Speed = 150 }, 6);
Near(q.SpeedStep * 9, 180, 0, "a slower ship shrinks to fit once it holds its speed");
Drive(q, ship with { Speed = 200 }, .5);
Near(q.SpeedStep * 9, 450, 0, "and the first ship is still remembered");
Drive(q, new DashReadings { Seated = true, Ship = "R", Ground = true, Power = true, Engines = true, Speed = 20 }, 3);
Check(q is { SpeedUnit: "MPH" } && q.SpeedStep == 10, "a rover reads 0 to 90 mph");
Near(q.SpeedNeedle.At, 20 * 2.23694 / 90, .01, "and the needle points at 45 mph");

// ---- quantum ----
DashReadings jump = ship with { Mode = 1, Quantum = 4, Speed = 1.5e8, QuantumLeft = 2.5e9, QuantumEta = 30 };
DashEngine z = New();
double trip = z.Settings.Trip;
Drive(z, jump, 4);
Check(z.SpeedNeedle.At > .97 && z.Sim.Rpm > truck.Engine.Redline, "the speedometer pins and the revs sit in the red");
Check(z.Note == "QUANTUM" && z.DisplayText() is ["DIST", "2.500", "Gm"], "the display shows the distance left: " + string.Join(' ', z.DisplayText()));
var seen = new HashSet<double>();
for (int k = 0; k < 20; k++) { z.Step(.016); seen.Add(z.SpeedNeedle.Shiver); }
Check(seen.Count > 15, "the needle flutters");
z.Calm = true; z.Step(.016);
Check(z.SpeedNeedle.Shiver == 0, "unless less motion was asked for");
Near(z.Settings.Trip, trip, 1, "the trip meter ignores the jump");
z.Press("select");
Check(z.DisplayText()[0] != "DIST", "Select shows something else for the rest of the jump");
z.Settings.Quantum = "light"; Drive(z, jump, 4);
Check(z.SpeedUnit == "C", "or the numbers turn to light speed");
Near(z.SpeedNeedle.At, 1.5e8 / 299792458 / .9, .01, "and the needle reads them");
foreach (var (m, n, u) in new[] { (370_700.0, "370.7", "km"), (57.88e6, "57.88", "Mm"), (1.121e9, "1.121", "Gm"), (999_960.0, "1.000", "Mm"), (999.96e6, "1.000", "Gm"), (0.0, "0.000", "km") })
	Check(DashEngine.Distance(m) == (n, u), $"{m} m reads {n} {u}, got {DashEngine.Distance(m)}");

// ---- gears on a hill ----
var sim = new EngineSim();
DashReadings rover = new() { Seated = true, Ground = true, Power = true, Engines = true };
double speed = 0;
void Road(double seconds, double accel, double slope) { for (double t = 0; t < seconds; t += .05) { speed = Math.Max(0, speed + accel * .05); sim.Step(rover with { Speed = speed, Climb = speed * slope }, truck.Engine, .05); } }
Road(5.2, 5, 0); Road(4, 0, 0);
int flat = sim.Gear;
double cruising = sim.Rpm;
Road(8, -2, .24);
Check(sim.Gear < flat, $"it drops gears on a climb (from {flat} to {sim.Gear})");
Check(sim.Rpm > cruising && sim.Load > .4, $"and works harder, not slower ({cruising:0} to {sim.Rpm:0})");
Near(Math.Asin(sim.Slope) * 57.3, 13.9, 1, "it knows the slope from the climb rate");
speed = 26; sim = new EngineSim(); Road(4, 0, 0);
int before = sim.Gear; Road(4, -4, 0);
Check(sim.Load < .1 && before >= 4, "braking on the flat isn't a hill");
Road(30, -2, 0);
Check(sim.Gear == 1 && Math.Abs(sim.Rpm - truck.Engine.Idle) < 40, "stopped, it idles in first");

// ---- lamps, ship names, signal ----
DashEngine w = New();
Drive(w, ship with { Gear = 3 }, 4);
Check(w.LampGlow["brake"] == 1 && w.LampGlow["airbag"] == 0 && w.LampGlow["low"] == 1, "gear down lights BRAKE, SCM lights LOW RANGE");
w.Settings.ShipNames = true;
Check(w.SelectorNames[w.SelectorPlace] == "SCM", "with ship names the shifter says SCM");
Drive(w, jump, 1);
Check(w.SelectorNames[w.SelectorPlace] == "QTM", "and QTM in a jump");
Drive(w, DashReadings.None, 6);
Check(w.Sim.Rpm < 5 && w.LampGlow.Values.All(v => v == 0) && w.SmallNeedles.All(n => n.At < .01), "no vehicle: engine off, lamps out, needles down");
Check(w.Selector == 0, "and in park");

// ---- settings survive, and a spoiled file doesn't hurt ----
string file = Path.Combine(folder, "dashes.json");
w.Settings.Volume = .33; w.Setup.Lamps["belt"] = "hit"; w.Settings.Save(file);
DashSettings back = DashSettings.Load(file);
Check(back.Volume == .33 && back.For(truck).Lamps["belt"] == "hit" && back.TopSpeeds.Count == w.Settings.TopSpeeds.Count, "settings and learned speeds come back");
File.WriteAllText(file, "{\"dim\":99,\"display\":77,\"setups\":null,\"fps\":-3}");
back = DashSettings.Load(file);
Check(back is { Dim: 1, Fps: 60, Setups: not null } && back.Display < DashEngine.Displays.Count, "silly values are put right");
File.WriteAllText(file, "not json");
Check(DashSettings.Load(file).Volume == .8, "a broken file gives the defaults");

Check(library.Find(null).Id == DashLibrary.First && library.Find("gone").Id == DashLibrary.First, "a new player starts on the pickup");

// ---- a quantum jump ----
foreach (DashDefinition d in library.All)
{
	var j = new DashEngine(d, new DashSettings()) { Calm = true };
	DashReadings fly = new() { Seated = true, Ship = "J", Power = true, Engines = true, Mode = 1, Speed = 300, Hydrogen = .5, HasShield = true, Shield = .2, Hull = .3, Quantum = 2 };
	(bool Over, bool Check, bool Dark) Watch(DashReadings r, double seconds)
	{
		bool over = false, check = false, dark = false;
		for (double t = 0; t < seconds; t += .02) { j.Read(r, .02); j.Step(.02); if (t < seconds - 1.6) continue; over |= j.LampGlow["overdrive"] > .9; check |= j.LampGlow["check"] > .9; dark |= j.LampGlow["overdrive"] < .1 && j.LampGlow["check"] < .1; }
		return (over, check, dark);
	}
	Check(Watch(fly, 6) is { Over: false, Check: false } && j.SmallNeedles[0].At < .6, d.Id + ": quiet before the jump");
	Check(Watch(fly with { Quantum = 4, Speed = 2e8 }, 6) is { Over: true, Check: true, Dark: true }, d.Id + ": overdrive and check engine flash in a jump");
	Check(j.SmallNeedles.Take(3).All(n => n.At > .97) && Math.Abs(j.SmallNeedles[3].At - .5) < .03, d.Id + ": oil, volts and temperature pin high, fuel stays true");
	Check(Watch(fly with { Quantum = 5 }, 8) is { Over: false, Check: false } && j.SmallNeedles[0].At < .6, d.Id + ": and all settles after it");
	j.Settings.Quantum = "light"; Watch(fly with { Quantum = 4, Speed = 2e8 }, 6);
	Check(j.SmallNeedles[0].At < .9, d.Id + ": with light speed numbers the gauges stay true");
}

// ---- is it running? ----
{
	const string V = "vehicle.state.";
	// A frame as the game sends it: the vehicle type, speed, its switches (null: none sent) and the power light.
	DashReadings Frame(string ship, int type, double speed, bool? plant, bool? engines, bool? sensors, int light) => DashReadings.From(p => p switch
	{
		V + "type" => type, V + "flight.instruments.speed" => speed, V + "power.powerplants" => plant is bool a ? a ? 1 : 0 : null,
		V + "power.engines" => engines is bool b ? b ? 1 : 0 : null, V + "power.sensors" => sensors is bool c2 ? c2 ? 1 : 0 : null, V + "annunciators.pwr" => light, _ => null
	}, ship);
	(DashEngine E, DashSettings S) Fresh(DashSettings? s = null) { s ??= new DashSettings(); return (new DashEngine(library.Find("nineties-diesel-pickup"), s), s); }
	void For(DashEngine e, double seconds, DashReadings r) { for (double t = 0; t < seconds; t += .05) e.Read(r, .05); }
	double idle = library.Find("nineties-diesel-pickup").Engine.Idle;

	var (a, _) = Fresh();
	For(a, 20, Frame("ursa", 2, 0, true, false, true, 1));
	Check(a.Now.Engines && a.Sim.Rpm > idle * .9, "the app starts while you sit in a running rover, parked: it idles, though the engines switch says off");
	For(a, 3, Frame("ursa", 2, 0, false, false, true, 2));
	Check(!a.Now.Power && a.Sim.Rpm < 5, "switched off, it stops, even with a system left switched on");
	For(a, 2, Frame("ursa", 2, 0, true, false, true, 1));
	Check(a.Now.Engines, "and on again, it starts");
	For(a, 1, DashReadings.None);
	Check(a.Ignition.LeftRunning == true && a.Sim.Rpm < idle, "getting out, it remembers it was left running");
	For(a, 1, Frame("ursa", 2, 0, true, false, true, 1));
	Check(a.Ignition.LeftRunning == null && a.Now.Engines, "getting back in, it's running again");
	For(a, 1, Frame("ursa", 2, 0, false, false, false, 2)); For(a, 1, DashReadings.None);
	Check(a.Ignition.LeftRunning == false, "or that it was left off");

	var (b, _) = Fresh();
	For(b, 2, Frame("mule", 2, 0, null, null, null, 0)); Check(b.Now.Engines, "a rover that reports no switches runs");
	For(b, 2, Frame("cart", 2, 0, false, false, false, 0)); Check(b.Now.Engines, "so does one whose switches all say off with nothing to back it up");

	var (c1, kept) = Fresh();
	For(c1, 2, Frame("odd", 2, 0, false, false, false, 2)); Check(!c1.Now.Power, "everything off, power light too: off");
	For(c1, 6, Frame("odd", 2, 12, false, false, false, 2)); Check(c1.Now.Engines, "but it drives, so it's running");
	For(c1, 2, Frame("odd", 2, 0, false, false, false, 2)); Check(c1.Now.Engines, "and once it's known not to report, it idles when parked");
	For(Fresh(kept).E, .1, DashReadings.None);
	var (c3, _) = Fresh(kept); For(c3, 1, Frame("odd", 2, 0, false, false, false, 2)); Check(c3.Now.Engines, "the next time the app starts too");

	var (s1, _) = Fresh();
	For(s1, 1, Frame("ship", 1, 0, false, false, false, 2)); Check(!s1.Now.Power, "a cold ship is dark");
	For(s1, 1, Frame("ship", 1, 0, true, false, true, 1)); Check(s1.Now.Power && !s1.Now.Engines && s1.Sim.Rpm < 5, "a ship with power but engines off doesn't idle");
	For(s1, 1, Frame("ship", 1, 0, true, true, true, 1)); Check(s1.Now.Engines, "engines on: it runs");
	s1.Settings.Ignition = "seat"; For(s1, 1, Frame("ship", 1, 0, false, false, false, 2)); Check(s1.Now.Engines, "or always, when set to run in the seat");
}

// ---- rovers: a speed without the game's ----
{
	var drive = new RoverDrive();
	void Hold(double s, Pedals p, double top = 30) { for (double t = 0; t < s; t += .05) drive.Step(p, top, .05); }
	Hold(3, default); Check(drive.Speed == 0, "no pedals, no speed");
	Hold(2, new(1, 0)); double two = drive.Speed; Hold(25, new(1, 0));
	Check(two is > 8 and < 16, "it gathers speed"); Near(drive.Speed, 24, 1, "and settles at a cruise");
	Hold(20, new(1, 0, true)); Near(drive.Speed, 30, 1, "with boost, at its top speed");
	Hold(2, default); double coast = drive.Speed; Check(coast is > 15 and < 29, "off the gas it coasts");
	Hold(2.5, new(0, 1)); Check(drive.Speed < 3, "brakes bring it down"); Hold(4, new(0, 1)); Check(drive.Reversing && drive.Speed < 9, "then it backs up, slowly");
	Hold(8, default); Check(drive.Speed == 0, "and rolls to a stop");

	var e = new DashEngine(library.Find("nineties-diesel-pickup"), new DashSettings());
	void Roll(double s, double v, bool est) { for (double t = 0; t < s; t += .05) { e.Read(new DashReadings { Seated = true, Ground = true, Bare = true, Estimated = est, Power = true, Engines = true, Ship = "ursa", Speed = v, Hull = 1, Hydrogen = 1 }, .05); for (int k = 0; k < 3; k++) e.Step(.05 / 3); } }
	Roll(3, 0, true); double idle = e.Sim.Rpm; Roll(3, 15, true);
	Check(e.Sim.Rpm > idle + 200 && e.Note == "EST. SPEED" && Math.Abs(e.SpeedNeedle.At * e.SpeedStep * 9 - 15 * 2.23694) < 1, "driving, the revs and the speedometer come up, marked as an estimate");
	Check(e.SmallNeedles[0].At > .2 && e.SmallNeedles[3].At < 0, "oil is simulated, fuel rests: the game doesn't send it");
	Roll(1, 15, false); Check(e.Note == "", "a measured speed isn't marked");

	var at = new PositionSpeed();
	double T = 0; for (; T < 4; T += .25) at.Add(1000 + T * .02 + (Math.Abs(T - 3) < .01 ? 5 : 0), 2, 3, "daymar", T);
	Near(at.At(T) ?? -1, 20, 1.5, "20 m/s from positions, one of them misread");
	Check(at.At(T + 5) == null, "and nothing once they stop coming");
	for (double k = 0; k < 3; k += .25) at.Add(7, 7, 7, "yela", T + k);
	Check(at.At(T + 3) == 0, "parked is zero");
	Check(SeatName.Plain("TMBL_Nova_SCItem_Seat_CoDriver_12") == "Nova" && SeatName.Vehicle("") == "", "a vehicle's name from its seat");
}

// ---- slowing down, reverse, and sticks and pedals ----
{
	(double Up, double End, double LoadMax) Slow(DashReadings at, double from, double rate)
	{
		var sim = new EngineSim(); EngineSpec spec = library.Find("nineties-diesel-pickup").Engine;
		for (double t = 0; t < 8; t += .05) sim.Step(at with { Speed = Math.Min(from, t * from / 5) }, spec, .05);
		double up = 0, last = 0, load = 0; bool first = true;
		for (double t = 0; t < from / rate + 2; t += .05)
		{
			sim.Step(at with { Speed = Math.Max(0, from - rate * t) }, spec, .05);
			if (t < .5) { last = sim.Rpm; continue; }                                       // the first half second is letting off
			if (!first) up = Math.Max(up, sim.Rpm - last);
			(last, first, load) = (sim.Rpm, false, Math.Max(load, sim.Load));
		}
		return (up, sim.Rpm - spec.Idle, load);
	}
	foreach (var (what, at, from) in new[] { ("a truck", new DashReadings { Seated = true, Power = true, Engines = true, Ground = true }, 30.0), ("a ship", new DashReadings { Seated = true, Power = true, Engines = true, Mode = 2 }, 200.0) })
		foreach (double rate in new[] { from / 30, from / 12, from / 4 })
		{
			var (up, end, load) = Slow(at, from, rate);
			Check(up < 1 && Math.Abs(end) < 25 && load < .02, $"{what} slowing at {rate:0.0}: the revs only fall, to idle, and the turbo stays out of it ({up:0.0}, {end:0}, {load:0.00})");
		}

	var e = new DashEngine(library.Find("nineties-diesel-pickup"), new DashSettings());
	var go = new DashReadings { Seated = true, Power = true, Engines = true, Ground = true, Speed = 4 };
	e.Read(go with { Backing = true }, .05); e.Step(.05); Check(e.Selector == 1 && e.SelectorNames[1] == "R", "back held: R");
	e.Read(go, .05); e.Step(.05); Check(e.Selector == 3, "let go: D");
	e.Settings.ShipNames = true; e.Read(go with { Backing = true }, .05); e.Step(.05); Check(e.SelectorNames[e.SelectorPlace] == "REV", "with ship names it says REV");

	foreach (string text in new[] { "W", "Space", "joy:231D:0200:1:Y:32767:0", "joy:044F:B679:0:R:65535:0", "joy:231D:0201:0:B32" }) Check(PedalBinding.Parse(text)?.ToString() == text, "a control is kept: " + text);
	foreach (string? text in new[] { "", null, "joy", "joy:1:2:3:Q:0:65535", "joy:231D:0200:0:B33", "joy:231D:0200:0:Y:5:5", "Banana" }) Check(PedalBinding.Parse(text) == null, "not a control: " + text);
	PedalBinding stick = PedalBinding.Parse("joy:231D:0200:0:Y:32767:0")!, pedal = PedalBinding.Parse("joy:044F:B679:0:Z:65535:0")!;
	Check(stick.Push(32767) == 0 && stick.Push(33500) == 0 && stick.Push(65535) == 0 && stick.Push(0) == 1 && stick.Push(16000) is > .4 and < .6, "a stick pushed forward, and not when pulled back");
	Check(pedal.Push(65535) == 0 && pedal.Push(0) == 1, "a pedal that rests at the top of its travel");
	Check(PedalBinding.Moved(new[] { 32000, 33100, 0 }, new[] { 32100, 5000, 900 }) == (1, 32767, 0), "a stick is noticed, resting in the middle");
	Check(PedalBinding.Moved(new[] { 32000, 33100, 65400 }, new[] { 32100, 33000, 20000 }) == (2, 65535, 0), "so is a pedal, resting at one end");
	Check(PedalBinding.Moved(new[] { 32000, 33100 }, new[] { 40000, 26000 }) == null, "a nudge isn't a choice");
	Check(SeatName.Drives("TMBL_Cyclone_SCItem_Seat_Driver_9") && SeatName.Drives("RSI_URSA_ROVER_SCITEM_SEAT_PILOT_7") && !SeatName.Drives("TMBL_Nova_SCItem_Seat_CoDriver_1") && !SeatName.Drives("TMBL_Cyclone_SCItem_Seat_Passenger_2"), "whose seat it is, from its name");
}

// ---- the starter ----
{
	EngineSpec spec = library.Find("nineties-diesel-pickup").Engine;
	var on = new DashReadings { Seated = true, Power = true, Engines = true, Ground = true };
	var motor = new EngineSim { Starts = "once" }; double cranked = 0, peak = 0; bool slow = true;
	for (double t = 0; t < 6; t += .05) { motor.Step(on, spec, .05); if (motor.Cranking) { cranked += .05; slow &= motor.Rpm < spec.Idle * .35 && motor.Load == 0; } else peak = Math.Max(peak, motor.Rpm); }
	Check(slow, "on the starter it turns slowly");
	Near(cranked, spec.Crank, .11, "it cranks for as long as the dash says"); Check(peak > spec.Idle * 1.15, "catches with a flare"); Near(motor.Rpm, spec.Idle, 15, "and settles to idle");
	for (double t = 0; t < 1; t += .05) motor.Step(on, spec, .05); Check(!motor.Cranking, "running, it doesn't crank again");
	for (double t = 0; t < 3; t += .05) motor.Step(DashReadings.None, spec, .05); motor.Step(on, spec, .05); Check(motor.Cranking, "off and on again, it does");
	var going = new EngineSim(); going.Step(on with { Speed = 15 }, spec, .05); Check(!going.Cranking, "already moving, it was running all along");
	var quiet = new EngineSim { Starts = "off" }; quiet.Step(on, spec, .05); Check(!quiet.Cranking, "and not when switched off");

	// Cold: two tries.
	(int Tries, double Caught, double High) Begin(EngineSim m, EngineSpec sp, double secs) { int n = 0; bool was = false; double at = -1, high = 0; for (double t = 0; t < secs; t += .05) { m.Step(on, sp, .05); if (m.Cranking && !was) n++; if (was && !m.Cranking) at = t; was = m.Cranking; high = Math.Max(high, m.Rpm); } return (n, at, high); }
	var cold = new EngineSim(); var began = Begin(cold, spec, 24);
	Check(began.Tries == 1 && began.Caught is > 2 and < 2.5 && began.High < spec.Idle * 1.55, $"a cold diesel goes straight to the crank that fires over, after {began.Caught:0.0} s"); Near(cold.Rpm, spec.Idle, 15, "then settles");
	for (double t = 0; t < 60; t += .05) cold.Step(DashReadings.None, spec, .05); Check(Begin(cold, spec, 10).Caught < 1.8, "a minute later it's still warm: a short crank");
	for (double t = 0; t < 700; t += .5) cold.Step(DashReadings.None, spec, .5); Check(Begin(cold, spec, 12).Caught > 2, "after a long rest, a cold one again");
	var frozen = Begin(new EngineSim { Starts = "freezing" }, spec, 40); Check(frozen.Tries == 2 && frozen.Caught is > 25 and < 26, $"below freezing it takes as long as the real one: {frozen.Caught:0.0} s");
	Check(Begin(new EngineSim(), library.Find("seventies-pickup").Engine, 10).Tries == 1, "a petrol V8 catches on the first");
	var hurry = new EngineSim(); hurry.Step(on, spec, .05); hurry.Step(on with { Speed = 5 }, spec, .05); Check(!hurry.Cranking, "driving off ends the starting");
	var voice = new EngineSound(spec); var l = new float[4410]; var r2 = new float[4410]; double Loud() { voice.Fill(l, r2); return Math.Sqrt(l.Average(x => (double)x * x)); }
	voice.Set(spec.Idle * .24, 0, .8, .6, false, true); double top = 0; for (int i = 0; i < 12; i++) top = Math.Max(top, Loud());
	Check(top is > .03 and < .6 && l.All(float.IsFinite), "the starter is heard: " + top.ToString("0.000"));
	voice.Set(0, 0, .8, .6, false); for (int i = 0; i < 40; i++) top = Loud(); Check(top < .002, "and stops");
}

// ---- getting out ----
{
	var e = new DashEngine(library.Find("nineties-diesel-pickup"), new DashSettings());
	var run = new DashReadings { Seated = true, Ship = "ursa", Ground = true, Bare = true, Power = true, Engines = true, Speed = 20, Estimated = true };
	for (double t = 0; t < 3; t += .05) e.Read(run, .05);
	DashReadings? left = e.Now.Parked();
	for (double t = 0; t < 6; t += .05) { e.Read(left!, .05); e.Step(.05); }
	Check(e.Sim.Rpm > e.Dash.Engine.Idle * .9 && e.Sim.Rpm < e.Dash.Engine.Idle * 1.2 && e.Now.Speed == 0 && e.Selector == 0 && e.Note == "", "left running: it idles in Park after you get out");
	Check((run with { Power = false }).Parked() == null && DashReadings.None.Parked() == null, "left off: it stays off");
}

// ---- what arrives from the game ----
{
	double clock = 100; int again = 0; ulong number = 1;
	TelemetryStatus status = TelemetryStatus.Connected;
	TelemetrySnapshot? frame = null;
	IReadOnlyList<TelemetryField> fields = Array.Empty<TelemetryField>();
	TelemetrySnapshot Shot(bool vehicle, TelemetryLocomotion where, bool pilot, ulong n) => new(DateTime.UtcNow, n, 0, TelemetryGameState.InGame, false, "", true, where, pilot, "", Array.Empty<string>(),
		vehicle ? new TelemetryVehicle("Ursa", "ursa", "", TelemetryVehicleType.Ground, null, 0, null, null, null, null, null) : null);
	var feed = new DashTelemetry(() => status, () => "Connected", () => frame, () => fields) { Clock = () => clock, Reconnect = () => again++ };
	DashFeed Go(double seconds, Func<TelemetrySnapshot> next) { DashFeed f = default; for (double t = 0; t < seconds; t += .05) { clock += .05; frame = next(); DashFeed got = feed.Next(); if (got.Readings != null || got.Message != null) f = got; } return f; }

	fields = new TelemetryField[] { new("vehicle.state.class_name", "ursa"), new("vehicle.state.type", "Ground", 2), new("vehicle.state.power.powerplants", "true", 1), new("vehicle.state.power.engines", "false", 0), new("vehicle.state.flight.instruments.speed", "0", 0) };
	DashFeed f1 = Go(2, () => Shot(true, TelemetryLocomotion.Seated, true, number++));
	Check(f1.Readings is { Seated: true, Ground: true } && System.Text.RegularExpressions.Regex.IsMatch(feed.Report(), "Updating: yes, (19|20|21) ") && feed.Report().Contains("Power plant: on. Engines: off"), "starting up in the seat: the rover is read, and the report says it's updating");
	bool frozen = false;
	for (double t = 0; t < 4; t += .05) { clock += .05; frame = Shot(true, TelemetryLocomotion.Seated, true, number); frozen |= feed.Next() is { Message: "FROZEN", Hold: true }; }
	Check(frozen && again == 1, "the same frame again and again is noticed, and it connects again");
	Check(Go(1, () => Shot(true, TelemetryLocomotion.Seated, true, ++number)).Readings != null, "new frames: straight back to work");
	again = 0; clock += 30;
	fields = new TelemetryField[] { new("actor.state.seat_name", "RSI_URSA_ROVER_SCITEM_SEAT_PILOT_7"), new("actor.state.crew_role", "Pilot", 1) };
	DashFeed f3 = Go(5, () => Shot(false, TelemetryLocomotion.Seated, true, ++number));
	Check(f3 is { Message: "NO DATA", Seat: DashSeat.Driver } && again == 1 && f3.SeatName == "RSI_URSA_ROVER_SCITEM_SEAT_PILOT_7" && f3.Status.Contains("Ursa Rover") && feed.Report().Contains("Vehicle: NONE"), "at the controls with no vehicle sent: says so and connects again");
	again = 0; Go(300, () => Shot(false, TelemetryLocomotion.Seated, true, ++number));
	Check(again == 0, "once only: for a rover it's normal");
	again = 0; Check(Go(120, () => Shot(false, TelemetryLocomotion.OnFoot, false, ++number)).Message == "NO VEHICLE" && again == 0, "on foot is no fault");
	fields = new TelemetryField[] { new("actor.state.seat_name", "TMBL_Cyclone_SCItem_Seat_Driver_9") };
	Check(Go(1, () => Shot(false, TelemetryLocomotion.Seated, false, ++number)) is { Seat: DashSeat.Driver }, "a Cyclone's driver, by the name of the seat");
	fields = new TelemetryField[] { new("actor.state.seat_name", "TMBL_Cyclone_SCItem_Seat_Passenger_9") };
	Check(Go(1, () => Shot(false, TelemetryLocomotion.Seated, false, ++number)) is { Message: "NOT DRIVING", Seat: DashSeat.Seated }, "a seat that isn't the driver's");
	feed.Refresh(); status = TelemetryStatus.Connecting; clock += .05;
	Check(again == 1 && feed.Next() is { Message: "REFRESHING", Hold: true }, "refresh connects again without dropping the needles");
	clock += 5; Check(feed.Next().Message == "NO SIGNAL", "and says so if nothing comes back");
}

// ---- the sample gives way to the game ----
{
	var demo = new DashDemo();
	bool Run(bool live, double seconds) { bool back = false; for (double t = 0; t < seconds; t += .1) back |= demo.GiveWay(live, .1); return back; }
	Check(!Run(false, 300), "the sample runs on with no game");
	Check(!Run(true, 15) && Run(true, 10), "with a vehicle in the game it plays 20 seconds, then gives way");
	Run(true, 15); demo.Begin();
	Check(!Run(true, 15), "asked for again, it gets its full time");
	var e = new DashEngine(library.Find("nineties-diesel-pickup"), new DashSettings()) { Sample = true };
	e.Step(.02);
	Check(e.Note == "SAMPLE DRIVE", "the dash says it's a sample");
	// Back on the game: the needle goes to the game's own speed.
	e.Sample = false;
	for (int i = 0; i < 100; i++) { e.Read(new DashReadings { Seated = true, Ship = "T", Mode = 2, Power = true, Engines = true, Speed = 135 }, .05); for (int k = 0; k < 3; k++) e.Step(.05 / 3); }
	Near(e.SpeedNeedle.At * e.SpeedStep * 9, 135, .5, "and the speedometer reads the game's speed");
	Check(e.Note == "", "with no sample note");
}

// ---- the horizon and the G ball ----
{
	const double G = 9.80665;
	DashReadings air = new() { Seated = true, Ship = "F", Power = true, Engines = true, Mode = 2, NearPlanet = true, G = 1 };
	DashMotion Fly(double seconds, Func<double, DashReadings> at)
	{
		var m = new DashMotion();
		for (int i = 0; i * .05 < seconds; i++) { m.Read(at(i * .05), .05); for (int k = 0; k < 3; k++) m.Step(.05 / 3); }
		return m;
	}
	DashMotion level = Fly(3, _ => air with { Speed = 200 });
	Check(Math.Abs(level.Pitch) < .1 && Math.Abs(level.Bank) < .1 && level.Flag < .01 && Math.Abs(level.BallX) + Math.Abs(level.BallY) < .01, "straight and level: wings level, ball in the middle, no flag");
	Near(Fly(3, _ => air with { Speed = 200, Climb = 100 }).Pitch, 30, .5, "climbing at half the speed is 30 degrees nose up");
	Near(Fly(3, _ => air with { Speed = 200, Climb = -200 }).Pitch, -90, .5, "straight down is 90 degrees");
	// A turn at 100 m/s that needs 45 degrees of bank: v x rate = g. It crosses north on the way.
	double rate = G / 100 * 180 / Math.PI;
	DashMotion right = Fly(6, t => air with { Speed = 100, G = 1.41, Heading = (340 + rate * t) % 360 }), left = Fly(6, t => air with { Speed = 100, G = 1.41, Heading = (20 - rate * t + 360) % 360 });
	Near(right.Bank, 45, 1, "a right turn banks right"); Near(left.Bank, -45, 1, "and a left turn left");
	Check(right.BallX < -.1 && left.BallX > .1 && Math.Abs(right.BallY) < .01, "the ball rolls to the outside of the turn");
	Near(right.BallX, -1.0 / 8, .005, "by as much as the turn pulls");
	DashMotion push = Fly(2, t => air with { Speed = 50 + 2 * G * t, G = 2 }), stop = Fly(2, t => air with { Speed = 200 - 2 * G * t, G = 2 });
	Near(push.BallY, -2.0 / 8, .01, "speeding up pushes it back"); Near(stop.BallY, 2.0 / 8, .01, "braking throws it forward");
	Near(push.Ring, 2.0 / 8, .01, "the ring is the game's own G");
	Check(Fly(2, _ => air with { Speed = 200, NearPlanet = false }) is { Flag: > .99, Pitch: < .01 }, "no up or down in space: the OFF flag is out");
	Check(Fly(2, _ => air with { Speed = 200, NearPlanet = false, Pitch = 12, Bank = -170 }) is { Flag: < .01 } real && Math.Abs(real.Pitch - 12) < .1 && Math.Abs(real.Bank + 170) < .1, "real angles are used when they're known");
	DashMotion leap = Fly(3, t => air with { Speed = t < 1 ? 200 : 2e8, Quantum = t < 1 ? 2 : 4, G = 1 });
	Check(Math.Abs(leap.BallX) + Math.Abs(leap.BallY) + leap.Ring < .01, "a quantum jump doesn't throw the ball");
	DashMotion wild = Fly(3, t => air with { Speed = t % .2 < .1 ? 0 : 900, Heading = t % .3 < .15 ? 10 : 190, G = 50, Climb = 5000 });
	Check(Math.Sqrt(wild.BallX * wild.BallX + wild.BallY * wild.BallY) <= 1.0001 && wild.Ring <= 1 && double.IsFinite(wild.Bank), "nonsense stays inside the glass");
	Check(Fly(4, t => air with { Ground = true, Speed = 30, Heading = 20 * t % 360, Climb = 3 }) is { Full: 2 } truck2 && Math.Abs(truck2.Bank) < .1 && truck2.Pitch > 5, "a truck on a hill shows the hill, and doesn't bank in corners");
}

{
	double s30 = Math.Sin(Math.PI / 6), c30 = Math.Cos(Math.PI / 6);
	Check(DashMotion.FromUp(0, s30, c30) is var (p1, b1) && Math.Abs(p1 - 30) < 1e-6 && Math.Abs(b1) < 1e-6, "up ahead of you is nose up");
	Check(DashMotion.FromUp(-s30, 0, c30) is var (p2, b2) && Math.Abs(p2) < 1e-6 && Math.Abs(b2 - 30) < 1e-6, "up to your left is banked right");
	Check(DashMotion.FromUp(0, 0, -1) is var (_, b3) && Math.Abs(Math.Abs(b3) - 180) < 1e-6 && DashMotion.FromUp(0, 0, 0) is null, "upside down, and nothing known");
}

// ---- the seventies pickup ----
{
	DashDefinition d = library.Find("seventies-pickup");
	var e = new DashEngine(d, new DashSettings());
	Check(d.Id == "seventies-pickup" && e.Preset?.Id == "truck" && !e.ShowsHorizon && !e.ShowsGBall, "it starts as a stock truck");
	foreach (DashPreset p in DashSources.Presets) { e.Use(p); Check(e.Preset == p && e.Settings.ShipNames == p.ShipNames && e.ShowsHorizon == (p.Id == "flight") && e.ShowsGBall == (p.Id == "flight"), "layout: " + p.Name); }
	Check(d.Readouts.Count(e.Shown) == 3 && e.Readout("heading").Word == "HDG", "the horizon brings heading and climb with it");
	e.Use(DashSources.Presets[1]);
	Check(d.Readouts.Count(e.Shown) == 3 && e.Readout("clock").Text.Contains(':'), "the tachometer brings the clock and trip");
	for (int i = 0; i < 40; i++) e.Read(new DashReadings { Seated = true, Ship = "T", Ground = true, Power = true, Engines = true, Speed = 20 }, .05);
	Near(e.SpeedStep, 10, .01, "120 on the speedometer for a truck");
	Check(DashEngine.Angle(d.Small[0], 0) > 90 && DashEngine.Angle(d.Small[1], 0) < 0 && DashEngine.Angle(d.Small[2], 0) < 270 && DashEngine.Angle(d.Small[3], 0) > 180, "low is left on the flat gauges and down on the tall ones");
	foreach (LampSpec l in d.Lamps) Check(Math.Abs(Math.Abs(l.X) - 7.8) < .01, "lamp on a post: " + l.Id);
}

// ---- hotkeys ----
{
	Check(DashKeys.Actions.All(a => DashKeys.Parse(a.Usual, out _) is { Key: not 0 } k && k.Text == a.Usual) && DashKeys.Actions.Select(a => a.Usual).Distinct().Count() == DashKeys.Actions.Count, "every hotkey is a good one, and no two are the same");
	Check(DashKeys.Parse(" shift + CTRL+f8 ", out _) is { Modifiers: 6, Key: 0x77, Text: "Ctrl+Shift+F8" }, "written the standard way");
	Check(DashKeys.Parse("", out _) is { Key: 0 } && DashKeys.Parse("F13", out _) != null, "empty means none, and F13 can stand alone");
	Check(new[] { "F8", "Shift+W", "Ctrl+", "Ctrl+F8+F9", "Ctrl+Banana" }.All(t => DashKeys.Parse(t, out string? why) == null && why != null), "the game's own keys and nonsense are turned down");
	var k = new DashSettings(); k.Hotkeys["select"] = ""; k.Hotkeys["dim"] = "Ctrl+Alt+D";
	Check(DashKeys.For(k, DashKeys.Actions.First(a => a.Id == "select")) == "" && DashKeys.For(k, DashKeys.Actions.First(a => a.Id == "dim")) == "Ctrl+Alt+D" && DashKeys.For(k, DashKeys.Actions.First(a => a.Id == "trip")) == "Ctrl+Alt+F7", "the player's own come first");
}

// ---- sound ----
foreach (DashDefinition d in library.All)
{
	var s = new EngineSound(d.Engine);
	float[] Hear(double rpm, double load, double volume, double seconds) { var o = new float[(int)(seconds * EngineSound.Rate)]; s.Set(rpm, load, volume, .6, false); s.Fill(o); return o[(o.Length / 2)..]; }
	static double Loud(float[] x) => Math.Sqrt(x.Average(v => (double)v * v));
	float[] idle = Hear(d.Engine.Idle, .05, .8, 2), hard = Hear(d.Engine.Limit, 1, 1, 2);
	Check(Loud(idle) > .03 && idle.Concat(hard).All(v => float.IsFinite(v) && Math.Abs(v) < .96), d.Id + ": heard, and never clips");
	Check(Loud(Hear(d.Engine.Idle + (d.Engine.Limit - d.Engine.Idle) * .25, 1, .8, 2)) > Loud(idle), d.Id + ": louder when it works");
	Check(Loud(Hear(0, 0, .8, 5)) < .002, d.Id + ": silent when it's off");
	Check(Loud(Hear(d.Engine.Idle, 0, 0, 2)) < 1e-4, d.Id + ": silent at no volume");
	// The beat of the engine: the firing note shows how fast it turns (a mix may slow its beat on purpose).
	float[] steady = Hear(d.Engine.Idle, .05, .8, 8);
	double firing = d.Engine.Idle / 60 * d.Engine.Cylinders / 2 * EngineMix.For(d.Engine)["beat"], at = 0, most = 0;
	for (double hz = firing * .8; hz < firing * 1.2; hz += .1)
	{
		double re = 0, im = 0;
		for (int k = 0; k < steady.Length; k++) { (double sn, double cs) = Math.SinCos(2 * Math.PI * hz * k / EngineSound.Rate); re += steady[k] * cs; im += steady[k] * sn; }
		if (re * re + im * im > most) (most, at) = (re * re + im * im, hz);
	}
	Near(at, firing, firing * .03, d.Id + ": idles at the right speed");
}

// ---- sounds: the turbo hangs, and a sound copied from the Sound Lab is read with care ----
{
	EngineMix whistle = EngineMix.Read(JsonDocument.Parse("{\"layers\":[{\"kind\":\"turbo\",\"vol\":1,\"idle\":1,\"pure\":1}],\"master\":{\"room\":0,\"hunt\":0}}").RootElement)!;
	var s = new EngineSound(truck.Engine, null, whistle);
	double Pitch(double rpm, double seconds)
	{
		var o = new float[(int)(seconds * EngineSound.Rate)];
		s.Set(rpm, rpm > 1000 ? 1 : .05, .5, .6, false); s.Fill(o);
		int up = 0; for (int k = o.Length - 4410; k < o.Length; k++) if (o[k - 1] < 0 && o[k] >= 0) up++;
		return up * 10;
	}
	double rest = Pitch(700, 6), peak = Pitch(3200, 2), soon = Pitch(700, 1), later = Pitch(700, 1.6), end = Pitch(700, 8);
	Near(rest, 2000, 60, "the turbo idles at its own pitch");
	Check(peak > 6500 && soon > rest + (peak - rest) * .4 && later < soon && later > rest + 500, "it climbs with the revs and hangs on after them");
	Near(end, rest, 60, "then settles");
	EngineMix? Read(string json) => EngineMix.Read(JsonDocument.Parse(json).RootElement);
	Check(Read("{}") == null && Read("[]") == null && Read("{\"layers\":[]}") == null && Read("{\"layers\":[{\"kind\":\"file\"}]}") == null && Read("{\"layers\":[3]}") == null, "what isn't a sound is left alone");
	EngineMix odd = Read("{\"idle\":-5,\"limit\":\"x\",\"cylinders\":900,\"pat\":[{\"a\":99}],\"master\":{\"drive\":1e9,\"beat\":null},\"layers\":[{\"kind\":\"sub\",\"vol\":1e300,\"nope\":1},{\"kind\":\"3\"},{\"kind\":\"knock\",\"on\":false}]}")!;
	Check(odd is { Cylinders: 16, Layers.Count: 1 } && odd.Limit > odd.Idle && odd.Layers[0]["vol"] == 2 && odd["drive"] == 1 && odd["beat"] == 1 && odd.Pattern[0].Strength == 2, "silly numbers are put right");
	var heard = new float[44100]; var strange = new EngineSound(truck.Engine, null, odd); strange.Set(3000, 1, 1, 1, true); strange.Fill(heard);
	Check(heard.All(v => float.IsFinite(v) && Math.Abs(v) < .96), "and it still plays");
	string soundFile = Path.Combine(folder, "sound.json");
	Check(EngineMix.Load(soundFile) == null, "no sound.json means the dash's own sound");
	File.WriteAllText(soundFile, "{oops"); Check(EngineMix.Load(soundFile) == null, "a broken one too");
	Check(EngineMix.For(truck.Engine).Name == "7.3L Turbo Diesel" && EngineMix.For(truck.Engine).Layers.Count == 8, "the pickup has its own mix");
}

// ---- recordings: a made-up .gls and a .wav, written and read back ----
string sounds = Path.Combine(folder, "sounds");
Directory.CreateDirectory(sounds);
Check(EngineBank.Load(sounds) == null, "an empty folder means the built-in engine");
using (var b = new BinaryWriter(File.Create(Path.Combine(sounds, "test.gls"))))
{
	b.Write(" slg"u8); foreach (int v in new[] { 17, 2, 44100, 0, 0, 0, 0, 0, 0, 0, 0, 2, 1 }) b.Write(v);
	foreach (var (rpm, tail) in new[] { (750f, 0), (2200f, 37), (900f, 5) })
	{
		b.Write(1.5f); b.Write(rpm); b.Write(rpm + 300); b.Write(rpm); b.Write(0); b.Write(0); b.Write(4000); b.Write(8000);
		for (int k = 0; k < 4000; k++) b.Write((short)(8000 * Math.Sin(k * .1)));
		b.Write(new byte[tail]);
	}
}
EngineBank? bank = EngineBank.Load(sounds);
Check(bank is { Recorded: true } && bank.Bay.Select(l => l.Rpm).SequenceEqual([750, 2200]) && bank.Exhaust.Single().Rpm == 900, "a .gls gives its engine and exhaust loops at their own revs");
Near(bank!.Bay[0].Samples.Max(), 8000 / 32768.0 * 1.5, .01, "with its gain");
var played = new float[44100]; var player = new EngineSound(truck.Engine, bank); player.Set(1500, .5, .8, 0, true); player.Fill(played);
Check(played.Any(v => Math.Abs(v) > .05) && played.All(float.IsFinite), "and it plays");
File.WriteAllBytes(Path.Combine(sounds, "test.gls"), new byte[] { 32, 115, 108, 103, 1, 2 });
Check(EngineBank.Load(sounds) == null, "a cut-off .gls is left alone");

Directory.Delete(folder, true);
Console.WriteLine($"{passed} dash checks passed, {failed} failed");
return failed == 0 ? 0 : 1;

/// <summary>A canvas that only counts, and looks for numbers that would break a real one.</summary>
sealed class Counter : IDashCanvas, DashRenderer.IHost
{
	public int Shapes, Bad, Depth;
	public IDashCanvas Canvas => this;
	public void Layer(string name, string key, double dx, double dy, double opacity, Action<IDashCanvas> paint) { if (!double.IsFinite(dx + dy + opacity)) Bad++; paint(this); }
	public void Push(Matrix3x2 m) { Depth++; if (!float.IsFinite(m.M11 + m.M12 + m.M21 + m.M22 + m.M31 + m.M32)) Bad++; }
	public void PushOpacity(double o) => Depth++;
	public void PushClip(DashPath p) => Depth++;
	public void Pop() => Depth--;
	public void Fill(DashPath p, DashBrush b) { Look(p); foreach (DashStop s in b.Stops) if (s.At is < 0 or > 1) Bad++; }
	public void Stroke(DashPath p, uint c, double w, bool round) { Look(p); if (!(w > 0)) Bad++; }
	private void Look(DashPath p) { Shapes++; foreach (float v in p.P) if (!float.IsFinite(v) || Math.Abs(v) > 500) { Bad++; break; } }
}

namespace Uplink.Telemetry
{
	/// <summary>As in TelemetryMapper.cs, which needs the protobuf package.</summary>
	public readonly record struct TelemetryField(string Path, string Text, double? Number = null);
}
