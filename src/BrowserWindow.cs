using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Documents;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Threading;
using Microsoft.Win32;

namespace Hd2Qd.LobbyBrowser
{
    /// <summary>The plugin's body — ghost buttons, chips, ticks, a dark card, banded rows, the
    /// count and Join in a bar at the bottom right — shown as a tab of the manager's window when
    /// Quick Deploy 0.25.0 passes host["tab"], or inside host["window"]'s frame on older managers
    /// and in the standalone build.</summary>
    internal static class BrowserWindow
    {
        /// <summary>Returns the tab's "show" action, or null when opened as a window.</summary>
        internal static Action Show(Window owner, Dictionary<string, object> host, Action closed)
        {
            var shell = new LobbyShell(host, closed);
            if (host.TryGetValue("tab", out var t) && t is Func<string, FrameworkElement, Action, Dictionary<string, object>> tab)
            {
                // The tab has no window of its own. Shell stops its timers when the manager
                // closes the tab, and tells Plugin so a later Open shows this tab again.
                var handle = tab(Words.Get(shell.Lang, "title"), shell.Root, shell.Close);
                return handle.TryGetValue("show", out var show) ? show as Action : null;
            }
            var make = (Func<string, FrameworkElement, Window>)host["window"];
            var window = make(Words.Get(shell.Lang, "title"), shell.Root);
            shell.Host = window;
            window.Show();
            return null;
        }
    }

    /// <summary>The window body, and the one thing that survives a language switch: the element
    /// the manager's frame holds. A switch builds that body again in the other language, carrying
    /// the filters, the rows already scanned and the pings measured so far — the frame itself is
    /// the manager's, and is not touched.</summary>
    internal sealed class LobbyShell
    {
        readonly Grid _root = new Grid();
        readonly Dictionary<string, object> _host;
        readonly string _home;
        readonly Action _closed;
        LobbyPage _page;

        internal LobbyShell(Dictionary<string, object> host, Action closed = null)
        {
            _host = host;
            _closed = closed;
            _home = host != null && host.TryGetValue("home", out var home) ? home as string : null;
            MissionNames.Load(_home);          // the player's own mission names, before any row is dressed
            War.Warm(_home);                   // upstream WAR.warm(): variants ready before the first scan
            Live.Warm(_home);                  // upstream STATS.warm(): planet counts for the menu
            Lang = Language.Manager(_home, Words.Lang(host));
            Show();
        }

        /// <summary>The manager calls this once when it closes our tab: stop the timers and let
        /// Plugin forget the tab handle. A window's own Closed does the same through Host.</summary>
        internal void Close() { _page?.Stop(); _closed?.Invoke(); }

        /// <summary>The language this body is drawn in.</summary>
        internal string Lang { get; private set; }

        internal FrameworkElement Root => _root;

        Window _window;
        internal Window Host
        {
            get => _window;
            set
            {
                _window = value;
                if (value != null) value.Closed += (s, e) => _page?.Stop();
            }
        }

        void Show()
        {
            _page?.Stop();
            _root.Children.Clear();
            _page = new LobbyPage(Lang, _host, this);
            _root.Children.Add(_page.Root);
            // upstream refreshes on open: scan right away; if Steam is not running the list
            // area says so instead
            _page.Refresh();
        }
    }

    internal sealed class LobbyPage
    {
        const string Upstream = "https://github.com/QLongYan/HD2LobbyBrowser";
        const string Bilibili = "https://space.bilibili.com/38739761";
        const string AWeb = "https://ayakamods.com/mods/hd2lobbybrowser.6133/";
        const string Hd2Runtime = "https://github.com/SkyeShade/HD2Runtime";
        const string Filediver = "https://github.com/xypwn/filediver";
        const string PluginRepo = "https://github.com/ahe-meow/hd2qd-lobbybrowser";
        const string AuthorQq = "https://qm.qq.com/q/n3kmlnv2so";
        static bool _aboutShown;                 // one auto-open per process, the first open

        enum Sort { Planet, Front, Diff, Members, Mission, Privacy, Platform, Region, Ping, Host, Age }

        // the table's columns, in the same stars in the header and in every row
        // the front column carries the variant names under the front, so it needs room;
        // the age column fits the loadout badge as well as an age
        static readonly double[] Columns = { 1.1, 1.06, 0.6, 0.54, 1.05, 0.55, 0.5, 0.55, 0.32, 0.6, 0.85, 1.0, 0.72 };
        static readonly string[] Heads = { "col_planet", "col_front", "col_diff", "col_members", "col_mission", "col_priv", "col_platform", "col_region", "col_sos", "col_ping", "col_host", "col_tag", "col_age" };
        static readonly bool[] AlignRight = { false, false, false, true, false, false, false, false, false, true, false, false, true };
        static readonly bool[] Numeric = { false, false, false, true, false, false, false, false, false, true, false, false, true };
        static readonly Sort?[] SortOf = { Sort.Planet, Sort.Front, Sort.Diff, Sort.Members, Sort.Mission, Sort.Privacy, Sort.Platform, Sort.Region, null, Sort.Ping, Sort.Host, null, Sort.Age };

        readonly string _lang;
        readonly string _home;
        readonly Action<string, string> _foot;
        readonly ListBox _list = new ListBox();
        readonly Grid _head = new Grid { Height = 34, Margin = new Thickness(16, 0, 26, 0) };
        readonly TextBlock _status = new TextBlock { FontSize = 12, Foreground = Theme.B("Muted"), VerticalAlignment = VerticalAlignment.Center, TextTrimming = TextTrimming.CharacterEllipsis };
        readonly TextBlock _progressDetail = new TextBlock
        {
            FontSize = 12, Foreground = Theme.B("Muted"), TextTrimming = TextTrimming.CharacterEllipsis,
            Margin = new Thickness(0, 5, 0, 0), Visibility = Visibility.Collapsed,
        };
        readonly Border _progressTrack;
        readonly Border _progressFill = new Border
        {
            Background = Theme.B("Yellow"),
            HorizontalAlignment = HorizontalAlignment.Left,
            VerticalAlignment = VerticalAlignment.Stretch,
            RenderTransformOrigin = new Point(0, 0.5),
            IsHitTestVisible = false,
        };
        readonly ScaleTransform _progressScale = new ScaleTransform(0, 1);
        readonly TranslateTransform _progressShift = new TranslateTransform();
        readonly DispatcherTimer _ageTimer = new DispatcherTimer(DispatcherPriority.Background)
        {
            Interval = TimeSpan.FromSeconds(5),
        };
        double _progressWidth;
        double _percent = -1;
        bool _flowing;
        readonly TextBlock _empty = new TextBlock
        {
            FontSize = 13, Foreground = Theme.B("Muted"), HorizontalAlignment = HorizontalAlignment.Center,
            VerticalAlignment = VerticalAlignment.Center, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(40),
        };
        readonly HashSet<string> _fronts = new HashSet<string> { "Terminids", "Automatons", "Illuminate" };
        readonly ToggleButton _publicOnly;
        readonly ToggleButton _hideNoSession;
        readonly ToggleButton _hideFull;
        readonly ToggleButton _sosOnly;
        readonly Button _refresh;
        readonly Button _planetButton;
        readonly Button _frontButton;
        readonly Button _scanRangeButton;
        readonly Button _difficulty;
        readonly Button _missionButton;
        readonly Button _mapButton;
        readonly Button _variantButton;
        readonly Button _platformButton;
        readonly Button _regionButton;
        readonly Button _tagButton;
        readonly ToggleButton _crossButton;
        readonly Button _presetButton;
        readonly Button _join;
        readonly Grid _joinSplit;
        readonly Button _joinArrow;
        readonly Popup _joinOptions;
        readonly DispatcherTimer _joinCloseTimer = new DispatcherTimer(DispatcherPriority.Background)
        {
            Interval = TimeSpan.FromMilliseconds(180),
        };
        readonly Button _aboutButton;
        Popup _openPopup;
        ContextMenu _openMenu;
        readonly Func<string, string, string, string> _askText;
        readonly HashSet<int> _planets = new HashSet<int>();
        readonly HashSet<string> _missions = new HashSet<string>();     // by display name
        readonly HashSet<int> _mapSel = new HashSet<int>();             // V26/V27: contains-any
        readonly HashSet<int> _mapEx = new HashSet<int>();              // excluded map types
        readonly HashSet<string> _varSel = new HashSet<string>();       // V27: contains-any
        readonly HashSet<string> _varEx = new HashSet<string>();        // excluded variants
        readonly HashSet<string> _regions = new HashSet<string>();      // upstream: region codes
        readonly HashSet<string> _platforms = new HashSet<string>();    // steam/psn/xbox/unknown
        readonly HashSet<int> _difficulties = new HashSet<int>();       // V28: 0 = any
        TagLibrary _tags = new TagLibrary();                             // shared tag library + host tags
        readonly HashSet<string> _tagSel = new HashSet<string>();        // included tag ids
        readonly HashSet<string> _tagEx = new HashSet<string>();         // excluded tag ids
        string _crossMode = "";                                          // V35: "", "only", "exclude"
        Popup _tagCard;                                                  // host tag card (hover/click)
        Room _tagCardRoom;
        FrameworkElement _tagCardAnchor;
        bool _tagCardAdd;                                                // card shows the add panel
        bool _tagCardPointer;
        readonly DispatcherTimer _tagOpenTimer = new DispatcherTimer(DispatcherPriority.Background) { Interval = TimeSpan.FromMilliseconds(250) };
        readonly DispatcherTimer _tagCloseTimer = new DispatcherTimer(DispatcherPriority.Background) { Interval = TimeSpan.FromMilliseconds(300) };
        FrameworkElement _tagHoverTarget;
        Action _tagDragCancel;
        string _selfLobby = "";                                          // V28: my current lobby
        int _randMin = 1;                                                // V33: random join's age range
        int _randMax = 15;
        Room _selfRoom;                                                  // kept across refreshes
        List<Room> _rooms = new List<Room>();
        Dictionary<int, List<string>> _effects = new Dictionary<int, List<string>>();  // V27: planet -> variants
        Dictionary<string, int> _steamPings = new Dictionary<string, int>();
        int _difficultyValue;
        int _scanTotal;
        string _self = "0";
        Sort _sort = Sort.Members;
        bool _sortDesc = true;
        bool _busy;
        volatile bool _scanStopped;            // JoinRoom ended the scan on purpose
        bool _showHint = true;                 // first open: wait for a manual Refresh
        string _note;
        int _skipped;                          // planets Steam never answered, said in the status
        int _pingRound;
        volatile Process _scanProcess;         // the scan process in flight, to end with the tab
        volatile bool _closed;                 // the page is gone: touch no UI, end the scan

        LobbyShell _shell;
        int _scannedPlanets;
        int _variantExtra;                       // variant planets added beyond the slider total

