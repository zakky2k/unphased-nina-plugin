# Unphased Nights verification

Unphased Nights provides its own dock in N.I.N.A.'s Imaging tab. Night Planner can compare observing windows and multiple altitude curves, including a target selected in the Framing Assistant. Lunar Atlas draws a time-dependent, observer-specific Moon globe from local data. The plugin reads the active profile and framing target. Equipment and sequence operations remain with N.I.N.A.

## Astrometry

Planet altitude and azimuth use N.I.N.A.'s `NOVAS.Place` with an Earth-surface observer and its `AstroUtil` coordinate utilities. Deep-sky target overlays use N.I.N.A.'s SOFA topocentric conversion after the Framing Assistant coordinates are normalized to J2000.

Sun and Moon planning uses the pinned Astronomy Engine package. The same core library calculates the observer and sunlight direction in the Moon's body-fixed frame, including light time and lunar orientation. Sharing that core keeps the plugin and standalone [Unphased Atlas Cache Builder](https://github.com/zakky2k/unphased-atlas-release) preview on the same geometry. The topocentric altitude and phase calculations are local and are refreshed for the selected time and site.

In the development checkout, `NightAccuracyTests` checks the planning calculations against independent reference data. `LunarAtlasGeometryTests.MatchesHorizons` checks observer and Sun coordinates, illumination, disk orientation, and the horizon orientation derived from azimuth and altitude against JPL Horizons for Prague and Sydney. `OverlayAltitudesAgreeWithIndependentEphemerisAndFollowTheLatestFrame` exercises the plugin's NOVAS and SOFA adapters against Astronomy Engine and checks the chart update path. The adapter test uses the host's native astrometry files.

## Package

The Windows plugin targets .NET 8 and builds against N.I.N.A. 3.2.0.9001. Its assembly metadata and installer manifest declare that same minimum. The release archive contains the plugin, its private dependencies, licence notices, and the prepared Atlas cache. The same [Compact - MedDetail cache](https://github.com/zakky2k/unphased-plugin-caches/releases/tag/v1.0.0.0) is also available as a standalone import ZIP. N.I.N.A. assemblies are supplied by the host. The manifest contains the installer checksum. The installer source notice points to the exact versioned source snapshot from the build.

Sources and credits for the bundled lunar imagery, elevation, vector data, and Astronomy Engine are listed in THIRD-PARTY-NOTICES.txt.
