// This Source Code Form is subject to the terms of the Mozilla Public License, v. 2.0.
// If a copy of the MPL was not distributed with this file, You can obtain one at https://mozilla.org/MPL/2.0/.

using CommunityToolkit.Mvvm.Input;
using NINA.Core.Model;
using NINA.Core.Utility;
using NINA.Profile;
using NINA.Profile.Interfaces;
using System;
using System.ComponentModel.Composition;
using System.Globalization;
using System.IO;
using System.Runtime.CompilerServices;
using System.Text.Json;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Media;
using Zakfo.Unphased.Features.atlas;
using Zakfo.Unphased.Features.planner;
// NINA.Core.Utility has a RelayCommand of its own; the commands here are the
// CommunityToolkit ones, whose WPF integration N.I.N.A. also uses.
using RelayCommand = CommunityToolkit.Mvvm.Input.RelayCommand;

namespace Zakfo.Unphased.Features.settings {
    /// <summary>
    /// Plugin settings. Site latitude/longitude default to the astrometry
    /// settings of the active N.I.N.A. profile but can be overridden per
    /// profile; an explicit override also keeps the chart stable when the
    /// profile has no astrometry site configured. The palette scheme and the
    /// chart colours are global: the scheme switches the chart between the
    /// N.I.N.A. theme, red night vision and the plugin's navy Enhanced chart,
    /// and the colours are per-role overrides on top of whichever scheme is
    /// active. Unlike the site and the colours, the scheme is not saved: it is
    /// a preference for the session you are in, and the file written by an older
    /// build carries a single night flag that reads across once.
    ///
    /// One object for the whole plugin, reached through <see cref="For"/> rather than a MEF
    /// import. N.I.N.A. composes a plugin's manifest and its parts in two **separate**
    /// composition containers (PluginLoader.LoadPlugin calls GetContainer for the manifest,
    /// then PluginLoader.Compose calls GetContainer again for the dockables and templates),
    /// and CreationPolicy.Shared only shares within one container. Exported as a part it
    /// therefore existed twice: one copy behind the options page, another behind the panel.
    /// A colour picked on the options page updated the copy the panel never looked at - and
    /// whichever copy wrote last overwrote the other's values in settings.json.
    /// </summary>
    public sealed class PluginSettings : BaseINPC, IDisposable {
        private readonly IProfileService profiles;
        private readonly PluginOptionsAccessor profileOptions;
        private readonly string globalPath;
        private ChartScheme scheme = ChartScheme.Default;
        private bool initialized;
        private bool showStartupMessages = true;
        private IRelayCommand dismissStartupMessage;

        private static readonly object SharedGate = new();

        /// <summary>The object handed out by <see cref="For"/>, or null before anything asks for it.</summary>
        public static PluginSettings Shared { get; private set; }

        /// <summary>
        /// The plugin's settings object, built once per application run. The options page
        /// reaches it through the plugin manifest and the dockable panel through its own
        /// import; N.I.N.A. hands both the same IProfileService, so both get the same
        /// instance and share one set of change notifications.
        /// </summary>
        public static PluginSettings For(IProfileService profiles) {
            lock (SharedGate) {
                if (Shared != null) return Shared;
                var settings = new PluginSettings(profiles);
                settings.Initialize();
                Shared = settings;
                return settings;
            }
        }

        // Chart colours, global like the scheme - they are a viewing preference, not a
        // property of the site. Stored as hex so the file stays hand-editable; empty
        // means "follow the scheme", which for the sun and the moon is the live N.I.N.A.
        // theme brush, and for the horizon is the plugin's own green.
        private string sunColor = string.Empty, moonColor = string.Empty, horizonColor = string.Empty;
        // Lunar Atlas annotation colours: names, outlines and markers share the first,
        // the latitude/longitude grid uses the second. Empty means the default black;
        // the lunar night side draws the complement while atlasNightInvert is on.
        private string atlasOverlayColor = string.Empty, atlasGridColor = string.Empty;
        private string atlasSurfaceColor = string.Empty, atlasMareColor = string.Empty;
        private string atlasColoursReadout = string.Empty;
        private bool atlasNightInvert = true, atlasNightLabels, atlasGrid, atlasLandings = true;
        private bool atlasHighContrastLabels;
        private int atlasLabelSize;
        // The Atlas sliders' shipped starting point, their range, and how far the shadow
        // smoothing may go. The Atlas view reads these rather than carrying its own numbers,
        // so the Values a person meets on a fresh install and the values Reset All offers
        // before anyone has changed them cannot drift apart.
        public const double DefaultOverlayDetail = .2, DefaultShadowIntensity = .7, DefaultPhotoContrast = 1;
        public const double MinPhotoContrast = .5, MaxPhotoContrast = 1.5;
        private double atlasOverlayDetail = DefaultOverlayDetail, atlasShadowIntensity = DefaultShadowIntensity,
            atlasPhotoContrast = DefaultPhotoContrast;
        private double atlasColourPassthrough = LunarPhotoBlend.DefaultColour,
            atlasLuminosityPassthrough = LunarPhotoBlend.DefaultLuminosity,
            atlasDetailPassthrough = LunarPhotoBlend.DefaultDetail;
        private bool atlasFullShadowResolution;
        private bool atlasGpuRelief = true;
        private bool atlasGpuPhoto = true;
        // What Reset All restores, until the person sets their own on the Options page.
        private bool atlasDefaultNightInvert = true, atlasDefaultNightLabels, atlasDefaultGrid,
            atlasDefaultLandings = true, atlasDefaultFullShadowResolution;
        private double atlasDefaultOverlayDetail = DefaultOverlayDetail,
            atlasDefaultShadowIntensity = DefaultShadowIntensity,
            atlasDefaultPhotoContrast = DefaultPhotoContrast;
        private int deepSkyClearanceArcminutes = 10;
        public ChartElementPreset ChartDefaults { get; } = new();

        /// <summary>
        /// XAML-bound expansion states. Groups with no saved choice start collapsed.
        /// </summary>
        public GroupExpansionState Groups { get; }
        internal IReadOnlyDictionary<string, string[]> GroupDocks { get; private set; } = new Dictionary<string, string[]>();

        public bool ShowStartupMessages {
            get => showStartupMessages;
            set {
                if (showStartupMessages == value) return;
                showStartupMessages = value;
                SaveGlobal();
                RaisePropertyChanged();
            }
        }

        public IRelayCommand DismissStartupMessageCommand =>
            dismissStartupMessage ??= new RelayCommand(() => ShowStartupMessages = false);

        internal void SaveGroupDocks(IReadOnlyDictionary<string, string[]> layout) {
            GroupDocks = layout;
            SaveGlobal();
        }

        public int DeepSkyClearanceArcminutes {
            get => deepSkyClearanceArcminutes;
            set {
                int bounded = Math.Clamp(value, 1, LunarOccultationSearch.MaximumClearanceArcminutes);
                if (deepSkyClearanceArcminutes == bounded) return;
                deepSkyClearanceArcminutes = bounded;
                SaveGlobal();
                RaisePropertyChanged();
            }
        }

        private void OnChartDefaultsChanged(object sender, System.ComponentModel.PropertyChangedEventArgs args) => SaveGlobal();

        [ImportingConstructor]
        public PluginSettings(IProfileService profiles) : this(profiles, null) { }