        internal LobbyPage(string lang, Dictionary<string, object> host, LobbyShell shell)
        {
            _lang = lang;
            _shell = shell;
            // One full-width hairline, drawn outside the content flow. The negative side margins
            // cross the root's gutters; the negative bottom margin crosses its 18px bottom frame,
            // so the track reaches the real edge without ever stealing space from the Join row.
            var progressTransform = new TransformGroup();
            progressTransform.Children.Add(_progressScale);
            progressTransform.Children.Add(_progressShift);
            _progressFill.RenderTransform = progressTransform;
            _progressTrack = new Border
            {
                Height = 6, Margin = new Thickness(-20, 12, -20, -18),
                Background = Theme.B("Grid"), ClipToBounds = true, Child = _progressFill,
                VerticalAlignment = VerticalAlignment.Bottom, Visibility = Visibility.Collapsed,
            };
            _progressTrack.SizeChanged += (s, e) =>
            {
                _progressWidth = e.NewSize.Width;
                _progressFill.Width = _progressWidth;
                if (_flowing) Flow();
                else
                {
                    _progressScale.BeginAnimation(ScaleTransform.ScaleXProperty, null);
                    _progressScale.ScaleX = _percent < 0 ? 0 : _percent / 100.0;
                }
            };
            _ageTimer.Tick += (s, e) => { foreach (var room in _rooms) room.RefreshAge(); };
            _ageTimer.Start();
            _home = host != null && host.TryGetValue("home", out var home) ? home as string : null;
            _tags = Tags.Load(_home);
            _scanTotal = ScanSettings.Load(_home, SelectedFronts().Count);
            _foot = host != null && host.TryGetValue("foot", out var foot) ? foot as Action<string, string> : null;
            _askText = host != null && host.TryGetValue("ask_text", out var ask) ? ask as Func<string, string, string, string> : null;

            _refresh = Farm(Words.Get(lang, "refresh"), "Primary");
            _refresh.ToolTip = Words.Get(lang, "refresh_tip");
            _refresh.Click += (s, e) => Refresh();

            _planetButton = Farm(Words.Get(lang, "filter_planet_all"), "Ghost");
            _planetButton.Click += (s, e) => PickPlanets();
            _frontButton = Farm(Words.Get(lang, "filter_front_all"), "Ghost");
            _frontButton.Click += (s, e) => PickFronts();
            _scanRangeButton = Farm(Words.Get(lang, "scan_range"), "Ghost");
            _scanRangeButton.ToolTip = Words.Get(lang, "scan_tip");
            _scanRangeButton.Click += (s, e) => PickScanRange();
            _difficulty = Farm(Words.Get(lang, "diff_any"), "Ghost");
            _difficulty.Click += (s, e) => PickDifficulty();
            _missionButton = Farm(Words.Get(lang, "filter_mission_all"), "Ghost");
            _missionButton.Click += (s, e) => PickMissions();
            _mapButton = Farm(Words.Get(lang, "filter_map_all"), "Ghost");
            _mapButton.ToolTip = Words.Get(lang, "map_tip");
            _mapButton.Click += (s, e) => PickMaps();
            _variantButton = Farm(Words.Get(lang, "filter_variant_all"), "Ghost");
            _variantButton.ToolTip = Words.Get(lang, "variant_tip");
            _variantButton.Click += (s, e) => PickVariants();
            _platformButton = Farm(Words.Get(lang, "filter_platform_all"), "Ghost");
            _platformButton.ToolTip = Words.Get(lang, "platform_tip");
            _platformButton.Click += (s, e) => PickPlatforms();
            _regionButton = Farm(Words.Get(lang, "filter_region_all"), "Ghost");
            _regionButton.ToolTip = Words.Get(lang, "region_tip");
            _regionButton.Click += (s, e) => PickRegions();
            _tagButton = Farm(Words.Get(lang, "filter_tag_all"), "Ghost");
            _tagButton.ToolTip = Words.Get(lang, "tip_tags");
            _tagButton.Click += (s, e) => PickTags();
            _crossButton = new ToggleButton
            {
                Content = Words.Get(lang, "filter_cross_all"), Style = CrossChipStyle(), FontSize = 12,
                Margin = new Thickness(0, 0, 10, 0), VerticalAlignment = VerticalAlignment.Center,
                ToolTip = Words.Get(lang, "cross_tip"),
            };
            Chrome.Name(_crossButton, Words.Get(lang, "filter_cross_all"), "cross_mode");
            _crossButton.Click += (s, e) =>
            {
                _crossMode = _crossMode == "" ? "only" : _crossMode == "only" ? "exclude" : "";
                SyncCrossButton();
                UpdateFilterLabels();
                ShowRows();
            };
            _presetButton = Farm(Words.Get(lang, "preset"), "Ghost");
            _presetButton.Click += (s, e) => PickPresets();

            _join = new Button
            {
                Content = Words.Get(lang, "join"), Style = Theme.S("Primary"), MinHeight = 40, MinWidth = 116,
                Padding = new Thickness(22, 0, 22, 0), IsEnabled = false, ToolTip = Words.Get(lang, "hint_wait"),
            };
            Chrome.Name(_join, Words.Get(lang, "join"), "join");
            _join.Click += (s, e) => Join();

            // Join and its arrow are two halves of one yellow block. The arrow is never bound to
            // Join's IsEnabled: random join does not need a selected row, and Join keeps the
            // theme's own disabled state when it has none.
            _joinSplit = new Grid { VerticalAlignment = VerticalAlignment.Center };
            _joinSplit.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            _joinSplit.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1) });
            _joinSplit.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(32) });
            var joinDivider = new Border
            {
                Width = 1, Background = Theme.B("TapeInk"), VerticalAlignment = VerticalAlignment.Stretch,
            };
            _joinArrow = new Button
            {
                Content = new TextBlock { Text = "▾", FontSize = 11, Foreground = Theme.B("TapeInk") },
                Style = Theme.S("Primary"), MinHeight = 40, Width = 32,
                Padding = new Thickness(0), HorizontalContentAlignment = HorizontalAlignment.Center,
                ToolTip = Words.Get(lang, "rand_title"),
            };
            Chrome.Name(_joinArrow, Words.Get(_lang, "rand_title"), "join_options");
            _joinSplit.Children.Add(_join);
            _joinSplit.Children.Add(joinDivider);
            _joinSplit.Children.Add(_joinArrow);
            Grid.SetColumn(_join, 0);
            Grid.SetColumn(joinDivider, 1);
            Grid.SetColumn(_joinArrow, 2);

            _joinOptions = new Popup
            {
                PlacementTarget = _joinSplit, Placement = PlacementMode.Bottom, VerticalOffset = 2,
                StaysOpen = true, AllowsTransparency = true, PopupAnimation = PopupAnimation.None,
            };
            WatchPopup(_joinOptions);
            var rand = Farm(Words.Get(_lang, "rand_btn"), "Ghost");
            // The split is 116 + 1 + 32 = 149 wide and 40 high. The card supplies the last
            // pixel on each side, so the Ghost item inside is exactly the size of Join.
            rand.Width = 147;
            rand.Height = 38;
            rand.Margin = new Thickness(0);
            Chrome.Name(rand, Words.Get(_lang, "rand_btn"), "rand_join");
            rand.ToolTip = Words.Get(_lang, "rand_tip");
            rand.Click += (s, e) => { _joinOptions.IsOpen = false; PickRandom(); };
            _joinOptions.Child = Theme.SolidCard(rand, 0);
            _joinOptions.Child.MouseEnter += (s, e) => _joinCloseTimer.Stop();
            _joinOptions.Child.MouseLeave += (s, e) => ArmJoinOptionsClose();
            _joinSplit.MouseEnter += (s, e) => ShowJoinOptions();
            _joinSplit.MouseLeave += (s, e) => ArmJoinOptionsClose();
            _joinArrow.MouseEnter += (s, e) => ShowJoinOptions();
            _joinArrow.Click += (s, e) =>
            {
                if (_joinOptions.IsOpen) _joinOptions.IsOpen = false;
                else ShowJoinOptions();
            };
            _joinCloseTimer.Tick += (s, e) =>
            {
                _joinCloseTimer.Stop();
                if (!_joinSplit.IsMouseOver && !_joinOptions.Child.IsMouseOver) _joinOptions.IsOpen = false;
            };

            _aboutButton = Farm(Words.Get(lang, "about"), "Ghost");
            _aboutButton.ToolTip = Words.Get(lang, "about_title");
            _aboutButton.Click += (s, e) => PickAbout();

            // two groups on one line — the menus and the switches — with a hairline between them
            var bar = new WrapPanel { VerticalAlignment = VerticalAlignment.Center };
            bar.Children.Add(_planetButton);
            bar.Children.Add(_frontButton);
            bar.Children.Add(_scanRangeButton);
            bar.Children.Add(_difficulty);
            bar.Children.Add(_missionButton);
            bar.Children.Add(_mapButton);
            bar.Children.Add(_variantButton);
            bar.Children.Add(_platformButton);
            bar.Children.Add(_regionButton);
            bar.Children.Add(_tagButton);
            bar.Children.Add(_presetButton);
            bar.Children.Add(Rule());
            _publicOnly = Toggle(lang, "tick_public", "public_only", true);
            _hideNoSession = Toggle(lang, "tick_nosession", "hide_nosession", true);
            _hideFull = Toggle(lang, "tick_full", "hide_full", false);
            _sosOnly = Toggle(lang, "tick_sos", "sos_only", false);
            bar.Children.Add(_publicOnly);
            bar.Children.Add(_hideNoSession);
            bar.Children.Add(_hideFull);
            bar.Children.Add(_sosOnly);
            bar.Children.Add(_crossButton);

            // the table: a card of the manager's, its words over the columns, a grid line, the rows
            var table = new Grid();
            table.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            table.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            table.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
            Grid.SetRow(_head, 0);
            var rule = new Border { Height = 1, Background = Theme.B("Grid"), Margin = new Thickness(16, 0, 16, 0) };
            Grid.SetRow(rule, 1);
            Dress();
            _list.SelectionChanged += (s, e) => SyncJoin(_list.SelectedItem as Room);
            _list.MouseDoubleClick += (s, e) => { if (_list.SelectedItem is Room) Join(); };
            _list.KeyDown += (s, e) => { if (e.Key == Key.Enter) Join(); };
            var body = new Grid();
            Grid.SetRow(body, 2);
            body.Children.Add(_list);
            body.Children.Add(_empty);
            table.Children.Add(_head);
            table.Children.Add(rule);
            table.Children.Add(body);
            var card = Theme.Card(table, 0);

            // Status and the current operation are one stack on the left; the Join split is the
            // rightmost primary action, with About just left of it. Dock.Right adds right-to-left,
            // so the split goes in first. Neither depends on the progress row being present.
            var info = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
            info.Children.Add(_status);
            info.Children.Add(_progressDetail);
            var line = new DockPanel { VerticalAlignment = VerticalAlignment.Center };
            DockPanel.SetDock(_joinSplit, Dock.Right);
            line.Children.Add(_joinSplit);
            DockPanel.SetDock(_aboutButton, Dock.Right);
            line.Children.Add(_aboutButton);
            line.Children.Add(info);

            // Only one row here. The progress hairline lives in its own row on the root below.
            var bottom = new Grid { Margin = new Thickness(0, 12, 0, 0) };
            bottom.Children.Add(line);

            // No ground of our own: the manager already paints Ground900 behind a tab (0.25's
            // acrylic makes that brush translucent so the desktop shows through), and a window
            // host paints it too. Painting it again here stacks two layers — near-black in the
            // middle while the margin shows one — so let the host's ground and texture show.
            var root = new Grid { Margin = new Thickness(20, 18, 20, 18), MinWidth = 1120, MinHeight = 560, Background = Brushes.Transparent };
            root.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            root.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
            root.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            root.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            var top = new DockPanel { Margin = new Thickness(0, 0, 0, 14) };
            DockPanel.SetDock(_refresh, Dock.Right);
            top.Children.Add(_refresh);
            top.Children.Add(bar);
            Grid.SetRow(top, 0);
            Grid.SetRow(card, 1);
            Grid.SetRow(bottom, 2);
            Grid.SetRow(_progressTrack, 3);
            root.Children.Add(top);
            root.Children.Add(card);
            root.Children.Add(bottom);
            root.Children.Add(_progressTrack);
            Root = root;
            Root.PreviewKeyDown += (s, e) =>
            {
                if (e.Key == Key.Escape && _tagCard != null) { CloseTagCard(); e.Handled = true; }
            };
            // the first open of the process says who wrote this
            Root.Loaded += (s, e) =>
            {
                if (!_aboutShown)
                {
                    _aboutShown = true;
                    Root.Dispatcher.BeginInvoke(new Action(PickAbout), DispatcherPriority.ApplicationIdle);
                }
            };

            BuildHeader();
            UpdateFilterLabels();
            _showHint = true;
            DressTags();
            ShowRows();
            SetStatus(Words.Get(lang, "ready"));
        }

        internal FrameworkElement Root { get; }

        Button Farm(string text, string style)
        {
            var button = new Button
            {
                Content = text, Style = Theme.S(style), MinHeight = 34,
                Padding = new Thickness(8, 0, 8, 0), Margin = new Thickness(0, 0, 6, 0),
            };
            Chrome.Name(button, text, style);
            return button;
        }

        /// <summary>A hairline between two groups of the filter row: the manager's grid colour,
        /// as tall as a button's words.</summary>
        static Border Rule() => Chrome.Rule();

        /// <summary>A switch: a short word on the row, the whole sentence in its tip.</summary>
        ToggleButton Toggle(string lang, string key, string tip, bool on)
        {
            var toggle = new ToggleButton
            {
                Content = Words.Get(lang, key), IsChecked = on, Style = Theme.S("ToggleChip"),
                ToolTip = Words.Get(lang, tip), FontSize = 12,
                Margin = new Thickness(0, 0, 10, 0), VerticalAlignment = VerticalAlignment.Center,
            };
            Chrome.Name(toggle, Words.Get(lang, key), key);
            toggle.Click += (s, e) => ShowRows();
            return toggle;
        }

        /// <summary>The table's words, over the same columns as the rows, in the manager's label
        /// style: 12, semi-bold, muted; a column that sorts says so under the pointer, and the one
        /// sorting now carries its arrow.</summary>
        void BuildHeader()
        {
            _head.Children.Clear();
            _head.ColumnDefinitions.Clear();
            AddColumns(_head);
            for (var i = 0; i < Heads.Length; i++)
            {
                var text = new TextBlock
                {
                    Text = Words.Get(_lang, Heads[i]) + Arrow(i), FontSize = 12, FontWeight = FontWeights.SemiBold,
                    Foreground = Theme.B(SortOf[i].HasValue && SortOf[i].Value == _sort ? "Ink" : "Muted"),
                    VerticalAlignment = VerticalAlignment.Center,
                    TextAlignment = AlignRight[i] ? TextAlignment.Right : TextAlignment.Left,
                    HorizontalAlignment = HorizontalAlignment.Stretch, TextTrimming = TextTrimming.CharacterEllipsis,
                    Margin = new Thickness(0, 0, AlignRight[i] ? 16 : 10, 0),
                };
                if (Numeric[i]) text.FontFamily = Theme.Font("Mono");
                // the ping column is to Steam's relay, not to the host — say so on hover,
                // because no lobby publishes a host IP and the two numbers are not comparable
                if (Heads[i] == "col_ping") text.ToolTip = Words.Get(_lang, "ping_tip");
                if (SortOf[i].HasValue)
                {
                    var key = SortOf[i].Value;
                    text.Cursor = Cursors.Hand;
                    text.MouseLeftButtonUp += (s, e) => SortBy(key);
                }
                Grid.SetColumn(text, i);
                _head.Children.Add(text);
            }
        }

        string Arrow(int column) =>
            SortOf[column].HasValue && SortOf[column].Value == _sort ? (_sortDesc ? " ▼" : " ▲") : "";

        static void AddColumns(Grid grid)
        {
            foreach (var star in Columns)
                grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(star, GridUnitType.Star) });
        }

        /// <summary>The list: no frame, no ground of its own, a row per lobby on the band of every
        /// other row, lit yellow when chosen — the manager's list, not the Windows one.</summary>
        void Dress()
        {
            _list.Background = Brushes.Transparent;
            _list.BorderThickness = new Thickness(0);
            _list.Padding = new Thickness(0);
            _list.Margin = new Thickness(0);
            _list.AlternationCount = 2;
            _list.ItemContainerStyle = Theme.Parse<Style>(Container);
            _list.ItemTemplate = Theme.Parse<DataTemplate>(Row);
            ScrollViewer.SetHorizontalScrollBarVisibility(_list, ScrollBarVisibility.Disabled);
            ScrollViewer.SetVerticalScrollBarVisibility(_list, ScrollBarVisibility.Visible);
            VirtualizingPanel.SetIsVirtualizing(_list, true);
            VirtualizingPanel.SetScrollUnit(_list, ScrollUnit.Pixel);
            _list.AddHandler(ButtonBase.ClickEvent, new RoutedEventHandler(OnRowButtonClick));
            _list.AddHandler(Mouse.MouseUpEvent, new MouseButtonEventHandler(OnRowTagAddClick));
            _list.MouseMove += (s, e) => OnListMouseMove(e);
            _list.MouseLeave += (s, e) => { _tagHoverTarget = null; ArmTagCardClose(); };
            _tagOpenTimer.Tick += (s, e) =>
            {
                _tagOpenTimer.Stop();
                if (_tagHoverTarget == null || !_tagHoverTarget.IsMouseOver) return;
                if (_tagHoverTarget.DataContext is Room room) OpenTagCard(room, _tagHoverTarget);
            };
            _tagCloseTimer.Tick += (s, e) =>
            {
                _tagCloseTimer.Stop();
                if (_tagCard == null || _tagCardPointer) return;
                if (_tagHoverTarget != null && _tagHoverTarget.IsMouseOver) return;
                CloseTagCard();
            };
        }

        /// <summary>A click on a tag cell button opens the host's tag card at once; hover is
        /// handled by the list's mouse-move timer.</summary>
        void OnRowButtonClick(object sender, RoutedEventArgs e)
        {
            var button = FindButton(e.OriginalSource);
            if (button == null || !(button.DataContext is Room room)) return;
            if (!Equals(button.Tag, "tag") && !Equals(button.Tag, "tagadd")) return;
            e.Handled = true;
            _tagOpenTimer.Stop();
            _tagCloseTimer.Stop();
            OpenTagCard(room, button);
        }

        /// <summary>The add link in an untagged host's tag cell opens the card at once, like a click on the tag chip.</summary>
        void OnRowTagAddClick(object sender, MouseButtonEventArgs e)
        {
            if (e.ChangedButton != MouseButton.Left) return;
            var target = FindTagTarget(e.OriginalSource);
            if (!(target is TextBlock) || !(target.DataContext is Room room)) return;
            e.Handled = true;
            _tagOpenTimer.Stop();
            _tagCloseTimer.Stop();
            OpenTagCard(room, target);
        }

        void OnListMouseMove(MouseEventArgs e)
        {
            var target = FindTagTarget(e.OriginalSource);
            if (ReferenceEquals(target, _tagHoverTarget)) return;
            _tagHoverTarget = target;
            if (target != null)
            {
                _tagCloseTimer.Stop();
                _tagOpenTimer.Stop();
                var hovered = target.DataContext as Room;
                if (_tagCard == null || _tagCardRoom == null || hovered == null || _tagCardRoom.Lobby != hovered.Lobby)
                    _tagOpenTimer.Start();
            }
            else
            {
                _tagOpenTimer.Stop();
                ArmTagCardClose();
            }
        }

        static FrameworkElement FindTagTarget(object source)
        {
            var current = source as DependencyObject;
            while (current != null)
            {
                if (current is Button button && (Equals(button.Tag, "tag") || Equals(button.Tag, "tagadd"))) return button;
                if (current is TextBlock text && Equals(text.Tag, "tagadd")) return text;
                current = current is Visual || current is System.Windows.Media.Media3D.Visual3D
                    ? VisualTreeHelper.GetParent(current)
                    : LogicalTreeHelper.GetParent(current);
            }
            return null;
        }

        static Button FindButton(object source)
        {
            var current = source as DependencyObject;
            while (current != null)
            {
                if (current is Button button) return button;
                current = current is Visual || current is System.Windows.Media.Media3D.Visual3D
                    ? VisualTreeHelper.GetParent(current)
                    : LogicalTreeHelper.GetParent(current);
            }
            return null;
        }

        static string Container =>
            "<Style xmlns='http://schemas.microsoft.com/winfx/2006/xaml/presentation'" +
            " xmlns:x='http://schemas.microsoft.com/winfx/2006/xaml' TargetType='ListBoxItem'>" +
            "<Setter Property='Foreground' Value='$Ink$'/>" +
            "<Setter Property='HorizontalContentAlignment' Value='Stretch'/>" +
            "<Setter Property='FocusVisualStyle' Value='{x:Null}'/>" +
            "<Setter Property='Template'><Setter.Value><ControlTemplate TargetType='ListBoxItem'>" +
            "<Border x:Name='b' Background='Transparent' BorderBrush='Transparent' BorderThickness='3,0,0,0' Padding='13,0' Cursor='Hand'>" +
            "<ContentPresenter HorizontalAlignment='Stretch' VerticalAlignment='Center'/></Border>" +
            "<ControlTemplate.Triggers>" +
            "<Trigger Property='ItemsControl.AlternationIndex' Value='1'><Setter TargetName='b' Property='Background' Value='$Band$'/></Trigger>" +
            "<Trigger Property='IsMouseOver' Value='True'><Setter TargetName='b' Property='Background' Value='$Grid$'/></Trigger>" +
            "<DataTrigger Binding='{Binding IsMine}' Value='True'><Setter TargetName='b' Property='Background' Value='$YellowWash$'/>" +
            "<Setter TargetName='b' Property='BorderBrush' Value='$Yellow$'/></DataTrigger>" +
            "<Trigger Property='IsSelected' Value='True'><Setter TargetName='b' Property='Background' Value='$Yellow$'/>" +
            "<Setter Property='Foreground' Value='$TapeInk$'/></Trigger>" +
            "</ControlTemplate.Triggers></ControlTemplate></Setter.Value></Setter></Style>";

        static string Row
        {
            get
            {
                var xaml =
                    "<DataTemplate xmlns='http://schemas.microsoft.com/winfx/2006/xaml/presentation'" +
                    " xmlns:x='http://schemas.microsoft.com/winfx/2006/xaml'>" +
                    "<Grid Height='44'><Grid.ColumnDefinitions>";
                foreach (var star in Columns)
                    xaml += "<ColumnDefinition Width='" + star.ToString(CultureInfo.InvariantCulture) + "*'/>";
                xaml +=
                    "</Grid.ColumnDefinitions><Grid.Resources>" +
                    "<Style TargetType='TextBlock'>" +
                    "<Setter Property='VerticalAlignment' Value='Center'/>" +
                    "<Setter Property='TextTrimming' Value='CharacterEllipsis'/>" +
                    "<Setter Property='Margin' Value='0,0,10,0'/>" +
                    "<Setter Property='Foreground' Value='{Binding Foreground, RelativeSource={RelativeSource AncestorType=ListBoxItem}}'/>" +
                    "</Style></Grid.Resources>";
                var cells = new[]
                {
                    new[] { "PlanetText", "SemiBold", "" },
                    new[] { "FrontText", "Normal", "" },
                    new[] { "DifficultyText", "Normal", "" },
                    new[] { "MembersText", "Normal", "mono" },
                    new[] { "MissionText", "Normal", "" },
                    new[] { "PrivacyText", "Normal", "" },
                    new[] { "PlatformText", "Normal", "" },
                    new[] { "RegionText", "Normal", "" },
                    null,                                             // the SOS tag
                    new[] { "PingText", "Normal", "mono" },
                    new[] { "HostText", "Normal", "" },
                    new[] { "FollowText", "Normal", "" },
                    new[] { "AgeText", "Normal", "mono" },
                };
                for (var i = 0; i < cells.Length; i++)
                {
                    if (cells[i] == null)
                    {
                        // the manager's own tag (a mod's LUA tag): blue box, dark words — and blue,
                        // not yellow, so it still reads on a chosen row's yellow
                        xaml += "<Border Grid.Column='" + i + "' Background='$Blue$' Padding='6,1' HorizontalAlignment='Left' VerticalAlignment='Center'>" +
                                "<Border.Style><Style TargetType='Border'><Style.Triggers>" +
                                "<DataTrigger Binding='{Binding SosText}' Value=''><Setter Property='Visibility' Value='Collapsed'/></DataTrigger>" +
                                "</Style.Triggers></Style></Border.Style>" +
                                "<TextBlock Text='SOS' FontSize='10' FontWeight='Bold' Foreground='$TapeInk$' Margin='0'/></Border>";
                        continue;
                    }
                    if (i == 0)
                    {
                        // the planet cell carries the sector and map type under its name
                        xaml += "<StackPanel Grid.Column='0' Margin='0,0,10,0' VerticalAlignment='Center'>" +
                                "<TextBlock Text='{Binding PlanetText}' FontSize='13' FontWeight='SemiBold'/>" +
                                "<TextBlock Text='{Binding SubText}' FontSize='11' Opacity='0.78'/>" +
                                "</StackPanel>";
                        continue;
                    }
                    if (i == 1)
                    {
                        // variants are planet-level; they read under the front, in the same small type
                        xaml += "<StackPanel Grid.Column='1' Margin='0,0,10,0' VerticalAlignment='Center'>" +
                                "<TextBlock Text='{Binding FrontText}' FontSize='13'/>" +
                                "<TextBlock Text='{Binding VariantText}' FontSize='11' Opacity='0.78' TextWrapping='Wrap' TextTrimming='None'/>" +
                                "</StackPanel>";
                        continue;
                    }
                    if (i == 4)
                    {
                        // a name inferred from the objective reads italic, the reason on hover
                        xaml += "<TextBlock Grid.Column='4' Text='{Binding MissionText}' ToolTip='{Binding MissionTip}'>" +
                                "<TextBlock.Style><Style TargetType='TextBlock' BasedOn='{StaticResource {x:Type TextBlock}}'>" +
                                "<Style.Triggers><DataTrigger Binding='{Binding IsMissionDerived}' Value='True'>" +
                                "<Setter Property='FontStyle' Value='Italic'/></DataTrigger></Style.Triggers>" +
                                "</Style></TextBlock.Style></TextBlock>";
                        continue;
                    }
                    if (i == 11)
                    {
                        // the host's first tag with its palette colour and a +N count of the rest;
                        // an add link while untagged; a dash when the host has no stable id
                        xaml += "<Grid Grid.Column='11' Margin='0,0,4,0' VerticalAlignment='Center'>" +
                                "<Button Tag='tag' ToolTip='{Binding TagTip}' Cursor='Hand' HorizontalAlignment='Left'>" +
                                "<Button.Style><Style TargetType='Button'>" +
                                "<Setter Property='Visibility' Value='Collapsed'/>" +
                                "<Setter Property='Template'><Setter.Value><ControlTemplate TargetType='Button'>" +
                                "<Border Background='Transparent'><ContentPresenter/></Border>" +
                                "</ControlTemplate></Setter.Value></Setter>" +
                                "<Style.Triggers><DataTrigger Binding='{Binding TagShow}' Value='True'>" +
                                "<Setter Property='Visibility' Value='Visible'/></DataTrigger></Style.Triggers>" +
                                "</Style></Button.Style>" +
                                "<Grid><Grid.ColumnDefinitions><ColumnDefinition Width='*'/><ColumnDefinition Width='Auto'/></Grid.ColumnDefinitions>" +
                                "<Border Grid.Column='0' Background='{Binding TagBrush}' BorderBrush='$TapeInk$' BorderThickness='1'" +
                                " Padding='5,0' Height='20' HorizontalAlignment='Left' VerticalAlignment='Center'>" +
                                "<TextBlock Text='{Binding TagText}' FontSize='12' Foreground='$TapeInk$' Margin='0' VerticalAlignment='Center'" +
                                " TextTrimming='CharacterEllipsis'/></Border>" +
                                "<TextBlock Grid.Column='1' Text='{Binding TagMoreText}' FontSize='11' VerticalAlignment='Center' Margin='2,0,0,0'>" +
                                "<TextBlock.Style><Style TargetType='TextBlock'><Setter Property='Foreground' Value='$Muted$'/>" +
                                "<Style.Triggers><DataTrigger Binding='{Binding TagMoreText}' Value=''>" +
                                "<Setter Property='Visibility' Value='Collapsed'/></DataTrigger>" +
                                "<DataTrigger Binding='{Binding IsSelected, RelativeSource={RelativeSource AncestorType=ListBoxItem}}' Value='True'>" +
                                "<Setter Property='Foreground' Value='$TapeInk$'/></DataTrigger></Style.Triggers></Style></TextBlock.Style></TextBlock>" +
                                "</Grid></Button>" +
                                "<TextBlock Tag='tagadd' Text='{Binding TagAddText}' ToolTip='{Binding TagTip}' FontSize='12' VerticalAlignment='Center'>" +
                                "<TextBlock.Style><Style TargetType='TextBlock'>" +
                                "<Setter Property='Visibility' Value='Collapsed'/>" +
                                "<Setter Property='Foreground' Value='{Binding Foreground, RelativeSource={RelativeSource AncestorType=ListBoxItem}}'/>" +
                                "<Setter Property='Cursor' Value='Hand'/>" +
                                "<Style.Triggers>" +
                                "<DataTrigger Binding='{Binding TagAdd}' Value='True'><Setter Property='Visibility' Value='Visible'/></DataTrigger>" +
                                "<Trigger Property='IsMouseOver' Value='True'><Setter Property='Foreground' Value='$Yellow$'/>" +
                                "<Setter Property='TextDecorations' Value='Underline'/></Trigger>" +
                                "<MultiDataTrigger><MultiDataTrigger.Conditions>" +
                                "<Condition Binding='{Binding IsSelected, RelativeSource={RelativeSource AncestorType=ListBoxItem}}' Value='True'/>" +
                                "<Condition Binding='{Binding IsMouseOver, RelativeSource={RelativeSource Self}}' Value='True'/>" +
                                "</MultiDataTrigger.Conditions><Setter Property='Foreground' Value='$TapeInk$'/></MultiDataTrigger>" +
                                "</Style.Triggers></Style></TextBlock.Style></TextBlock>" +
                                "<TextBlock Text='—' ToolTip='{Binding TagTip}' FontSize='12' VerticalAlignment='Center'" +
                                " Foreground='{Binding Foreground, RelativeSource={RelativeSource AncestorType=ListBoxItem}}'>" +
                                "<TextBlock.Style><Style TargetType='TextBlock'>" +
                                "<Setter Property='Visibility' Value='Collapsed'/>" +
                                "<Style.Triggers><DataTrigger Binding='{Binding TagNone}' Value='True'>" +
                                "<Setter Property='Visibility' Value='Visible'/></DataTrigger></Style.Triggers></Style></TextBlock.Style></TextBlock>" +
                                "</Grid>";
                        continue;
                    }
                    if (i == 12)
                    {
                        // V36: a room still choosing its loadout shows a green badge in place
                        // of an age; its words and hover note follow the manager's language
                        xaml += "<Grid Grid.Column='12' Margin='0,0,16,0' VerticalAlignment='Center'>" +
                                "<TextBlock Text='{Binding AgeText}' FontFamily='$Mono$' FontSize='12' TextAlignment='Right'" +
                                " Margin='0' HorizontalAlignment='Right' VerticalAlignment='Center'" +
                                " Foreground='{Binding Foreground, RelativeSource={RelativeSource AncestorType=ListBoxItem}}'>" +
                                "<TextBlock.Style><Style TargetType='TextBlock'>" +
                                "<Style.Triggers><DataTrigger Binding='{Binding Loadout}' Value='True'>" +
                                "<Setter Property='Visibility' Value='Collapsed'/></DataTrigger></Style.Triggers>" +
                                "</Style></TextBlock.Style></TextBlock>" +
                                "<Border Background='$Green$' BorderBrush='$TapeInk$' BorderThickness='1' Padding='5,0' Height='20'" +
                                " HorizontalAlignment='Right' VerticalAlignment='Center' ToolTip='{Binding LoadoutTip}'>" +
                                "<Border.Style><Style TargetType='Border'>" +
                                "<Setter Property='Visibility' Value='Collapsed'/>" +
                                "<Style.Triggers><DataTrigger Binding='{Binding Loadout}' Value='True'>" +
                                "<Setter Property='Visibility' Value='Visible'/></DataTrigger></Style.Triggers></Style></Border.Style>" +
                                "<TextBlock Text='{Binding AgeText}' FontSize='11.5' FontWeight='SemiBold' Foreground='$TapeInk$'" +
                                " Margin='0' VerticalAlignment='Center'/>" +
                                "</Border></Grid>";
                        continue;
                    }
                    var extra = AlignRight[i] ? " TextAlignment='Right' Margin='0,0,16,0'" : "";
                    if (cells[i][2] == "mono") extra += " FontFamily='$Mono$' FontSize='12'";
                    if (cells[i][1] == "SemiBold") extra += " FontWeight='SemiBold'";
                    xaml += "<TextBlock Grid.Column='" + i + "' Text='{Binding " + cells[i][0] + "}'" + extra + "/>";
                }
                xaml += "</Grid></DataTemplate>";
                return xaml;
            }
        }

        /// <summary>The three races are a local row filter with the room count of the current
        /// results, like mission/map/region. Picking one never starts another scan.</summary>
        void PickFronts()
        {
            CloseFloats();
            var items = new[] { "Terminids", "Automatons", "Illuminate" }.Select(front => new Picker.Item
            {
                Key = front,
                Text = Tables.FrontShort(front, _lang),
                Note = Words.F(_lang, "front_count", _rooms.Count(r => r.Front == front)),
                On = _fronts.Contains(front),
            }).ToList();
            _openPopup = Picker.Show(_frontButton, Words.Get(_lang, "front_pick"), Words.Get(_lang, "filter_search"),
                Words.Get(_lang, "filter_clear"), Words.Get(_lang, "filter_all"), Words.Get(_lang, "filter_invert"),
                Words.Get(_lang, "filter_empty"), items, () =>
                {
                    _fronts.Clear();
                    foreach (var item in items.Where(i => i.On)) _fronts.Add(item.Key);
                    ClampScan();
                    UpdateFilterLabels();
                    ShowRows();
                });
            WatchPopup(_openPopup);
        }

        /// <summary>The total-planet slider. Its range follows the front filter: five to fifteen
        /// planets per selected front. It only applies when no planet was picked by hand; the
        /// estimate moves with the thumb so the cost is visible before Refresh.</summary>
        void PickScanRange()
        {
            CloseFloats();
            var popup = Chrome.Below(_scanRangeButton);
            var value = new TextBlock
            {
                FontSize = 14, FontWeight = FontWeights.SemiBold, Foreground = Theme.B("Ink"),
                Margin = new Thickness(0, 8, 0, 2),
            };
            var estimate = new TextBlock
            {
                FontSize = 12, Foreground = Theme.B("Muted"), Margin = new Thickness(0, 0, 0, 4),
            };
            var lines = SelectedFronts().Count;
            var slider = new Slider
            {
                Style = Theme.S("Range"), Width = 260,
                Minimum = 5 * lines, Maximum = 15 * lines, IsSnapToTickEnabled = true, TickFrequency = 1,
            };
            slider.ValueChanged += (s, e) =>
            {
                _scanTotal = (int)slider.Value;
                value.Text = Words.F(_lang, "scan_per_front", _scanTotal);
                estimate.Text = Words.F(_lang, "scan_estimate", ScanSettings.EstimateSeconds(_scanTotal));
                _scanRangeButton.Content = Words.Get(_lang, "scan_range") + " " + _scanTotal.ToString(CultureInfo.InvariantCulture)
                    + (_variantExtra > 0 ? Words.F(_lang, "scan_variant_n", _variantExtra) : "");
                ScanSettings.Save(_home, _scanTotal, lines);
            };
            slider.Value = _scanTotal;
            var body = new StackPanel
            {
                Children =
                {
                    Chrome.Title(Words.Get(_lang, "scan_range")),
                    slider, value, estimate,
                },
            };
            popup.Child = Theme.Card(body, 14);
            popup.IsOpen = true;
            _openPopup = popup;
            WatchPopup(popup);
        }

        /// <summary>Credits first, then the plugin author. Both sets of links stay one click away
        /// without taking room from the filter row.</summary>
        void PickAbout()
        {
            CloseFloats();
            var popup = new Popup
            {
                PlacementTarget = _aboutButton, Placement = PlacementMode.Top, VerticalOffset = 6,
                StaysOpen = false, AllowsTransparency = true, PopupAnimation = PopupAnimation.None,
            };
            Hyperlink Link(string label, string url, string tip)
            {
                var link = new Hyperlink(new Run(Words.Get(_lang, label))) { NavigateUri = new Uri(url), ToolTip = Words.Get(_lang, tip) };
                link.Click += (s, e) =>
                {
                    try { Process.Start(new ProcessStartInfo { FileName = url, UseShellExecute = true }); }
                    catch { }
                };
                return link;
            }
            TextBlock Lead(string label, string url, string tip)
            {
                var line = new TextBlock { FontSize = 12, Margin = new Thickness(0, 6, 0, 0), TextWrapping = TextWrapping.Wrap };
                line.Inlines.Add(Link(label, url, tip));
                return line;
            }
            var body = new StackPanel
            {
                Children =
                {
                    Theme.Words(Words.Get(_lang, "about_title"), 14, Theme.B("Ink"), true),
                    new TextBlock
                    {
                        Text = Words.Get(_lang, "about_credits_title"), FontSize = 13,
                        FontWeight = FontWeights.SemiBold, Foreground = Theme.B("Ink"),
                        Margin = new Thickness(0, 10, 0, 0),
                    },
                    new TextBlock
                    {
                        Text = Words.Get(_lang, "about_credit"), FontSize = 12,
                        Foreground = Theme.B("Ink"), FontWeight = FontWeights.SemiBold,
                        TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 6, 0, 0),
                    },
                    new TextBlock
                    {
                        Text = Words.Get(_lang, "about_annex_author"), FontSize = 12,
                        Foreground = Theme.B("Ink"), TextWrapping = TextWrapping.Wrap,
                        Margin = new Thickness(0, 6, 0, 0),
                    },
                    Lead("about_annex_bili", Bilibili, "about_bili_open"),
                    Lead("about_annex_a", AWeb, "about_a_open"),
                    Lead("about_annex_github", Upstream, "about_repo_open"),
                    new TextBlock
                    {
                        Text = Words.Get(_lang, "about_annex_disclaimer"), FontSize = 12,
                        Foreground = Theme.B("Muted"), TextWrapping = TextWrapping.Wrap,
                        Margin = new Thickness(0, 6, 0, 0),
                    },
                    new TextBlock
                    {
                        Text = Words.Get(_lang, "about_annex_en"), FontSize = 12,
                        Foreground = Theme.B("Muted"), TextWrapping = TextWrapping.Wrap,
                        Margin = new Thickness(0, 6, 0, 0),
                        Visibility = _lang == "zh-CN" ? Visibility.Collapsed : Visibility.Visible,
                    },
                    new TextBlock
                    {
                        FontSize = 12, Foreground = Theme.B("Muted"),
                        TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 6, 0, 0),
                        Inlines =
                        {
                            new Run(Words.Get(_lang, "about_data_before")),
                            Link("about_runtime_label", Hd2Runtime, "about_runtime_open"),
                            new Run(Words.Get(_lang, "about_data_mid")),
                            Link("about_filediver_label", Filediver, "about_filediver_open"),
                            new Run(Words.Get(_lang, "about_data_after")),
                        },
                    },
                    new Border { Height = 1, Background = Theme.B("Grid"), Margin = new Thickness(0, 10, 0, 10) },
                    Theme.Words(Words.Get(_lang, "about_author_title"), 13, Theme.B("Ink"), true),
                    new TextBlock
                    {
                        FontSize = 12, Foreground = Theme.B("Ink"), TextWrapping = TextWrapping.Wrap,
                        Margin = new Thickness(0, 6, 0, 0),
                        Inlines =
                        {
                            Link("about_author_label", AuthorQq, "about_author_open"),
                            new Run(Words.Get(_lang, "about_author_note")),
                        },
                    },
                    Lead("about_author_repo_label", PluginRepo, "about_author_repo_open"),
                },
            };
            var card = Theme.SolidCard(body, 14);
            card.Width = 360;
            popup.Child = card;
            popup.IsOpen = true;
            _openPopup = popup;
            WatchPopup(popup);
        }

        /// <summary>V33: join a room from the filtered rows by the age range a preset keeps: the
        /// count says what is left before the click, and Go is dead while nothing matches.</summary>
        void PickRandom()
        {
            CloseFloats();
            var popup = new Popup
            {
                PlacementTarget = _joinSplit, Placement = PlacementMode.Top, VerticalOffset = 6,
                StaysOpen = false, AllowsTransparency = true, PopupAnimation = PopupAnimation.None,
            };
            var min = _randMin;
            var max = _randMax;
            RandomJoin.Normalize(ref min, ref max);
            var minValue = new TextBlock
            {
                FontSize = 12, Foreground = Theme.B("Ink"), MinWidth = 26,
                TextAlignment = TextAlignment.Right, VerticalAlignment = VerticalAlignment.Center,
            };
            var minLoadout = new Border
            {
                Background = Tags.Brush("green"), BorderBrush = Theme.B("TapeInk"), BorderThickness = new Thickness(1),
                Padding = new Thickness(5, 0, 5, 0), Height = 20, HorizontalAlignment = HorizontalAlignment.Right,
                VerticalAlignment = VerticalAlignment.Center, Visibility = Visibility.Collapsed,
                ToolTip = Words.Get(_lang, "loadout_tip"),
                Child = new TextBlock
                {
                    Text = Words.Get(_lang, "rand_loadout"), FontSize = 11.5, FontWeight = FontWeights.SemiBold,
                    Foreground = Theme.B("TapeInk"), VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0),
                },
            };
            var minValueCell = new Grid { VerticalAlignment = VerticalAlignment.Center, HorizontalAlignment = HorizontalAlignment.Right };
            minValueCell.Children.Add(minValue);
            minValueCell.Children.Add(minLoadout);
            var maxValue = new TextBlock
            {
                FontSize = 12, Foreground = Theme.B("Ink"), MinWidth = 26,
                TextAlignment = TextAlignment.Right, VerticalAlignment = VerticalAlignment.Center,
            };
            var count = new TextBlock { FontSize = 12, Foreground = Theme.B("Muted"), Margin = new Thickness(0, 10, 0, 0) };
            var go = new Button
            {
                Content = Words.Get(_lang, "rand_go"), Style = Theme.S("Primary"),
                MinHeight = 34, Padding = new Thickness(16, 0, 16, 0),
            };
            Chrome.Name(go, Words.Get(_lang, "rand_go"), "rand_go");
            go.Margin = new Thickness(8, 0, 0, 0);
            var cancel = new Button
            {
                Content = Words.Get(_lang, "rand_cancel"), Style = Theme.S("Ghost"),
                MinHeight = 34, Padding = new Thickness(14, 0, 14, 0),
            };
            Chrome.Name(cancel, Words.Get(_lang, "rand_cancel"), "rand_cancel");
            var minSlider = new Slider
            {
                Style = Theme.S("Range"), Minimum = -1, Maximum = 60, Value = min,
                IsSnapToTickEnabled = true, TickFrequency = 1, VerticalAlignment = VerticalAlignment.Center,
            };
            var maxSlider = new Slider
            {
                Style = Theme.S("Range"), Minimum = 0, Maximum = 60, Value = max,
                IsSnapToTickEnabled = true, TickFrequency = 1, VerticalAlignment = VerticalAlignment.Center,
            };
            Grid Row(string label, Slider slider, FrameworkElement value, out TextBlock labelText)
            {
                labelText = new TextBlock
                {
                    Text = label, FontSize = 12, Foreground = Theme.B("Muted"),
                    Margin = new Thickness(0, 0, 10, 0), VerticalAlignment = VerticalAlignment.Center,
                    TextTrimming = TextTrimming.CharacterEllipsis,
                };
                var row = new Grid { Margin = new Thickness(0, 6, 0, 0) };
                row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(134) });
                row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
                row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(66) });
                Grid.SetColumn(labelText, 0);
                row.Children.Add(labelText);
                slider.Margin = new Thickness(0, 0, 8, 0);
                Grid.SetColumn(slider, 1);
                row.Children.Add(slider);
                Grid.SetColumn(value, 2);
                row.Children.Add(value);
                return row;
            }
            var tip = new TextBlock
            {
                Text = Words.Get(_lang, "rand_tip"), FontSize = 12,
                Foreground = Theme.B("Muted"), TextWrapping = TextWrapping.Wrap,
                Margin = new Thickness(0, 10, 0, 0),
            };
            var minRow = Row(Words.Get(_lang, "rand_min"), minSlider, minValueCell, out _);
            var maxRow = Row(Words.Get(_lang, "rand_max"), maxSlider, maxValue, out var maxLabel);
            void Sync()
            {
                var lo = (int)minSlider.Value;
                var hi = (int)maxSlider.Value;
                RandomJoin.Normalize(ref lo, ref hi);
                _randMin = lo;
                _randMax = hi;
                if (minSlider.Value != lo) minSlider.Value = lo;
                if (maxSlider.Value != hi) maxSlider.Value = hi;
                var loadout = lo < 0;
                minValue.Text = lo.ToString(CultureInfo.InvariantCulture);
                minValue.Visibility = loadout ? Visibility.Collapsed : Visibility.Visible;
                minLoadout.Visibility = loadout ? Visibility.Visible : Visibility.Collapsed;
                maxSlider.IsEnabled = !loadout;
                maxSlider.Opacity = loadout ? 0.35 : 1;
                maxLabel.Opacity = loadout ? 0.45 : 1;
                maxValue.Opacity = loadout ? 0.45 : 1;
                maxValue.Text = hi.ToString(CultureInfo.InvariantCulture);
                tip.Text = Words.Get(_lang, loadout ? "rand_tip_loadout" : "rand_tip");
                var matches = RandomJoin.Pool(FilteredRooms(), lo, hi, _selfLobby).Count;
                count.Text = Words.F(_lang, "rand_count", matches);
                go.IsEnabled = matches > 0;
            }
            minSlider.ValueChanged += (s, e) => Sync();
            maxSlider.ValueChanged += (s, e) => Sync();
            go.Click += (s, e) =>
            {
                var room = RandomJoin.Pick(FilteredRooms(), (int)minSlider.Value, (int)maxSlider.Value, _selfLobby);
                if (room == null) { SetStatus(Words.Get(_lang, "rand_none")); return; }
                popup.IsOpen = false;
                // the pinned/sorted list may hold another object for the same lobby
                var shown = (_list.ItemsSource as IEnumerable<Room>)?.FirstOrDefault(r => r.Lobby == room.Lobby);
                if (shown != null) _list.SelectedItem = shown;
                JoinRoom(room);
            };
            cancel.Click += (s, e) => popup.IsOpen = false;
            var footer = new DockPanel { Margin = new Thickness(0, 14, 0, 0) };
            DockPanel.SetDock(go, Dock.Right);
            footer.Children.Add(go);
            DockPanel.SetDock(cancel, Dock.Right);
            footer.Children.Add(cancel);
            var body = new StackPanel
            {
                Children =
                {
                    Chrome.Title(Words.Get(_lang, "rand_title")),
                    new TextBlock
                    {
                        Text = Words.Get(_lang, "rand_desc"), FontSize = 12,
                        Foreground = Theme.B("Muted"), TextWrapping = TextWrapping.Wrap,
                        Margin = new Thickness(0, 6, 0, 0),
                    },
                    minRow,
                    maxRow,
                    tip,
                    count,
                    footer,
                },
            };
            var card = Theme.SolidCard(body, 14);
            card.Width = 390;
            popup.Child = card;
            Sync();
            popup.IsOpen = true;
            _openPopup = popup;
            WatchPopup(popup);
        }

        /// <summary>V28: the difficulties are ticks, not one menu choice. An empty set is "any";
        /// the old single value stays for old presets and for the Steam query split.</summary>
        void PickDifficulty()
        {
            CloseFloats();
            var items = Enumerable.Range(0, 11).Select(i => new Picker.Item
            {
                Key = i.ToString(CultureInfo.InvariantCulture),
                Text = i == 0 ? Words.Get(_lang, "diff_any") : Words.F(_lang, "diff_n", i),
                Note = Words.F(_lang, "map_count", _rooms.Count(r => i == 0 || r.Difficulty == i)),
                On = i == 0 ? _difficulties.Count == 0 : _difficulties.Contains(i),
            }).ToList();
            _openPopup = Picker.Show(_difficulty, Words.Get(_lang, "difficulty_pick"), Words.Get(_lang, "filter_search"),
                Words.Get(_lang, "filter_clear"), Words.Get(_lang, "filter_all"), Words.Get(_lang, "filter_invert"),
                Words.Get(_lang, "filter_empty"), items, () =>
                {
                    // V28: the ticks own difficulty now; a legacy preset's single value goes
                    _difficultyValue = 0;
                    _difficulties.Clear();
                    foreach (var item in items.Where(i => i.On))
                    {
                        int value;
                        if (int.TryParse(item.Key, NumberStyles.Integer, CultureInfo.InvariantCulture, out value) && value > 0)
                            _difficulties.Add(value);
                    }
                    UpdateFilterLabels();
                    ShowRows();
                }, exclusiveKey: "0");
            WatchPopup(_openPopup);
        }

        /// <summary>V26/V27: map types come from the mission hash in the current results; a room
        /// with several scenes matches any selected one.</summary>
        void PickMaps()
        {
            CloseFloats();
            var counts = new Dictionary<int, int>();
            foreach (var room in _rooms) foreach (var type in room.MapTypes)
                if (!counts.ContainsKey(type)) counts[type] = 1; else counts[type]++;
            if (counts.Count == 0)
            {
                SetStatus(Words.Get(_lang, "map_empty"));
                return;
            }
            var items = counts.Keys.OrderBy(k => k).Select(k => new Picker.Item
            {
                Key = k.ToString(CultureInfo.InvariantCulture),
                Text = Tables.MapTypeName(k, _lang),
                Note = Words.F(_lang, "map_count", counts[k]),
                State = _mapSel.Contains(k) ? 1 : _mapEx.Contains(k) ? 2 : 0,
            }).ToList();
            _openPopup = Picker.Show(_mapButton, Words.Get(_lang, "map_pick"), Words.Get(_lang, "filter_search"),
                Words.Get(_lang, "filter_clear"), Words.Get(_lang, "filter_all"), Words.Get(_lang, "filter_invert"),
                Words.Get(_lang, "filter_empty"), items, () =>
                {
                    _mapSel.Clear();
                    _mapEx.Clear();
                    foreach (var item in items)
                    {
                        int value;
                        if (!int.TryParse(item.Key, NumberStyles.Integer, CultureInfo.InvariantCulture, out value)) continue;
                        if (item.State == 1) _mapSel.Add(value);
                        else if (item.State == 2) _mapEx.Add(value);
                    }
                    UpdateFilterLabels();
                    ShowRows();
                }, triState: true, filterExclude: Words.Get(_lang, "filter_exclude"));
            WatchPopup(_openPopup);
        }

        /// <summary>V27/V28: variants are planet-level; the list is every known type, with the
        /// count in the current results so an absent one reads as 0.</summary>
        void PickVariants()
        {
            CloseFloats();
            var counts = new Dictionary<string, int>();
            foreach (var room in _rooms) foreach (var variant in room.Variants)
                if (!counts.ContainsKey(variant)) counts[variant] = 1; else counts[variant]++;
            // Upstream's warReady is bool(WAR and WAR.planets); when true, buildVarPanel lists
            // every VARLABELS key with a count from the current rooms. Match that exactly.
            _effects = War.Cached();
            if (_effects.Count == 0)
            {
                SetStatus(Words.Get(_lang, "variant_empty"));
                return;
            }
            var items = Tables.VariantKeys().OrderByDescending(k => counts.ContainsKey(k) ? counts[k] : 0)
                .ThenBy(k => Tables.VariantName(k, _lang)).Select(k => new Picker.Item
                {
                    Key = k,
                    Text = Tables.VariantName(k, _lang),
                    Note = Words.F(_lang, "variant_count", counts.ContainsKey(k) ? counts[k] : 0),
                    State = _varSel.Contains(k) ? 1 : _varEx.Contains(k) ? 2 : 0,
                }).ToList();
            _openPopup = Picker.Show(_variantButton, Words.Get(_lang, "variant_pick"), Words.Get(_lang, "filter_search"),
                Words.Get(_lang, "filter_clear"), Words.Get(_lang, "filter_all"), Words.Get(_lang, "filter_invert"),
                Words.Get(_lang, "variant_empty"), items, () =>
                {
                    _varSel.Clear();
                    _varEx.Clear();
                    foreach (var item in items)
                    {
                        if (item.State == 1) _varSel.Add(item.Key);
                        else if (item.State == 2) _varEx.Add(item.Key);
                    }
                    UpdateFilterLabels();
                    ShowRows();
                }, triState: true, filterExclude: Words.Get(_lang, "filter_exclude"));
            WatchPopup(_openPopup);
        }

        /// <summary>Platform filter: Steam, PSN, Xbox and Unknown (rooms whose platform lookup gave
        /// no answer), filtered locally like regions. While crossplay is excluded the selection is
        /// fixed to Steam + Unknown and the button is disabled.</summary>
        void PickPlatforms()
        {
            if (_crossMode == "exclude") return;
            CloseFloats();
            var counts = new Dictionary<string, int> { { "steam", 0 }, { "psn", 0 }, { "xbox", 0 }, { "unknown", 0 } };
            foreach (var room in _rooms)
            {
                var key = string.IsNullOrEmpty(room.Platform) ? "unknown" : room.Platform;
                if (counts.ContainsKey(key)) counts[key]++;
            }
            var items = new[] { "steam", "psn", "xbox", "unknown" }.Select(key => new Picker.Item
            {
                Key = key,
                Text = key == "unknown" ? Words.Get(_lang, "plat_unknown") : Words.Get(_lang, "plat_" + key),
                Note = Words.F(_lang, "platform_count", counts[key]),
                On = _platforms.Contains(key),
            }).ToList();
            _openPopup = Picker.Show(_platformButton, Words.Get(_lang, "platform_pick"), Words.Get(_lang, "filter_search"),
                Words.Get(_lang, "filter_clear"), Words.Get(_lang, "filter_all"), Words.Get(_lang, "filter_invert"),
                Words.Get(_lang, "filter_empty"), items, () =>
                {
                    _platforms.Clear();
                    foreach (var item in items.Where(i => i.On)) _platforms.Add(item.Key);
                    UpdateFilterLabels();
                    ShowRows();
                });
            WatchPopup(_openPopup);
        }

        /// <summary>Upstream's region chips: seven fixed Steam regions, filtered locally on the
        /// lobby data (never sent to the Steam query). The count is from the current results.</summary>
        void PickRegions()
        {
            CloseFloats();
            var counts = new Dictionary<string, int>();
            foreach (var room in _rooms)
                if (!string.IsNullOrEmpty(room.Region))
                {
                    var key = room.Region.Trim().ToUpperInvariant();
                    if (!counts.ContainsKey(key)) counts[key] = 1; else counts[key]++;
                }
            var items = new[] { "AS", "NA", "EU", "OC", "SA", "ME", "AF" }.Select(key => new Picker.Item
            {
                Key = key,
                Text = Tables.RegionName(key, _lang),
                Note = Words.F(_lang, "region_count", counts.ContainsKey(key) ? counts[key] : 0),
                On = _regions.Contains(key),
            }).ToList();
            _openPopup = Picker.Show(_regionButton, Words.Get(_lang, "region_pick"), Words.Get(_lang, "filter_search"),
                Words.Get(_lang, "filter_clear"), Words.Get(_lang, "filter_all"), Words.Get(_lang, "filter_invert"),
                Words.Get(_lang, "filter_empty"), items, () =>
                {
                    _regions.Clear();
                    foreach (var item in items.Where(i => i.On)) _regions.Add(item.Key);
                    UpdateFilterLabels();
                    ShowRows();
                });
            WatchPopup(_openPopup);
        }

        /// <summary>The tag filter card: tri-state rows with colour chips, counts in the current
        /// results, a hover edit button opening the edit/delete panel, and export/import in the footer.</summary>
        void PickTags()
        {
            CloseFloats();
            var popup = Chrome.Below(_tagButton);
            var search = new TextBox { Style = Theme.S("Input"), Tag = Words.Get(_lang, "filter_search"), Margin = new Thickness(0, 10, 0, 8) };
            Chrome.Name(search, Words.Get(_lang, "filter_search"), "tag_search");
            var head = new DockPanel();
            var body = new StackPanel { Width = 330 };
            int CountOf(string id) => _rooms.Count(r => Tags.HostTags(_tags, Tags.Key(r)).Contains(id));

            void Persist()
            {
                var error = Tags.Save(_home, _tags);
                if (error != null) SetStatus(error);
            }

            void PruneSelection()
            {
                _tagSel.RemoveWhere(id => Tags.Find(_tags, id) == null);
                _tagEx.RemoveWhere(id => Tags.Find(_tags, id) == null);
            }

            void Changed()
            {
                PruneSelection();
                DressTags();
                UpdateFilterLabels();
                ShowRows();
            }

            void Cycle(string id)
            {
                var state = _tagSel.Contains(id) ? 1 : _tagEx.Contains(id) ? 2 : 0;
                _tagSel.Remove(id);
                _tagEx.Remove(id);
                if (state == 0) _tagSel.Add(id);
                else if (state == 1) _tagEx.Add(id);
                Changed();
                ShowList();
            }

            void SetVisible(int state)
            {
                var needle = (search.Text ?? "").Trim();
                foreach (var tag in _tags.Tags)
                {
                    if (needle != "" && tag.Name.IndexOf(needle, StringComparison.CurrentCultureIgnoreCase) < 0) continue;
                    _tagSel.Remove(tag.Id);
                    _tagEx.Remove(tag.Id);
                    if (state == 1) _tagSel.Add(tag.Id);
                    else if (state == 2) _tagEx.Add(tag.Id);
                }
                Changed();
                ShowList();
            }

            void Export()
            {
                var dialog = new SaveFileDialog
                {
                    Title = Words.Get(_lang, "tag_export_title"), FileName = "lobbybrowser-tags.json",
                    Filter = "JSON (*.json)|*.json", DefaultExt = ".json",
                };
                if (dialog.ShowDialog() != true) return;
                try
                {
                    Files.SaveText(dialog.FileName, Tags.ExportJson(_tags));
                    SetStatus(Words.F(_lang, "tag_exported", _tags.Tags.Count, _tags.Hosts.Count));
                }
                catch (Exception e)
                {
                    SetStatus(Words.F(_lang, "tag_export_failed", e.Message));
                }
            }

            void Import()
            {
                var dialog = new OpenFileDialog
                {
                    Title = Words.Get(_lang, "tag_import_title"), Filter = "JSON (*.json)|*.json", DefaultExt = ".json",
                };
                if (dialog.ShowDialog() != true) return;
                string raw;
                try { raw = File.ReadAllText(dialog.FileName); }
                catch (Exception e) { SetStatus(Words.F(_lang, "tag_import_failed", e.Message)); return; }
                if (!Tags.ReadImport(raw, out var fileLib, out var skipped, out var truncated,
                    out var slotNames, out var upstream, out var error))
                {
                    SetStatus(Words.F(_lang, "tag_import_failed", error));
                    return;
                }
                ShowImport(fileLib, skipped, truncated, slotNames, dialog.FileName);
            }

            void ShowList()
            {
                var list = new StackPanel();
                void AddAction(string label, Action act)
                {
                    var button = Chrome.Action(label, act);
                    DockPanel.SetDock(button, Dock.Right);
                    head.Children.Add(button);
                }
                head.Children.Clear();
                AddAction(Words.Get(_lang, "filter_clear"), () => SetVisible(0));
                AddAction(Words.Get(_lang, "filter_exclude"), () => SetVisible(2));
                AddAction(Words.Get(_lang, "filter_all"), () => SetVisible(1));
                head.Children.Add(Chrome.Title(Words.Get(_lang, "tag_pick")));
                search.Visibility = Visibility.Visible;
                var needle = (search.Text ?? "").Trim();
                var shown = 0;
                foreach (var tag in _tags.Tags)
                {
                    if (needle != "" && tag.Name.IndexOf(needle, StringComparison.CurrentCultureIgnoreCase) < 0) continue;
                    shown++;
                    var id = tag.Id;
                    var state = _tagSel.Contains(id) ? 1 : _tagEx.Contains(id) ? 2 : 0;
                    var row = new Grid { Margin = new Thickness(0, 2, 0, 2) };
                    row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
                    row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
                    row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
                    row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
                    row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
                    var box = new CheckBox
                    {
                        Style = Theme.S("TriTick"), IsThreeState = true,
                        IsChecked = state == 1 ? true : state == 2 ? (bool?)null : false,
                        Margin = new Thickness(0, 0, 8, 0), VerticalAlignment = VerticalAlignment.Center,
                    };
                    Chrome.Name(box, tag.Name, "tag_" + id);
                    box.Click += (s, e) => Cycle(id);
                    row.Children.Add(box);
                    var chip = new Border
                    {
                        Background = Tags.Brush(tag.Color), BorderBrush = Theme.B("TapeInk"), BorderThickness = new Thickness(1),
                        Padding = new Thickness(6, 1, 6, 1), VerticalAlignment = VerticalAlignment.Center, Cursor = Cursors.Hand,
                        Child = new TextBlock { Text = tag.Name, FontSize = 12, Foreground = Theme.B("TapeInk") },
                    };
                    chip.MouseLeftButtonUp += (s, e) => Cycle(id);
                    Grid.SetColumn(chip, 1);
                    row.Children.Add(chip);
                    var note = Chrome.Note(Words.F(_lang, "tag_count", CountOf(id)));
                    note.Margin = new Thickness(8, 0, 4, 0);
                    Grid.SetColumn(note, 3);
                    row.Children.Add(note);
                    var edit = new Button
                    {
                        Content = "✎", Style = Theme.S("Ghost"), MinHeight = 22, Width = 26, Padding = new Thickness(0),
                        FontSize = 12, Margin = new Thickness(0), Visibility = Visibility.Hidden, Cursor = Cursors.Hand,
                        ToolTip = Words.Get(_lang, "tag_edit_title"),
                    };
                    Chrome.Name(edit, Words.Get(_lang, "tag_edit_title"), "tag_edit_" + id);
                    edit.Click += (s, e) => ShowEdit(tag);
                    Grid.SetColumn(edit, 4);
                    row.Children.Add(edit);
                    var rowBorder = new Border
                    {
                        Padding = new Thickness(2, 2, 2, 2), Background = Brushes.Transparent, Child = row,
                    };
                    rowBorder.MouseEnter += (s, e) => edit.Visibility = Visibility.Visible;
                    rowBorder.MouseLeave += (s, e) => edit.Visibility = Visibility.Hidden;
                    list.Children.Add(rowBorder);
                }
                if (_tags.Tags.Count == 0)
                    list.Children.Add(new TextBlock
                    {
                        Text = Words.Get(_lang, "tag_empty_library"), FontSize = 12, Foreground = Theme.B("Muted"),
                        TextWrapping = TextWrapping.Wrap, Margin = new Thickness(2, 8, 2, 8),
                    });
                else if (shown == 0)
                    list.Children.Add(new TextBlock
                    {
                        Text = Words.Get(_lang, "filter_empty"), FontSize = 12, Foreground = Theme.B("Muted"),
                        Margin = new Thickness(2, 8, 2, 8),
                    });
                body.Children.Clear();
                body.Children.Add(head);
                body.Children.Add(search);
                body.Children.Add(new ScrollViewer
                {
                    MaxHeight = 340, VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
                    HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled, Content = list,
                });
                body.Children.Add(new Border { Height = 1, Background = Theme.B("Grid"), Margin = new Thickness(0, 10, 0, 0) });
                var footer = new Grid { Margin = new Thickness(0, 8, 0, 0) };
                footer.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
                footer.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(8) });
                footer.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
                var exportButton = new Button
                {
                    Content = Words.Get(_lang, "tag_export"), Style = Theme.S("Ghost"), MinHeight = 32, Padding = new Thickness(0),
                    Margin = new Thickness(0), HorizontalAlignment = HorizontalAlignment.Stretch,
                };
                Chrome.Name(exportButton, Words.Get(_lang, "tag_export"), "tag_export");
                exportButton.Click += (s, e) => Export();
                var importButton = new Button
                {
                    Content = Words.Get(_lang, "tag_import"), Style = Theme.S("Ghost"), MinHeight = 32, Padding = new Thickness(0),
                    Margin = new Thickness(0), HorizontalAlignment = HorizontalAlignment.Stretch,
                };
                Chrome.Name(importButton, Words.Get(_lang, "tag_import"), "tag_import");
                importButton.Click += (s, e) => Import();
                Grid.SetColumn(exportButton, 0);
                Grid.SetColumn(importButton, 2);
                footer.Children.Add(exportButton);
                footer.Children.Add(importButton);
                body.Children.Add(footer);
                search.TextChanged -= OnTagSearch;
                search.TextChanged += OnTagSearch;
            }

            void OnTagSearch(object s, TextChangedEventArgs e) => ShowList();

            void ShowEdit(Tag tag)
            {
                var chosen = tag.Color;
                var swatches = new WrapPanel { Margin = new Thickness(0, 10, 0, 0) };
                var input = new TextBox
                {
                    Style = Theme.S("Input"), MaxLength = Tags.NameMax, Tag = Words.Get(_lang, "tag_new_prompt"),
                    Text = tag.Name, Margin = new Thickness(0, 10, 0, 0),
                };
                Chrome.Name(input, Words.Get(_lang, "tag_new_prompt"), "tag_edit_name");
                var error = new TextBlock
                {
                    FontSize = 12, Foreground = Theme.B("Ink"), TextWrapping = TextWrapping.Wrap,
                    Margin = new Thickness(0, 8, 0, 0), Visibility = Visibility.Collapsed,
                };
                void PaintSwatches()
                {
                    swatches.Children.Clear();
                    foreach (var color in Tags.Palette)
                    {
                        var c = color;
                        var swatch = new Border
                        {
                            Width = 24, Height = 24, Background = Tags.Brush(c), Margin = new Thickness(0, 0, 4, 4),
                            BorderThickness = new Thickness(2), Cursor = Cursors.Hand,
                            BorderBrush = chosen == c ? Theme.B("Ink") : Theme.B("Grid"),
                        };
                        Chrome.Name(swatch, c, "tag_color_" + c);
                        swatch.MouseLeftButtonUp += (s, e) => { chosen = c; PaintSwatches(); };
                        swatches.Children.Add(swatch);
                    }
                }
                PaintSwatches();
                var save = new Button
                {
                    Content = Words.Get(_lang, "mission_name_save"), Style = Theme.S("Primary"),
                    MinHeight = 32, Padding = new Thickness(14, 0, 14, 0), Margin = new Thickness(8, 0, 0, 0),
                };
                Chrome.Name(save, Words.Get(_lang, "mission_name_save"), "tag_edit_save");
                var cancel = new Button
                {
                    Content = Words.Get(_lang, "rand_cancel"), Style = Theme.S("Ghost"),
                    MinHeight = 32, Padding = new Thickness(12, 0, 12, 0), Margin = new Thickness(8, 0, 0, 0),
                };
                Chrome.Name(cancel, Words.Get(_lang, "rand_cancel"), "tag_edit_cancel");
                cancel.Click += (s, e) => ShowList();
                var delete = new Button
                {
                    Content = Words.Get(_lang, "tag_delete"), Style = Theme.S("Ghost"),
                    MinHeight = 32, Padding = new Thickness(12, 0, 12, 0), Margin = new Thickness(0),
                };
                Chrome.Name(delete, Words.Get(_lang, "tag_delete"), "tag_edit_delete");
                var deleteArmed = false;
                delete.Click += (s, e) =>
                {
                    if (!deleteArmed)
                    {
                        deleteArmed = true;
                        delete.Content = Words.Get(_lang, "tag_delete_yes");
                        delete.Style = Theme.S("Danger");
                        delete.ToolTip = Words.F(_lang, "tag_delete_confirm", tag.Name,
                            _tags.Hosts.Values.Count(list => list.Contains(tag.Id)));
                        return;
                    }
                    Tags.DeleteTag(_tags, tag.Id);
                    Persist();
                    Changed();
                    ShowList();
                };
                void Commit()
                {
                    var name = input.Text != null ? input.Text.Trim() : "";
                    if (!Tags.ValidName(name, out var trimmed)) { error.Text = Words.Get(_lang, "tag_name_empty"); error.Visibility = Visibility.Visible; return; }
                    var same = Tags.ByName(_tags, trimmed);
                    if (same != null && same.Id != tag.Id) { error.Text = Words.Get(_lang, "tag_edit_duplicate"); error.Visibility = Visibility.Visible; return; }
                    if (!Tags.Rename(_tags, tag.Id, trimmed, chosen, out var why)) { error.Text = why; error.Visibility = Visibility.Visible; return; }
                    Persist();
                    Changed();
                    ShowList();
                }
                save.Click += (s, e) => Commit();
                input.KeyDown += (s, e) =>
                {
                    if (e.Key == Key.Enter) { Commit(); e.Handled = true; }
                    else if (e.Key == Key.Escape) { ShowList(); e.Handled = true; }
                };
                var footer = new DockPanel { Margin = new Thickness(0, 12, 0, 0), LastChildFill = false };
                DockPanel.SetDock(save, Dock.Right);
                footer.Children.Add(save);
                DockPanel.SetDock(cancel, Dock.Right);
                footer.Children.Add(cancel);
                DockPanel.SetDock(delete, Dock.Left);
                footer.Children.Add(delete);
                body.Children.Clear();
                body.Children.Add(Chrome.Title(Words.Get(_lang, "tag_edit_title")));
                body.Children.Add(input);
                body.Children.Add(swatches);
                body.Children.Add(error);
                body.Children.Add(footer);
                input.Loaded += (s, e) => input.Focus();
                input.Focus();
            }

            void ShowImport(TagLibrary fileLib, int skipped, int truncated, string[] slotNames, string importPath)
            {
                var error = new TextBlock
                {
                    FontSize = 12, Foreground = Theme.B("Ink"), TextWrapping = TextWrapping.Wrap,
                    Margin = new Thickness(0, 8, 0, 0), Visibility = Visibility.Collapsed,
                };
                void Finish(string status, int skip, int trunc, TagLibrary result, bool clearFilter)
                {
                    _tags = result;
                    if (clearFilter) { _tagSel.Clear(); _tagEx.Clear(); }
                    Persist();
                    Changed();
                    var notes = "";
                    if (trunc > 0) notes += " · " + Words.F(_lang, "tag_import_truncated", trunc);
                    if (skip > 0) notes += " · " + Words.F(_lang, "tag_import_skipped", skip);
                    if (slotNames != null) notes += FinishUpstreamImport(slotNames, importPath);
                    SetStatus(status + notes);
                    ShowList();
                }
                var merge = new Button
                {
                    Content = Words.Get(_lang, "tag_import_merge"), Style = Theme.S("Primary"),
                    MinHeight = 32, Padding = new Thickness(12, 0, 12, 0), Margin = new Thickness(0),
                };
                Chrome.Name(merge, Words.Get(_lang, "tag_import_merge"), "tag_import_merge");
                merge.Click += (s, e) =>
                {
                    if (!Tags.Merge(_tags, fileLib, out var merged, out var added, out var updated,
                        out var cut, out var skip, out var why))
                    {
                        error.Text = int.TryParse(why, out var total)
                            ? Words.F(_lang, "tag_import_too_many", total)
                            : Words.F(_lang, "tag_import_failed", why);
                        error.Visibility = Visibility.Visible;
                        return;
                    }
                    Finish(Words.F(_lang, "tag_import_merged", added, updated), skip, cut, merged, false);
                };
                var replace = new Button
                {
                    Content = Words.Get(_lang, "tag_import_replace"), Style = Theme.S("Ghost"),
                    MinHeight = 32, Padding = new Thickness(12, 0, 12, 0), Margin = new Thickness(8, 0, 0, 0),
                };
                Chrome.Name(replace, Words.Get(_lang, "tag_import_replace"), "tag_import_replace");
                replace.Click += (s, e) =>
                    Finish(Words.F(_lang, "tag_import_replaced", fileLib.Tags.Count, fileLib.Hosts.Count),
                        skipped, truncated, Tags.Clone(fileLib), true);
                var cancel = new Button
                {
                    Content = Words.Get(_lang, "rand_cancel"), Style = Theme.S("Ghost"),
                    MinHeight = 32, Padding = new Thickness(12, 0, 12, 0), Margin = new Thickness(8, 0, 0, 0),
                };
                Chrome.Name(cancel, Words.Get(_lang, "rand_cancel"), "tag_import_cancel");
                cancel.Click += (s, e) => ShowList();
                var footer = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 12, 0, 0) };
                footer.Children.Add(merge);
                footer.Children.Add(replace);
                footer.Children.Add(cancel);
                body.Children.Clear();
                body.Children.Add(Chrome.Title(Words.Get(_lang, "tag_import_title")));
                body.Children.Add(new TextBlock
                {
                    Text = Words.F(_lang, "tag_import_summary", fileLib.Tags.Count, fileLib.Hosts.Count, _tags.Tags.Count, _tags.Hosts.Count),
                    FontSize = 12, Foreground = Theme.B("Muted"), TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 8, 0, 0),
                });
                if (slotNames != null)
                    body.Children.Add(new TextBlock
                    {
                        Text = Words.Get(_lang, "tag_import_upstream_note"), FontSize = 12,
                        Foreground = Theme.B("Muted"), TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 6, 0, 0),
                    });
                body.Children.Add(error);
                body.Children.Add(footer);
            }

            popup.Child = new Border
            {
                Background = Theme.B("Ground700"), BorderBrush = Theme.B("Grid"), BorderThickness = new Thickness(1),
                Padding = new Thickness(12), Child = body,
            };
            popup.Opened += (s, e) => { search.Focus(); ShowList(); };
            ShowList();
            popup.IsOpen = true;
            _openPopup = popup;
            WatchPopup(popup);
        }

        /// <summary>The host tag card: header (name · host id), ordered tag chips (✕ arms on
        /// first click, detaches on second; drag to reorder) and the + button opening the add panel.</summary>
        void OpenTagCard(Room room, FrameworkElement anchor)
        {
            var key = Tags.Key(room);
            if (room == null || key == "") return;
            if (_tagCard != null && _tagCardRoom != null && _tagCardRoom.Lobby == room.Lobby && _tagCard.IsOpen)
            {
                PaintTagCard();
                return;
            }
            CloseTagCard();
            _tagCardRoom = room;
            _tagCardAnchor = anchor;
            _tagCardAdd = false;
            var popup = new Popup
            {
                PlacementTarget = _list, Placement = PlacementMode.Relative,
                StaysOpen = true, AllowsTransparency = true, PopupAnimation = PopupAnimation.None,
            };
            _tagCard = popup;
            var card = new Border
            {
                Background = Theme.Opaque("Ground700"), BorderBrush = Theme.Opaque("Grid"), BorderThickness = new Thickness(1),
                Padding = new Thickness(14), Width = 330,
            };
            popup.Child = card;
            card.MouseEnter += (s, e) => { _tagCardPointer = true; _tagCloseTimer.Stop(); };
            card.MouseLeave += (s, e) => { _tagCardPointer = false; ArmTagCardClose(); };
            card.PreviewKeyDown += (s, e) =>
            {
                if (e.Key != Key.Escape) return;
                e.Handled = true;
                if (_tagDragCancel != null) { var cancel = _tagDragCancel; _tagDragCancel = null; cancel(); return; }
                if (_tagCardAdd) { _tagCardAdd = false; PaintTagCard(); }
                else CloseTagCard();
            };
            PaintTagCard();
            PositionTagCard();
            popup.IsOpen = true;
        }

        void PositionTagCard()
        {
            if (_tagCard == null || _tagCardAnchor == null) return;
            try
            {
                if (!_tagCardAnchor.IsLoaded) return;
                var point = _tagCardAnchor.TranslatePoint(new Point(0, _tagCardAnchor.ActualHeight + 4), _list);
                _tagCard.HorizontalOffset = Math.Max(0, Math.Min(point.X, Math.Max(0, _list.ActualWidth - 334)));
                _tagCard.VerticalOffset = point.Y;
            }
            catch { }
        }

        void CloseTagCard()
        {
            _tagOpenTimer.Stop();
            _tagCloseTimer.Stop();
            if (_tagDragCancel != null) { var cancel = _tagDragCancel; _tagDragCancel = null; cancel(); }
            if (_tagCard != null)
            {
                _tagCard.IsOpen = false;
                _tagCard = null;
            }
            _tagCardRoom = null;
            _tagCardAnchor = null;
            _tagCardAdd = false;
            _tagCardPointer = false;
        }

        void ArmTagCardClose()
        {
            if (_tagCard == null) return;
            _tagCloseTimer.Stop();
            _tagCloseTimer.Start();
        }

        bool TagCardRoomVisible() => _tagCardRoom != null && _list.ItemsSource is IEnumerable<Room> rows
            && rows.Any(r => r.Lobby == _tagCardRoom.Lobby);

        void TagCardSaved()
        {
            var error = Tags.Save(_home, _tags);
            if (error != null) SetStatus(error);
            OnTagsChanged();
            if (!TagCardRoomVisible()) { CloseTagCard(); return; }
            PaintTagCard();
        }

        static bool InsideElement(DependencyObject source, DependencyObject ancestor)
        {
            var current = source;
            while (current != null)
            {
                if (ReferenceEquals(current, ancestor)) return true;
                current = current is Visual || current is System.Windows.Media.Media3D.Visual3D
                    ? VisualTreeHelper.GetParent(current)
                    : LogicalTreeHelper.GetParent(current);
            }
            return false;
        }

        void PaintTagCard()
        {
            if (_tagCard == null || _tagCardRoom == null) return;
            var room = _tagCardRoom;
            var key = Tags.Key(room);
            if (key == "" || !(_tagCard.Child is Border card)) { CloseTagCard(); return; }
            var list = Tags.HostTags(_tags, key);
            var body = new StackPanel();
            var header = new TextBlock { TextWrapping = TextWrapping.Wrap };
            header.Inlines.Add(new Run(string.IsNullOrEmpty(room.Host) ? Words.Get(_lang, "no_host") : room.Host)
            {
                FontSize = 14, FontWeight = FontWeights.SemiBold, Foreground = Theme.B("Ink"),
            });
            header.Inlines.Add(new Run(" · " + key)
            {
                FontSize = 12, FontFamily = Theme.Font("Mono"), Foreground = Theme.B("Muted"),
            });
            body.Children.Add(header);
            body.Children.Add(new Border { Height = 1, Background = Theme.B("Grid"), Margin = new Thickness(0, 8, 0, 8) });
            if (_tagCardAdd && !room.HostResolved)
            {
                _tagCardAdd = false;
            }
            if (_tagCardAdd)
            {
                body.Children.Add(TagAddPanel(key));
                card.Child = body;
                return;
            }
            var area = new Grid();
            var wrap = new WrapPanel();
            var overlay = new Canvas { IsHitTestVisible = false };
            area.Children.Add(wrap);
            area.Children.Add(overlay);
            var chips = new List<Border>();
            for (var i = 0; i < list.Count; i++)
            {
                var tag = Tags.Find(_tags, list[i]);
                if (tag == null) continue;
                var chip = TagChip(tag, key, list, wrap, area, overlay, chips);
                chips.Add(chip);
                wrap.Children.Add(chip);
            }
            if (room.HostResolved && list.Count < Tags.HostMax)
            {
                var add = new Border
                {
                    BorderBrush = Theme.B("Grid"), BorderThickness = new Thickness(1), Padding = new Thickness(7, 2, 7, 2),
                    Margin = new Thickness(0, 0, 4, 4), Cursor = Cursors.Hand, Background = Brushes.Transparent,
                    Child = new TextBlock { Text = "＋", FontSize = 12, Foreground = Theme.B("Muted") },
                };
                Chrome.Name(add, Words.Get(_lang, "tag_add_tip"), "tag_card_add");
                add.ToolTip = Words.Get(_lang, "tag_add_tip");
                add.MouseLeftButtonUp += (s, e) => { _tagCardAdd = true; PaintTagCard(); };
                wrap.Children.Add(add);
            }
            body.Children.Add(area);
            card.Child = body;
        }

        Border TagChip(Tag tag, string key, List<string> list, WrapPanel wrap, Grid area, Canvas overlay, List<Border> chips)
        {
            var chip = new Border
            {
                Background = Tags.Brush(tag.Color), BorderBrush = Theme.B("TapeInk"), BorderThickness = new Thickness(1),
                Padding = new Thickness(6, 2, 4, 2), Margin = new Thickness(0, 0, 4, 4), Cursor = Cursors.SizeAll,
            };
            var row = new StackPanel { Orientation = Orientation.Horizontal };
            row.Children.Add(new TextBlock
            {
                Text = tag.Name, FontSize = 12, Foreground = Theme.B("TapeInk"), VerticalAlignment = VerticalAlignment.Center,
            });
            var remove = new TextBlock
            {
                Text = "✕", FontSize = 11, Foreground = Theme.B("TapeInk"), Opacity = 0.55, VerticalAlignment = VerticalAlignment.Center,
                Margin = new Thickness(4, 0, 1, 0), Visibility = Visibility.Collapsed, Cursor = Cursors.Hand,
            };
            Chrome.Name(remove, Words.Get(_lang, "tag_delete"), "tag_detach_" + tag.Id);
            row.Children.Add(remove);
            chip.Child = row;
            var armed = false;
            chip.MouseEnter += (s, e) => remove.Visibility = Visibility.Visible;
            chip.MouseLeave += (s, e) =>
            {
                if (chip.IsMouseCaptured) return;
                remove.Visibility = Visibility.Collapsed;
                armed = false;
                remove.FontSize = 11;
                remove.FontWeight = FontWeights.Normal;
                remove.Opacity = 0.55;
            };
            remove.MouseLeftButtonUp += (s, e) =>
            {
                e.Handled = true;
                if (!armed)
                {
                    armed = true;
                    remove.FontSize = 14;
                    remove.FontWeight = FontWeights.Bold;
                    remove.Opacity = 1;
                    return;
                }
                armed = false;
                remove.FontSize = 11;
                remove.FontWeight = FontWeights.Normal;
                remove.Opacity = 0.55;
                if (Tags.Detach(_tags, key, tag.Id)) TagCardSaved();
            };
            // drag to reorder inside the card: >4px movement, a ghost chip and a 2px Yellow insertion line
            Point start = default;
            Border ghost = null;
            Border line = null;
            var dragging = false;
            var target = 0;
            void Cleanup()
            {
                if (ghost != null) { overlay.Children.Remove(ghost); ghost = null; }
                if (line != null) { overlay.Children.Remove(line); line = null; }
                chip.Opacity = 1;
                dragging = false;
                start = new Point(double.NaN, double.NaN);
                _tagDragCancel = null;
                if (chip.IsMouseCaptured) chip.ReleaseMouseCapture();
            }
            chip.MouseLeftButtonDown += (s, e) =>
            {
                if (InsideElement(e.OriginalSource as DependencyObject, remove)) return;
                start = e.GetPosition(area);
                target = list.IndexOf(tag.Id);
            };
            chip.MouseMove += (s, e) =>
            {
                if (e.LeftButton != MouseButtonState.Pressed) return;
                var point = e.GetPosition(area);
                if (!dragging)
                {
                    if (double.IsNaN(start.X)) return;
                    if (Math.Abs(point.X - start.X) < 4 && Math.Abs(point.Y - start.Y) < 4) return;
                    dragging = true;
                    ghost = new Border
                    {
                        Background = Tags.Brush(tag.Color), BorderBrush = Theme.B("TapeInk"), BorderThickness = new Thickness(1),
                        Opacity = 0.65, Padding = new Thickness(6, 2, 6, 2), IsHitTestVisible = false,
                        Child = new TextBlock { Text = tag.Name, FontSize = 12, Foreground = Theme.B("TapeInk") },
                    };
                    overlay.Children.Add(ghost);
                    line = new Border { Width = 2, Background = Theme.B("Yellow"), IsHitTestVisible = false };
                    overlay.Children.Add(line);
                    chip.Opacity = 0.35;
                    _tagDragCancel = Cleanup;
                    // CaptureMouse synchronises the mouse device and can re-enter this handler,
                    // so the ghost and line must already exist before it is called.
                    chip.CaptureMouse();
                }
                if (ghost == null || line == null) return;
                Canvas.SetLeft(ghost, point.X - 20);
                Canvas.SetTop(ghost, point.Y - 12);
                // where the chip would land among the other chips (row-major)
                var from = list.IndexOf(tag.Id);
                var before = 0;
                Border beforeChip = null;
                foreach (var other in chips)
                {
                    if (ReferenceEquals(other, chip)) continue;
                    var topLeft = other.TranslatePoint(new Point(0, 0), area);
                    var center = new Point(topLeft.X + other.ActualWidth / 2, topLeft.Y + other.ActualHeight / 2);
                    var isBefore = point.Y < topLeft.Y + other.ActualHeight / 2 && (point.Y < topLeft.Y || point.X < center.X)
                        || point.Y < topLeft.Y;
                    if (isBefore) break;
                    before++;
                    beforeChip = other;
                }
                var remaining = list.Count - 1;
                target = Math.Max(0, Math.Min(before, remaining));
                double lx = 0, ly = 0, lh = chip.ActualHeight;
                var others = chips.Where(c => !ReferenceEquals(c, chip)).ToList();
                if (target < others.Count)
                {
                    var edge = others[target].TranslatePoint(new Point(0, 0), area);
                    lx = edge.X - 2; ly = edge.Y;
                }
                else if (others.Count > 0)
                {
                    var last = others[others.Count - 1];
                    var edge = last.TranslatePoint(new Point(last.ActualWidth, 0), area);
                    lx = edge.X + 1; ly = edge.Y;
                }
                Canvas.SetLeft(line, lx);
                Canvas.SetTop(line, ly);
                line.Height = lh;
            };
            chip.MouseLeftButtonUp += (s, e) =>
            {
                if (!dragging) return;
                var from = list.IndexOf(tag.Id);
                Cleanup();
                if (from < 0 || target == from) return;
                if (Tags.Move(_tags, key, from, Math.Min(target, list.Count - 1))) TagCardSaved();
            };
            chip.LostMouseCapture += (s, e) => { if (dragging) Cleanup(); };
            return chip;
        }

        FrameworkElement TagAddPanel(string key)
        {
            var list = Tags.HostTags(_tags, key);
            var panel = new StackPanel();
            var input = new TextBox { Style = Theme.S("Input"), Tag = Words.Get(_lang, "tag_add_search"), Margin = new Thickness(0, 0, 0, 8) };
            Chrome.Name(input, Words.Get(_lang, "tag_add_search"), "tag_add_search");
            panel.Children.Add(input);
            var candidates = new StackPanel();
            panel.Children.Add(new ScrollViewer
            {
                MaxHeight = 220, VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
                HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled, Content = candidates,
            });
            var chosen = Tags.DefaultColor(_tags);
            var swatches = new WrapPanel { Margin = new Thickness(0, 6, 0, 0) };
            var createRow = new StackPanel { Margin = new Thickness(0, 6, 0, 0), Visibility = Visibility.Collapsed };
            var createLabel = new TextBlock { FontSize = 12, Foreground = Theme.B("Ink"), VerticalAlignment = VerticalAlignment.Center };
            var full = new TextBlock
            {
                Text = Words.Get(_lang, "tag_add_full"), FontSize = 12, Foreground = Theme.B("Muted"),
                Margin = new Thickness(0, 6, 0, 0), Visibility = Visibility.Collapsed,
            };
            void AddExisting(string tagId)
            {
                if (!Tags.Attach(_tags, key, tagId, out _)) return;
                _tagCardAdd = false;
                TagCardSaved();
            }
            void PaintSwatches()
            {
                swatches.Children.Clear();
                foreach (var color in Tags.Palette)
                {
                    var c = color;
                    var swatch = new Border
                    {
                        Width = 22, Height = 22, Background = Tags.Brush(c), Margin = new Thickness(0, 0, 4, 4),
                        BorderThickness = new Thickness(2), Cursor = Cursors.Hand,
                        BorderBrush = chosen == c ? Theme.B("Ink") : Theme.B("Grid"),
                    };
                    Chrome.Name(swatch, c, "tag_add_color_" + c);
                    swatch.MouseLeftButtonUp += (s, e) => { chosen = c; PaintSwatches(); };
                    swatches.Children.Add(swatch);
                }
            }
            void Create()
            {
                var typed = input.Text != null ? input.Text.Trim() : "";
                if (!Tags.ValidName(typed, out var name)) return;
                var existing = Tags.ByName(_tags, name);
                if (existing != null)
                {
                    if (!list.Contains(existing.Id)) AddExisting(existing.Id);
                    return;
                }
                var tag = Tags.NewTag(_tags, name, chosen, out _);
                if (tag == null) return;
                if (!Tags.Attach(_tags, key, tag.Id, out _)) { Tags.DeleteTag(_tags, tag.Id); return; }
                _tagCardAdd = false;
                TagCardSaved();
            }
            var createButton = new Button
            {
                Content = Words.Get(_lang, "mission_name_save"), Style = Theme.S("Ghost"), MinHeight = 26,
                Padding = new Thickness(10, 0, 10, 0), FontSize = 12, Margin = new Thickness(8, 0, 0, 0),
            };
            Chrome.Name(createButton, Words.Get(_lang, "tag_new_title"), "tag_add_create");
            createButton.Click += (s, e) => Create();
            var createHead = new StackPanel { Orientation = Orientation.Horizontal };
            createHead.Children.Add(createLabel);
            createHead.Children.Add(createButton);
            createRow.Children.Add(createHead);
            createRow.Children.Add(swatches);
            panel.Children.Add(createRow);
            panel.Children.Add(full);
            PaintSwatches();

            void Paint()
            {
                candidates.Children.Clear();
                var needle = (input.Text ?? "").Trim();
                foreach (var tag in _tags.Tags)
                {
                    if (list.Contains(tag.Id)) continue;
                    if (needle != "" && tag.Name.IndexOf(needle, StringComparison.CurrentCultureIgnoreCase) < 0) continue;
                    var id = tag.Id;
                    var chip = new Border
                    {
                        Background = Tags.Brush(tag.Color), BorderBrush = Theme.B("TapeInk"), BorderThickness = new Thickness(1),
                        Padding = new Thickness(6, 2, 6, 2), Margin = new Thickness(0, 0, 4, 4), Cursor = Cursors.Hand,
                        Child = new TextBlock { Text = tag.Name, FontSize = 12, Foreground = Theme.B("TapeInk") },
                    };
                    chip.MouseLeftButtonUp += (s, e) => AddExisting(id);
                    candidates.Children.Add(new Border { Padding = new Thickness(0, 2, 0, 0), Child = chip });
                }
                var exists = needle != "" && Tags.ByName(_tags, needle) != null;
                var canCreate = needle != "" && !exists && _tags.Tags.Count < Tags.LibraryMax;
                createRow.Visibility = canCreate ? Visibility.Visible : Visibility.Collapsed;
                full.Visibility = _tags.Tags.Count >= Tags.LibraryMax ? Visibility.Visible : Visibility.Collapsed;
                if (canCreate)
                {
                    createLabel.Text = Words.F(_lang, "tag_add_create", needle);
                    chosen = Tags.DefaultColor(_tags);
                    PaintSwatches();
                }
            }
            input.TextChanged += (s, e) => Paint();
            input.KeyDown += (s, e) =>
            {
                if (e.Key == Key.Enter) { Create(); e.Handled = true; }
            };
            input.Loaded += (s, e) => input.Focus();
            input.Focus();
            Paint();
            return panel;
        }

        /// <summary>The crossplay button keeps one label and shows its three states by appearance:
        /// outlined (off), yellow (only crossplay hosts), hazard stripes (exclude them).</summary>
        void SyncCrossButton()
        {
            _crossButton.IsChecked = _crossMode == "only";
            _crossButton.Tag = _crossMode == "exclude" ? "exclude" : null;
            var state = _crossMode == "only" ? Words.Get(_lang, "cross_only")
                : _crossMode == "exclude" ? Words.Get(_lang, "cross_exclude")
                : Words.Get(_lang, "cross_off");
            _crossButton.ToolTip = Words.Get(_lang, "cross_tip") + "\n" + Words.F(_lang, "cross_tip_now", state);
        }

        static Style CrossChipStyle() => Theme.Parse<Style>(
            "<Style xmlns='http://schemas.microsoft.com/winfx/2006/xaml/presentation'" +
            " xmlns:x='http://schemas.microsoft.com/winfx/2006/xaml' TargetType='ToggleButton'>" +
            "<Setter Property='FontFamily' Value='$Ui$'/>" +
            "<Setter Property='FontSize' Value='12'/>" +
            "<Setter Property='FontWeight' Value='SemiBold'/>" +
            "<Setter Property='Foreground' Value='$Ink$'/>" +
            "<Setter Property='Cursor' Value='Hand'/>" +
            "<Setter Property='FocusVisualStyle' Value='{x:Null}'/>" +
            "<Setter Property='Template'><Setter.Value><ControlTemplate TargetType='ToggleButton'>" +
            "<Grid>" +
            "<Border x:Name='b' Background='Transparent' BorderBrush='$Grid$' BorderThickness='1' Padding='8,0' MinHeight='34'/>" +
            "<Border x:Name='stripes' Visibility='Collapsed' Opacity='0.35' Margin='1'>" +
            "<Border.Background><LinearGradientBrush MappingMode='Absolute' StartPoint='0,0' EndPoint='10,10' SpreadMethod='Repeat'>" +
            "<GradientStop Color='$Yellow$' Offset='0'/><GradientStop Color='$Yellow$' Offset='0.5'/>" +
            "<GradientStop Color='$TapeInk$' Offset='0.5'/><GradientStop Color='$TapeInk$' Offset='1'/>" +
            "</LinearGradientBrush></Border.Background></Border>" +
            "<ContentPresenter x:Name='c' VerticalAlignment='Center' HorizontalAlignment='Center' Margin='8,0'/>" +
            "</Grid>" +
            "<ControlTemplate.Triggers>" +
            "<Trigger Property='IsKeyboardFocused' Value='True'><Setter TargetName='b' Property='BorderBrush' Value='$Blue$'/></Trigger>" +
            "<Trigger Property='Tag' Value='exclude'><Setter TargetName='stripes' Property='Visibility' Value='Visible'/>" +
            "<Setter TargetName='c' Property='Opacity' Value='0.6'/></Trigger>" +
            "<Trigger Property='IsMouseOver' Value='True'><Setter TargetName='b' Property='Background' Value='$Grid$'/>" +
            "<Setter TargetName='c' Property='Opacity' Value='1'/></Trigger>" +
            "<Trigger Property='IsChecked' Value='True'><Setter TargetName='b' Property='Background' Value='$Yellow$'/>" +
            "<Setter TargetName='b' Property='BorderBrush' Value='$Yellow$'/>" +
            "<Setter Property='Foreground' Value='$TapeInk$'/></Trigger>" +
            "</ControlTemplate.Triggers></ControlTemplate></Setter.Value></Setter></Style>");

        void DressTags()
        {
            foreach (var room in _rooms)
            {
                var key = Tags.Key(room);
                if (key == "")
                {
                    room.SetTag("", "", null, Words.Get(_lang, "tag_no_id"), false, false, true);
                    continue;
                }
                var list = Tags.HostTags(_tags, key);
                var first = list.Count > 0 ? Tags.Find(_tags, list[0]) : null;
                if (first != null)
                {
                    var more = list.Count > 1 ? "+" + (list.Count - 1).ToString(CultureInfo.InvariantCulture) : "";
                    room.SetTag(first.Name, more, Tags.Brush(first.Color), null, true, false, false);
                }
                else if (room.HostResolved)
                {
                    room.TagAddText = "＋ " + Words.Get(_lang, "tag_add_tip");
                    room.SetTag("", "", null, Words.Get(_lang, "tag_add_tip"), false, true, false);
                }
                else
                {
                    room.SetTag("", "", null, Words.Get(_lang, "tag_wait_name"), false, false, true);
                }
            }
        }

        /// <summary>After an upstream follows import succeeds: convert old presets' follow slots
        /// with the file's slot names, and delete the plugin's own old follows.json when that
        /// was the file imported.</summary>
        string FinishUpstreamImport(string[] slotNames, string importPath)
        {
            var notes = "";
            try
            {
                var presets = Presets.Load(_home);
                Presets.ResolveAll(presets, _tags, slotNames, _lang, _rooms);
                if (presets.Count > 0 || File.Exists(Presets.PathOf(_home)))
                {
                    var presetError = Presets.Save(_home, presets);
                    if (presetError != null) notes += " · " + Words.F(_lang, "tag_import_preset_failed", presetError);
                }
            }
            catch (Exception e)
            {
                notes += " · " + Words.F(_lang, "tag_import_preset_failed", e.Message);
            }
            try
            {
                var legacyPath = Tags.LegacyPathOf(_home);
                if (!string.IsNullOrEmpty(importPath) && File.Exists(legacyPath)
                    && string.Equals(Path.GetFullPath(importPath), Path.GetFullPath(legacyPath), StringComparison.OrdinalIgnoreCase))
                {
                    var deleteError = Tags.DeleteLegacy(_home);
                    if (deleteError != null) notes += " · " + Words.F(_lang, "tag_import_delete_failed", deleteError);
                }
            }
            catch (Exception e)
            {
                notes += " · " + Words.F(_lang, "tag_import_delete_failed", e.Message);
            }
            return notes;
        }

        void OnTagsChanged()
        {
            DressTags();
            UpdateFilterLabels();
            ShowRows();
        }

        /// <summary>V28: only one filter panel at a time. The manager's own menus obey the same
        /// rule, so a Popup or a ContextMenu never stacks over another.</summary>
        void CloseFloats()
        {
            if (_openPopup != null) { _openPopup.IsOpen = false; _openPopup = null; }
            if (_openMenu != null) { _openMenu.IsOpen = false; _openMenu = null; }
            CloseTagCard();
        }

        void WatchPopup(Popup popup)
        {
            if (popup == null) return;
            popup.Closed += (s, e) => { if (ReferenceEquals(_openPopup, popup)) _openPopup = null; };
        }

        /// <summary>The Join split's dropdown opens below on hover or on an arrow click. Leaving
        /// either element arms a short grace so the pointer can cross the gap into the menu.</summary>
        void ShowJoinOptions()
        {
            _joinCloseTimer.Stop();
            if (_joinOptions.IsOpen) return;
            CloseFloats();
            _openPopup = _joinOptions;
            _joinOptions.IsOpen = true;
        }

        void ArmJoinOptionsClose()
        {
            if (!_joinOptions.IsOpen) return;
            _joinCloseTimer.Stop();
            _joinCloseTimer.Start();
        }

        void WatchMenu(ContextMenu menu)
        {
            _openMenu = menu;
            menu.Closed += (s, e) => { if (ReferenceEquals(_openMenu, menu)) _openMenu = null; };
        }

        /// <summary>The planets the scan should ask for, by name in the manager's language, in a
        /// sector → planet menu: a sector's own tick box takes or leaves all its planets. As
        /// upstream, sectors and planets carry their live player counts (the warm timer keeps
        /// them fresh) and sort by them, busiest first; counts of zero sit at the bottom.</summary>
        void PickPlanets()
        {
            CloseFloats();
            var rows = Tables.Planets(_lang);
            if (rows.Count == 0)
            {
                SetStatus(Words.Get(_lang, "planet_none"));
                return;
            }
            var counts = Live.Counts();
            long Count(PlanetRow p) => counts.TryGetValue(p.Index, out var n) ? n : 0;
            var items = new List<Picker.Item>();
            foreach (var sector in rows.GroupBy(p => p.Sector ?? "")
                .Select(g => new { Key = g.Key, Rows = g.ToList(), Total = g.Sum(Count) })
                .OrderByDescending(g => g.Total)
                .ThenBy(g => g.Key, StringComparer.CurrentCulture))
            {
                foreach (var p in sector.Rows.OrderByDescending(Count).ThenBy(p => p.Name, StringComparer.CurrentCulture))
                {
                    var live = Count(p);
                    var front = Tables.FrontName(p.Front, _lang);
                    items.Add(new Picker.Item
                    {
                        Key = p.Index.ToString(CultureInfo.InvariantCulture),
                        Text = p.Name,
                        // V28: group by sector so ticking a group takes a whole sector. The note
                        // keeps the front (the chip row is not beside this menu) and adds the live
                        // player count, warm yellow when anyone is there — as upstream.
                        Note = (string.IsNullOrEmpty(front) ? "" : front + " · ")
                            + live.ToString("N0", CultureInfo.CurrentCulture),
                        Hot = live > 0,
                        Count = live,
                        Group = sector.Key,
                        On = _planets.Contains(p.Index),
                    });
                }
            }
            _openPopup = Picker.Show(_planetButton, Words.Get(_lang, "planet_pick"), Words.Get(_lang, "filter_search"),
                Words.Get(_lang, "filter_clear"), Words.Get(_lang, "filter_all"), Words.Get(_lang, "filter_invert"),
                Words.Get(_lang, "filter_empty"), items, () =>
                {
                    _planets.Clear();
                    foreach (var item in items.Where(i => i.On))
                    {
                        int index;
                        if (int.TryParse(item.Key, NumberStyles.Integer, CultureInfo.InvariantCulture, out index)) _planets.Add(index);
                    }
                    UpdateFilterLabels();
                }, grouped: true);
            WatchPopup(_openPopup);
        }

        /// <summary>The missions the current results hold, filtered here: the scan is not asked
        /// again for them, so picking one costs nothing and the list keeps its age.</summary>
        void PickMissions()
        {
            CloseFloats();
            if (_rooms.Count == 0)
            {
                SetStatus(Words.Get(_lang, "mission_none"));
                return;
            }
            var groups = _rooms.GroupBy(MissionFilterName).OrderByDescending(g => g.Count()).ThenBy(g => g.Key, StringComparer.CurrentCulture).ToList();
            var items = groups.Select(g => new Picker.Item
            {
                Key = g.Key,
                Text = g.Key,
                Note = Words.F(_lang, "mission_count", g.Count()),
                On = _missions.Contains(g.Key),
            }).ToList();
            FrameworkElement footer = null;
            var unnamed = UnknownMissions().Count();
            if (unnamed > 0)
            {
                var name = Farm(Words.F(_lang, "mission_name_btn", unnamed), "Ghost");
                name.HorizontalAlignment = HorizontalAlignment.Stretch;
                name.ToolTip = Words.Get(_lang, "mission_name_title");
                Chrome.Name(name, Words.Get(_lang, "mission_name_btn"), "mission_name_unknown");
                name.Margin = new Thickness(0);
                name.Click += (s, e) => NameMissions(_missionButton);
                footer = name;
            }
            _openPopup = Picker.Show(_missionButton, Words.Get(_lang, "mission_pick"), Words.Get(_lang, "filter_search"),
                Words.Get(_lang, "filter_clear"), Words.Get(_lang, "filter_all"), null,
                Words.Get(_lang, "filter_empty"), items, () =>
                {
                    _missions.Clear();
                    foreach (var item in items.Where(i => i.On)) _missions.Add(item.Key);
                    UpdateFilterLabels();
                    ShowRows();
                }, footer: footer, allowInvert: false);
            WatchPopup(_openPopup);
        }

        string MissionFilterName(Room room) =>
            string.IsNullOrEmpty(room.Mission) ? Words.Get(_lang, "unknown_mission") : room.Mission;

        /// <summary>V32: a mission the tables do not know gets its name from the player — asked
        /// for directly when there is one, picked from a card when there are several.</summary>
        void NameMissions(FrameworkElement anchor)
        {
            CloseFloats();
            var unknown = UnknownMissions().ToList();
            if (unknown.Count == 0) return;
            if (unknown.Count == 1)
            {
                NameMission(unknown[0].Key);
                return;
            }
            var popup = Chrome.Below(anchor);
            var rows = new StackPanel { Children = { Chrome.Title(Words.Get(_lang, "mission_name_title")) } };
            foreach (var group in unknown)
            {
                var hash = group.Key;
                var action = Chrome.Action(Words.Get(_lang, "name_action"), () =>
                {
                    popup.IsOpen = false;
                    NameMission(hash);
                });
                var label = Theme.Words(hash, 12, Theme.B("Muted"));
                label.FontFamily = Theme.Font("Mono");
                label.Margin = new Thickness(0, 0, 12, 0);
                var count = Chrome.Note(Words.F(_lang, "mission_count", group.Count()));
                count.Margin = new Thickness(0, 0, 12, 0);
                var texts = new StackPanel
                {
                    Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center,
                    Children = { label, count },
                };
                var line = new DockPanel { Margin = new Thickness(0, 8, 0, 0) };
                DockPanel.SetDock(action, Dock.Right);
                line.Children.Add(action);
                line.Children.Add(texts);
                rows.Children.Add(line);
            }
            popup.Child = Theme.Card(rows, 14);
            popup.IsOpen = true;
            _openPopup = popup;
            WatchPopup(popup);
        }

        /// <summary>One hash named: the manager's text dialog, then the file and every row that
        /// carries the hash — the filter menu included.</summary>
        void NameMission(string hash)
        {
            CloseFloats();
            var popup = new Popup
            {
                PlacementTarget = _missionButton, Placement = PlacementMode.Bottom, VerticalOffset = 6,
                StaysOpen = false, AllowsTransparency = true, PopupAnimation = PopupAnimation.None,
            };
            var input = new TextBox
            {
                Style = Theme.S("Input"), MaxLength = 60, Margin = new Thickness(0, 8, 0, 0),
            };
            Chrome.Name(input, Words.Get(_lang, "mission_name_title"), "mission_name_input");
            var save = new Button
            {
                Content = Words.Get(_lang, "mission_name_save"), Style = Theme.S("Primary"),
                MinHeight = 34, Padding = new Thickness(18, 0, 18, 0), Margin = new Thickness(8, 0, 0, 0),
            };
            Chrome.Name(save, Words.Get(_lang, "mission_name_save"), "mission_name_save");
            var cancel = new Button
            {
                Content = Words.Get(_lang, "rand_cancel"), Style = Theme.S("Ghost"),
                MinHeight = 34, Padding = new Thickness(14, 0, 14, 0),
            };
            Chrome.Name(cancel, Words.Get(_lang, "rand_cancel"), "mission_name_cancel");
            var footer = new DockPanel { Margin = new Thickness(0, 12, 0, 0) };
            DockPanel.SetDock(save, Dock.Right);
            footer.Children.Add(save);
            footer.Children.Add(cancel);
            var body = new StackPanel
            {
                Children =
                {
                    Chrome.Title(Words.Get(_lang, "mission_name_title")),
                    new TextBlock
                    {
                        Text = Words.F(_lang, "mission_name_prompt", hash), FontSize = 12,
                        Foreground = Theme.B("Muted"), TextWrapping = TextWrapping.Wrap,
                        Margin = new Thickness(0, 6, 0, 0),
                    },
                    input,
                    footer,
                },
            };
            var card = Theme.SolidCard(body, 14);
            card.Width = 360;
            popup.Child = card;

            void Done()
            {
                popup.IsOpen = false;
                var typed = input.Text != null ? input.Text.Trim() : "";
                if (typed == "")
                {
                    SetStatus(Words.Get(_lang, "mission_name_empty"));
                    return;
                }
                var error = MissionNames.Save(_home, hash, _lang, typed);
                if (error != null)
                {
                    SetStatus(Words.F(_lang, "mission_save_failed", error));
                    return;
                }
                foreach (var room in _rooms.Where(r => r.MissionHash == hash)) room.Dress(_lang);
                UpdateFilterLabels();
                ShowRows();
                SetStatus(Words.F(_lang, "mission_named", typed));
            }
            save.Click += (s, e) => Done();
            cancel.Click += (s, e) => popup.IsOpen = false;
            input.KeyDown += (s, e) =>
            {
                if (e.Key == Key.Enter) { Done(); e.Handled = true; }
                else if (e.Key == Key.Escape) { popup.IsOpen = false; e.Handled = true; }
            };
            popup.Opened += (s, e) => input.Focus();
            popup.IsOpen = true;
            _openPopup = popup;
            WatchPopup(popup);
        }

        /// <summary>The missions in hand that neither a table nor an objective named, by hash.</summary>
        IEnumerable<IGrouping<string, Room>> UnknownMissions() => _rooms
            .Where(r => r.Session && string.IsNullOrEmpty(r.Mission) && !string.IsNullOrEmpty(r.MissionHash))
            .GroupBy(r => r.MissionHash).OrderByDescending(g => g.Count());

        /// <summary>Old presets store follow slots and mission hashes; resolve them once against
        /// the current tag library and language, using the legacy follows.json slot names.</summary>
        void ResolvePresets(List<Preset> presets) =>
            Presets.ResolveAll(presets, _tags, LegacySlotNames(), _lang, _rooms);

        string[] LegacySlotNames()
        {
            try
            {
                var path = Tags.LegacyPathOf(_home);
                if (!File.Exists(path)) return null;
                var parsed = new System.Web.Script.Serialization.JavaScriptSerializer()
                    .Deserialize<Dictionary<string, object>>(File.ReadAllText(path));
                if (parsed == null || !parsed.TryGetValue("tags", out var tags) || !(tags is System.Collections.IList list)) return null;
                var names = new string[Math.Min(9, list.Count)];
                for (var i = 0; i < names.Length; i++) names[i] = list[i] != null ? Convert.ToString(list[i]) : "";
                return names;
            }
            catch
            {
                return null;
            }
        }

        /// <summary>The presets: the filters in hand saved under a name, and put back with one
        /// click. Each name has its own line, with Load and Delete beside it — a list that grows
        /// costs one line a preset, not two (the user, 2026-11-25).</summary>
        void PickPresets()
        {
            CloseFloats();
            var popup = Chrome.Below(_presetButton);
            void Paint()
            {
                var presets = Presets.Load(_home);
                ResolvePresets(presets);
                popup.Child = PresetView.Card(presets, _lang,
                    name =>
                    {
                        popup.IsOpen = false;
                        var preset = presets.Find(p => string.Equals(p.Name, name, StringComparison.CurrentCulture));
                        if (preset != null) ApplyPreset(preset);
                    },
                    name =>
                    {
                        RemovePreset(name);
                        Paint();                       // the list is drawn again, one line shorter
                    },
                    () =>
                    {
                        popup.IsOpen = false;
                        SavePreset(presets);
                    });
            }
            Paint();
            popup.IsOpen = true;
            _openPopup = popup;
            WatchPopup(popup);
        }

        /// <summary>The filters in hand, named: a name already in the list is replaced by what is
        /// in hand now, which is how a preset is changed.</summary>
        void SavePreset(List<Preset> presets)
        {
            var name = AskName(presets);
            if (string.IsNullOrEmpty(name)) return;
            var preset = CollectPreset(name);
            var same = presets.FindIndex(p => string.Equals(p.Name, name, StringComparison.CurrentCultureIgnoreCase));
            if (same >= 0) presets[same] = preset;
            else presets.Add(preset);
            var error = Presets.Save(_home, presets);
            SetStatus(error == null ? Words.F(_lang, "preset_saved", name) : Words.F(_lang, "preset_failed", error));
            UpdateFilterLabels();
        }

        /// <summary>The manager's own "type a line in" dialog when it is there (it hands one in
        /// host["ask_text"]); otherwise the next free default name, so no click is lost.</summary>
        string AskName(List<Preset> presets)
        {
            var start = Words.F(_lang, "preset_name_default", presets.Count + 1);
            if (_askText != null)
            {
                try
                {
                    var typed = _askText(Words.Get(_lang, "preset_name"), Words.Get(_lang, "preset_save_action"), start);
                    return typed == null ? null : typed.Trim();
                }
                catch
                {
                    // an older manager without the dialog: fall through to the default
                }
            }
            var index = presets.Count + 1;
            while (presets.Exists(p => string.Equals(p.Name, Words.F(_lang, "preset_name_default", index), StringComparison.CurrentCultureIgnoreCase)))
                index++;
            return Words.F(_lang, "preset_name_default", index);
        }

        Preset CollectPreset(string name) => new Preset
        {
            Name = name,
            Planets = _planets.ToList(),
            Fronts = _fronts.ToList(),
            Difficulty = _difficultyValue,
            Difficulties = _difficulties.ToList(),
            Maps = _mapSel.ToList(),
            MapExcludes = _mapEx.ToList(),
            Vars = _varSel.ToList(),
            VarExcludes = _varEx.ToList(),
            Regions = _regions.ToList(),
            Platforms = _platforms.ToList(),
            PublicOnly = _publicOnly.IsChecked == true,
            HideNoSession = _hideNoSession.IsChecked == true,
            HideFull = _hideFull.IsChecked == true,
            SosOnly = _sosOnly.IsChecked == true,
            MissionNames = _missions.ToList(),
            TagIncludes = _tagSel.ToList(),
            TagExcludes = _tagEx.ToList(),
            Cross = _crossMode,
            Sort = (int)_sort,
            SortDesc = _sortDesc,
            RandMin = _randMin,
            RandMax = _randMax,
        };

        void ApplyPreset(Preset preset)
        {
            _planets.Clear();
            foreach (var planet in preset.Planets) _planets.Add(planet);
            _fronts.Clear();
            foreach (var front in preset.Fronts) _fronts.Add(front);
            _difficultyValue = preset.Difficulty;
            _difficulty.Content = preset.Difficulty <= 0 ? Words.Get(_lang, "diff_any") : Words.F(_lang, "diff_n", preset.Difficulty);
            _difficulties.Clear();
            foreach (var diff in preset.Difficulties) _difficulties.Add(diff);
            _mapSel.Clear();
            foreach (var map in preset.Maps) _mapSel.Add(map);
            _mapEx.Clear();
            foreach (var map in preset.MapExcludes) _mapEx.Add(map);
            _varSel.Clear();
            foreach (var variant in preset.Vars) _varSel.Add(variant);
            _varEx.Clear();
            foreach (var variant in preset.VarExcludes) _varEx.Add(variant);
            _regions.Clear();
            foreach (var region in preset.Regions) _regions.Add(region);
            _platforms.Clear();
            foreach (var platform in preset.Platforms)
                if (platform == "steam" || platform == "psn" || platform == "xbox" || platform == "unknown") _platforms.Add(platform);
            _publicOnly.IsChecked = preset.PublicOnly;
            _hideNoSession.IsChecked = preset.HideNoSession;
            _hideFull.IsChecked = preset.HideFull;
            _sosOnly.IsChecked = preset.SosOnly;
            _missions.Clear();
            foreach (var name in preset.MissionNames) _missions.Add(name);
            _tagSel.Clear();
            foreach (var id in preset.TagIncludes) _tagSel.Add(id);
            _tagEx.Clear();
            foreach (var id in preset.TagExcludes) _tagEx.Add(id);
            _crossMode = preset.Cross == "only" || preset.Cross == "exclude" ? preset.Cross : "";
            _sort = (Sort)preset.Sort;
            _sortDesc = preset.SortDesc;
            _randMin = preset.RandMin;
            _randMax = preset.RandMax;
            RandomJoin.Normalize(ref _randMin, ref _randMax);
            ClampScan();
            BuildHeader();
            UpdateFilterLabels();
            SetStatus(Words.F(_lang, "preset_applied", preset.Name));
            Refresh();
        }

        void RemovePreset(string name)
        {
            var presets = Presets.Load(_home);
            presets.RemoveAll(p => string.Equals(p.Name, name, StringComparison.CurrentCultureIgnoreCase));
            var error = Presets.Save(_home, presets);
            SetStatus(error == null ? Words.F(_lang, "preset_removed", name) : Words.F(_lang, "preset_failed", error));
        }

        void UpdateFilterLabels()
        {
            _planetButton.Content = _planets.Count == 0
                ? Words.Get(_lang, "filter_planet_all")
                : Words.F(_lang, "filter_planet_n", _planets.Count);
            _frontButton.Content = AllFronts(_fronts)
                ? Words.Get(_lang, "filter_front_all")
                : Words.F(_lang, "filter_front_n", _fronts.Count);
            _scanRangeButton.Content = Words.Get(_lang, "scan_range") + " " + _scanTotal.ToString(CultureInfo.InvariantCulture)
                + (_variantExtra > 0 ? Words.F(_lang, "scan_variant_n", _variantExtra) : "");
            _missionButton.Content = _missions.Count == 0
                ? Words.Get(_lang, "filter_mission_all")
                : Words.F(_lang, "filter_mission_n", _missions.Count);
            _mapButton.Content = _mapSel.Count == 0 && _mapEx.Count == 0
                ? Words.Get(_lang, "filter_map_all")
                : Words.F(_lang, "filter_map_tri_n", _mapSel.Count, _mapEx.Count);
            _variantButton.Content = _varSel.Count == 0 && _varEx.Count == 0
                ? Words.Get(_lang, "filter_variant_all")
                : Words.F(_lang, "filter_variant_tri_n", _varSel.Count, _varEx.Count);
            _regionButton.Content = _regions.Count == 0
                ? Words.Get(_lang, "filter_region_all")
                : Words.F(_lang, "filter_region_n", _regions.Count);
            var platformCount = _crossMode == "exclude" ? 2 : _platforms.Count;
            _platformButton.Content = platformCount == 0
                ? Words.Get(_lang, "filter_platform_all")
                : Words.F(_lang, "filter_platform_n", platformCount);
            _platformButton.IsEnabled = _crossMode != "exclude";
            if (_crossMode == "exclude" && _openPopup != null && _openPopup.IsOpen && ReferenceEquals(_openPopup.PlacementTarget, _platformButton))
                _openPopup.IsOpen = false;
            _tagButton.Content = _tagSel.Count == 0 && _tagEx.Count == 0
                ? Words.Get(_lang, "filter_tag_all")
                : Words.F(_lang, "filter_tag_tri_n", _tagSel.Count, _tagEx.Count);
            SyncCrossButton();
            _difficulty.Content = _difficulties.Count == 0
                ? Words.Get(_lang, "diff_any")
                : Words.F(_lang, "filter_difficulty_n", _difficulties.Count);
        }

        void SortBy(Sort key)
        {
            if (_sort == key) _sortDesc = !_sortDesc;
            else
            {
                _sort = key;
                _sortDesc = key == Sort.Members;      // the fullest first, everything else as it reads
            }
            BuildHeader();
            ShowRows();
        }

        int Compare(Room a, Room b)
        {
            int result;
            switch (_sort)
            {
                case Sort.Planet: result = string.Compare(a.PlanetText, b.PlanetText, StringComparison.CurrentCulture); break;
                case Sort.Front: result = string.Compare(a.FrontText, b.FrontText, StringComparison.CurrentCulture); break;
                case Sort.Diff: result = a.Difficulty.CompareTo(b.Difficulty); break;
                case Sort.Members: result = a.Members.CompareTo(b.Members); break;
                case Sort.Mission: result = string.Compare(a.MissionText, b.MissionText, StringComparison.CurrentCulture); break;
                case Sort.Privacy: result = a.Privacy.CompareTo(b.Privacy); break;
                case Sort.Platform: result = string.Compare(a.PlatformText, b.PlatformText, StringComparison.CurrentCulture); break;
                case Sort.Region: result = string.Compare(a.RegionText, b.RegionText, StringComparison.CurrentCulture); break;
                case Sort.Ping: result = (a.Ping ?? int.MaxValue).CompareTo(b.Ping ?? int.MaxValue); break;
                case Sort.Host: result = string.Compare(a.HostText, b.HostText, StringComparison.CurrentCulture); break;
                default:
                {
                    var ak = a.Loadout ? long.MinValue : (a.Age < 0 ? long.MaxValue : a.Age);
                    var bk = b.Loadout ? long.MinValue : (b.Age < 0 ? long.MaxValue : b.Age);
                    result = ak.CompareTo(bk);
                    break;
                }
            }
            if (result == 0) result = string.Compare(a.PlanetText, b.PlanetText, StringComparison.CurrentCulture);
            return _sortDesc ? -result : result;
        }

        internal static bool AllFronts(HashSet<string> fronts) => fronts.Count == 0 || fronts.Count == 3;
        List<string> SelectedFronts()
        {
            var all = new[] { "Terminids", "Automatons", "Illuminate" };
            return AllFronts(_fronts) ? all.ToList() : all.Where(_fronts.Contains).ToList();
        }
        void ClampScan()
        {
            var lines = SelectedFronts().Count;
            _scanTotal = ScanSettings.Load(_home, lines);
            ScanSettings.Save(_home, _scanTotal, lines);
        }
        internal static bool MatchesFront(HashSet<string> fronts, Room room) =>
            AllFronts(fronts) || (room.Front != null && fronts.Contains(room.Front));
        bool MatchesMission(Room room) => _missions.Count == 0 || _missions.Contains(MissionFilterName(room));
        bool MatchesTags(Room room) => Tags.Matches(_tags, room, _tagSel, _tagEx);
        bool MatchesCross(Room room) => _crossMode == ""
            || (_crossMode == "only" ? room.Crossplay == "0" : room.Crossplay != "0");
        bool MatchesPlatform(Room room)
        {
            var platform = string.IsNullOrEmpty(room.Platform) ? "unknown" : room.Platform;
            if (_crossMode == "exclude") return platform == "steam" || platform == "unknown";
            return _platforms.Count == 0 || _platforms.Contains(platform);
        }
        internal static bool TriMatch<T>(IEnumerable<T> values, HashSet<T> include, HashSet<T> exclude)
        {
            if (values == null) return include.Count == 0;
            if (values.Any(exclude.Contains)) return false;
            return include.Count == 0 || values.Any(include.Contains);
        }
        bool MatchesMap(Room room) => TriMatch(room.MapTypes, _mapSel, _mapEx);
        bool MatchesVariant(Room room) => TriMatch(room.Variants, _varSel, _varEx);
        bool MatchesRegion(Room room) => _regions.Count == 0 ||
            (!string.IsNullOrEmpty(room.Region) && _regions.Contains(room.Region.Trim().ToUpperInvariant()));
        bool MatchesDifficulty(Room room) => _difficulties.Count == 0 || _difficulties.Contains(room.Difficulty);

        /// <summary>Fold a scan batch into the rows already on screen. A lobby seen twice keeps
        /// one row, keyed by its Steam lobby id, so late or overlapping batches never duplicate it.</summary>
        internal static void MergeRooms(List<Room> target, IEnumerable<Room> incoming)
        {
            var seen = new HashSet<ulong>(target.Select(r => r.Lobby));
            foreach (var room in incoming)
                if (seen.Add(room.Lobby)) target.Add(room);
        }

        /// <summary>The rows the filters leave, before sorting and before this player's room is
        /// pinned — also what the random join draws from.</summary>
        List<Room> FilteredRooms() =>
            _rooms.Where(r => MatchesFront(_fronts, r) && MatchesMission(r) && MatchesMap(r) && MatchesVariant(r) && MatchesRegion(r) && MatchesDifficulty(r)
                && MatchesTags(r) && MatchesCross(r) && MatchesPlatform(r)
                && r.MatchesToggles(_publicOnly.IsChecked == true, _hideNoSession.IsChecked == true,
                    _hideFull.IsChecked == true, _sosOnly.IsChecked == true)).ToList();

        /// <summary>The rows as the filters leave them, sorted, with this player's room pinned:
        /// what the list shows and what the count in the status bar speaks of. While a scan is
        /// running the count becomes "found so far" and leaves the progress bar untouched.</summary>
        void ShowRows(bool incremental = false)
        {
            var rooms = FilteredRooms();
            rooms.Sort(Compare);
            // V28: the room you joined stays at the top even after a refresh, and even when a
            // filter would otherwise hide it — the cached room is used when it is not in the list.
            var mine = rooms.FirstOrDefault(r => r.Lobby.ToString(CultureInfo.InvariantCulture) == _selfLobby) ?? _selfRoom;
            if (mine != null)
            {
                rooms.Remove(mine);
                rooms.Insert(0, mine);
            }
            foreach (var room in _rooms) room.IsMine = room.Lobby == mine?.Lobby;
            _list.ItemsSource = rooms;
            // the running count is not a finished scan: it replaces the status without stopping
            // the progress bar, which keeps showing the planet step it is working on. An empty
            // table mid-scan says the same thing rather than "no lobby matches".
            var running = incremental ? Words.F(_lang, "found_so_far", rooms.Count) : null;
            _empty.Text = incremental ? running
                : Words.Get(_lang, rooms.Count == 0 && _showHint ? "start_hint" : "empty");
            _empty.Visibility = rooms.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
            SyncJoin(null);
            if (incremental)
            {
                _status.Text = running;
                try { _foot?.Invoke(_status.Text, "Muted"); } catch { }
            }
            else SetFoundText(rooms.Count);
        }

        /// <summary>V28: the room you are already in has no Join button — it says so instead.</summary>
        void SyncJoin(Room room)
        {
            var mine = room != null && room.Lobby.ToString(CultureInfo.InvariantCulture) == _selfLobby;
            _join.Content = Words.Get(_lang, mine ? "you_here" : "join");
            _join.IsEnabled = room != null && !mine;
            _join.ToolTip = Words.Get(_lang, mine ? "state_joined" : "hint_wait");
        }

        /// <summary>V26: the number beside the table is the number of rows on screen, not the
        /// number Steam returned before the local filters ran.</summary>
        void SetFoundText(int count)
        {
            // a scan where every planet went unanswered is not a worldwide scan
            var text = _scannedPlanets == 0 && _skipped == 0
                ? Words.F(_lang, "found_world_ok", count)
                : _variantExtra > 0
                    ? Words.F(_lang, "found_variant", count, _scannedPlanets, _variantExtra)
                    : Words.F(_lang, "found", count, _scannedPlanets);
            if (_note != null) text += " · " + _note;
            // a planet Steam never answered is worth a word: the count misses its lobbies
            if (_skipped > 0) text += " · " + Words.F(_lang, "scan_skipped", _skipped);
            SetStatus(text);
        }

        /// <summary>Stop the scan's animations and the age clock when the window closes or the
        /// body is rebuilt for another language; the scan process in flight goes with it,
        /// and Finish learns from _closed that there is no UI left to speak to.</summary>
        internal void Stop()
        {
            _closed = true;
            StopProgress();
            _ageTimer.Stop();
            var scan = _scanProcess;
            _scanProcess = null;
            if (scan != null)
            {
                try { scan.Kill(); } catch { }
                try { scan.Dispose(); } catch { }
            }
        }

        void StopProgress()
        {
            _flowing = false;
            _progressFill.BeginAnimation(UIElement.OpacityProperty, null);
            _progressScale.BeginAnimation(ScaleTransform.ScaleXProperty, null);
            _progressShift.BeginAnimation(TranslateTransform.XProperty, null);
            _progressScale.ScaleX = 0;
            _progressShift.X = 0;
            _progressFill.Opacity = 1;
            _progressTrack.Visibility = Visibility.Collapsed;
            _progressDetail.Visibility = Visibility.Collapsed;
        }

        void SetStatus(string text)
        {
            StopProgress();
            _status.Text = text;
            try { _foot?.Invoke(text, "Muted"); } catch { }   // the manager's own status bar
        }

        /// <summary>A real counter eases the fill toward its new width — no sudden jump between
        /// scan steps. Only ScaleX changes, so the animation stays on the render thread.</summary>
        void Bar(double percent)
        {
            var from = _progressScale.ScaleX;
            var wasFlowing = _flowing;
            _flowing = false;
            _percent = Math.Max(0, Math.Min(100, percent));
            _progressFill.BeginAnimation(UIElement.OpacityProperty, null);
            _progressShift.BeginAnimation(TranslateTransform.XProperty, null);
            _progressFill.Opacity = 1;
            _progressScale.BeginAnimation(ScaleTransform.ScaleXProperty, null);
            _progressScale.ScaleX = wasFlowing ? 0 : from;
            var target = _percent / 100.0;
            if (!SystemParameters.ClientAreaAnimation)
            {
                _progressScale.ScaleX = target;
                return;
            }
            var grow = new DoubleAnimation(_progressScale.ScaleX, target, TimeSpan.FromMilliseconds(280))
            {
                EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut },
                FillBehavior = FillBehavior.HoldEnd,
            };
            _progressScale.BeginAnimation(ScaleTransform.ScaleXProperty, grow);
        }

        /// <summary>No counter: a short packet fades in at the left edge, crosses the track, and
        /// fades out at the right. It never reverses at a margin, so an unknown-length wait reads
        /// as a flow rather than a bouncing object.</summary>
        void Flow()
        {
            _flowing = true;
            _percent = -1;
            if (_progressWidth <= 0) return;               // the first layout has not happened yet
            var dash = _progressWidth * 0.24;
            _progressScale.BeginAnimation(ScaleTransform.ScaleXProperty, null);
            _progressScale.ScaleX = 0.24;
            _progressShift.BeginAnimation(TranslateTransform.XProperty, null);
            _progressShift.X = -dash;
            _progressFill.BeginAnimation(UIElement.OpacityProperty, null);
            _progressFill.Opacity = 0;
            if (!SystemParameters.ClientAreaAnimation)
            {
                _progressFill.Opacity = 0.75;
                return;
            }
            var duration = TimeSpan.FromMilliseconds(2400);
            _progressShift.BeginAnimation(TranslateTransform.XProperty, new DoubleAnimation(-dash, _progressWidth, duration)
            {
                RepeatBehavior = RepeatBehavior.Forever,
                EasingFunction = new SineEase { EasingMode = EasingMode.EaseInOut },
            });
            var fade = new DoubleAnimationUsingKeyFrames
            {
                Duration = duration, RepeatBehavior = RepeatBehavior.Forever,
            };
            fade.KeyFrames.Add(new LinearDoubleKeyFrame(0, KeyTime.FromPercent(0)));
            fade.KeyFrames.Add(new LinearDoubleKeyFrame(1, KeyTime.FromPercent(0.12)));
            fade.KeyFrames.Add(new LinearDoubleKeyFrame(1, KeyTime.FromPercent(0.84)));
            fade.KeyFrames.Add(new LinearDoubleKeyFrame(0, KeyTime.FromPercent(1)));
            _progressFill.BeginAnimation(UIElement.OpacityProperty, fade);
        }

        /// <summary>One line of stage, one line of what is actually happening. Only the planet
        /// stage has a real counter; every other stage uses a moving bar rather than inventing a
        /// percentage the scan cannot know.</summary>
        void SetProgress(string stage, int done, int total, List<int> planets, string lang)
        {
            SetProgress(stage, done, total, planets, lang, true);
        }

        /// <summary>During an incremental scan the status line carries the running "found so far"
        /// count set by ShowRows(true). A planet step must move the bar and its detail without
        /// replacing that count: all these callbacks are drained together on the UI dispatcher,
        /// so a status-setting progress step posted right after a batch would hide it immediately.</summary>
        void AdvanceProgress(string stage, int done, int total, List<int> planets, string lang)
        {
            SetProgress(stage, done, total, planets, lang, false);
        }

        void SetProgress(string stage, int done, int total, List<int> planets, string lang, bool status)
        {
            _progressTrack.Visibility = Visibility.Visible;
            _progressDetail.Visibility = Visibility.Visible;
            var percent = -1.0;
            string detail;
            switch (stage)
            {
                case "steam":
                    if (status) _status.Text = Words.Get(lang, "stage_steam");
                    detail = Words.Get(lang, "detail_steam");
                    break;
                case "scan":
                    if (status) _status.Text = Words.F(lang, "stage_scan", done, total);
                    detail = planets != null && done > 0 && done <= planets.Count && planets[done - 1] > 0
                        ? Words.F(lang, "detail_scan", Tables.Planet(planets[done - 1], lang))
                        : Words.Get(lang, "detail_scan_more");
                    if (total > 0) percent = 100.0 * done / total;
                    break;
                case "rooms":
                    if (status) _status.Text = Words.Get(lang, "stage_rooms");
                    detail = Words.Get(lang, "detail_rooms");
                    break;
                case "pings":
                    if (status) _status.Text = Words.Get(lang, "stage_pings");
                    detail = Words.Get(lang, "detail_pings");
                    break;
                case "platforms":
                    if (status) _status.Text = Words.Get(lang, "stage_platforms");
                    detail = Words.Get(lang, "detail_platforms");
                    break;
                default:
                    if (status) _status.Text = Words.Get(lang, "stage_planets");
                    detail = Words.Get(lang, "detail_planets");
                    break;
            }
            _progressDetail.Text = detail;
            if (percent >= 0) Bar(percent);
            else Flow();
            if (status) try { _foot?.Invoke(_status.Text, "Muted"); } catch { }
        }

        Filters Read()
        {
            var filters = new Filters
            {
                Difficulty = _difficultyValue,
                Difficulties = _difficulties.ToList(),
                MapTypes = _mapSel.ToList(),
                Variants = _varSel.ToList(),
                Regions = _regions.ToList(),
                PublicOnly = _publicOnly.IsChecked == true,
                HideNoSession = _hideNoSession.IsChecked == true,
                HideFull = _hideFull.IsChecked == true,
                SosOnly = _sosOnly.IsChecked == true,
            };
            // a planet named means exactly that planet; the front menu is a local row filter
            filters.Planets.AddRange(_planets);
            return filters;
        }

        static bool SteamRunning()
        {
            try { return Process.GetProcessesByName("steam").Length > 0; }
            catch { return false; }
        }

        internal void Refresh()
        {
            _pingRound++;
            if (_busy) return;
            var lang = _lang;
            // No process to scan in: a manager before Quick Deploy 0.27.0 has no run_command.
            // The table stays as it is — an old list is better than none.
            if (Helper.Launch == null)
            {
                SetStatus(Words.Get(lang, "needs_027"));
                return;
            }
            if (!SteamRunning())
            {
                _showHint = false;
                SetStatus(Words.Get(lang, "steam_not_running"));
                _empty.Text = Words.Get(lang, "steam_not_running");
                _empty.Visibility = Visibility.Visible;
                return;
            }
            _busy = true;
            _scanStopped = false;
            _refresh.IsEnabled = false;
            // a new scan empties the table; batches refill it as the scan process reads each planet
            _rooms = new List<Room>();
            _list.ItemsSource = null;
            SetProgress("steam", 0, 0, null, lang);
            _showHint = false;
            _empty.Visibility = Visibility.Collapsed;
            _variantExtra = 0;
            _skipped = 0;
            var filters = Read();
            var fronts = SelectedFronts();
            var variants = _varSel.ToList();
            // the scan reads these, not the fields: the player may edit them while it runs, and
            // a UI collection read from this thread is not safe to enumerate on another
            var pickedPlanets = _planets.ToList();
            var scanTotal = _scanTotal;
            var dispatcher = _shell.Host != null ? _shell.Host.Dispatcher : Dispatcher.CurrentDispatcher;
            Task.Run(() =>
            {
                // 1.11.0 wrote a helper program beside the settings for the scan to run from;
                // 1.12.0 does not, so drop any the older version left. Background thread: it
                // touches the disk.
                try
                {
                    foreach (var old in Directory.GetFiles(Files.Folder(_home), "HD2QD.LobbyBrowser.Helper.*.exe"))
                        try { File.Delete(old); } catch { }
                }
                catch { }
                string note = null;
                if (_closed) return Tuple.Create(new ScanResult(), note);   // the tab went before the scan
                if (pickedPlanets.Count == 0)
                {
                    var targets = Live.Pick(fronts, _home, lang, scanTotal, out note);
                    filters.Planets.AddRange(targets);
                }
                if (_closed) return Tuple.Create(new ScanResult(), note);
                // a join during the pre-scan fetch has already stopped this refresh: skip the war probe
                if (_scanStopped) return Tuple.Create<ScanResult, string>(null, note);
                var basePlanets = filters.Planets.Distinct().Take(45).ToList();
                // A variant lives on planets, not in lobby data, so its planets are named even
                // when they are not among the busiest ones picked above. This runs in the
                // background task, so the fetch is still off the window's thread.
                filters.Planets.AddRange(War.PlanetsFor(War.Effects(_home), variants));
                var planets = filters.Planets.Distinct().Take(45).ToList();
                var extra = Math.Max(0, planets.Count - basePlanets.Count);
                dispatcher.BeginInvoke((Action)(() =>
                {
                    if (_closed || _scanStopped) return;
                    _variantExtra = extra;
                    UpdateFilterLabels();
                    SetProgress("steam", 0, 0, planets, lang);
                }));
                if (_closed) return Tuple.Create(new ScanResult(), note);
                // a join during the fetches above has already stopped this refresh: no scan child
                if (_scanStopped) return Tuple.Create<ScanResult, string>(null, note);
                var result = Helper.Scan(_home, filters, lang,
                    stage => dispatcher.BeginInvoke((Action)(() => { if (!_closed && !_scanStopped) SetProgress(stage, 0, 0, planets, lang); })),
                    (done, total) => dispatcher.BeginInvoke((Action)(() => { if (!_closed && !_scanStopped) AdvanceProgress("scan", done, total, planets, lang); })),
                    (batch, planet, selfLobby, self) => dispatcher.BeginInvoke((Action)(() =>
                    {
                        if (_closed || _scanStopped) return;
                        if (!string.IsNullOrEmpty(self)) _self = self;
                        // the scan process knows only lobby data: the manager adds the table-derived
                        // map types, the planet-level variants and this language's words
                        var effects = War.Cached();
                        foreach (var room in batch)
                        {
                            if (room.MapTypes.Count == 0) room.MapTypes = Tables.MapTypes(room.MissionHash);
                            if (room.Variants.Count == 0 && effects.TryGetValue(room.Planet, out var batchVariants))
                                room.Variants = new List<string>(batchVariants);
                            room.Dress(lang);
                        }
                        var selected = (_list.SelectedItem as Room)?.Lobby;
                        MergeRooms(_rooms, batch);
                        DressTags();
                        // a batch carries the joined lobby too; keep the pinned room current
                        if (!string.IsNullOrEmpty(selfLobby))
                        {
                            _selfLobby = selfLobby;
                            var mine = _rooms.FirstOrDefault(r => r.Lobby.ToString(CultureInfo.InvariantCulture) == selfLobby);
                            if (mine != null) _selfRoom = mine;
                        }
                        ShowRows(true);
                        // re-sorting replaces ItemsSource: select the same lobby by id, not object
                        if (selected.HasValue)
                        {
                            var row = ((System.Collections.IEnumerable)_list.ItemsSource)?.Cast<Room>()
                                .FirstOrDefault(r => r.Lobby == selected.Value);
                            if (row != null) _list.SelectedItem = row;
                        }
                    })),
                    p =>
                    {
                        _scanProcess = p;         // Stop() ends this with the tab
                        if (_closed || _scanStopped) { try { p.Kill(); } catch { } }
                    },
                    updates => dispatcher.BeginInvoke((Action)(() =>
                    {
                        if (_closed || _scanStopped) return;
                        ApplyRoomUpdates(updates, lang);
                    })));
                return Tuple.Create(result, note);
            }).ContinueWith(task => dispatcher.BeginInvoke((Action)(() => Finish(task, lang))));
        }

        /// <summary>Fold incremental platform/host updates into the rows already on screen
        /// without touching the status bar or the progress bar.</summary>
        void ApplyRoomUpdates(Dictionary<string, Dictionary<string, string>> updates, string lang)
        {
            if (updates == null || updates.Count == 0) return;
            var changed = false;
            foreach (var room in _rooms)
            {
                if (!updates.TryGetValue(room.Lobby.ToString(CultureInfo.InvariantCulture), out var fields)) continue;
                var roomChanged = false;
                if (fields.TryGetValue("platform", out var platform) && (platform ?? "") != room.Platform)
                {
                    room.Platform = platform ?? "";
                    roomChanged = true;
                }
                if (fields.TryGetValue("host", out var host) && !string.IsNullOrEmpty(host) && host != room.Host)
                {
                    room.Host = host;
                    roomChanged = true;
                }
                if (fields.TryGetValue("resolved", out var resolved) && (resolved == "1" || resolved == "true") && !room.HostResolved)
                {
                    room.HostResolved = true;
                    roomChanged = true;
                }
                if (roomChanged)
                {
                    room.Dress(lang);
                    changed = true;
                }
            }
            if (!changed) return;
            var selected = (_list.SelectedItem as Room)?.Lobby;
            DressTags();
            if (_tagCard != null && _tagCard.IsOpen) PaintTagCard();
            ShowRows(true);
            if (selected.HasValue)
            {
                var row = ((System.Collections.IEnumerable)_list.ItemsSource)?.Cast<Room>()
                    .FirstOrDefault(r => r.Lobby == selected.Value);
                if (row != null) _list.SelectedItem = row;
            }
        }

        void Finish(Task<Tuple<ScanResult, string>> task, string lang)
        {
            if (!_closed) _scanProcess = null;    // the scan task has ended, nothing left to kill
            if (_closed) return;          // the page is gone: its scan was killed with it
            _busy = false;
            _refresh.IsEnabled = true;
            if (_scanStopped)
            {
                _scanStopped = false;
                // A scan cut short by the join failed or was killed; one that had already sent
                // its final line still has its metadata to fold.
                if (task.IsFaulted || task.Result.Item1 == null || task.Result.Item1.Error != null) return;
            }
            if (task.IsFaulted)
            {
                SetStatus(task.Exception != null ? task.Exception.GetBaseException().Message : "");
                return;
            }
            var result = task.Result.Item1;
            var note = task.Result.Item2;
            if (result.Error != null)
            {
                SetStatus(note == null ? result.Error : result.Error + " · " + note);
                // batches may already have filled the table: an error does not throw them away
                _empty.Text = result.Error;
                _empty.Visibility = _rooms.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
                return;
            }
            // The rows came from the batches; the final line only adds what Steam had to stay
            // open for. Never swap in result.Rooms — that would drop rows shown incrementally.
            _self = result.Self;
            _steamPings = result.SteamPings;
            _scannedPlanets = result.Planets;
            _skipped = result.Skipped;        // planets Steam never answered, said in the status
            _note = note;
            // V26/V27: map types come from the mission hash; variants are planet-level war
            // effects. Both are computed here, in the manager, so the scan process's Steam session
            // stays short and the HTTP stays out of it (Live.cs's design constraint).
            _effects = War.Cached();
            var effects = _effects;
            foreach (var room in _rooms)
            {
                // platform and host arrived in the final message, keyed by lobby id
                if (result.Platforms.TryGetValue(room.Lobby.ToString(CultureInfo.InvariantCulture), out var fields))
                {
                    if (fields.TryGetValue("platform", out var platform)) room.Platform = platform ?? "";
                    if (fields.TryGetValue("host", out var host) && string.IsNullOrEmpty(room.Host)) room.Host = host ?? "";
                }
                room.HostResolved = true;      // final line is this scan's nickname conclusion
                if (room.MapTypes.Count == 0) room.MapTypes = Tables.MapTypes(room.MissionHash);
                if (room.Variants.Count == 0 && effects.TryGetValue(room.Planet, out var variants))
                    room.Variants = new List<string>(variants);
                room.Dress(lang);
            }
            // V28: an empty reading is not a reason to forget the room we are in.
            if (!string.IsNullOrEmpty(result.SelfLobby))
            {
                _selfLobby = result.SelfLobby;
                var mine = _rooms.FirstOrDefault(r => r.Lobby.ToString(CultureInfo.InvariantCulture) == _selfLobby);
                if (mine != null) _selfRoom = mine;
            }
            DressTags();
            UpdateFilterLabels();
            ShowRows(false);
            MeasurePings(lang);
        }

        /// <summary>The ping column: each room gets an estimate from the host coordinates the
        /// lobby publishes, anchored on Steam's measured latency to that region's relay. Rooms
        /// without coordinates keep the measured regional value; regions Steam missed are probed
        /// by ICMP. The rows are sorted again after.</summary>
        void MeasurePings(string lang)
        {
            var regions = _rooms.Select(r => r.Region).Where(r => !string.IsNullOrEmpty(r)).Distinct().ToList();
            if (regions.Count == 0)
            {
                foreach (var room in _rooms) room.ShowPing();
                ShowRows();
                return;
            }
            var round = ++_pingRound;
            var dispatcher = _shell.Host != null ? _shell.Host.Dispatcher : Dispatcher.CurrentDispatcher;
            Task.Run(() => Tuple.Create(Ping.Regions(regions, _steamPings), Live.Where(_home)))
                .ContinueWith(task => dispatcher.BeginInvoke((Action)(() =>
            {
                if (round != _pingRound || task.IsFaulted) return;
                if (_closed) return;          // the page is gone: no status bar to rewrite
                var byRegion = task.Result.Item1;
                var here = task.Result.Item2;
                foreach (var room in _rooms)
                {
                    int? value;
                    var estimate = Ping.Estimate(room, _steamPings, here);
                    room.PingEstimated = estimate.HasValue;
                    room.Ping = estimate ?? (room.Region != null && byRegion.TryGetValue(room.Region.ToUpperInvariant(), out value)
                        ? value : (int?)null);
                    room.ShowPing();
                }
                ShowRows();
            })));
        }

        static bool GameRunning()
        {
            try { return Process.GetProcessesByName("helldivers2").Length > 0; }
            catch { return false; }
        }

        /// <summary>Join: one steam://joinlobby, which Steam itself turns into a launch when the
        /// game is closed — the client starts it with "+connect_lobby &lt;lobby&gt;" and the game
        /// joins as it boots, the same mechanism its own launch options use (a lobby that does
        /// not exist leaves the game at its menu, which is how players skip the intro).
        ///
        /// Starting the game first, as 1.3.0 did, makes Steam believe a game is already running:
        /// it then hands the lobby to the running-game callback, in a process that has not started
        /// its Steamworks yet, and the request is dropped. Valve's own note on the invitation flow
        /// says it plainly — closed game: "+connect_lobby" on the command line; running game:
        /// GameLobbyJoinRequested_t.</summary>
        void Join()
        {
            var room = _list.SelectedItem as Room;
            if (room == null)
            {
                SetStatus(Words.Get(_lang, "no_selection"));
                return;
            }
            JoinRoom(room);
        }

        /// <summary>One room, whichever way it was picked (a row, the random join). A closed game
        /// is started by Steam, so a scan child still holding Steamworks for the game's App ID is
        /// ended first: Steam shows that child as the running game and sends the lobby there.</summary>
        void JoinRoom(Room room)
        {
            _pingRound++;
            var url = JoinLink.Url(room.Lobby, room.HostId, _self);
            var where = room.PlanetText + " · " + room.DifficultyText;
            try
            {
                var running = GameRunning();
                SetStatus(Words.F(_lang, running ? "join_sent" : "join_launching", where));
                if (!running) StopScan();
                Process.Start(new ProcessStartInfo { FileName = url, UseShellExecute = true });
                if (!running) WatchLaunch();
            }
            catch (Exception e)
            {
                SetStatus(e.Message);
            }
        }

        /// <summary>Take the scan process in flight and end it before Steam starts the game; the
        /// scan task itself learns nothing and finishes with an empty result.</summary>
        void StopScan()
        {
            var scan = _scanProcess;
            _scanProcess = null;
            _scanStopped = true;
            if (scan == null) return;
            try { scan.Kill(); scan.WaitForExit(2000); } catch { }
        }

        /// <summary>Steam was asked to start the game and enter the lobby: say so if it never
        /// appears (not installed, Steam offline, the client refused), rather than leaving the
        /// sentence hanging.</summary>
        async void WatchLaunch()
        {
            var until = DateTime.UtcNow.AddSeconds(30);
            while (DateTime.UtcNow < until)
            {
                await Task.Delay(1000);
                if (_closed) return;          // the page is gone: no sentence to finish
                if (GameRunning()) return;
            }
            SetStatus(Words.Get(_lang, "launch_timeout"));
        }
    }
}
