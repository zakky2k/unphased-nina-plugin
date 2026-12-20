// This Source Code Form is subject to the terms of the Mozilla Public License, v. 2.0.
// If a copy of the MPL was not distributed with this file, You can obtain one at https://mozilla.org/MPL/2.0/.

using CommunityToolkit.Mvvm.Input;
using NINA.Equipment.Interfaces.Mediator;
using NINA.Profile.Interfaces;
using NINA.WPF.Base.Interfaces.ViewModel;
using NINA.WPF.Base.ViewModel;
using System;
using System.ComponentModel.Composition;
using System.Globalization;
using System.Windows.Input;
using Zakfo.Unphased.Features.settings;

namespace Zakfo.Unphased.Features.planner {
    /// <summary>
    /// The plugin's main page: a dockable panel showing the night planner
    /// chart. Everything lives inside this panel, so the plugin never touches
    /// other N.I.N.A. UI elements.
    /// </summary>
    [Export(typeof(NINA.Equipment.Interfaces.ViewModel.IDockableVM))]
    [PartCreationPolicy(CreationPolicy.Shared)]
    public class PlannerDockableVM : DockableVM {
        public const string ContentIdKey = "Zakfo.Unphased.Planner";

        private readonly PluginSettings settings;
        private readonly ITelescopeMediator telescope;
        private readonly IFramingAssistantVM framingAssistant;
        private readonly Func<OverlayChoice, Zakfo.Unphased.Core.Site, DateTimeOffset, double> overlayAltitude;

        private NightPlannerVM planner;
        private IRelayCommand prev, next, tonight, scrubBack, scrubForward, scrubClear, zoomOut, zoomIn, resetZoom;

        [ImportingConstructor]
        public PlannerDockableVM(IProfileService profileService, ITelescopeMediator telescope,
            [Import(AllowDefault = true)] IFramingAssistantVM framingAssistant = null)
            : this(profileService, telescope, framingAssistant, PluginSettings.For(profileService)) { }

        internal PlannerDockableVM(IProfileService profileService, ITelescopeMediator telescope,
            IFramingAssistantVM framingAssistant, PluginSettings settings,
            Func<OverlayChoice, Zakfo.Unphased.Core.Site, DateTimeOffset, double> overlayAltitude = null) : base(profileService) {
            // For(), not an import: N.I.N.A. composes the manifest and the parts of a plugin
            // in two different containers, so an imported part would be a second settings
            // object that the options page never writes to.
            this.settings = settings;
            settings.PropertyChanged += (_, e) => {
                if (e.PropertyName != nameof(PluginSettings.Display)) return;
                RaisePropertyChanged(nameof(ActiveUtcLabel));
                RaisePropertyChanged(nameof(AtlasDateLabel));
                RaisePropertyChanged(nameof(AtlasTimeLabel));
                NotifyOrreryClock();
            };
            Orrery.HeaderChanged += () => {
                NotifyOrreryClock();
                if (!IsOrreryActive) return;
                RaisePropertyChanged(nameof(HeaderDate));
                RaisePropertyChanged(nameof(AtlasTimeForEditing));
                RaisePropertyChanged(nameof(BackLabel));
                RaisePropertyChanged(nameof(ForwardLabel));
            };
            this.telescope = telescope;
            this.framingAssistant = framingAssistant;
            this.overlayAltitude = overlayAltitude;
            // The manifest title, not a literal: N.I.N.A. draws the plugin list, the store page and
            // the caption above its Options from the same string, so a second copy here could fall
            // behind it. The title is display text only - the dock layout N.I.N.A. saves per profile
            // keys the panel on this class's name (ContentId "PlannerDockableVM"), which is why the
            // class name stays put while this text is free to change.
            Title = new Plugin().Name;
            // The same string is what the button's tooltip shows, and N.I.N.A. draws the button's
            // artwork from ImageGeometry - seeded by its base class with a stock puzzle piece, which
            // is why plugins that never set one are all but indistinguishable in that strip. Not the
            // listing image: that one is a bitmap URL, read only by the plugin list and settings page.
            ImageGeometry = PlannerIcon.Create();
            CanClose = true;
        }