        internal PluginSettings(IProfileService profiles, string settingsPath) {
            this.profiles = profiles;
            var id = new Plugin().Identifier;
            ResetDisplayCommand = new RelayCommand(() => { DateOrder = ClockStyle = ClockLayout = 0; });
            profileOptions = new PluginOptionsAccessor(profiles, Guid.Parse(id));
            globalPath = settingsPath ?? Path.Combine(CoreUtil.APPLICATIONTEMPPATH, "PluginSettings", id, "settings.json");
            Groups = new GroupExpansionState(SaveGlobal);
        }

        public void Initialize() {
            lock (SharedGate) {
                if (initialized) return;
                bool carriedNightFlag = LoadGlobal();
                try {
                    profiles.ProfileChanged += OnProfileChanged;
                    profiles.HorizonChanged += OnHorizonChanged;
                    ChartDefaults.PropertyChanged += OnChartDefaultsChanged;
                    LunarGpuPhoto.DriverFailed += OnPhotoDriverFailed;
                    LunarGpuRelief.DriverFailed += OnReliefDriverFailed;
                    SeedSiteDrafts();
                    initialized = true;
                    if (carriedNightFlag) SaveGlobal();
                    RaisePropertyChanged(nameof(Scheme));
                    RaisePropertyChanged(nameof(SchemeName));
                    RaiseColours();
                    RaiseSiteState();
                } catch {
                    DetachSettingsHandlers();
                    throw;
                }
            }
        }

        private bool LoadGlobal() {
            try {
                using var doc = JsonDocument.Parse(File.ReadAllText(globalPath));
                var root = doc.RootElement;
                if (root.ValueKind != JsonValueKind.Object)
                    throw new JsonException("Expected a settings object.");

                // Import the old night flag once. The current palette is session-only.
                bool carriedNightFlag = root.TryGetProperty("darkMode", out var dark);
                if (carriedNightFlag && dark.ValueKind == JsonValueKind.True)
                    scheme = ChartScheme.Night;
                sunColor = ReadHex(doc, "sunColor");
                moonColor = ReadHex(doc, "moonColor");
                horizonColor = ReadHex(doc, "horizonColor");
                bool currentAtlas = root.TryGetProperty("atlasSettingsVersion", out var version) &&
                    version.ValueKind == JsonValueKind.Number && version.TryGetInt32(out int schema) && schema == 2;
                if (currentAtlas) {
                    atlasOverlayColor = ReadHex(doc, "atlasOverlayColor");
                    atlasGridColor = ReadHex(doc, "atlasGridColor");
                    atlasSurfaceColor = ReadHex(doc, "atlasSurfaceColor");
                    atlasMareColor = ReadHex(doc, "atlasMareColor");
                    atlasColoursReadout = ReadHex(doc, "atlasColoursReadout");
                    if (root.TryGetProperty("atlasNightInvert", out var nightInvert))
                        atlasNightInvert = nightInvert.ValueKind != JsonValueKind.False;
                    if (root.TryGetProperty("atlasNightLabels", out var nightLabels))
                        atlasNightLabels = nightLabels.ValueKind == JsonValueKind.True;
                    if (root.TryGetProperty("atlasGrid", out var atlasGridToken))
                        atlasGrid = atlasGridToken.ValueKind == JsonValueKind.True;
                    if (root.TryGetProperty("atlasLandings", out var atlasLandingsToken))
                        atlasLandings = atlasLandingsToken.ValueKind == JsonValueKind.True;
                }
                double Number(string key, double fallback, double low, double high) =>
                    root.TryGetProperty(key, out var token) && token.ValueKind == JsonValueKind.Number
                        ? Math.Clamp(token.GetDouble(), low, high) : fallback;
                bool Flag(string key, bool fallback) =>
                    root.TryGetProperty(key, out var token) ? token.ValueKind == JsonValueKind.True : fallback;
                if (root.TryGetProperty("showStartupMessages", out var startupMessages)
                    && startupMessages.ValueKind is JsonValueKind.True or JsonValueKind.False)
                    showStartupMessages = startupMessages.GetBoolean();
                bool labelSizesShifted = false;
                if (currentAtlas) {
                    atlasOverlayDetail = Number("atlasOverlayDetail", atlasOverlayDetail, 0, 1);
                    atlasShadowIntensity = Number("atlasShadowIntensity", atlasShadowIntensity, 0, 1);
                    if (root.TryGetProperty("viewerPreferences", out var viewers) && viewers.ValueKind == JsonValueKind.Object)
                        foreach (var body in viewers.EnumerateObject())
                            if (body.Value.ValueKind == JsonValueKind.Object)
                                viewerPreferences[body.Name] = body.Value.EnumerateObject()
                                    .ToDictionary(item => item.Name, item => item.Value.Clone());
                    atlasPhotoContrast = Number("atlasPhotoContrast", atlasPhotoContrast, MinPhotoContrast, MaxPhotoContrast);
                    atlasColourPassthrough = Number("atlasColourPassthrough", atlasColourPassthrough, 0, 1);
                    atlasLuminosityPassthrough = Number("atlasLuminosityPassthrough", atlasLuminosityPassthrough, 0, 1);
                    atlasDetailPassthrough = Number("atlasDetailPassthrough", atlasDetailPassthrough, 0, 1);
                    // Two smaller label stops were added below the ladder, so the six stops an existing
                    // profile chose move up two and draw the size they drew before. A profile that never
                    // chose a size keeps the new default, which is the smallest. The flag is written back
                    // so this happens once, not every time the app starts.
                    int savedLabelSize = (int)Number("atlasLabelSize", 0, 0, MaxAtlasLabelSize);
                    if (root.TryGetProperty("atlasLabelSize", out var savedLabelToken)
                        && savedLabelToken.ValueKind == JsonValueKind.Number
                        && !Flag("atlasLabelSizesShifted", false)) {
                        savedLabelSize = Math.Clamp(savedLabelSize + 2, 0, MaxAtlasLabelSize);
                        labelSizesShifted = true;
                    }
                    atlasLabelSize = savedLabelSize;
                    atlasHighContrastLabels = root.TryGetProperty("atlasHighContrastLabels", out var highContrast)
                        && highContrast.ValueKind == JsonValueKind.True;
                    atlasFullShadowResolution = Flag("atlasFullShadowResolution", atlasFullShadowResolution);
                    // Earlier versions wrote false even when the user had never touched the options.
                    if (Flag("atlasGpuAutomaticDefaults", false)) {
                        atlasGpuRelief = Flag("atlasGpuRelief", atlasGpuRelief);
                        atlasGpuPhoto = Flag("atlasGpuPhoto", atlasGpuPhoto);
                    }
                    atlasDefaultOverlayDetail = Number("atlasDefaultOverlayDetail", atlasDefaultOverlayDetail, 0, 1);
                    atlasDefaultShadowIntensity = Number("atlasDefaultShadowIntensity", atlasDefaultShadowIntensity, 0, 1);
                    atlasDefaultPhotoContrast = Number("atlasDefaultPhotoContrast", atlasDefaultPhotoContrast,
                        MinPhotoContrast, MaxPhotoContrast);
                    atlasDefaultFullShadowResolution = Flag("atlasDefaultFullShadowResolution",
                        atlasDefaultFullShadowResolution);
                    atlasDefaultNightInvert = Flag("atlasDefaultNightInvert", atlasDefaultNightInvert);
                    atlasDefaultNightLabels = Flag("atlasDefaultNightLabels", atlasDefaultNightLabels);
                    atlasDefaultGrid = Flag("atlasDefaultGrid", atlasDefaultGrid);
                    atlasDefaultLandings = Flag("atlasDefaultLandings", atlasDefaultLandings);
                }
                if (root.TryGetProperty("deepSkyClearanceArcminutes", out var clearance) && clearance.ValueKind == JsonValueKind.Number
                    && clearance.TryGetInt32(out int arcminutes))
                    deepSkyClearanceArcminutes = Math.Clamp(arcminutes, 1, LunarOccultationSearch.MaximumClearanceArcminutes);
                if (root.TryGetProperty("chartDefaults", out var defaults) && defaults.ValueKind == JsonValueKind.Number
                    && defaults.TryGetInt32(out int flags) && flags >= 0)
                    ChartDefaults.Value = (ChartElements)flags & ~ChartElements.LunarOccultations;
                if (root.TryGetProperty("groupsExpanded", out var groupsToken))
                    Groups.LoadFrom(groupsToken);
                if (root.TryGetProperty("groupDocks", out var docksToken) && docksToken.ValueKind == JsonValueKind.Object) {
                    var layout = new Dictionary<string, string[]>(StringComparer.Ordinal);
                    foreach (var dock in docksToken.EnumerateObject()) {
                        if (dock.Value.ValueKind == JsonValueKind.Array)
                            layout[dock.Name] = dock.Value.EnumerateArray().Where(key => key.ValueKind == JsonValueKind.String)
                                .Select(key => key.GetString()).ToArray();
                    }
                    GroupDocks = layout;
                }
                return carriedNightFlag || labelSizesShifted;
            } catch (Exception ex) when (ex is FileNotFoundException or DirectoryNotFoundException) {
                return false;
            } catch (Exception ex) when (ex is JsonException or IOException or UnauthorizedAccessException) {
                Logger.Error($"Unphased could not read settings at {globalPath}", ex);
                return false;
            }
        }

