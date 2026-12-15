# DigitalDashboard

A fullscreen Avalonia dashboard with a live clock, weather cards, and upcoming
Google Calendar events. Built with .NET 10.

The dusk-themed home overview is designed for 7-inch landscape displays at
800×480 and 1024×600. A persistent navigation rail sits beside a large clock and
weather panel, with the agenda, lights and plug summary, and Spotify controls
below. The sky has a daylight tint for the selected weather location. Night mode
automatically dims the display and softens the horizon glow from 23:00 to 07:00
local time. Buttons have a minimum 48×48 logical-pixel touch target, with spacing
between adjacent controls.
Use native display resolution and check OS display scaling on the target device.

The clock, configured weather locations, and Google Calendar retain their live
connections. The weather card shows one location at a time with previous/next
buttons, wrapping through configured locations. It uses Celsius and mph, with
current conditions, today's high, humidity, UV index and four forecasts across
the next 12 hours in local time. Each forecast shows the chance of precipitation
for the hour ending at that time. Data refreshes every ten minutes. AQI is not
included. Weather details and agenda lists scroll independently with touch inertia;
mouse dragging also works for touch drivers that report mouse input. Calendar
entries include their start time or an all-day label.

After network availability or address changes, the dashboard waits three seconds
for the connection to settle, then refreshes weather, calendar, devices and Spotify.
If internet access returns without a network notification, a 30-second timer
retries weather and calendar connection failures and failed Spotify library loads
while browsing. Failed device list loads also retry every 30 seconds. Recovery
only reads state and never replays device or playback commands.

The overview Lights card shows configured bulbs with individual power controls.
One bulb fills the card width; multiple bulbs appear in two columns and scroll
when needed. Climate and Security each show a connection placeholder with a return
button. The thermostat status appears on the Climate page. No device status is
simulated.

## Spotify card

The existing Spotify connection supplies the current track, artists, and playback
state. Album artwork downloads asynchronously into an Avalonia bitmap, reuses the
current cover while its URL is unchanged, and falls back to a music icon if missing
or unavailable. Downloads are buffered before bitmap decoding on the UI thread;
failed covers are retried at most once per minute. A UI dispatcher timer drives
refreshes. Playback requests cannot overlap; artwork loads independently so a
slow cover download does not disable the transport controls. Stale downloads
cannot replace the current track's cover.

Previous, play/pause, and next controls keep 48-pixel minimum touch targets within
the existing card margins. Artwork fills the card behind a dark gradient and
the track details and controls sit above it. Long track names wrap to two lines
and then truncate.
Controls are disabled during user playback commands and when no controllable device is available.
Routine polling leaves buttons enabled; a command pressed during a poll waits for
that read to finish instead of being dropped. Open Spotify
on a playback device to start listening. Playback refreshes every five seconds;
connection failures show an offline state and retry automatically.

## Media page

Choose **Media** in the sidebar for the Spotify remote. Music continues on your
active Spotify device. The page shares playback state with the overview card and
shows artwork, progress, elapsed/duration labels, device name, previous/play/next,
shuffle, and repeat (off, context, track). The full album cover sits over a
softened copy that fills the player card behind the track details and controls.
Progress animates locally every 33 ms using a monotonic clock; Spotify polling remains at
five seconds to resynchronise track changes, pauses, and seeks.

Library rows include album or playlist covers, larger titles, and a play affordance
against a gradient background. Covers load independently with at most four concurrent
requests. Missing covers use a music placeholder; switching collections cancels
pending downloads and releases their bitmaps.

The library and the player without artwork use a purple-to-green gradient. Drag a song
or playlist row vertically to scroll; an eight-pixel movement threshold separates
scrolling from a tap, so a swipe does not start playback. Mouse wheels and scrollbars
remain available.