        /// <summary>
        /// Lazily built because the effective site depends on the active
        /// profile, which is not ready at MEF construction time.
        /// </summary>
        public NightPlannerVM Planner {
            get {
                if (planner != null) return planner;
                planner = new NightPlannerVM(settings, TargetCatalog.FindMatch, overlayAltitude);
                planner.PropertyChanged += (_, e) => {
                    if (!IsPlannerActive) return;
                    if (e.PropertyName == nameof(NightPlannerVM.CanZoomIn)) {
                        RaisePropertyChanged(nameof(CanZoomLess));
                        RaisePropertyChanged(nameof(CanResetZoom));
                    }
                    if (e.PropertyName == nameof(NightPlannerVM.CanZoomOut)) RaisePropertyChanged(nameof(CanZoomMore));
                    if (e.PropertyName == nameof(NightPlannerVM.SelectedDateForPicker)) RaisePropertyChanged(nameof(HeaderDate));
                };
                return planner;
            }
        }

        private const double MinAtlasZoom = .5;
        private const double DefaultAtlasZoomCap = 12;
        private double maxAtlasZoom = DefaultAtlasZoomCap;
        internal const double AtlasZoomStep = 1.2;
        private bool isAtlasActive;
        private DateTimeOffset atlasInstant;
        private double atlasZoom = 1;
        // private bool atlasSmoothShadowRelief;
        private IRelayCommand showPlanner, showAtlas;

        public bool IsAtlasActive => isAtlasActive;
        public bool IsPlannerActive => !isAtlasActive && !IsOrreryActive;
        public bool IsOrreryActive { get; private set; }
        public OrreryVM Orrery { get; } = new();
        public bool IsPlannerMode => !IsAtlasActive;
        public bool UsesUtc => !IsPlannerActive;
        public IRelayCommand PlannerModeCommand => IsOrreryActive ? ShowOrreryCommand : ShowPlannerCommand;
        public string PlannerTitle => IsOrreryActive ? "Orrery" : "Night Planner";
        private string StepLabel => IsOrreryActive && Orrery.Unit != "hour" ? Orrery.Unit : "hr";
        public string BackLabel => "− " + StepLabel;
        public string ForwardLabel => "+ " + StepLabel;
        private IRelayCommand showOrrery;
        public IRelayCommand ShowOrreryCommand => showOrrery ??= new RelayCommand(() => SetAtlasActive(false, true));
        public IRelayCommand ShowPlannerCommand => showPlanner ??= new RelayCommand(() => SetAtlasActive(false));
        public IRelayCommand ShowAtlasCommand => showAtlas ??= new RelayCommand(() => SetAtlasActive(true));
        public PluginSettings AtlasSettings => settings;
        public bool AtlasFullShadowResolution {
            get => settings.AtlasFullShadowResolution;
            set {
                if (settings.AtlasFullShadowResolution == value) return;
                settings.AtlasFullShadowResolution = value;
                RaisePropertyChanged(nameof(AtlasFullShadowResolution));
            }
        }

        internal event EventHandler AtlasFitRequested;

        /// <summary>
        /// Offered briefly as "Shadow smoothing": a radius across the fine parallel streaks
        /// inside long cast shadows, in mask pixels. Cheap, and it moved the measurement, from
        /// 2.67 to 1.76 at radius one and 1.13 at four on a 1400 pixel mask, for under ten
        /// milliseconds against roughly 300 for the march. It did not remove the ribbing in
        /// practice at any radius, so the choice is not offered; the pass stays in
        /// LunarShadowRelief, where the measurement is written out again.
        /// </summary>
        // public int AtlasShadowSmoothing { get => settings.AtlasShadowSmoothing; set; }