        /// <summary>
        /// Which palette the chart paints with: the N.I.N.A. theme, red night vision, or
        /// the plugin's navy Enhanced chart. Exactly one, which is why the panel offers
        /// three buttons instead of a night switch with a third palette nowhere to go.
        ///
        /// Not saved, unlike the site and the colours. Night mode is what you want at 2am
        /// under a torch and not what you want with the room light on and the chart still
        /// open in the morning, so a saved choice is a trap - a fresh run starts on the
        /// theme palette and the buttons are one click away.
        /// </summary>
        public ChartScheme Scheme {
            get => scheme;
            set {
                if (scheme == value) return;
                scheme = value;
                RaisePropertyChanged();
                RaisePropertyChanged(nameof(SchemeName));
                // The scheme changes what an unpicked colour resolves to, so the
                // options page has to repaint its swatches.
                RaiseColours();
                RaisePropertyChanged(nameof(AtlasSurfaceColorBrush));
                RaisePropertyChanged(nameof(AtlasMareColorBrush));
            }
        }

        /// <summary>
        /// The palette said in words, for the readout on the options page. The enum's own name is
        /// "Default"/"Night"/"Enhanced", which are the panel's compact button labels - right inside
        /// an 86 DIP button, wrong as the name of the thing: the description, the page and the
        /// README all call these N.I.N.A. theme, Night vision and High contrast, and a readout has
        /// the room to say so. The panel keeps the short forms and says the full names in its
        /// tooltips; one palette, one name, and the abbreviations point back at the name.
        /// </summary>
        public string SchemeName => Scheme switch {
            ChartScheme.Night => "Night vision",
            ChartScheme.Enhanced => "High contrast",
            _ => "N.I.N.A. theme",
        };

        private IRelayCommand schemeDefault, schemeNight, schemeEnhanced;

        /// <summary>
        /// The three palette buttons, one per scheme. They are on the settings object
        /// rather than each view model so the panel's buttons and the options page's
        /// buttons are the same action; the panel just hands them out.
        /// </summary>
        public IRelayCommand DefaultSchemeCommand =>
            schemeDefault ??= new RelayCommand(() => Scheme = ChartScheme.Default, () => true);

        public IRelayCommand NightSchemeCommand =>
            schemeNight ??= new RelayCommand(() => Scheme = ChartScheme.Night, () => true);

        public IRelayCommand EnhancedSchemeCommand =>
            schemeEnhanced ??= new RelayCommand(() => Scheme = ChartScheme.Enhanced, () => true);

        // ---- Chart colours ---------------------------------------------------------------
        // Three roles the user can pin a colour to. Empty means "follow the scheme", and
        // the palette resolves that to the live N.I.N.A. theme brush (sun, moon) or the
        // plugin's own green (horizon). A value that cannot be parsed is stored as typed -
        // so it can be corrected - but is ignored when drawing.

        /// <summary>The sun curve colour, as #rrggbb; empty follows the scheme.</summary>
        public string SunColor {
            get => sunColor;
            set {
                var normalized = NormalizeHex(value);
                if (sunColor == normalized) return;
                sunColor = normalized;
                SaveGlobal();
                RaiseColours();
            }
        }

        /// <summary>The moon track colour, as #rrggbb; empty follows the scheme.</summary>
        public string MoonColor {
            get => moonColor;
            set {
                var normalized = NormalizeHex(value);
                if (moonColor == normalized) return;
                moonColor = normalized;
                SaveGlobal();
                RaiseColours();
            }
        }

        /// <summary>The horizon line colour, as #rrggbb; empty follows the scheme.</summary>
        public string HorizonColor {
            get => horizonColor;
            set {
                var normalized = NormalizeHex(value);
                if (horizonColor == normalized) return;
                horizonColor = normalized;
                SaveGlobal();
                RaiseColours();
            }
        }

        // What the swatches on the options page show: the picked colour if there is one,
        // otherwise what the current scheme resolves to - for the sun and the moon that is
        // a live N.I.N.A. theme brush, which is what "take from the N.I.N.A. palette" means.
        public Brush SunColorBrush => PlannerPalette.EffectiveSun(sunColor, scheme);
        public Brush MoonColorBrush => PlannerPalette.EffectiveMoon(moonColor, scheme);
        public Brush HorizonColorBrush => PlannerPalette.EffectiveHorizon(horizonColor, scheme);

        // The swatch buttons replaced the hex boxes, so the exact value the chart paints
        // moves to the tooltip: still discoverable, no longer a wide text field per role.
        public string SunColorNote => ColourNote("Sun path", sunColor, SunColorBrush);
        public string MoonColorNote => ColourNote("Moon track", moonColor, MoonColorBrush);
        public string HorizonColorNote => ColourNote("Horizon", horizonColor, HorizonColorBrush);

        private static string ColourNote(string role, string pinned, Brush effective) {
            var painted = effective is SolidColorBrush brush
                ? $"#{brush.Color.R:X2}{brush.Color.G:X2}{brush.Color.B:X2}"
                : "nothing yet";
            return pinned.Length == 0
                ? $"{role}: follows the palette, currently {painted}"
                : $"{role}: pinned to {pinned}, currently {painted}";
        }

        private IRelayCommand pickSun, pickMoon, pickHorizon, pickAtlasOverlay, pickAtlasGrid, resetColours;

        /// <summary>Pick the sun curve colour.</summary>
        public IRelayCommand PickSunColorCommand =>
            pickSun ??= new RelayCommand(() => PickColour(sunColor, PlannerPalette.EffectiveSun(sunColor, scheme), c => SunColor = c));

