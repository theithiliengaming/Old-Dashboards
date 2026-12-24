TRUCK DASH TELEMETRY PANEL
A 1990s pickup instrument cluster for a second monitor, driven by Star Citizen telemetry.
Standalone: it does not use or need Co-Driver or Uplink.

This project is unofficial and independent. It is neither endorsed nor supported by
Roberts Space Industries or Cloud Imperium Games. Compatible with the Star Citizen SDK.

SET UP
1. Install Node.js (LTS) from https://nodejs.org
2. In Star Citizen: Options > Comms, FOIP, VR & Head Tracking
     Game Telemetry = Yes
     Game Telemetry Debug Info = Yes   (only for the frame rate and ping dials)
     Click Game Telemetry Passphrase to copy it
3. Unzip this folder and double-click START.bat. Paste the passphrase when asked.
4. The dash opens at http://localhost:8795. Drag it to your spare monitor and press F.

If a vehicle is not being driven, the needles rest and the lamps go out. That is normal.

STRIP SCREENS AND THE BOTTOM OF YOUR MAIN SCREEN
The panel is about 3 times as wide as it is tall and scales to any window or touchscreen strip.
To float it over the game, open Settings > Keep on top of the game (Chrome or Edge), with
Star Citizen in borderless mode. The floating window has a solid background and a thin title bar.
Settings > Dash size makes it smaller, and Position moves it to the top or bottom edge.
On a touchscreen, the LIGHTS, DIMMER, RESET and SELECT controls work by touch.

OBS
Tick Settings > Monitor > Transparent background. In OBS, add http://localhost:8795 as a
Browser Source; it has its own settings, so use Interact to change them there.
CIG's Developer Terms say telemetry is for the player it concerns, so read them before
you show this on a public stream.

HOW YOUR DATA IS USED
The bridge reads the game's telemetry on this PC and shows it on this PC. It answers this PC
only, sends nothing anywhere, and never sends an action to the game. It skips your player name,
credits, location, contract and shard. On Windows the passphrase is saved in passphrase.dat,
encrypted for your Windows account. Delete that file to forget it.

WHAT IS REAL AND WHAT IS SIMULATED
Real:       speed, hydrogen, hull, shields, boost, G-force, height, heading, vitals, warning lights
Simulated:  RPM, and the oil, voltage and coolant sources marked "simulated"
The odometer adds up real speed over time. It pauses during quantum travel.
R on the shifter never lights, because the game does not report reverse.

SPEEDOMETER NUMBERS
The game does not send a ship's top speed. The dash starts at 0 to 270 m/s in SCM and 0 to 1350 in
NAV, then refits the numbers for each ship model as you fly: at once if you go faster, or after about
4 seconds of steady speed. It remembers them in this browser. Settings can clear them.
During a jump the display shows the distance left in km, Mm (1,000 km) or Gm (1,000,000 km).
Press Select to see something else until that jump ends.
In quantum travel the needles pin and flutter, or the numbers change to fractions of light speed.

HILLS
In ground vehicles the simulated engine has a five-speed automatic. When you slow down on a climb it
drops gears and holds them, so the revs and the sound rise. Going downhill it holds a lower gear.
The slope comes from the game's climb rate, so this depends on the game sending it for ground vehicles.

SHIP NAMES
Settings > Names on lamps, icons and shifter swaps the truck wording for what each item really shows:
CHECK ENGINE becomes THR, BRAKE becomes GEAR, and PRND21 becomes LAND, QTM, HOLD, NAV, SCM, VTOL.

ENGINE SOUND
Press Sound (or E) for a V8 turbo diesel that follows the simulated RPM. It is generated live, with
no recordings. Its tone is matched to measurements of a real 7.3 litre V8 turbo diesel.
Use my recordings (Settings > Engine sound) plays your own .gls engine samples instead. They are kept
in your browser and are not part of this download. It is off until you turn it on, and after a restart it may wait for your first click.
Test the sound (or R) plays a 15 second run without the game.
If you hear nothing, the line under the test says whether audio is playing or blocked, and
Make a player instead plays the same test the ordinary way.
It goes quiet if the page is minimized or its tab is hidden.

CHANGING IT
data.js holds every gauge, dial and lamp source, one line each. Add a line to add a source.
A game patch can change the telemetry format. If readings go wrong after one, bridge.js needs updating.

LICENSES
three.js (MIT). Michroma and Barlow fonts (SIL Open Font License 1.1).