        /// <summary>
        /// The "Smooth shadow relief" experiment averaged elevations during each redraw and
        /// stepped the shadow rays off the grid lattice. It reduced high-frequency variation in
        /// the mask by about a third, but a deep-zoom redraw took close to a minute without a
        /// comparable visible improvement.
        /// </summary>
        // public bool AtlasSmoothShadowRelief {
        //     get => atlasSmoothShadowRelief;
        //     set {
        //         if (atlasSmoothShadowRelief == value) return;
        //         atlasSmoothShadowRelief = value;
        //         RaisePropertyChanged(nameof(AtlasSmoothShadowRelief));
        //     }
        // }

        public DateTime? HeaderDate {
            get => IsOrreryActive ? Orrery.Instant.UtcDateTime.Date : IsAtlasActive ? AtlasInstant.UtcDateTime.Date : Planner.SelectedDateForPicker;
            set {
                if (IsOrreryActive) {
                    if (value is { } day) Orrery.Seek(new DateTimeOffset(day.Date + Orrery.Instant.TimeOfDay, TimeSpan.Zero));
                } else if (!IsAtlasActive) Planner.SelectedDateForPicker = value;
                else if (value is { } date)
                    AtlasInstant = new DateTimeOffset(date.Date + AtlasInstant.TimeOfDay, TimeSpan.Zero);
            }
        }

        public string DatePickerToolTip => UsesUtc
            ? "Pick the date in UTC. The current UTC time of day is kept."
            : "Pick the calendar day the night ends on.";
        private void NotifyOrreryClock() {
            RaisePropertyChanged(nameof(ActiveUtcLabel));
            RaisePropertyChanged(nameof(OrreryDateLabel));
            RaisePropertyChanged(nameof(OrreryTimeLabel));
            RaisePropertyChanged(nameof(OrreryStamp));
            RaisePropertyChanged(nameof(OrreryRangeStart));
            RaisePropertyChanged(nameof(OrreryRangeEnd));
        }
        public string OrreryRangeStart => RangeLabel(Orrery.State?.FirstUtc);
        public string OrreryRangeEnd => RangeLabel(Orrery.State?.LastUtc);
        private string RangeLabel(long? milliseconds) {
            if (milliseconds == null) return "";
            var utc = DateTimeOffset.FromUnixTimeMilliseconds(milliseconds.Value).UtcDateTime;
            var date = settings.Display.Date(utc);
            return Orrery.Unit == "hour" ? $"{date} {settings.Display.Time(utc)}" : date;
        }
        public string OrreryDateLabel => settings.Display.Date(Orrery.Instant.UtcDateTime);
        public string OrreryTimeLabel => settings.Display.Clock(Orrery.Instant, true, true);
        public string OrreryStamp => $"{OrreryDateLabel} {OrreryTimeLabel}";
        public string AtlasDateLabel => settings.Display.Date(AtlasInstant.UtcDateTime);
        // Display is to the minute: the scrub keeps full sub-second precision internally, but
        // the header never shows seconds or the chart's fractional dust.
        public string ActiveUtcLabel => IsOrreryActive ? OrreryTimeLabel : AtlasTimeLabel;
        public string AtlasTimeLabel => settings.Display.Clock(AtlasInstant, true);
        private static readonly string[] AtlasTimeInputFormats = { "HH:mm", "HH:mm:ss", "HH:mm:ss.FFFFFFF" };
        public string AtlasTimeForEditing {
            get => (IsOrreryActive ? Orrery.Instant : AtlasInstant).ToString("HH:mm", CultureInfo.InvariantCulture);
            set {
                if (!UsesUtc) return;
                if (!TimeOnly.TryParseExact(value?.Trim(), AtlasTimeInputFormats, CultureInfo.InvariantCulture, DateTimeStyles.None, out var time))
                    throw new FormatException("Enter a UTC time as HH:mm.");
                if (IsOrreryActive) Orrery.Seek(new DateTimeOffset(Orrery.Instant.Date + time.ToTimeSpan(), TimeSpan.Zero));
                else AtlasInstant = new DateTimeOffset(AtlasInstant.Date + time.ToTimeSpan(), TimeSpan.Zero);
            }
        }