        /// <summary>Pick the moon track colour.</summary>
        public IRelayCommand PickMoonColorCommand =>
            pickMoon ??= new RelayCommand(() => PickColour(moonColor, PlannerPalette.EffectiveMoon(moonColor, scheme), c => MoonColor = c));

        /// <summary>Pick the horizon line colour.</summary>
        public IRelayCommand PickHorizonColorCommand =>
            pickHorizon ??= new RelayCommand(() => PickColour(horizonColor, PlannerPalette.EffectiveHorizon(horizonColor, scheme), c => HorizonColor = c));

        /// <summary>
        /// Atlas feature name, outline and marker colour. Empty follows the default
        /// warm off-white; the lunar night side draws the complement while <see cref="AtlasNightInvert"/> is on.
        /// </summary>
        public string AtlasOverlayColor {
            get => atlasOverlayColor;
            set => SetAtlasColour(ref atlasOverlayColor, value);
        }

        /// <summary>Atlas latitude and longitude grid colour.</summary>
        public string AtlasGridColor {
            get => atlasGridColor;
            set => SetAtlasColour(ref atlasGridColor, value);
        }

        public string AtlasSurfaceColor {
            get => atlasSurfaceColor;
            set => SetAtlasColour(ref atlasSurfaceColor, value);
        }

        public string AtlasMareColor {
            get => atlasMareColor;
            set => SetAtlasColour(ref atlasMareColor, value);
        }

        private void SetAtlasColour(ref string stored, string value, [CallerMemberName] string property = "") {
            string normalized = NormalizeHex(value);
            var colour = PlannerPalette.ParseHex(normalized)?.Color;
            string readout = colour is { } picked
                ? (picked.A == 255 ? $"#{picked.R:X2}{picked.G:X2}{picked.B:X2}" : picked.ToString())
                : atlasColoursReadout;
            bool changed = stored != normalized;
            bool readoutChanged = atlasColoursReadout != readout;
            if (!changed && !readoutChanged) return;
            stored = normalized;
            atlasColoursReadout = readout;
            SaveGlobal();
            if (changed) {
                RaisePropertyChanged(property);
                RaisePropertyChanged(property + "Brush");
            }
            if (readoutChanged) RaisePropertyChanged(nameof(AtlasColoursReadout));
        }

        /// <summary>Draw atlas overlays and grid in the complement colour on the lunar night side.</summary>
        public bool AtlasNightInvert {
            get => atlasNightInvert;
            set {
                if (atlasNightInvert == value) return;
                atlasNightInvert = value;
                SaveGlobal();
                RaisePropertyChanged(nameof(AtlasNightInvert));
            }
        }

        /// <summary>Keep showing atlas names and outlines past the terminator, on the shaded side.</summary>
        public bool AtlasNightLabels {
            get => atlasNightLabels;
            set {
                if (atlasNightLabels == value) return;
                atlasNightLabels = value;
                SaveGlobal();
                RaisePropertyChanged(nameof(AtlasNightLabels));
            }
        }

        /// <summary>Draw the lunar latitude and longitude grid over the disc.</summary>
        public bool AtlasGrid {
            get => atlasGrid;
            set {
                if (atlasGrid == value) return;
                atlasGrid = value;
                SaveGlobal();
                RaisePropertyChanged(nameof(AtlasGrid));
            }
        }

        /// <summary>
        /// Draw the human footprint: every crewed and robotic landing site plus the recorded
        /// crash and deliberate-impact points, as named dots in the overlay colour.
        /// </summary>
        public bool AtlasLandings {
            get => atlasLandings;
            set {
                if (atlasLandings == value) return;
                atlasLandings = value;
                SaveGlobal();
                RaisePropertyChanged(nameof(AtlasLandings));
            }
        }

        /// <summary>
        /// The Atlas controls as the panel left them. Saved as they change, so a panel reopened
        /// tomorrow is the way it was shut, and nothing else moves them.
        /// </summary>
        // Eight label sizes, 0 to 7. The two smallest were added under the ladder the map has
        // always used, so the old stop 0 is now stop 2 and old 5 is 7: 11 unit names crowded a
        // deep-zoom view, and there was nothing smaller to ask for.
        public const int MaxAtlasLabelSize = 7;

        public int AtlasLabelSize {
            get => atlasLabelSize;
            set {
                int size = Math.Clamp(value, 0, MaxAtlasLabelSize);
                if (atlasLabelSize == size) return;
                atlasLabelSize = size;
                SaveGlobal();
                RaisePropertyChanged(nameof(AtlasLabelSize));
            }
        }

        public bool AtlasHighContrastLabels {
            get => atlasHighContrastLabels;
            set {
                if (atlasHighContrastLabels == value) return;
                atlasHighContrastLabels = value;
                SaveGlobal();
                RaisePropertyChanged(nameof(AtlasHighContrastLabels));
            }
        }

        public double AtlasOverlayDetail {
            get => atlasOverlayDetail;
            set {
                double clamped = Math.Clamp(value, 0, 1);
                if (Math.Abs(atlasOverlayDetail - clamped) < 1e-4) return;
                atlasOverlayDetail = clamped;
                SaveGlobal();
                RaisePropertyChanged(nameof(AtlasOverlayDetail));
            }
        }

        public double AtlasShadowIntensity {
            get => atlasShadowIntensity;
            set {
                double clamped = Math.Clamp(value, 0, 1);
                if (Math.Abs(atlasShadowIntensity - clamped) < 1e-4) return;
                atlasShadowIntensity = clamped;
                SaveGlobal();
                RaisePropertyChanged(nameof(AtlasShadowIntensity));
            }
        }

        // The resolver validates each value against the display profile on restore.
        private readonly Dictionary<string, Dictionary<string, JsonElement>> viewerPreferences = new();
        internal IReadOnlyDictionary<string, JsonElement> ViewerPreferences(string body) =>
            viewerPreferences.TryGetValue(body, out var saved) ? saved : new Dictionary<string, JsonElement>();

        internal void SaveViewerPreferences(string body, Dictionary<string, object> values) {
            viewerPreferences[body] = values.ToDictionary(pair => pair.Key, pair => JsonSerializer.SerializeToElement(pair.Value));
            SaveGlobal();
        }

        public double AtlasPhotoContrast {
            get => atlasPhotoContrast;
            set {
                double clamped = Math.Clamp(value, MinPhotoContrast, MaxPhotoContrast);
                if (Math.Abs(atlasPhotoContrast - clamped) < 1e-4) return;
                atlasPhotoContrast = clamped;
                SaveGlobal();
                RaisePropertyChanged(nameof(AtlasPhotoContrast));
            }
        }

        public double AtlasColourPassthrough {
            get => atlasColourPassthrough;
            set => SetAtlasPassthrough(ref atlasColourPassthrough, value);
        }

        public double AtlasLuminosityPassthrough {
            get => atlasLuminosityPassthrough;
            set => SetAtlasPassthrough(ref atlasLuminosityPassthrough, value);
        }

        public double AtlasDetailPassthrough {
            get => atlasDetailPassthrough;
            set => SetAtlasPassthrough(ref atlasDetailPassthrough, value);
        }

        private void SetAtlasPassthrough(ref double current, double value, [CallerMemberName] string property = null) {
            if (!double.IsFinite(value)) return;
            double clamped = Math.Clamp(value, 0, 1);
            if (Math.Abs(current - clamped) < 1e-4) return;
            current = clamped;
            SaveGlobal();
            RaisePropertyChanged(property);
        }

