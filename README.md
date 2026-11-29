# Unphased Night Planner

**Visualise darkness, twilight and moonlight with altitude overlays for the Moon, planets and deep-sky targets across consecutive nights in a single interactive astronomical chart.**

**[Download the Windows plugin ZIP · v0.9.0 Beta](https://github.com/zakky2k/unphased-nina-plugin/releases/download/v0.9.0.0/UnphasedNina.0.9.0.0.zip)**

Requires N.I.N.A. **3.2.0.9001 or newer**. This beta is available as a manual install.

1. Close N.I.N.A. and extract the ZIP directly into
   `%LOCALAPPDATA%\NINA\Plugins\3.0.0\Unphased Night Planner\`.
2. Check that `UnphasedNina.dll` sits directly inside that folder, then reopen N.I.N.A.
3. In **Imaging**, use the puzzle-piece button in the Info bar to open the planner.

[All releases](https://github.com/zakky2k/unphased-nina-plugin/releases) · [Changelog](CHANGELOG.md) · [Build and test](#build-from-source)

## Three perspectives in one view of the night.

### Lunar and planetary phases

<img src="assets/pillars/lunar-phases.svg" width="64" height="64" alt="A crescent Moon with its trajectory across the horizon">

Explore the altitude curves and phases of the Moon, Mercury and Venus on the selected night.
Identify dark imaging windows when the Moon is below the horizon.

*Understand the Moon and inner planets.*

### Astronomical darkness

<img src="assets/pillars/astronomical-darkness.svg" width="64" height="64" alt="A setting Sun above the twilight bands, falling below the horizon">

Visualise the transition from daylight through civil, nautical and astronomical twilight into
astronomical darkness.
Easily identify when darkness begins, when it ends and how much dark imaging time is available throughout each night.
Assess potential moonlight interference and find moon-free imaging windows for your N.I.N.A. custom horizon.

*Understand the darkness.*

### Multi-night visualisation

<img src="assets/pillars/multi-night-visualisation.svg" width="64" height="64" alt="A calendar carrying three astronomical altitude curves">

Look beyond tonight and explore how astronomical darkness and the Moon evolve across consecutive
nights. Compare upcoming nights and identify favourable windows for future astrophotography
sessions.
Fast scrubbing through the nights ahead to visualise the evolution of the phases, altitude curves and longer term trends.

*Plan the nights ahead.*

---

The planner calculates conditions locally for the selected observatory using Astronomy Engine
and N.I.N.A.'s astrometry libraries. It visualises astronomical conditions independently of
weather forecasts, atmospheric transparency and local light pollution.

## Planner controls

- **Overlays** start with the Moon enabled. Use **All** or **Reset** in each group. **Targets → All** preserves enabled targets and fills open slots in list order, up to 10. You can keep additional targets saved.
- **Glyph style** offers photorealistic artwork for the Sun, Moon, planets and deep-sky object types. The Moon's shading follows the observing site and time, with simulated warming near the horizon in Photorealistic mode.
- **Lunar occultations** is experimental and starts off each session. Enable it to mark predicted events for displayed planets and single stars. **Deep-sky proximity** estimates close passes for displayed targets with a catalogue size. **Find next** searches enabled alerts up to 90 days ahead and jumps to the event. Hover over a marker for timing details.

## Lunar Atlas

In builds with Lunar Atlas, select **Lunar Atlas** at the top of the Unphased dock. The view opens at the
chart's scrubbed instant, or at the current time when the chart has no marker. Use the same calendar to
pick a UTC date, then edit the UTC time or step it by an hour with the time scrub arrows. **Now** sets
both to the current instant. Use the zoom buttons or scroll over the disk to zoom, and drag to pan.
**Fit to Disk** restores the centered view. Switch between **Lunar North Up** and **Horizon Up** above
the disk. The night palette gives the Moon a red tint. The surface, lighting and relief work offline.

**Atlas** draws an offline vector map with mare outlines and named features. **Photo** renders the
bundled 8,192 × 4,096 NASA color map and redraws the visible area after a zoom or pan, so craters
stay sharp when zoomed in. Both show the Moon's
apparent topocentric RA/Dec and let you toggle names, outlines and the lunar grid. Hover for lunar
coordinates or click a named feature for its location and size.

Photo imagery is NASA's CGI Moon Kit (SVS 4720) shipped in pre-rendered form — no downloads, no
network use. See THIRD-PARTY-NOTICES.txt for the credit and links to the original files.

## Options

**Observatory location** uses the active N.I.N.A. profile by default. To plan for another
site, enter its coordinates in decimal degrees and select **Apply location**.
Select **Use N.I.N.A. profile location** to return to the profile location.

**Display palette** offers **N.I.N.A. theme**, **Night vision** and **High contrast**.
N.I.N.A. theme follows the host application, Night vision uses red tones, and High
contrast makes chart elements easier to distinguish.

**Custom chart colours** lets you set the colours for solar altitude, lunar altitude and
the horizon. Select **Restore default colours** to use the palette colours again.

**Custom horizon** uses the active N.I.N.A. profile. Choose one reference object at a time.
The chart shows the horizon along its path, and scrubbing shows the object's azimuth and clearance.

**Deep-sky proximity** uses a circle centred on the catalogue position with the object's
longest dimension as its diameter. Set the clearance from the Moon's limb to the estimated
edge from **1′ to 5°**. Elongated targets can trigger early.

## Build from source

Use Windows, the .NET 10 SDK specified in [`global.json`](global.json) and the .NET 8
Windows Desktop Runtime. Run both commands from the repository root.

```powershell
dotnet build UnphasedNina.slnx
dotnet test UnphasedNina.slnx
```

[Contributor guide](CONTRIBUTING.md) · [Maintainer release guide](docs/RELEASING.md)

## Maintenance and disclosure

**zakky2k** maintains the plugin and is responsible for reviewing, testing and approving
changes. Development was assisted by a locally run Qwen3.8-FlashNext model and
ChatGPT/Codex.

## Licence

Unphased Night Planner is licensed under [MPL-2.0](LICENSE.txt). See
[Third-party notices](THIRD-PARTY-NOTICES.txt) for redistributed code and its licences.