        public string DateResetLabel => UsesUtc ? "Now" : "Tonight";
        // One short word, one shared button width with Now/Tonight.
        public string ZoomResetLabel => "Fit";
        public string AtlasZoomLabel => AtlasZoom.ToString("P0", CultureInfo.InvariantCulture);
        public bool CanZoomLess => IsOrreryActive || (IsAtlasActive ? AtlasZoom > MinAtlasZoom : Planner.CanZoomIn);
        public bool CanZoomMore => IsOrreryActive || (IsAtlasActive ? AtlasZoom < maxAtlasZoom : Planner.CanZoomOut);
        public bool CanResetZoom => IsAtlasActive || CanZoomLess;

        internal double AtlasZoom => atlasZoom;
        internal double BoundAtlasZoom(double zoom) => Math.Clamp(zoom, MinAtlasZoom, maxAtlasZoom);
        // The atlas raises this when a higher-resolution NASA map is selected, so deep
        // zoom is only offered where the installed imagery and elevation can back it up.
        internal void SetAtlasZoomCap(double cap, bool regionalPhoto = false) {
            cap = Math.Clamp(cap, DefaultAtlasZoomCap, regionalPhoto ? 512 : 48);
            if (maxAtlasZoom == cap) return;
            maxAtlasZoom = cap;
            if (atlasZoom > cap) SetAtlasZoom(cap);
            else NotifyZoomButtons();
        }
        internal void SetAtlasZoom(double zoom) {
            zoom = BoundAtlasZoom(zoom);
            if (atlasZoom == zoom) return;
            atlasZoom = zoom;
            RaisePropertyChanged(nameof(AtlasZoom));
            RaisePropertyChanged(nameof(AtlasZoomLabel));
            NotifyZoomButtons();
        }

        private void NotifyZoomButtons() {
            RaisePropertyChanged(nameof(CanZoomLess));
            RaisePropertyChanged(nameof(CanZoomMore));
            RaisePropertyChanged(nameof(CanResetZoom));
        }

        internal DockObserver Observation { get; set; }
        internal DateTimeOffset AtlasInstant {
            get => atlasInstant;
            set {
                var utc = value.ToUniversalTime();
                if (atlasInstant == utc) return;
                if (IsAtlasActive) Observation?.Begin("time");
                atlasInstant = utc;
                RaisePropertyChanged(nameof(AtlasInstant));
                if (IsAtlasActive) RaisePropertyChanged(nameof(HeaderDate));
                RaisePropertyChanged(nameof(AtlasDateLabel));
                RaisePropertyChanged(nameof(ActiveUtcLabel));
                RaisePropertyChanged(nameof(AtlasTimeLabel));
                RaisePropertyChanged(nameof(AtlasTimeForEditing));
            }
        }