        public bool AtlasFullShadowResolution {
            get => atlasFullShadowResolution;
            set {
                if (atlasFullShadowResolution == value) return;
                atlasFullShadowResolution = value;
                SaveGlobal();
                RaisePropertyChanged(nameof(AtlasFullShadowResolution));
            }
        }

        public bool AtlasGpuRelief {
            get => atlasGpuRelief;
            set {
                if (atlasGpuRelief == value) return;
                atlasGpuRelief = value;
                if (!value) _ = Task.Run(() => {
                    if (!AtlasGpuRelief) LunarGpuRelief.Clear();
                });
                SaveGlobal();
                RaisePropertyChanged(nameof(AtlasGpuRelief));
            }
        }

        public bool AtlasGpuPhoto {
            get => atlasGpuPhoto;
            set {
                if (atlasGpuPhoto == value) return;
                atlasGpuPhoto = value;
                if (!value) _ = Task.Run(() => {
                    if (!AtlasGpuPhoto) LunarGpuPhoto.Clear();
                });
                SaveGlobal();
                RaisePropertyChanged(nameof(AtlasGpuPhoto));
            }
        }

        private void OnPhotoDriverFailed() => DisableGpuAfterDriverFailure(photo: true);

        private void OnReliefDriverFailed() => DisableGpuAfterDriverFailure(photo: false);

        private void DisableGpuAfterDriverFailure(bool photo) {
            var dispatcher = Application.Current?.Dispatcher;
            if (dispatcher != null && !dispatcher.CheckAccess()) {
                dispatcher.InvokeAsync(() => DisableGpuAfterDriverFailure(photo));
                return;
            }
            if (!initialized) return;
            if (photo) AtlasGpuPhoto = false;
            else AtlasGpuRelief = false;
        }

        /// <summary>
        /// What the Atlas Options button "Reset All" restores, set on the Options page. Kept apart
        /// from the working values above on purpose: those are what you left the panel in and are
        /// only moved by the button, so a default is a place to come back to and not a value that
        /// quietly reappears under you. The colours reset separately, from their own button.
        /// </summary>
        public bool AtlasDefaultNightInvert {
            get => atlasDefaultNightInvert;
            set {
                if (atlasDefaultNightInvert == value) return;
                atlasDefaultNightInvert = value;
                SaveGlobal();
                RaisePropertyChanged(nameof(AtlasDefaultNightInvert));
            }
        }

        public bool AtlasDefaultNightLabels {
            get => atlasDefaultNightLabels;
            set {
                if (atlasDefaultNightLabels == value) return;
                atlasDefaultNightLabels = value;
                SaveGlobal();
                RaisePropertyChanged(nameof(AtlasDefaultNightLabels));
            }
        }

        public bool AtlasDefaultGrid {
            get => atlasDefaultGrid;
            set {
                if (atlasDefaultGrid == value) return;
                atlasDefaultGrid = value;
                SaveGlobal();
                RaisePropertyChanged(nameof(AtlasDefaultGrid));
            }
        }

        public bool AtlasDefaultLandings {
            get => atlasDefaultLandings;
            set {
                if (atlasDefaultLandings == value) return;
                atlasDefaultLandings = value;
                SaveGlobal();
                RaisePropertyChanged(nameof(AtlasDefaultLandings));
            }
        }

        public double AtlasDefaultOverlayDetail {
            get => atlasDefaultOverlayDetail;
            set {
                double clamped = Math.Clamp(value, 0, 1);
                if (Math.Abs(atlasDefaultOverlayDetail - clamped) < 1e-4) return;
                atlasDefaultOverlayDetail = clamped;
                SaveGlobal();
                RaisePropertyChanged(nameof(AtlasDefaultOverlayDetail));
            }
        }

        public double AtlasDefaultShadowIntensity {
            get => atlasDefaultShadowIntensity;
            set {
                double clamped = Math.Clamp(value, 0, 1);
                if (Math.Abs(atlasDefaultShadowIntensity - clamped) < 1e-4) return;
                atlasDefaultShadowIntensity = clamped;
                SaveGlobal();
                RaisePropertyChanged(nameof(AtlasDefaultShadowIntensity));
            }
        }

        public double AtlasDefaultPhotoContrast {
            get => atlasDefaultPhotoContrast;
            set {
                double clamped = Math.Clamp(value, MinPhotoContrast, MaxPhotoContrast);
                if (Math.Abs(atlasDefaultPhotoContrast - clamped) < 1e-4) return;
                atlasDefaultPhotoContrast = clamped;
                SaveGlobal();
                RaisePropertyChanged(nameof(AtlasDefaultPhotoContrast));
            }
        }

        public bool AtlasDefaultFullShadowResolution {
            get => atlasDefaultFullShadowResolution;
            set {
                if (atlasDefaultFullShadowResolution == value) return;
                atlasDefaultFullShadowResolution = value;
                SaveGlobal();
                RaisePropertyChanged(nameof(AtlasDefaultFullShadowResolution));
            }
        }

        /// <summary>
        /// Put the recorded defaults onto the working values. This is what Reset All asks for;
        /// the Atlas colours keep their own button and their own shipped defaults.
        /// </summary>
        internal void ApplyAtlasDefaults() {
            atlasNightInvert = atlasDefaultNightInvert;
            atlasNightLabels = atlasDefaultNightLabels;
            atlasGrid = atlasDefaultGrid;
            atlasLandings = atlasDefaultLandings;
            atlasOverlayDetail = atlasDefaultOverlayDetail;
            atlasShadowIntensity = atlasDefaultShadowIntensity;
            atlasPhotoContrast = atlasDefaultPhotoContrast;
            atlasColourPassthrough = LunarPhotoBlend.DefaultColour;
            atlasLuminosityPassthrough = LunarPhotoBlend.DefaultLuminosity;
            atlasDetailPassthrough = LunarPhotoBlend.DefaultDetail;
            atlasLabelSize = 0;
            atlasHighContrastLabels = false;
            atlasFullShadowResolution = atlasDefaultFullShadowResolution;
            SaveGlobal();
            foreach (string name in new[] {
                nameof(AtlasNightInvert), nameof(AtlasNightLabels), nameof(AtlasGrid), nameof(AtlasLandings),
                nameof(AtlasOverlayDetail), nameof(AtlasShadowIntensity), nameof(AtlasPhotoContrast),
                nameof(AtlasColourPassthrough), nameof(AtlasLuminosityPassthrough), nameof(AtlasDetailPassthrough),
                nameof(AtlasLabelSize), nameof(AtlasHighContrastLabels),
                nameof(AtlasFullShadowResolution),
            }) RaisePropertyChanged(name);
        }

        public SolidColorBrush AtlasOverlayColorBrush => PlannerPalette.ParseHex(atlasOverlayColor) ?? PlannerPalette.AtlasOverlayDefault;
        public SolidColorBrush AtlasGridColorBrush => PlannerPalette.ParseHex(atlasGridColor) ?? PlannerPalette.AtlasGridDefault;

        public Brush AtlasSurfaceColorBrush =>
            PlannerPalette.ParseHex(atlasSurfaceColor) ?? PlannerPalette.AtlasSurfaceDefault(scheme == ChartScheme.Night);

        public Brush AtlasMareColorBrush =>
            PlannerPalette.ParseHex(atlasMareColor) ?? PlannerPalette.AtlasMareDefault(scheme == ChartScheme.Night);