Browse Liked Songs, Playlists, Recent, Top Tracks, or search for tracks by song or
artist. Tap a track to play it and the remaining songs in collection order. Remaining
pages are fetched before playback starts, so larger libraries can take a moment
to prepare; playback continues beyond the currently displayed page. A playlist
selection uses Spotify's playlist context. Existing shuffle/repeat settings still
apply. Playback remains on the active device. Library lists
load on demand with **Load more**; Recent shows up to 50 recent plays with duplicate
tracks removed. Failed loads retain existing items and offer **Retry**.

The authentication service requests playback read/modify/currently-playing,
library read, private/collaborative playlists, recently played, and top-items
permissions. Saved tokens missing any of these scopes trigger browser sign-in on
the next launch. Approve the expanded permissions; no token-file deletion is
needed. The existing client ID and loopback redirect configuration are unchanged.
Open Spotify on your listening device first. Spotify Premium is required for
remote playback controls. A failed control request displays an error while
keeping the current track visible.

## Smart plug

The Plugs page shows a vertically scrollable list of device cards with power controls and retry for unavailable devices. The homepage summary shows confirmed on/off counts and unknown states, with a View plugs shortcut. ISmartDeviceService loads configured devices from `/api/devices` at startup and every minute, adding or removing cards automatically. The same request updates light and plug states in the background without disabling their controls. If a device command overlaps the refresh, the dashboard ignores the older list result for that device. The page's Refresh button reloads the device list manually. Timers and requests are cleaned up when the dashboard closes.

The existing plug connection uses a local HTTP bridge at `http://127.0.0.1:8765/`.
This is a bridge API, not a direct connection to the Tapo device. The bridge must
run on the same machine as the dashboard (on the Pi when deployed there).
The typed client is registered with `AddHttpClient`, supplied by the
`Microsoft.Extensions.Http` package, with a 10-second timeout.

Expected endpoints:

- `GET /api/devices`: a JSON array such as `[{"id":"desk-lamp","name":"Desk lamp","type":"plug","isOn":false,"available":true}]`.
  Each device needs a stable, unique `id`. Configure new plugs in the bridge; the dashboard discovers them on its next list refresh.
- `GET /api/devices/{id}`: a single device object with the same fields.
  Power controls require `available: true` and a boolean `isOn`; unknown state is unavailable.
- `POST /api/devices/{id}/power?enabled=true` (or `false`): return a successful HTTP status.
  The dashboard then fetches the state again to display the confirmed result.
- `POST /api/devices/{id}/brightness?brightness=1` through `100`: set brightness (the bridge also turns the bulb on).
- `POST /api/devices/{id}/preset?preset=relax` or `bright`: apply 30% at 2700 K or 100% at 5000 K respectively (also turns the bulb on).

Device responses can include `capabilities`, for example `{"power":true,"brightness":true,"colour":true,"colourTemperature":true,"energyMonitoring":false}`.
The rectangular device tiles show a 1–100% brightness slider only when `brightness` is supported, and Relax/Bright buttons only when both `brightness` and `colourTemperature` are supported. Plugs keep their existing power and retry controls.
Slider changes are sent after a 500 ms pause, coalescing intermediate values; power and preset commands cancel any pending slider change. Controls are disabled during requests and unavailable states.
The current bridge does not return the current brightness, so the slider is labelled **Set brightness** and starts with a target of 50% without sending it. Successful presets update that target to 30% or 100%; external brightness changes cannot currently be reflected in the slider.

Each Retry button checks one unavailable device. Controls stay disabled until a valid state loads and while the dashboard applies a power, brightness or preset change. A successful refresh restores control after a failed command.

## Dashboard structure and tests

`DashboardView` hosts navigation and the pages. `OverviewView` holds the clock,
weather, calendar, lights and compact Spotify player. The overview and the
dedicated pages share the same device and playback view models. Shared visual
styles live in `Styles/`.

Run `dotnet test DigitalDashboard.slnx` to check refresh and retry behaviour,
device updates, Garmin readings, Spotify queues and both display sizes.
The UI tests run headlessly with simulated services and need no sign-in.

## Run locally

Install the .NET 10 SDK, configure the files described below, then run from the
project folder:

