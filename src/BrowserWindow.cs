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
        const string Hd2Runtime = "https://github.com/SkyeShade/HD2Runtime";
        const string Filediver = "https://github.com/xypwn/filediver";
        const string PluginRepo = "https://github.com/ahe-meow/hd2qd-lobbybrowser";
        const string AuthorQq = "https://qm.qq.com/q/n3kmlnv2so";
        static bool _aboutShown;                 // one auto-open per process, the first open

        enum Sort { Planet, Front, Diff, Members, Mission, Privacy, Platform, Region, Ping, Host, Age }

        // the table's columns, in the same stars in the header and in every row
        // the front column carries the variant names under the front, so it needs room
        static readonly double[] Columns = { 1.25, 1.3, 0.6, 0.58, 1.25, 0.55, 0.5, 0.55, 0.36, 0.62, 0.85, 0.55, 0.48 };
        static readonly string[] Heads = { "col_planet", "col_front", "col_diff", "col_members", "col_mission", "col_priv", "col_platform", "col_region", "col_sos", "col_ping", "col_host", "col_follow", "col_age" };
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
        readonly Button _regionButton;
        readonly Button _followButton;
        readonly Button _crossButton;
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
        readonly HashSet<string> _missions = new HashSet<string>();     // by mission hash
        readonly HashSet<string> _missionEx = new HashSet<string>();    // excluded mission hashes
        readonly HashSet<int> _mapSel = new HashSet<int>();             // V26/V27: contains-any
        readonly HashSet<int> _mapEx = new HashSet<int>();              // excluded map types
        readonly HashSet<string> _varSel = new HashSet<string>();       // V27: contains-any
        readonly HashSet<string> _varEx = new HashSet<string>();        // excluded variants
        readonly HashSet<string> _regions = new HashSet<string>();      // upstream: region codes
        readonly HashSet<int> _difficulties = new HashSet<int>();       // V28: 0 = any
        FollowBook _follows = new FollowBook();                          // V34: tag slots + host ids
        readonly HashSet<int> _followSel = new HashSet<int>();          // selected tag slots
        readonly HashSet<int> _followEx = new HashSet<int>();           // excluded tag slots
        string _crossMode = "";                                          // V35: "", "only", "exclude"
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
            _follows = Follows.Load(_home);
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
            _regionButton = Farm(Words.Get(lang, "filter_region_all"), "Ghost");
            _regionButton.ToolTip = Words.Get(lang, "region_tip");
            _regionButton.Click += (s, e) => PickRegions();
            _followButton = Farm(Words.Get(lang, "filter_follow_all"), "Ghost");
            _followButton.ToolTip = Words.Get(lang, "tip_follows");
            _followButton.Click += (s, e) => PickFollows();
            _crossButton = Farm(Words.Get(lang, "filter_cross_all"), "Ghost");
            _crossButton.ToolTip = Words.Get(lang, "cross_tip");
            _crossButton.Click += (s, e) => PickCross();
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
            bar.Children.Add(_regionButton);
            bar.Children.Add(_followButton);
            bar.Children.Add(_crossButton);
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
            // the first open of the process says who wrote this; later opens stay quiet
            if (!_aboutShown)
            {
                _aboutShown = true;
                Root.Loaded += (s, e) => Root.Dispatcher.BeginInvoke(new Action(PickAbout), DispatcherPriority.ApplicationIdle);
            }

            BuildHeader();
            UpdateFilterLabels();
            _showHint = true;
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
        }

        /// <summary>A click on the Follow button inside a row: the button lives in the row's
        /// template, so the event bubbles to the list and the room comes from its DataContext.</summary>
        void OnRowButtonClick(object sender, RoutedEventArgs e)
        {
            var button = FindButton(e.OriginalSource);
            if (button == null || !Equals(button.Tag, "follow") || !(button.DataContext is Room room)) return;
            e.Handled = true;
            PickFollowTag(room, button);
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
                        // V34: Follow while unfollowed, the tag number once followed, a dash when
                        // the host has no stable id. The click is routed to the page's handler.
                        xaml += "<Grid Grid.Column='11' Margin='0,0,10,0' VerticalAlignment='Center'>" +
                                "<Button Tag='follow' Content='{Binding FollowText}' ToolTip='{Binding FollowTip}'" +
                                " Foreground='{Binding Foreground, RelativeSource={RelativeSource AncestorType=ListBoxItem}}'" +
                                " Cursor='Hand' FontSize='12' MinHeight='22' Padding='7,0'>" +
                                "<Button.Style><Style TargetType='Button'>" +
                                "<Setter Property='Template'><Setter.Value><ControlTemplate TargetType='Button'>" +
                                "<Border x:Name='b' Background='Transparent' BorderBrush='$Grid$' BorderThickness='1' Padding='{TemplateBinding Padding}'>" +
                                "<ContentPresenter VerticalAlignment='Center' HorizontalAlignment='Center'/>" +
                                "</Border><ControlTemplate.Triggers>" +
                                "<Trigger Property='IsMouseOver' Value='True'><Setter TargetName='b' Property='Background' Value='$Grid$'/>" +
                                "<Setter TargetName='b' Property='BorderBrush' Value='$Muted$'/></Trigger>" +
                                "<Trigger Property='IsKeyboardFocused' Value='True'><Setter TargetName='b' Property='BorderBrush' Value='$Blue$'/></Trigger>" +
                                "</ControlTemplate.Triggers></ControlTemplate></Setter.Value></Setter>" +
                                "<Style.Triggers><DataTrigger Binding='{Binding FollowButton}' Value='False'>" +
                                "<Setter Property='Visibility' Value='Collapsed'/></DataTrigger></Style.Triggers>" +
                                "</Style></Button.Style></Button>" +
                                "<TextBlock Text='{Binding FollowText}' ToolTip='{Binding FollowTip}' FontSize='12' VerticalAlignment='Center'" +
                                " Foreground='{Binding Foreground, RelativeSource={RelativeSource AncestorType=ListBoxItem}}'>" +
                                "<TextBlock.Style><Style TargetType='TextBlock'>" +
                                "<Setter Property='Visibility' Value='Visible'/>" +
                                "<Style.Triggers><DataTrigger Binding='{Binding FollowButton}' Value='True'>" +
                                "<Setter Property='Visibility' Value='Collapsed'/></DataTrigger></Style.Triggers>" +
                                "</Style></TextBlock.Style></TextBlock></Grid>";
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
                        Text = Words.Get(_lang, "about_upstream_detail"), FontSize = 12,
                        Foreground = Theme.B("Muted"), TextWrapping = TextWrapping.Wrap,
                        Margin = new Thickness(0, 6, 0, 0),
                    },
                    Lead("about_bili_label", Bilibili, "about_bili_open"),
                    Lead("about_repo_label", Upstream, "about_repo_open"),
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
                Style = Theme.S("Range"), Minimum = 0, Maximum = 60, Value = min,
                IsSnapToTickEnabled = true, TickFrequency = 1, Width = 150,
                VerticalAlignment = VerticalAlignment.Center,
            };
            var maxSlider = new Slider
            {
                Style = Theme.S("Range"), Minimum = 0, Maximum = 60, Value = max,
                IsSnapToTickEnabled = true, TickFrequency = 1, Width = 150,
                VerticalAlignment = VerticalAlignment.Center,
            };
            DockPanel Row(string label, Slider slider, TextBlock value)
            {
                var row = new DockPanel { Margin = new Thickness(0, 6, 0, 0) };
                DockPanel.SetDock(value, Dock.Right);
                row.Children.Add(value);
                row.Children.Add(new TextBlock
                {
                    Text = label, FontSize = 12, Foreground = Theme.B("Muted"),
                    Margin = new Thickness(0, 0, 10, 0), VerticalAlignment = VerticalAlignment.Center,
                });
                row.Children.Add(slider);
                return row;
            }
            void Sync()
            {
                var lo = (int)minSlider.Value;
                var hi = (int)maxSlider.Value;
                RandomJoin.Normalize(ref lo, ref hi);
                _randMin = lo;
                _randMax = hi;
                if (minSlider.Value != lo) minSlider.Value = lo;
                if (maxSlider.Value != hi) maxSlider.Value = hi;
                minValue.Text = lo.ToString(CultureInfo.InvariantCulture);
                maxValue.Text = hi.ToString(CultureInfo.InvariantCulture);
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
                    Row(Words.Get(_lang, "rand_min"), minSlider, minValue),
                    Row(Words.Get(_lang, "rand_max"), maxSlider, maxValue),
                    new TextBlock
                    {
                        Text = Words.Get(_lang, "rand_tip"), FontSize = 12,
                        Foreground = Theme.B("Muted"), TextWrapping = TextWrapping.Wrap,
                        Margin = new Thickness(0, 10, 0, 0),
                    },
                    count,
                    footer,
                },
            };
            var card = Theme.SolidCard(body, 14);
            card.Width = 360;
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

        /// <summary>V34: follow tags as a tri-state tick list; the footer opens follows.json.</summary>
        void PickFollows()
        {
            CloseFloats();
            _follows = Follows.Load(_home);
            DressFollows();
            var items = Enumerable.Range(0, Follows.TagCount)
                .Where(i => !string.IsNullOrEmpty(_follows.Tags[i]))
                .Select(i => new Picker.Item
                {
                    Key = i.ToString(CultureInfo.InvariantCulture),
                    Text = _follows.Tags[i],
                    Note = Words.F(_lang, "follow_count", _follows.Ids.Values.Count(v => v == i)),
                    State = _followSel.Contains(i) ? 1 : _followEx.Contains(i) ? 2 : 0,
                }).ToList();
            var open = Farm(Words.Get(_lang, "follows_open"), "Ghost");
            open.Margin = new Thickness(0);
            open.HorizontalAlignment = HorizontalAlignment.Stretch;
            Chrome.Name(open, Words.Get(_lang, "follows_open"), "follows_open");
            open.Click += (s, e) =>
            {
                var error = Follows.Open(_home);
                if (error != null) SetStatus(error);
            };
            _openPopup = Picker.Show(_followButton, Words.Get(_lang, "follows_btn"), Words.Get(_lang, "filter_search"),
                Words.Get(_lang, "filter_clear"), Words.Get(_lang, "filter_all"), Words.Get(_lang, "filter_invert"),
                Words.Get(_lang, "tag_none"), items, () =>
                {
                    _followSel.Clear();
                    _followEx.Clear();
                    foreach (var item in items)
                    {
                        int slot;
                        if (!int.TryParse(item.Key, NumberStyles.Integer, CultureInfo.InvariantCulture, out slot)) continue;
                        if (item.State == 1) _followSel.Add(slot);
                        else if (item.State == 2) _followEx.Add(slot);
                    }
                    UpdateFilterLabels();
                    ShowRows();
                }, triState: true, filterExclude: Words.Get(_lang, "filter_exclude"), footer: open);
            WatchPopup(_openPopup);
        }

        /// <summary>V34: pick or create one of nine tag slots for a host, or unfollow it.</summary>
        void PickFollowTag(Room room, FrameworkElement anchor)
        {
            CloseFloats();
            _follows = Follows.Load(_home);
            DressFollows();
            var key = Follows.Key(room);
            if (key == "") return;
            var popup = Chrome.Below(anchor);
            var hostLine = (string.IsNullOrEmpty(room.Host) ? key : room.Host) + " · " + key;

            void Assign(int slot)
            {
                _follows.Ids[key] = slot;
                var error = Follows.Save(_home, _follows);
                if (error != null) { SetStatus(Words.F(_lang, "preset_failed", error)); return; }
                popup.IsOpen = false;
                OnFollowsChanged();
            }

            void ShowSlots()
            {
                var body = new StackPanel();
                body.Children.Add(Chrome.Title(Words.Get(_lang, "tag_title")));
                body.Children.Add(new TextBlock
                {
                    Text = hostLine, FontSize = 12, Foreground = Theme.B("Muted"),
                    TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 6, 0, 0),
                });
                for (var i = 0; i < Follows.TagCount; i++)
                {
                    var slot = i;
                    var name = _follows.Tags[slot] ?? "";
                    var row = new Grid { Margin = new Thickness(0, 4, 0, 0) };
                    row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
                    row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
                    var pick = new Button
                    {
                        Style = Theme.S("Ghost"), MinHeight = 32, Padding = new Thickness(8, 0, 8, 0),
                        HorizontalContentAlignment = HorizontalAlignment.Stretch, Margin = new Thickness(0),
                        Content = new TextBlock
                        {
                            Text = (slot + 1) + "  " + (name != "" ? name : Words.Get(_lang, "tag_empty")),
                            FontSize = 12, Foreground = name != "" ? Theme.B("Ink") : Theme.B("Muted"),
                            VerticalAlignment = VerticalAlignment.Center, TextTrimming = TextTrimming.CharacterEllipsis,
                        },
                        ToolTip = name != "" ? Words.Get(_lang, "tag_title") : Words.Get(_lang, "tag_new_prompt"),
                    };
                    Chrome.Name(pick, name != "" ? name : Words.Get(_lang, "tag_empty"), "follow_slot_" + (slot + 1));
                    pick.Click += (s, e) => { if (name != "") Assign(slot); else ShowName(slot); };
                    row.Children.Add(pick);
                    if (name != "")
                    {
                        var remove = new Button
                        {
                            Content = "✕", Style = Theme.S("Ghost"), MinHeight = 32, Width = 30,
                            Padding = new Thickness(0), Margin = new Thickness(6, 0, 0, 0), FontSize = 12,
                            ToolTip = Words.Get(_lang, "tag_delete"),
                        };
                        Chrome.Name(remove, Words.Get(_lang, "tag_delete"), "follow_tag_delete_" + (slot + 1));
                        remove.Click += (s, e) => ShowDelete(slot);
                        Grid.SetColumn(remove, 1);
                        row.Children.Add(remove);
                    }
                    body.Children.Add(row);
                }
                var footer = new DockPanel { Margin = new Thickness(0, 12, 0, 0) };
                var close = new Button
                {
                    Content = Words.Get(_lang, "tag_close"), Style = Theme.S("Ghost"),
                    MinHeight = 32, Padding = new Thickness(12, 0, 12, 0), Margin = new Thickness(0),
                };
                Chrome.Name(close, Words.Get(_lang, "tag_close"), "follow_close");
                close.Click += (s, e) => popup.IsOpen = false;
                DockPanel.SetDock(close, Dock.Right);
                footer.Children.Add(close);
                if (Follows.TagOf(_follows, key) >= 0)
                {
                    var unfollow = new Button
                    {
                        Content = Words.Get(_lang, "tag_unfollow"), Style = Theme.S("Ghost"),
                        MinHeight = 32, Padding = new Thickness(12, 0, 12, 0), Margin = new Thickness(0),
                    };
                    Chrome.Name(unfollow, Words.Get(_lang, "tag_unfollow"), "follow_unfollow");
                    unfollow.Click += (s, e) =>
                    {
                        _follows.Ids.Remove(key);
                        var error = Follows.Save(_home, _follows);
                        if (error != null) { SetStatus(Words.F(_lang, "preset_failed", error)); return; }
                        popup.IsOpen = false;
                        OnFollowsChanged();
                    };
                    footer.Children.Add(unfollow);
                }
                body.Children.Add(footer);
                var card = Theme.SolidCard(body, 14);
                card.Width = 330;
                popup.Child = card;
            }

            void ShowName(int slot)
            {
                var input = new TextBox
                {
                    Style = Theme.S("Input"), MaxLength = Follows.TagNameMax,
                    Margin = new Thickness(0, 8, 0, 0), Tag = Words.Get(_lang, "tag_new_prompt"),
                };
                Chrome.Name(input, Words.Get(_lang, "tag_new_prompt"), "follow_tag_name");
                var save = new Button
                {
                    Content = Words.Get(_lang, "mission_name_save"), Style = Theme.S("Primary"),
                    MinHeight = 32, Padding = new Thickness(14, 0, 14, 0), Margin = new Thickness(0),
                };
                Chrome.Name(save, Words.Get(_lang, "mission_name_save"), "follow_tag_save");
                var cancel = new Button
                {
                    Content = Words.Get(_lang, "rand_cancel"), Style = Theme.S("Ghost"),
                    MinHeight = 32, Padding = new Thickness(12, 0, 12, 0), Margin = new Thickness(0),
                };
                Chrome.Name(cancel, Words.Get(_lang, "rand_cancel"), "follow_tag_cancel");
                void Commit()
                {
                    var typed = (input.Text ?? "").Trim();
                    if (typed.Length > Follows.TagNameMax) typed = typed.Substring(0, Follows.TagNameMax);
                    if (typed == "") { SetStatus(Words.Get(_lang, "tag_name_empty")); return; }
                    var oldTag = _follows.Tags[slot];
                    var oldSlot = Follows.TagOf(_follows, key);
                    _follows.Tags[slot] = typed;
                    _follows.Ids[key] = slot;
                    var error = Follows.Save(_home, _follows);
                    if (error != null)
                    {
                        _follows.Tags[slot] = oldTag;
                        if (oldSlot >= 0) _follows.Ids[key] = oldSlot; else _follows.Ids.Remove(key);
                        SetStatus(Words.F(_lang, "preset_failed", error));
                        return;
                    }
                    popup.IsOpen = false;
                    OnFollowsChanged();
                }
                save.Click += (s, e) => Commit();
                cancel.Click += (s, e) => ShowSlots();
                input.KeyDown += (s, e) =>
                {
                    if (e.Key == Key.Enter) { Commit(); e.Handled = true; }
                    else if (e.Key == Key.Escape) { ShowSlots(); e.Handled = true; }
                };
                var footer = new DockPanel { Margin = new Thickness(0, 12, 0, 0) };
                DockPanel.SetDock(save, Dock.Right);
                footer.Children.Add(save);
                footer.Children.Add(cancel);
                var body = new StackPanel
                {
                    Children =
                    {
                        Chrome.Title(Words.Get(_lang, "tag_new_title")),
                        new TextBlock
                        {
                            Text = hostLine, FontSize = 12, Foreground = Theme.B("Muted"),
                            TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 6, 0, 0),
                        },
                        input, footer,
                    },
                };
                var card = Theme.SolidCard(body, 14);
                card.Width = 330;
                popup.Child = card;
                input.Loaded += (s, e) => input.Focus();
                input.Focus();
            }

            void ShowDelete(int slot)
            {
                var name = _follows.Tags[slot] ?? "";
                var cancel = new Button
                {
                    Content = Words.Get(_lang, "rand_cancel"), Style = Theme.S("Ghost"),
                    MinHeight = 32, Padding = new Thickness(12, 0, 12, 0), Margin = new Thickness(0),
                };
                Chrome.Name(cancel, Words.Get(_lang, "rand_cancel"), "follow_delete_cancel");
                cancel.Click += (s, e) => ShowSlots();
                var delete = new Button
                {
                    Content = Words.Get(_lang, "tag_delete"), Style = Theme.S("Ghost"),
                    MinHeight = 32, Padding = new Thickness(12, 0, 12, 0), Margin = new Thickness(8, 0, 0, 0),
                };
                Chrome.Name(delete, Words.Get(_lang, "tag_delete"), "follow_delete_confirm");
                delete.Click += (s, e) =>
                {
                    _follows.Tags[slot] = "";
                    foreach (var id in _follows.Ids.Where(p => p.Value == slot).Select(p => p.Key).ToList())
                        _follows.Ids.Remove(id);
                    _followSel.Remove(slot);
                    _followEx.Remove(slot);
                    var error = Follows.Save(_home, _follows);
                    if (error != null) { SetStatus(Words.F(_lang, "preset_failed", error)); return; }
                    OnFollowsChanged();
                    ShowSlots();
                };
                var footer = new DockPanel { Margin = new Thickness(0, 12, 0, 0) };
                DockPanel.SetDock(delete, Dock.Right);
                footer.Children.Add(delete);
                footer.Children.Add(cancel);
                var body = new StackPanel
                {
                    Children =
                    {
                        Chrome.Title(Words.Get(_lang, "tag_delete_title")),
                        new TextBlock
                        {
                            Text = Words.F(_lang, "tag_delete_confirm", (slot + 1) + ". " + name),
                            FontSize = 12, Foreground = Theme.B("Muted"),
                            TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 6, 0, 0),
                        },
                        footer,
                    },
                };
                var card = Theme.SolidCard(body, 14);
                card.Width = 330;
                popup.Child = card;
            }

            ShowSlots();
            popup.IsOpen = true;
            _openPopup = popup;
            WatchPopup(popup);
        }

        /// <summary>V35: crossplay-enabled hosts — only them, or hide them; off by default.</summary>
        void PickCross()
        {
            CloseFloats();
            var popup = Chrome.Below(_crossButton);
            var body = new StackPanel { Width = 330 };
            body.Children.Add(Chrome.Title(Words.Get(_lang, "cross_pick")));
            body.Children.Add(new TextBlock
            {
                Text = Words.Get(_lang, "cross_tip"), FontSize = 12, Foreground = Theme.B("Muted"),
                TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 6, 0, 0),
            });
            var options = new StackPanel { Margin = new Thickness(0, 10, 0, 0) };
            void Choose(string mode)
            {
                _crossMode = mode;
                popup.IsOpen = false;
                UpdateFilterLabels();
                ShowRows();
            }
            ToggleButton Option(string mode, string label)
            {
                var toggle = new ToggleButton
                {
                    Content = label, Style = Theme.S("ToggleChip"), IsChecked = _crossMode == mode,
                    FontSize = 12, HorizontalAlignment = HorizontalAlignment.Stretch,
                    Margin = new Thickness(0, 0, 0, 6), Padding = new Thickness(10, 0, 10, 0),
                };
                Chrome.Name(toggle, label, "cross_" + mode);
                toggle.Checked += (s, e) => Choose(mode);
                toggle.Unchecked += (s, e) => { if (_crossMode == mode) Choose(""); };
                return toggle;
            }
            options.Children.Add(Option("only", Words.Get(_lang, "cross_only")));
            options.Children.Add(Option("exclude", Words.Get(_lang, "cross_exclude")));
            body.Children.Add(options);
            var card = Theme.SolidCard(body, 14);
            popup.Child = card;
            popup.IsOpen = true;
            _openPopup = popup;
            WatchPopup(popup);
        }

        void DressFollows()
        {
            foreach (var room in _rooms)
            {
                var key = Follows.Key(room);
                if (key == "")
                {
                    room.SetFollow("—", false, null);
                    continue;
                }
                var slot = Follows.TagOf(_follows, key);
                if (slot >= 0) room.SetFollow((slot + 1).ToString(CultureInfo.InvariantCulture), true, _follows.Tags[slot]);
                else room.SetFollow(Words.Get(_lang, "follow"), true, null);
            }
        }

        void OnFollowsChanged()
        {
            DressFollows();
            UpdateFilterLabels();
            ShowRows();
        }

        /// <summary>V28: only one filter panel at a time. The manager's own menus obey the same
        /// rule, so a Popup or a ContextMenu never stacks over another.</summary>
        void CloseFloats()
        {
            if (_openPopup != null) { _openPopup.IsOpen = false; _openPopup = null; }
            if (_openMenu != null) { _openMenu.IsOpen = false; _openMenu = null; }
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
            var groups = _rooms.GroupBy(r => r.MissionHash ?? "").OrderByDescending(g => g.Count()).ToList();
            var items = groups.Select(g => new Picker.Item
            {
                Key = g.Key,
                Text = string.IsNullOrEmpty(g.First().Mission) ? Words.Get(_lang, "unknown_mission") : g.First().Mission,
                Note = Words.F(_lang, "mission_count", g.Count()),
                State = _missions.Contains(g.Key) ? 1 : _missionEx.Contains(g.Key) ? 2 : 0,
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
                Words.Get(_lang, "filter_clear"), Words.Get(_lang, "filter_all"), Words.Get(_lang, "filter_invert"),
                Words.Get(_lang, "filter_empty"), items, () =>
                {
                    _missions.Clear();
                    _missionEx.Clear();
                    foreach (var item in items)
                    {
                        if (item.State == 1) _missions.Add(item.Key);
                        else if (item.State == 2) _missionEx.Add(item.Key);
                    }
                    UpdateFilterLabels();
                    ShowRows();
                }, triState: true, filterExclude: Words.Get(_lang, "filter_exclude"), footer: footer);
            WatchPopup(_openPopup);
        }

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
            PublicOnly = _publicOnly.IsChecked == true,
            HideNoSession = _hideNoSession.IsChecked == true,
            HideFull = _hideFull.IsChecked == true,
            SosOnly = _sosOnly.IsChecked == true,
            Missions = _missions.ToList(),
            MissionExcludes = _missionEx.ToList(),
            FollowTags = _followSel.ToList(),
            FollowTagExcludes = _followEx.ToList(),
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
            _publicOnly.IsChecked = preset.PublicOnly;
            _hideNoSession.IsChecked = preset.HideNoSession;
            _hideFull.IsChecked = preset.HideFull;
            _sosOnly.IsChecked = preset.SosOnly;
            _missions.Clear();
            foreach (var hash in preset.Missions) _missions.Add(hash);
            _missionEx.Clear();
            foreach (var hash in preset.MissionExcludes) _missionEx.Add(hash);
            _followSel.Clear();
            foreach (var slot in preset.FollowTags) _followSel.Add(slot);
            _followEx.Clear();
            foreach (var slot in preset.FollowTagExcludes) _followEx.Add(slot);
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
            _missionButton.Content = _missions.Count == 0 && _missionEx.Count == 0
                ? Words.Get(_lang, "filter_mission_all")
                : Words.F(_lang, "filter_mission_tri_n", _missions.Count, _missionEx.Count);
            _mapButton.Content = _mapSel.Count == 0 && _mapEx.Count == 0
                ? Words.Get(_lang, "filter_map_all")
                : Words.F(_lang, "filter_map_tri_n", _mapSel.Count, _mapEx.Count);
            _variantButton.Content = _varSel.Count == 0 && _varEx.Count == 0
                ? Words.Get(_lang, "filter_variant_all")
                : Words.F(_lang, "filter_variant_tri_n", _varSel.Count, _varEx.Count);
            _regionButton.Content = _regions.Count == 0
                ? Words.Get(_lang, "filter_region_all")
                : Words.F(_lang, "filter_region_n", _regions.Count);
            _followButton.Content = _followSel.Count == 0 && _followEx.Count == 0
                ? Words.Get(_lang, "filter_follow_all")
                : Words.F(_lang, "filter_follow_tri_n", _followSel.Count, _followEx.Count);
            _crossButton.Content = _crossMode == "only" ? Words.Get(_lang, "filter_cross_only")
                : _crossMode == "exclude" ? Words.Get(_lang, "filter_cross_exclude")
                : Words.Get(_lang, "filter_cross_all");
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
                default: result = (a.Age < 0 ? long.MaxValue : a.Age).CompareTo(b.Age < 0 ? long.MaxValue : b.Age); break;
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
        bool MatchesMission(Room room) => TriMatch(new[] { room.MissionHash ?? "" }, _missions, _missionEx);
        bool MatchesFollow(Room room) => Follows.Matches(_follows, room, _followSel, _followEx);
        bool MatchesCross(Room room) => _crossMode == ""
            || (_crossMode == "only" ? room.Crossplay == "0" : room.Crossplay != "0");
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
                && MatchesFollow(r) && MatchesCross(r)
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
                        DressFollows();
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
                    });
                return Tuple.Create(result, note);
            }).ContinueWith(task => dispatcher.BeginInvoke((Action)(() => Finish(task, lang))));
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
            _missions.RemoveWhere(hash => _rooms.All(r => (r.MissionHash ?? "") != hash));
            _missionEx.RemoveWhere(hash => _rooms.All(r => (r.MissionHash ?? "") != hash));
            DressFollows();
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