        /// <summary>The last colour confirmed in one of the atlas pickers.</summary>
        public string AtlasColoursReadout => atlasColoursReadout;

        /// <summary>Pick the atlas overlay colour.</summary>
        public IRelayCommand PickAtlasOverlayColorCommand =>
            pickAtlasOverlay ??= new RelayCommand(() => PickColour(atlasOverlayColor, AtlasOverlayColorBrush, c => AtlasOverlayColor = c));

        /// <summary>Pick the atlas grid colour.</summary>
        public IRelayCommand PickAtlasGridColorCommand =>
            pickAtlasGrid ??= new RelayCommand(() => PickColour(atlasGridColor, AtlasGridColorBrush, c => AtlasGridColor = c));

        private IRelayCommand pickAtlasSurface, pickAtlasMare;

        public IRelayCommand PickAtlasSurfaceColorCommand =>
            pickAtlasSurface ??= new RelayCommand(() => PickColour(atlasSurfaceColor, AtlasSurfaceColorBrush, c => AtlasSurfaceColor = c));

        public IRelayCommand PickAtlasMareColorCommand =>
            pickAtlasMare ??= new RelayCommand(() => PickColour(atlasMareColor, AtlasMareColorBrush, c => AtlasMareColor = c));

        private IRelayCommand resetAtlasColours;

        public IRelayCommand ResetAtlasColoursCommand =>
            resetAtlasColours ??= new RelayCommand(() => ResetAtlasDefaults(resetBehaviour: false));

        internal void ResetAtlasDefaults(bool resetBehaviour) {
            atlasOverlayColor = atlasGridColor = atlasSurfaceColor = atlasMareColor = atlasColoursReadout = string.Empty;
            if (resetBehaviour) ApplyAtlasDefaults();
            SaveGlobal();
            RaisePropertyChanged(nameof(AtlasOverlayColor));
            RaisePropertyChanged(nameof(AtlasGridColor));
            RaisePropertyChanged(nameof(AtlasSurfaceColor));
            RaisePropertyChanged(nameof(AtlasMareColor));
            RaisePropertyChanged(nameof(AtlasOverlayColorBrush));
            RaisePropertyChanged(nameof(AtlasGridColorBrush));
            RaisePropertyChanged(nameof(AtlasSurfaceColorBrush));
            RaisePropertyChanged(nameof(AtlasMareColorBrush));
            RaisePropertyChanged(nameof(AtlasColoursReadout));
        }

        /// <summary>
        /// Drop every picked colour. The sun and the moon go back to the live N.I.N.A.
        /// theme palette; the horizon goes back to the plugin's green, because red was
        /// the thing that made it read as one of the tracks.
        /// </summary>
        public void ResetColors() {
            sunColor = moonColor = horizonColor = string.Empty;
            SaveGlobal();
            RaiseColours();
        }

        /// <summary>Reset the three chart colours to their scheme defaults.</summary>
        public IRelayCommand ResetColorsCommand => resetColours ??= new RelayCommand(ResetColors, () => true);

        /// <summary>
        /// Open the colour dialog seeded with what the chart currently shows for that
        /// role, and store the choice as hex. The dialog comes from WinForms because WPF
        /// ships no colour picker; that is the only place in the plugin that uses it.
        /// </summary>
        private void PickColour(string hex, Brush fallback, Action<string> apply) {
            var seed = PlannerPalette.ParseHex(hex)?.Color
                ?? (fallback as SolidColorBrush)?.Color
                ?? Color.FromRgb(0xC0, 0xC0, 0xC0);
            using var dialog = new System.Windows.Forms.ColorDialog {
                FullOpen = true,
                Color = System.Drawing.Color.FromArgb(seed.R, seed.G, seed.B),
            };
            if (dialog.ShowDialog() != System.Windows.Forms.DialogResult.OK) return;
            apply($"#{dialog.Color.R:X2}{dialog.Color.G:X2}{dialog.Color.B:X2}");
        }

        private void RaiseColours() {
            RaisePropertyChanged(nameof(SunColor));
            RaisePropertyChanged(nameof(MoonColor));
            RaisePropertyChanged(nameof(HorizonColor));
            RaisePropertyChanged(nameof(SunColorBrush));
            RaisePropertyChanged(nameof(MoonColorBrush));
            RaisePropertyChanged(nameof(HorizonColorBrush));
            RaisePropertyChanged(nameof(SunColorNote));
            RaisePropertyChanged(nameof(MoonColorNote));
            RaisePropertyChanged(nameof(HorizonColorNote));
        }

        private static string ReadHex(JsonDocument doc, string name) =>
            doc.RootElement.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.String
                ? NormalizeHex(value.GetString())
                : string.Empty;

        /// <summary>
        /// Trim and add the missing # so a typed value, a picked value and the file all
        /// look the same. Deliberately does not reject nonsense: it gets ignored when
        /// drawn and stays editable.
        /// </summary>
        private static string NormalizeHex(string text) {
            var trimmed = (text ?? string.Empty).Trim();
            if (trimmed.Length == 0) return string.Empty;
            return trimmed.StartsWith("#", StringComparison.Ordinal) ? trimmed : "#" + trimmed;
        }

        /// <summary>
        /// Latitude override. Empty means "take it from the profile's
        /// astrometry settings". Stored as an invariant-culture decimal string.
        /// </summary>
        public string SiteLatOverride {
            get => ReadSiteOverride(nameof(SiteLatOverride));
            set => WriteSiteOverride(nameof(SiteLatOverride), value);
        }

        /// <summary>Longitude override; empty means "from the profile".</summary>
        public string SiteLonOverride {
            get => ReadSiteOverride(nameof(SiteLonOverride));
            set => WriteSiteOverride(nameof(SiteLonOverride), value);
        }

        public IReadOnlyList<string> DateOrders { get; } = new[] { "YYYY-MM-DD", "DD/MM/YYYY", "MM/DD/YYYY" };
        public IReadOnlyList<string> ClockStyles { get; } = new[] { "24-hour", "12-hour AM/PM" };
        public IReadOnlyList<string> ClockLayouts { get; } = new[] { "Label first", "Time first" };

        private int Choice(string name, int count) =>
            int.TryParse(ReadSiteOverride(name), out var value) && value >= 0 && value < count ? value : 0;

        private void SetChoice(string name, int value, int count) {
            if (value < 0 || value >= count || Choice(name, count) == value) return;
            WriteSiteOverride(name, value.ToString(CultureInfo.InvariantCulture));
            UpdateDisplay();
        }

        public int DateOrder {
            get => Choice(nameof(DateOrder), DateOrders.Count);
            set => SetChoice(nameof(DateOrder), value, DateOrders.Count);
        }
        public int ClockStyle {
            get => Choice(nameof(ClockStyle), ClockStyles.Count);
            set => SetChoice(nameof(ClockStyle), value, ClockStyles.Count);
        }
        public int ClockLayout {
            get => Choice(nameof(ClockLayout), ClockLayouts.Count);
            set => SetChoice(nameof(ClockLayout), value, ClockLayouts.Count);
        }

        private Core.DisplayFormat display;
        public Core.DisplayFormat Display => display ??= new(
            DateOrder switch { 1 => "dmy", 2 => "mdy", _ => "ymd" }, ClockStyle == 1, ClockLayout == 1);
        public string DisplayPreview {
            get {
                var value = new DateTimeOffset(2026, 12, 31, 22, 53, 0, TimeSpan.FromHours(1));
                return $"{Display.Date(value.DateTime)}   ·   {Display.Clock(value, false)}   ·   {Display.Clock(value, true)}";
            }
        }
        public IRelayCommand ResetDisplayCommand { get; private set; }
        private void UpdateDisplay() {
            display = null;
            RaisePropertyChanged(nameof(Display));
            RaisePropertyChanged(nameof(DisplayPreview));
        }