        // The LUNAR CONSOLE group in the shared header, on the atlas tab. The atlas view owns
        // the strings because it has the ephemeris and geometry in hand each frame; the VM only
        // carries them so the header template, which lives far away from the atlas view, can
        // bind to them. The target box keeps its text across re-renders: the selected feature
        // stays selected while the site or palette races a new frame.
        private string atlasConsoleRa = string.Empty, atlasConsoleDec = string.Empty,
            atlasConsoleAlt = string.Empty, atlasConsoleAz = string.Empty,
            atlasConsoleTarget = "Click atlas to select",
            atlasConsolePhase = string.Empty, atlasConsoleCursor = string.Empty;
        private bool marsSelected, mercurySelected;
        private string rasterId = "mercury";
        private string RasterName => Zakfo.Unphased.Core.AtlasBodies.All[rasterId].Name;
        public bool AtlasSkyControls => !mercurySelected || mercuryPhoto;
        public bool AtlasTimeControls => AtlasSkyControls || rasterId == "mercury";
        private bool mercuryPhoto;
        internal void SetMercuryPhoto(bool photo) {
            mercuryPhoto = photo;
            RaisePropertyChanged(nameof(AtlasTimeControls));
            RaisePropertyChanged(nameof(AtlasSkyControls));
        }
        private Zakfo.Unphased.Core.AtlasBody SelectedBody => Zakfo.Unphased.Core.AtlasBodies.All[mercurySelected ? rasterId : marsSelected ? "mars" : "lunar"];
        public string AtlasTitle => SelectedBody.Title;
        public string DateGroupTitle => IsAtlasActive ? "Date" : "DATE";
        public string TimeGroupTitle => IsAtlasActive ? "Time / Scrub" : "TIME SCRUB";
        public string ZoomGroupTitle => IsAtlasActive ? "Zoom" : "ZOOM";
        public string PaletteGroupTitle => IsAtlasActive ? "Display Palette" : "DISPLAY PALETTE";
        public string AtlasConsoleTitle => SelectedBody.Name + " Console";
        internal void SelectAtlasBody(bool mars, bool mercury, string raster = "mercury") {
            rasterId = raster;
            mercurySelected = mercury;
            RaisePropertyChanged(nameof(AtlasTimeControls));
            RaisePropertyChanged(nameof(AtlasSkyControls));
            marsSelected = mars;
            RaisePropertyChanged(nameof(AtlasTitle));
            RaisePropertyChanged(nameof(AtlasConsoleTitle));
        }
        public string AtlasConsoleRa => atlasConsoleRa;
        public string AtlasConsoleDec => atlasConsoleDec;
        public string AtlasConsoleAlt => atlasConsoleAlt;
        public string AtlasConsoleAz => atlasConsoleAz;
        public string AtlasConsoleTarget => atlasConsoleTarget;
        public string AtlasConsolePhase => atlasConsolePhase;
        public string AtlasConsoleCursor => string.IsNullOrEmpty(atlasConsoleCursor) ? "0, 0" : atlasConsoleCursor;
        internal void SetAtlasConsole(string ra, string dec, string alt, string az, string phase) {
            atlasConsoleRa = ra;
            atlasConsoleDec = dec;
            atlasConsoleAlt = alt;
            atlasConsoleAz = az;
            atlasConsolePhase = phase;
            RaisePropertyChanged(nameof(AtlasConsoleRa));
            RaisePropertyChanged(nameof(AtlasConsoleDec));
            RaisePropertyChanged(nameof(AtlasConsoleAlt));
            RaisePropertyChanged(nameof(AtlasConsoleAz));
            RaisePropertyChanged(nameof(AtlasConsolePhase));
        }
        internal void SetAtlasConsoleTarget(string target) {
            if (atlasConsoleTarget == target) return;
            atlasConsoleTarget = target;
            RaisePropertyChanged(nameof(AtlasConsoleTarget));
        }
        internal void SetAtlasConsoleCursor(string cursor) {
            if (atlasConsoleCursor == cursor) return;
            atlasConsoleCursor = cursor;
            RaisePropertyChanged(nameof(AtlasConsoleCursor));
        }

        // Each console box only selects its own words, so one button copies the whole readout
        // at once, stamped with the scrub date and time so a pasted block stands on its own.
        private IRelayCommand copyAtlasConsole;
        public IRelayCommand CopyAtlasConsoleCommand => copyAtlasConsole ??= new RelayCommand(() => {
            var text = !AtlasSkyControls ? $"{RasterName} · north up\nTarget  {atlasConsoleTarget}\nCursor  {atlasConsoleCursor}" : string.Join(Environment.NewLine,
                $"{AtlasDateLabel} {AtlasTimeLabel}",
                $"{(mercurySelected ? RasterName : marsSelected ? "Mars" : "Lunar")}  RA {atlasConsoleRa}  Dec {atlasConsoleDec}  Alt {atlasConsoleAlt}  Az {atlasConsoleAz}",
                $"Target  {atlasConsoleTarget}",
                $"Phase  {atlasConsolePhase}",
                $"Cursor  {atlasConsoleCursor}");
            try {
                System.Windows.Clipboard.SetText(text);
            } catch (Exception) {
                // Windows clipboard occasionally stays locked by another process for a moment;
                // the click then simply does nothing rather than faulting the panel.
            }
        });