```sh
dotnet run --project DigitalDashboard.csproj
```

The app opens fullscreen and needs an internet connection for weather and calendar
updates. On a Raspberry Pi, run it in a graphical desktop session.

### Preview a 7-inch display

Open a fixed-size preview for the ELECROW 7-inch display:

```sh
dotnet run --project DigitalDashboard.csproj -- --preview
```

The preview uses a 1024×600 client area. For an 800×480 panel, pass
`--preview=800x480`. Preview sizes are in logical pixels, so monitor density
and OS scaling affect how large the window looks physically.

## Bridge addresses

The optional `TapoBaseAddress` and `GarminBaseAddress` keys in `appsettings.json`
default to `http://127.0.0.1:8765/` and `http://127.0.0.1:8766/` respectively.
Use an HTTP or HTTPS URL ending in a slash. Existing settings work without changes.

## Weather locations

Personal locations belong in `appsettings.json`, which Git ignores. The repository
includes `appsettings.example.json` with an empty list and no personal locations.

Copy the example to `appsettings.json` in the project folder and add your places:

```json
{
  "WeatherLocations": [
    {
      "Name": "Your town",
      "Latitude": 0.0,
      "Longitude": 0.0
    }
  ]
}
```

Replace the example name and coordinates with your own. Add more objects to the
list to display more places. Names are display labels; coordinates determine the
weather requested from Open-Meteo.

Your settings file is copied alongside the application when building or publishing.
For a deployed app, edit that copy and restart. If the file is missing, the app
creates an empty one beside the executable and keeps displaying the clock.

Weather refreshes every 10 minutes. Restart the app after changing its locations.

## Google Calendar

The dashboard reads your primary calendar using read-only access. It loads up to
10 events in the next 14 days, ordered by start time, and refreshes every five
minutes. Recurring events are expanded into individual occurrences. Timed events
use the device's local time zone.

### Credentials and first sign-in

1. Enable the Google Calendar API in your Google Cloud project and configure its
   OAuth consent screen. See Google's [Calendar API setup guide](https://developers.google.com/workspace/calendar/api/quickstart/python).
2. Create an OAuth client with the **Desktop app** application type and download
   its credentials JSON. If your external app is in testing, add your account as a
   test user.
3. Create the application data folder below and save the downloaded file there as
   `google-credentials.json`.
4. Launch DigitalDashboard and complete the browser sign-in to grant calendar access.
   For initial setup on a Raspberry Pi, use a browser in its local desktop session.

The service uses `Environment.SpecialFolder.ApplicationData` for the current user:

| Platform | Application data folder |
| --- | --- |
| Windows | `%APPDATA%\DigitalDashboard` |
| Linux / Raspberry Pi | Normally `~/.config/DigitalDashboard`; when configured, `$XDG_CONFIG_HOME/DigitalDashboard` |

Within that folder, the app expects this structure:

```text
DigitalDashboard/
  google-credentials.json
  google-tokens/            # Created automatically after authorization
```

The credentials identify the application. OAuth tokens represent the access you
granted to your calendar. Tokens are saved using Google's `FileDataStore` and reused
on subsequent launches. Run the app as the same OS user to reuse that user's tokens.
An earlier version used Google's default token location; switching to the dedicated
folder may require signing in again.

### Troubleshooting

If no events appear, check that the credentials are in the correct user's application
data folder, sign-in has completed, and the primary calendar has events within the
next 14 days. The UI currently shows the same empty message when the initial calendar
load fails; errors are written to debug output. A failed refresh preserves previously
loaded events.

## Private files

Keep credentials, OAuth tokens, and personal `appsettings.json` out of Git. The
repository ignores `google-credentials.json`, `client_secret*.json`, `credentials.json`,
`Google.Apis.Auth/`, `google-tokens/`, and `tokens/`, as well as personal settings.
It also ignores `spotify-settings.json`, `spotify-token.json` and local `.env` files.
Credentials and tokens belong in the application data folder, outside the checkout.
Ignore rules do not remove files that were already tracked by Git.