        public IReadOnlyList<KeyValuePair<string, string>> ObservatoryTimeZones => TimeZoneChoices;
        private static readonly IReadOnlyList<KeyValuePair<string, string>> TimeZoneChoices =
            new[] { new KeyValuePair<string, string>(string.Empty, "Windows local time") }
                .Concat(TimeZoneInfo.GetSystemTimeZones().Select(zone => new KeyValuePair<string, string>(zone.Id, zone.DisplayName)))
                .ToArray();

        public string ObservatoryTimeZoneId {
            get => ReadSiteOverride(nameof(ObservatoryTimeZoneId));
            set {
                if (ObservatoryTimeZoneId != value && ObservatoryTimeZones.Any(option => option.Key == value))
                    WriteSiteOverride(nameof(ObservatoryTimeZoneId), value);
            }
        }

        internal TimeZoneInfo ObservatoryTimeZone =>
            TimeZoneInfo.TryFindSystemTimeZoneById(ObservatoryTimeZoneId, out var zone) ? zone : TimeZoneInfo.Local;

        private string ReadSiteOverride(string key) => profiles.ActiveProfile == null ? string.Empty
            : profileOptions.GetValueString(key, string.Empty);

        private void WriteSiteOverride(string key, string value) {
            if (profiles.ActiveProfile == null) return;
            profileOptions.SetValueString(key, value ?? string.Empty);
            RaisePropertyChanged(key);
        }

        internal string OverlayTargetsJson {
            get => profiles.ActiveProfile == null ? string.Empty
                : profileOptions.GetValueString(nameof(OverlayTargetsJson), string.Empty);
            set {
                if (profiles.ActiveProfile != null) profileOptions.SetValueString(nameof(OverlayTargetsJson), value);
            }
        }

        internal CustomHorizon ActiveHorizon => profiles.ActiveProfile?.AstrometrySettings?.Horizon;
        internal IAstrometrySettings ActiveAstrometry => profiles.ActiveProfile?.AstrometrySettings;

        private void OnHorizonChanged(object sender, EventArgs args) => RaisePropertyChanged(nameof(ActiveHorizon));

        // ---- The two boxes on the options page --------------------------------------------
        // They edit drafts, never the stored pair. Until now the boxes wrote straight into
        // SiteLatOverride/SiteLonOverride, so a half-typed or mistyped pair sat in the
        // persisted settings while EffectiveSite() quietly fell back to the profile: the
        // chart moved or did not move with no explanation, and the only way out was to
        // notice which box was wrong. Apply writes a validated pair; Reset puts the profile
        // site in the boxes and clears the override, which is what "follow N.I.N.A." means.

        private string siteLatDraft = string.Empty, siteLonDraft = string.Empty, siteNotice = string.Empty;

        /// <summary>The latitude the box is showing. Nothing is stored until <see cref="ApplySite"/>.</summary>
        public string SiteLatDraft {
            get => siteLatDraft;
            set {
                var normalized = (value ?? string.Empty).Trim();
                if (siteLatDraft == normalized) return;
                siteLatDraft = normalized;
                RaiseSite();
            }
        }

        /// <summary>The longitude the box is showing. Nothing is stored until <see cref="ApplySite"/>.</summary>
        public string SiteLonDraft {
            get => siteLonDraft;
            set {
                var normalized = (value ?? string.Empty).Trim();
                if (siteLonDraft == normalized) return;
                siteLonDraft = normalized;
                RaiseSite();
            }
        }

        /// <summary>
        /// The line under the buttons: why the pair is not usable yet, or what Apply or
        /// Reset just did. There was no feedback at all before, which is why a rejected
        /// pair read as the plugin ignoring the user.
        /// </summary>
        public string SiteNotice {
            get => siteNotice;
            private set {
                if (siteNotice == value) return;
                siteNotice = value ?? string.Empty;
                RaisePropertyChanged();
            }
        }

        /// <summary>True while the planner is drawing with a pinned site rather than the profile's.</summary>
        public bool SiteOverrideActive => TryCoord(SiteLatOverride, out _) && TryCoord(SiteLonOverride, out _);

        /// <summary>
        /// What the planner is actually using, spelled out, because two text boxes that
        /// happen to be empty looked like "no site" even when the profile had one.
        /// </summary>
        public string SiteReadout {
            get {
                var site = EffectiveSite();
                if (site == null) {
                    return "No site in effect: this profile has no astrometry coordinates and nothing is pinned.";
                }

                var where = SiteOverrideActive ? "pinned here" : "this profile's astrometry settings";
                return $"Planner uses {FormatCoord(site.Value.Lat)}, {FormatCoord(site.Value.Lon)} - {where}";
            }
        }

        /// <summary>Both boxes hold a usable number, so Apply has something honest to store.</summary>
        public bool CanApplySite() => CanResetSite() && TryCoord(siteLatDraft, out _) && TryCoord(siteLonDraft, out _);

        private bool CanResetSite() => profiles.ActiveProfile != null;

        private IRelayCommand applySite, resetSite;

        /// <summary>Store the pair in the boxes as this profile's pinned site.</summary>
        public IRelayCommand ApplySiteCommand => applySite ??= new RelayCommand(ApplySite, CanApplySite);

        /// <summary>Put this profile's site in the boxes and stop pinning one.</summary>
        public IRelayCommand ResetSiteCommand => resetSite ??= new RelayCommand(ResetSite, CanResetSite);

        /// <summary>
        /// Write the drafted pair to the per-profile override. Out-of-range values are
        /// clamped to what a sphere can hold, and the notice says so rather than
        /// pretending the number typed is the number stored.
        /// </summary>
        public void ApplySite() {
            if (!CanResetSite()) return;
            if (!TryCoord(siteLatDraft, out var lat) || !TryCoord(siteLonDraft, out var lon)) {
                SiteNotice = IncompleteSite;
                return;
            }

            var clamped = false;
            if (lat is < -90 or > 90) {
                lat = Math.Clamp(lat, -90, 90);
                clamped = true;
            }

            if (lon is < -180 or > 180) {
                lon = Math.Clamp(lon, -180, 180);
                clamped = true;
            }

            SiteLatDraft = FormatCoord(lat);
            SiteLonDraft = FormatCoord(lon);
            SiteLatOverride = SiteLatDraft;
            SiteLonOverride = SiteLonDraft;
            RaiseSiteState();
            SiteNotice = clamped
                ? $"Latitude and longitude are limited to +/-90 and +/-180: pinned at {FormatCoord(lat)}, {FormatCoord(lon)} instead."
                : $"Site pinned to {FormatCoord(lat)}, {FormatCoord(lon)}.";
        }

        /// <summary>
        /// Follow the profile again: the override is cleared and the profile's own
        /// coordinates are shown in the boxes, so the page says what is in effect instead
        /// of presenting two empty fields.
        /// </summary>
        public void ResetSite() {
            if (!CanResetSite()) return;
            SiteLatOverride = string.Empty;
            SiteLonOverride = string.Empty;
            siteLatDraft = siteLonDraft = string.Empty;
            SeedSiteDrafts();
            RaiseSiteState();
            SiteNotice = string.IsNullOrEmpty(siteLatDraft)
                ? "Nothing to follow: this profile has no astrometry coordinates."
                : $"Following this profile's site {siteLatDraft}, {siteLonDraft}.";
        }