        private void SetAtlasActive(bool active, bool orrery = false) {
            if (isAtlasActive == active && IsOrreryActive == orrery) return;
            IsOrreryActive = orrery;
            RaisePropertyChanged(nameof(IsOrreryActive));
            Observation?.Activate(active, Planner.ScrubMinutes.HasValue && Planner.SelectedNight?.Chart != null);
            if (active) {
                AtlasInstant = Planner.ScrubMinutes is double minutes && Planner.SelectedNight?.Chart is { } chart
                    ? chart.TimeAtMinutes(minutes) : DateTimeOffset.UtcNow;
            }
            isAtlasActive = active;
            RaisePropertyChanged(nameof(IsAtlasActive));
            RaisePropertyChanged(nameof(DateGroupTitle));
            RaisePropertyChanged(nameof(TimeGroupTitle));
            RaisePropertyChanged(nameof(ZoomGroupTitle));
            RaisePropertyChanged(nameof(PaletteGroupTitle));
            RaisePropertyChanged(nameof(IsPlannerActive));
            RaisePropertyChanged(nameof(IsPlannerMode));
            RaisePropertyChanged(nameof(UsesUtc));
            RaisePropertyChanged(nameof(PlannerTitle));
            RaisePropertyChanged(nameof(PlannerModeCommand));
            RaisePropertyChanged(nameof(BackLabel));
            RaisePropertyChanged(nameof(ForwardLabel));
            RaisePropertyChanged(nameof(ActiveUtcLabel));
            RaisePropertyChanged(nameof(AtlasTimeForEditing));
            RaisePropertyChanged(nameof(HeaderDate));
            RaisePropertyChanged(nameof(DatePickerToolTip));
            RaisePropertyChanged(nameof(DateResetLabel));
            RaisePropertyChanged(nameof(ZoomResetLabel));
            NotifyZoomButtons();
        }

        private IRelayCommand addFramingTarget;
        public IRelayCommand AddFramingTargetCommand => addFramingTarget ??= new RelayCommand(
            () => Planner.AddFramingTarget(FramingTarget.FromObject(framingAssistant?.DSO)));

        public IRelayCommand PrevNightCommand => prev ??= new RelayCommand(() => StepDate(-1), () => true);
        public IRelayCommand NextNightCommand => next ??= new RelayCommand(() => StepDate(1), () => true);
        public IRelayCommand TonightCommand => tonight ??= new RelayCommand(() => {
            if (IsOrreryActive) Orrery.Send("now");
            else if (IsAtlasActive) AtlasInstant = DateTimeOffset.UtcNow;
            else Planner.Tonight();
        });

        private void StepDate(int days) {
            if (IsOrreryActive) Orrery.Seek(Orrery.Instant.AddDays(days));
            else if (IsAtlasActive) StepAtlasTime(TimeSpan.FromDays(days));
            else Planner.SelectedDate = Planner.SelectedDate.AddDays(days);
        }

        private void StepTime(int hours) {
            if (IsOrreryActive) Orrery.Send(hours < 0 ? "back" : "forward");
            else if (IsAtlasActive) StepAtlasTime(TimeSpan.FromHours(hours));
            else Planner.StepScrub(hours);
        }

        private void StepAtlasTime(TimeSpan step) =>
            AtlasInstant = new DateTimeOffset(Math.Clamp(AtlasInstant.Ticks + step.Ticks,
                DateTimeOffset.MinValue.Ticks, DateTimeOffset.MaxValue.Ticks), TimeSpan.Zero);

        // There used to be a RefreshCommand beside these. It went away with the button: the
        // panel works out a window when it is first shown and widens it on its own when the
        // calendar moves towards an edge, so a manual recompute is a way to press a button
        // that does nothing visible rather than a way to get unstuck.

