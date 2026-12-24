# The dash library

Each `.json` file here is one dash. There is no code in it, so a dash for another make or model is a new file.

- **Shipped with the app:** add the file to this folder. It's built in automatically.
- **Your own:** put the file in your dashes folder (Interstellar Dashes: `%LOCALAPPDATA%\Interstellar\Dashes\dashes`). A file with the same `id` as a shipped dash replaces it.

A file that can't be used is listed in the app with the reason.

## Making one

1. Copy the dash closest to what you want and give it a new `id` (letters, digits and dashes) and `name`.
2. Set `width` and `height`. Everything is placed in the dash's own units, with 0, 0 in the middle and y going up. Angles are in degrees: 0 is right, 90 is up.
3. Place `speed`, `dial`, up to four `small` gauges, `display`, `selector`, `note`, `lamps` and `controls`. Everything in `DashDefinition.cs` can be set, and each setting is explained there.
   - `pockets` gives separate framed openings instead of one panel. Lamps and controls outside them sit on the housing.
   - A dial with `w` and `h` is square: its marks run around a box. `plate` adds a square plate and a metal knob.
   - A small gauge with `toward` and a `slot` shows through a slot, its pivot hidden behind `center`.
   - `readouts` are digital lines that always show the same thing: `speed`, `clock`, `trip`, `odo`, `heading` or `climb`.
   - Any dash can show Flight Controls. The horizon takes the large dial's place, or `horizon` inside `dial`. The G ball needs a `center` plate.
4. Run `dotnet run --project tests/Uplink.DashChecks`. It checks every dash in this folder.

Don't use a maker's name, badge or logo. Describe the style instead, as in "Nineties Diesel Pickup".

## The engine

`engine` holds the numbers for the tachometer and gearbox: `idle`, `limit`, `yellow`, `redline`, `max`, `step`, `minor` and `gears` (metres per second in each gear at about 70% of full revs).

The sound comes from one of these, first match wins:

1. The player's own `sound.json` in the dash's recordings folder.
2. `mix` in the dash file: paste what **Copy settings** gives you in the Engine Sound Lab.
3. Worked out from `cylinders`, `clatter` (1 is a full diesel, 0 a smooth petrol engine), `turbo` and `lope`.

The player's own recordings, if they add any, replace the exhaust, knock, tick and gear layers. Never ship recordings you don't have the rights to.

`EngineSynth.cs` is the twin of the Sound Lab's `engine.js`. Change them together, or a sound made in the lab will be different in the app.