        private const string IncompleteSite =
            "Needs both a latitude and a longitude as decimal degrees, or Reset to follow this profile.";

        /// <summary>
        /// Start the boxes off showing whatever is in effect - a pinned pair, otherwise the
        /// profile's coordinates - so they are never blank while a site is being used.
        /// </summary>
        private void SeedSiteDrafts() {
            if (SiteOverrideActive) {
                siteLatDraft = SiteLatOverride;
                siteLonDraft = SiteLonOverride;
                return;
            }

            var site = EffectiveSite();
            if (site != null) {
                siteLatDraft = FormatCoord(site.Value.Lat);
                siteLonDraft = FormatCoord(site.Value.Lon);
            }
        }

        private static string FormatCoord(double value) => value.ToString("0.####", CultureInfo.InvariantCulture);

        private void RaiseSite() {
            RaiseSiteState();
            if (CanResetSite() && !CanApplySite() && (siteLatDraft.Length != 0 || siteLonDraft.Length != 0)) {
                SiteNotice = IncompleteSite;
            } else if (!string.IsNullOrEmpty(siteNotice) && siteNotice != IncompleteSite) {
                SiteNotice = string.Empty;
            }
        }

        /// <summary>Everything the page shows that depends on which site is in effect.</summary>
        private void RaiseSiteState() {
            RaisePropertyChanged(nameof(SiteLatDraft));
            RaisePropertyChanged(nameof(SiteLonDraft));
            RaisePropertyChanged(nameof(SiteReadout));
            RaisePropertyChanged(nameof(SiteOverrideActive));
            applySite?.NotifyCanExecuteChanged();
            resetSite?.NotifyCanExecuteChanged();
        }

        /// <summary>
        /// Effective site: override if both fields parse, otherwise the
        /// profile's astrometry lat/lon. Null when neither is available.
        /// </summary>
        public (double Lat, double Lon)? EffectiveSite() {
            var latText = SiteLatOverride;
            var lonText = SiteLonOverride;
            if (TryCoord(latText, out var lat) && TryCoord(lonText, out var lon))
                return (lat, lon);
            var astro = profiles.ActiveProfile?.AstrometrySettings;
            if (astro != null && double.IsFinite(astro.Latitude) && double.IsFinite(astro.Longitude))
                return (astro.Latitude, astro.Longitude);
            return null;
        }

        internal Core.Site? EffectiveAtlasSite() {
            var site = EffectiveSite();
            if (site is not { } coordinates || Math.Abs(coordinates.Lat) > 90 || Math.Abs(coordinates.Lon) > 180)
                return null;
            // A coordinate override describes a different site. The settings have no
            // corresponding elevation override, so use sea level in that case.
            double elevation = SiteOverrideActive ? 0 : ActiveAstrometry?.Elevation ?? 0;
            return new Core.Site(coordinates.Lat, coordinates.Lon, double.IsFinite(elevation) ? elevation : 0);
        }

        private static bool TryCoord(string text, out double value) {
            value = 0;
            return !string.IsNullOrWhiteSpace(text) &&
                double.TryParse(text.Trim(), NumberStyles.Float, CultureInfo.InvariantCulture, out value) &&
                double.IsFinite(value);
        }

        private void SaveGlobal() {
            var temporaryPath = $"{globalPath}.{Guid.NewGuid():N}.tmp";
            try {
                Directory.CreateDirectory(Path.GetDirectoryName(globalPath));
                var payload = JsonSerializer.Serialize(new {
                    sunColor, moonColor, horizonColor, deepSkyClearanceArcminutes, showStartupMessages,
                    atlasSettingsVersion = 2,
                    atlasOverlayColor, atlasGridColor, atlasSurfaceColor, atlasMareColor, atlasColoursReadout,
                    atlasNightInvert, atlasNightLabels, atlasGrid, atlasLandings,
                    atlasOverlayDetail, atlasShadowIntensity, atlasPhotoContrast, viewerPreferences,
                    atlasColourPassthrough, atlasLuminosityPassthrough, atlasDetailPassthrough,
                    atlasLabelSize, atlasHighContrastLabels,
                    // Tells the next load that the saved stop is already counted across eight stops
                    // rather than the old six, so the shift is not applied twice.
                    atlasLabelSizesShifted = true,
                    atlasFullShadowResolution,
                    atlasGpuAutomaticDefaults = true,
                    atlasGpuRelief,
                    atlasGpuPhoto,
                    atlasDefaultOverlayDetail, atlasDefaultShadowIntensity, atlasDefaultPhotoContrast,
                    atlasDefaultFullShadowResolution,
                    atlasDefaultNightInvert, atlasDefaultNightLabels, atlasDefaultGrid, atlasDefaultLandings,
                    chartDefaults = (int)(ChartDefaults.Value & ~ChartElements.LunarOccultations),
                    groupsExpanded = Groups.Snapshot(),
                    groupDocks = GroupDocks
                });
                File.WriteAllText(temporaryPath, payload);
                // Windows file watchers can briefly open the old file without delete
                // sharing. Keep the replacement atomic and retry that short window.
                for (int attempt = 0; ; attempt++) {
                    try {
                        File.Move(temporaryPath, globalPath, true);
                        break;
                    } catch (Exception ex) when (attempt < 3 && ex is IOException or UnauthorizedAccessException) {
                        Thread.Sleep(15 << attempt);
                    }
                }
            } catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) {
                Logger.Error($"Unphased could not save settings at {globalPath}", ex);
                try {
                    File.Delete(temporaryPath);
                } catch (Exception cleanupError) when (cleanupError is IOException or UnauthorizedAccessException) {
                    Logger.Error($"Unphased could not remove temporary settings at {temporaryPath}", cleanupError);
                }
            }
        }

        private void OnProfileChanged(object sender, EventArgs args) {
            RaisePropertyChanged(nameof(ActiveAstrometry));
            RaisePropertyChanged(nameof(OverlayTargetsJson));
            RaisePropertyChanged(nameof(ActiveHorizon));
            RaisePropertyChanged(nameof(DateOrder));
            RaisePropertyChanged(nameof(ClockStyle));
            RaisePropertyChanged(nameof(ClockLayout));
            UpdateDisplay();
            RaisePropertyChanged(nameof(ObservatoryTimeZoneId));
            RaisePropertyChanged(nameof(SiteLatOverride));
            RaisePropertyChanged(nameof(SiteLonOverride));
            siteLatDraft = siteLonDraft = string.Empty;
            SeedSiteDrafts();

            siteNotice = string.Empty;
            RaiseSiteState();
            RaisePropertyChanged(nameof(SiteNotice));
        }

        private void DetachSettingsHandlers() {
            profiles.ProfileChanged -= OnProfileChanged;
            profiles.HorizonChanged -= OnHorizonChanged;
            ChartDefaults.PropertyChanged -= OnChartDefaultsChanged;
            LunarGpuPhoto.DriverFailed -= OnPhotoDriverFailed;
            LunarGpuRelief.DriverFailed -= OnReliefDriverFailed;
            initialized = false;
        }

        public void Dispose() {
            lock (SharedGate) {
                if (initialized) DetachSettingsHandlers();
                if (ReferenceEquals(Shared, this)) Shared = null;
            }
        }
    }
}