        /// <summary>
        /// Hour-by-hour scrubbing of the chart. Dragging, Shift + the wheel and the arrow keys
        /// work on the chart itself; these buttons are the same control for people who
        /// would rather click, and the only way in when the panel is too small to
        /// pointer at.
        /// </summary>
        public IRelayCommand ScrubBackCommand => scrubBack ??= new RelayCommand(() => StepTime(-1), () => true);
        public IRelayCommand ScrubForwardCommand => scrubForward ??= new RelayCommand(() => StepTime(1), () => true);
        public IRelayCommand ScrubClearCommand => scrubClear ??= new RelayCommand(() => Planner.ClearScrub(), () => true);
        private IRelayCommand previousMinute, nextMinute;
        public IRelayCommand PreviousMinuteCommand => previousMinute ??= new RelayCommand(() => Planner.StepScrubMinute(-1));
        public IRelayCommand NextMinuteCommand => nextMinute ??= new RelayCommand(() => Planner.StepScrubMinute(1));

        /// <summary>
        /// Chart frame length, one night (noon to noon, like the desktop planner) up to
        /// a week. The panel width no longer decides it: on a wide monitor the chart
        /// showed two nights without being asked, and one night is the comparison people
        /// actually want first.
        ///
        /// Both commands can always execute, and the buttons' IsEnabled binds straight to
        /// the planner. A command's CanExecute is not the place for this limit: WPF ANDs it
        /// into ButtonBase.IsEnabled, and inside a dockable pane the requery that refreshes
        /// it is not reliable, so the button stayed grey at one night no matter what the
        /// binding said. Zooming past an end is a no-op in the planner instead.
        /// </summary>
        public IRelayCommand ZoomOutCommand => zoomOut ??= new RelayCommand(
            () => ChangeZoom(1), () => true);

        public IRelayCommand ZoomInCommand => zoomIn ??= new RelayCommand(
            () => ChangeZoom(-1), () => true);

        private void ChangeZoom(int direction) {
            if (IsOrreryActive) Orrery.Send(direction < 0 ? "zoom-out" : "zoom-in");
            else if (IsAtlasActive) SetAtlasZoom(AtlasZoom * Math.Pow(AtlasZoomStep, direction));
            else {
                Planner.SetZoom(Planner.ZoomNights + direction);
                CommandManager.InvalidateRequerySuggested();
            }
        }

        /// <summary>
        /// Straight back to one night, from however wide the frame currently is. Seven
        /// presses of `-` to get home from a week is not a reset, it is a chore, and the
        /// button sits between `-` and `+` so the group is one gesture in three places.
        /// Like the pair, it is a no-op rather than a limit at the end: the button's
        /// IsEnabled binds to Planner.CanZoomIn, which is exactly "is there anything left
        /// to shrink", and SetZoom clamps whatever arrives.
        /// </summary>
        public IRelayCommand ResetZoomCommand => resetZoom ??= new RelayCommand(
            () => {
                if (IsOrreryActive) Orrery.Send("reset");
                else if (IsAtlasActive) {
                    SetAtlasZoom(1);
                    AtlasFitRequested?.Invoke(this, EventArgs.Empty);
                } else {
                    Planner.SetZoom(1);
                    CommandManager.InvalidateRequerySuggested();
                }
            }, () => true);

        /// <summary>
        /// The panel's three palette buttons. They are exclusive because there is one
        /// setting behind them, not three switches - picking one sets the scheme, and the
        /// scheme label next to them says which one is on. Night changes what the plugin
        /// paints (the chart through PlannerPalette, this panel's chrome through brushes
        /// this panel puts in its own resources); Enhanced changes the chart only and
        /// leaves the panel looking like N.I.N.A. Either way N.I.N.A.'s theme is never
        /// touched, so the other tabs keep the user's colours. The commands come from the
        /// settings object, because the options page offers the same three and both have to
        /// mean the same thing.
        /// </summary>
        public IRelayCommand DefaultSchemeCommand => settings.DefaultSchemeCommand;

        public IRelayCommand NightSchemeCommand => settings.NightSchemeCommand;

        public IRelayCommand EnhancedSchemeCommand => settings.EnhancedSchemeCommand;
    }
}

