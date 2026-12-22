using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Threading;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Markup;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;

[assembly: AssemblyTitle("NHL 27 Live Editor")]
[assembly: AssemblyVersion("0.1.0.0")]

static class RatingBrush {
  public static Brush B(string c) { var b = (Brush)new BrushConverter().ConvertFromString(c); b.Freeze(); return b; }
  static readonly Brush[] T = { B("#FF6B5E"), B("#F59B42"), B("#F2D24E"), B("#9BD65B"), B("#3FCB7A") };
  public static Brush Of(int v) { return T[v >= 90 ? 4 : v >= 80 ? 3 : v >= 70 ? 2 : v >= 60 ? 1 : 0]; }
}

/// One line in the editor panel.
class Line : INotifyPropertyChanged {
  public event PropertyChangedEventHandler PropertyChanged;
  readonly IEdit p; readonly Field f; readonly Action changed;
  public Line(IEdit p, Field f, Action changed) { this.p = p; this.f = f; this.changed = changed; }
  public string Label { get { return f.Label; } }
  public int Min { get { return f.Min; } }
  public int Max { get { return f.Max; } }
  public string[] Options { get { return f.Options; } }
  public int Value {
    get { return p.Want(f); }
    set {
      // A control that is still being built can push a value back; only real changes inside the range count.
      if (value < f.Min || value > f.Max) return;
      int v = value - (value - f.Add) % f.Scale; if (v == p.Want(f)) return;
      p.Set(f, v);
      changed();
    }
  }
  public string Text {
    get { return f.Scale > 1 ? Value.ToString("N0", CultureInfo.InvariantCulture) : Value.ToString(); }
    set { int v; if (int.TryParse(value.Replace(",", "").Replace("$", "").Trim(), out v) && v != Value) Value = Math.Max(f.Min, Math.Min(f.Max, v)); Raise(); }
  }
  public string Note { get { return f.Notes == null || Value < 0 ? "" : f.Notes[Value]; } }
  public Visibility NoteVis { get { return V(Note != ""); } }
  public Brush Brush { get { return f.IsRating || f.Group == "Growth" ? RatingBrush.Of(Value) : Brushes.White; } }
  public Brush LabelBrush { get { return p.Dirty(f) ? Brushes.Gold : Brushes.Gainsboro; } }
  public double BoxWidth { get { return f.Scale > 1 ? 110 : f.IsRating || f.Group == "Growth" ? 40 : 60; } }
  public Visibility SliderVis { get { return V(f.IsRating || f.Group == "Growth" || Layout.Habits.Contains(f)); } }
  public Visibility BoxVis { get { return V(f.Options == null); } }
  public Visibility ComboVis { get { return V(f.Options != null); } }
  public Visibility RowVis { get { var q = p as Player; return V(q == null || q.Shows(f)); } }
  static Visibility V(bool b) { return b ? Visibility.Visible : Visibility.Collapsed; }
  public void Raise() { var h = PropertyChanged; if (h != null) h(this, new PropertyChangedEventArgs("")); }
}

class Editor {
  public readonly Window W;
  readonly Table grid = new Table(); readonly TextBlock status, empty, note, count; readonly TextBox search, aim; readonly ComboBox kind, posBox, teamBox; readonly TabControl tabs; readonly CheckBox[] scout; readonly CheckBox chem; readonly ComboBox chemBox;
  readonly Dictionary<ulong, Player> all = new Dictionary<ulong, Player>(); readonly List<Line> lines = new List<Line>(), coachLines = new List<Line>(); List<Coach> staff = new List<Coach>();
  readonly int me = Process.GetCurrentProcess().Id;
  Game game; Player sel; IntPtr hwnd;
  string error, sort = "OVR"; bool desc = true, hot, scanEnded, placed, dirty; int pass, ticks;
  readonly Stopwatch scanClock = new Stopwatch(); DateTime nextAttach, holdStatus, drawn; double first500;
  T G<T>(string n) where T : class { return (T)W.FindName(n); }
  void Click(string n, Action a) { G<Button>(n).Click += (o, e) => a(); }

  public Editor() {
    using (var s = Assembly.GetExecutingAssembly().GetManifestResourceStream("ui.xaml")) W = (Window)XamlReader.Load(s);
    G<Border>("GridHost").Child = grid; grid.Bars(G<ScrollBar>("V"), G<ScrollBar>("H")); status = G<TextBlock>("Status"); empty = G<TextBlock>("Empty"); note = G<TextBlock>("Note"); count = G<TextBlock>("Count");
    search = G<TextBox>("Search"); aim = G<TextBox>("Aim"); kind = G<ComboBox>("Kind"); posBox = G<ComboBox>("PosBox"); teamBox = G<ComboBox>("TeamBox"); tabs = G<TabControl>("Tabs");
    kind.ItemsSource = new[] { "Skaters", "Goalies" };
    posBox.ItemsSource = new[] { "All positions", "C", "LW", "RW", "LD", "RD" };
    teamBox.ItemsSource = new[] { "All teams" }.Concat(Layout.Teams.OrderBy(t => t)).Concat(new[] { "No NHL team" }).ToArray();
    kind.SelectedIndex = posBox.SelectedIndex = teamBox.SelectedIndex = 0;
    Columns();
    kind.SelectionChanged += (o, e) => { posBox.SelectedIndex = 0; posBox.IsEnabled = kind.SelectedIndex == 0; sort = "OVR"; desc = true; Columns(); View(); };
    posBox.SelectionChanged += (o, e) => View(); teamBox.SelectionChanged += (o, e) => View(); search.TextChanged += (o, e) => View();
    grid.HeaderClick += k => { desc = k == sort ? !desc : k != "Name" && k != "Pos" && k != "Team" && k != "Pot"; sort = k; View(); };
    grid.Picked += Open;
    tabs.SelectionChanged += (o, e) => { if (e.Source == tabs) Changed(); };
    G<Grid>("TitleBar").MouseLeftButtonDown += (o, e) => { if (e.ButtonState == MouseButtonState.Pressed) W.DragMove(); };
    Click("Hide", Toggle); Click("Quit", W.Close); Click("Refresh", Scan); Click("Apply", Apply); Click("Heal", Heal); Click("ProApply", ApplyPro); Click("ProMax", MaxPro); foreach (var n in LikeBars) { var s = G<Slider>(n); var t = G<TextBlock>(n + "T"); s.ValueChanged += (o, e) => t.Text = ((int)s.Value).ToString("+0;-0;0") + "%"; } for (int i = 0; i < 5; i++) { int k = i; var s = G<Slider>(LineBars[i]); s.ValueChanged += (o, e) => LineText(k); } Click("ProReload", () => { Scan(); LoadPro(); }); Click("ProUndo", () => { Undo(); likeHold = null; LoadPro(); }); Click("UndoBtn", Undo); Click("AimGo", Aim);
    Click("Clear", () => { sel.Pending.Clear(); Changed(); });
    Click("Plus", () => Bulk(v => v + 1)); Click("Minus", () => Bulk(v => v - 1)); Click("Max", () => Bulk(v => 99));
    var pages = G<TabControl>("Pages"); pages.SelectionChanged += (o, e) => { if (e.Source != pages) return; var each = new FrameworkElement[] { G<Grid>("PlayerPage"), G<TabControl>("FranchisePage"), G<ScrollViewer>("BeAProPage") }; for (int i = 0; i < each.Length; i++) each[i].Visibility = i == pages.SelectedIndex ? Visibility.Visible : Visibility.Collapsed; if (pages.SelectedIndex == 1) { Scan(); if (G<TabControl>("FranchisePage").SelectedIndex == 1) LoadScouts(); } if (pages.SelectedIndex == 2) LoadPro(); };
    var fr = G<TabControl>("FranchisePage"); fr.SelectionChanged += (o, e) => { if (e.Source != fr) return; Scan(); if (fr.SelectedIndex == 1) LoadScouts(); };   // staff changes with every hire   // staff changes with every hire
    Click("SApply", ApplyScouts); Click("SUndo", () => { Undo(); LoadScouts(); }); Click("SClear", () => { foreach (var c in scouts) c.Pending.Clear(); ScoutChanged(); });
    Click("SBest", () => { if (scoutSel == null) return; foreach (var f in ScoutStaff.Fields.Where(f => f.Id != "HOME" && f.Id != "TYPE")) scoutSel.Set(f, 0); ScoutChanged(); });
    G<ListBox>("ScoutList").SelectionChanged += (o, e) => { int i = G<ListBox>("ScoutList").SelectedIndex; if (i >= 0 && i < scouts.Count && scouts[i] != scoutSel) ShowScout(scouts[i]); };
    Click("CApply", ApplyCoaches); Click("CUndo", Undo); Click("CClear", () => { foreach (var c in staff) c.Pending.Clear(); CoachChanged(); });
    scout = new[] { G<CheckBox>("ScoutPro"), G<CheckBox>("ScoutDraft") }; for (int i = 0; i < 2; i++) { bool draft = i == 1; scout[i].Click += (o, e) => Scout(draft); }
    chem = G<CheckBox>("Chem"); chemBox = G<ComboBox>("ChemBox"); chemBox.ItemsSource = Enumerable.Range(-6, 13).Reverse().Select(v => v.ToString("+0;-0;0")).ToList(); chemBox.SelectedIndex = 1;
    foreach (var n in new[] { "TradeA", "TradeB" }) { var c = G<ComboBox>(n); c.ItemsSource = Layout.Teams.OrderBy(t => t).ToArray(); c.SelectionChanged += (o, e) => TradeView(); }
    Click("TradeGo", Trade); Click("TradeClear", () => { tradeSel.Clear(); TradeView(); }); Click("TradeUndo", () => { Undo(); Scan(); });   // the scan brings the moved players back up to date
    chem.Click += (o, e) => Chemistry(); chemBox.SelectionChanged += (o, e) => { if (chem.IsChecked == true) Chemistry(); };
    aim.KeyDown += (o, e) => { if (e.Key == Key.Enter) { Aim(); e.Handled = true; } };
    // Enter takes over a typed number, like Tab does.
    W.PreviewKeyDown += (o, e) => { var t = e.OriginalSource as TextBox; if (e.Key == Key.Enter && t != null && t.DataContext is Line) { t.GetBindingExpression(TextBox.TextProperty).UpdateSource(); t.SelectAll(); e.Handled = true; } };
    W.Closed += (o, e) => Application.Current.Shutdown();
    W.SourceInitialized += (o, e) => { hwnd = new WindowInteropHelper(W).Handle; HwndSource.FromHwnd(hwnd).AddHook(Hook); };
    var timer = new DispatcherTimer(DispatcherPriority.Background) { Interval = TimeSpan.FromMilliseconds(50) }; timer.Tick += (o, e) => Tick(); timer.Start();
    Changed();
  }

  void Columns() {
    grid.Cols = new List<Col> {
      new Col { Head = "OVR", Sort = "OVR", Tip = "Overall", Width = 46, Rating = p => p.Ovr }, new Col { Head = "Name", Sort = "Name", Width = 170, Left = true, Text = p => p.Name },
      new Col { Head = "Age", Sort = "Age", Tip = "Age on the date in your franchise", Width = 40, Text = p => game == null || game.Today == null ? "-" : p.Age(game.Today.Value).ToString() },
      new Col { Head = "Pos", Sort = "Pos", Width = 40, Text = p => p.Pos }, new Col { Head = "Team", Sort = "Team", Width = 48, Text = p => p.Team }, new Col { Head = "#", Sort = "NO", Tip = "Jersey number", Width = 34, Text = p => p["NO"].ToString() },
      new Col { Head = "Born", Sort = "Born", Width = 46, Text = p => p["BY"].ToString() }, new Col { Head = "Potential", Sort = "Pot", Width = 136, Text = p => p.Pot }, new Col { Head = "Salary", Sort = "Salary", Width = 92, Text = p => "$" + p["SAL"].ToString("N0", CultureInfo.InvariantCulture) } };
    foreach (var f in kind.SelectedIndex == 1 ? Layout.Goalie : Layout.Skater) { var g = f; grid.Cols.Add(new Col { Head = g.Id, Sort = g.Id, Tip = g.Label, Width = 42, Rating = p => g.Get(p.Raw) }); }
    grid.Cols.Add(new Col { Head = "X-Factors", Sort = "X", Width = 420, Left = true, Text = p => p.XNames });
  }

  IComparable SortKey(Player p) {
    switch (sort) {
      case "OVR": return p.Ovr; case "Name": return p.Last + " " + p.First; case "Pos": return p.Pos; case "Team": return p.Team;
      case "Age": return -(p["BY"] * 400 + p["BM"] * 31 + p["BD"]);
      case "Born": return p["BY"] * 400 + p["BM"] * 31 + p["BD"]; case "Pot": return p["GT"] * 10 + p["GL"]; case "Salary": return p["SAL"]; case "X": return p.Fields.Count(f => f.Slot > 0 && f.Get(p.Raw) > 0) * 10 + p["T1"] + p["T2"] + p["T3"]; default: return p[sort];
    }
  }
  void View() {
    if (kind.SelectedIndex < 0 || teamBox.SelectedIndex < 0 || posBox.SelectedIndex < 0) return;
    string q = Player.Fold(search.Text.Trim()), team = (string)teamBox.SelectedItem, pos = (string)posBox.SelectedItem; bool g = kind.SelectedIndex == 1;
    if (team == "No NHL team") team = "-";
    var v = all.Values.Where(p => p.IsGoalie == g && (q == "" || p.Plain.Contains(q)) && (teamBox.SelectedIndex == 0 || p.Team == team) && (posBox.SelectedIndex == 0 || p.Pos == pos));
    var r = (desc ? v.OrderByDescending(p => SortKey(p)) : v.OrderBy(p => SortKey(p))).ThenBy(p => p.Last, StringComparer.Ordinal).ToList();
    grid.Sort = sort; grid.Desc = desc; grid.Set(r, sel);
    count.Text = r.Count.ToString("N0") + " shown"; dirty = false; drawn = DateTime.Now;
  }

  void Say(string s) { status.Text = s; holdStatus = DateTime.Now.AddSeconds(10); }

  string mode = "?"; int modeTicks;
  // Franchise Options is greyed out in Be a Pro, where none of it applies.
  void ShowMode() {
    if (game == null || modeTicks++ % 40 != 0) return; var m = game.Mode(); if (m == mode) return; mode = m;
    var pages = G<TabControl>("Pages"); var fr = (TabItem)pages.Items[1]; fr.IsEnabled = m != "Be a Pro"; fr.ToolTip = fr.IsEnabled ? null : "Not used in Be a Pro";
    if (!fr.IsEnabled && pages.SelectedIndex == 1) pages.SelectedIndex = 0; G<TextBlock>("ModeText").Text = m == null ? "No franchise or Be a Pro found" : m;
  }
  DateTime gameSeen = DateTime.Now, nextLook;
  // The editor closes with the game. The 5 seconds are for a quick restart of the game.
  void FollowGame() {
    if (DateTime.Now < nextLook) return; nextLook = DateTime.Now.AddSeconds(1);
    if (Game.Running) gameSeen = DateTime.Now; else if ((DateTime.Now - gameSeen).TotalSeconds > 5) Environment.Exit(0);   // Exit, so an open message box can't hold it up
  }
  void Tick() {
    FollowGame();
    ShowMode(); if (game != null && modeTicks % 40 == 1) KeepPro();
    int pid; Native.GetWindowThreadProcessId(Native.GetForegroundWindow(), out pid); bool front = pid == me || game != null && pid == game.Proc.Id;
    // F9 belongs to us only while the game or the editor is in front, so other programs keep theirs.
    if (front && !hot && hwnd != IntPtr.Zero) hot = Native.RegisterHotKey(hwnd, 1, 0x4000, 0x78);
    else if (!front && hot) { Native.UnregisterHotKey(hwnd, 1); hot = false; }
    if (W.Topmost != front) W.Topmost = front;
    if (game != null && !game.Alive && !game.Scanning) { game.Dispose(); game = null; scanEnded = false; all.Clear(); Open(null); View(); ShowStaff(new List<Coach>()); ScoutOff(); Say("The game was closed."); }
    if (game == null) {
      if (DateTime.Now > nextAttach) { nextAttach = DateTime.Now.AddSeconds(2); game = Game.Attach(out error); if (game != null) { Place(); Scan(); } }
      empty.Text = error ?? "Waiting for the game. Start NHL 27 from the Faceoff launcher and open your franchise.";
      if (DateTime.Now > holdStatus) status.Text = error ?? "Waiting for NHL 27";
      return;
    }
    Player h; int n = 0; while (n++ < 500 && game.Found.TryDequeue(out h)) dirty |= Take(h);
    // Show the first 500 at once; after that redraw the list at most twice a second while the rest comes in.
    if (dirty && (all.Count >= 500 || !game.Scanning) && (DateTime.Now - drawn).TotalMilliseconds > 500 && !(scanEnded && game.Found.IsEmpty)) { View(); if (first500 == 0 && all.Count >= 500) first500 = scanClock.Elapsed.TotalSeconds; }
    if (scanEnded && game.Found.IsEmpty) {
      scanEnded = false; var gone = all.Where(x => x.Value.Seen != pass).Select(x => x.Key).ToList(); bool other = gone.Count * 3 > all.Count; foreach (var k in gone) all.Remove(k);
      var real = new HashSet<Player>(Game.Real(all.Values)); foreach (var k in all.Where(x => !real.Contains(x.Value)).Select(x => x.Key).ToList()) all.Remove(k);
      // Every player moved: a save was loaded, and it may be another franchise.
      if (other && scout.Any(c => c.IsChecked == true)) { ScoutOff(); Say("A save was loaded, so full scouting is off. Turn it on again if you want it here."); }
      if (sel != null && !all.ContainsKey(sel.Addr)) { var same = all.Values.FirstOrDefault(p => p.Key == sel.Key); if (same != null) foreach (var kv in sel.Pending) same.Pending[kv.Key] = kv.Value; Open(same); }
      for (int i = 0; i < 2; i++) if (scout[i].IsChecked == true) Scout(i == 1, false);   // reports filed since the last look
      // The game may hold a lock from before the editor started, or have lost it by restarting.
      var held = game.Chemistry(); if (held != null) { chem.IsChecked = true; chemBox.SelectedIndex = 6 - held.Value; } else if (chem.IsChecked == true && all.Count > 0) Chemistry();
      ShowStaff(game.Staff); View(); Changed();
      if (G<ComboBox>("TradeA").SelectedIndex < 0 && staff.Count > 0) G<ComboBox>("TradeA").SelectedItem = Layout.Teams[staff[0].Team]; TradeView();   // always: the franchise date, and so the ages, may have moved
    }
    // Loading a save moves the players. Check a few now and then, and look again when they are gone.
    if (++ticks % 60 == 0 && !game.Scanning) {
      var probe = all.Values.Take(8).ToList();
      if (probe.Count == 0 ? ticks % 180 == 0 : probe.Count(p => { var x = game.ReadPlayer(p.Addr); return x != null && x.Key == p.Key; }) <= probe.Count / 2) Scan();
    }
    empty.Text = all.Count == 0 ? (game.Scanning ? "Looking for players..." : "No franchise players found yet. Open a franchise in the game.") : grid.Count == 0 ? "No players match." : "";
    if (DateTime.Now > holdStatus) status.Text = game.Scanning ? "Loading players: " + all.Count.ToString("N0") : all.Count.ToString("N0") + " players and " + game.Reports.Count.ToString("N0") + " scouting reports, read in " + game.LastScan.ToString("0.0") + " s";
  }
  /// True when the list has something new to show.
  bool Take(Player p) {
    Player old; p.Seen = pass;
    if (!all.TryGetValue(p.Addr, out old) || old.Key != p.Key) { all[p.Addr] = p; return true; }
    old.Seen = pass; if (old.Raw.SequenceEqual(p.Raw)) return false;
    old.Update(p.Raw); if (old == sel) Changed(); return true;
  }
  int openGroup = -1;
  void Scan() {
    if (game == null || game.Scanning || scanEnded) return; var g = game; g.Scanning = true; pass++; scanClock.Restart();
    new Thread(() => { try { g.Scan(); } finally { W.Dispatcher.BeginInvoke(new Action(() => { scanEnded = g == game; g.Scanning = false; if (G<TabControl>("Pages").SelectedIndex == 2) LoadPro(); })); } }) { IsBackground = true }.Start();
  }

  void Open(Player p) {
    int keep = tabs.SelectedIndex; sel = p; openGroup = p == null ? -1 : p.Group; lines.Clear(); tabs.Items.Clear();
    G<DockPanel>("Editor").Visibility = p == null ? Visibility.Collapsed : Visibility.Visible; G<TextBlock>("Pick").Visibility = p == null ? Visibility.Visible : Visibility.Collapsed;
    if (p == null) return;
    foreach (var tab in new[] { "Ratings", "X-Factors", "Growth", "Potential", "Profile", "Contract" }) {
      var box = new StackPanel();
      foreach (var group in p.Fields.Where(f => tab == "Ratings" ? f.IsRating : tab == "X-Factors" ? f.Partner != null : f.Group == tab).GroupBy(f => f.Group)) {
        if (group.Key != tab) box.Children.Add(new TextBlock { Text = group.Key, Foreground = (Brush)W.FindResource("Accent"), FontWeight = FontWeights.SemiBold, Margin = new Thickness(0, 8, 0, 3) });
        var part = group.Select(f => new Line(p, f, Changed)).ToList(); lines.AddRange(part);
        box.Children.Add(new ItemsControl { ItemTemplate = (DataTemplate)W.FindResource("Row"), ItemsSource = part, Focusable = false, ItemsPanel = new ItemsPanelTemplate(new FrameworkElementFactory(typeof(WrapPanel))) });
      }
      tabs.Items.Add(new TabItem { Header = tab, Content = new ScrollViewer { Content = box, VerticalScrollBarVisibility = ScrollBarVisibility.Auto, HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled, Focusable = false } });
    }
    tabs.SelectedIndex = Math.Max(0, keep); Changed(); aim.Text = p.Ovr.ToString();
  }
  void Changed() {
    if (sel != null && sel.Group != openGroup) { Open(sel); return; }   // forward <-> defense swaps the type list and potential names
    foreach (var l in lines.ToArray()) l.Raise();
    CoachChanged(); if (sel == null) return;
    G<TextBlock>("PName").Text = sel.Name;
    G<TextBlock>("PInfo").Text = sel.Pos + "   " + (sel.Team == "-" ? "No NHL team" : sel.Team) + "   #" + sel["NO"] + "   Born " + sel["BY"] + (sel.City == "" ? "" : ", " + sel.City) + "\nPotential: " + sel.Pot + (sel.XNames == "" ? "" : "\n" + sel.XNames);
    G<Border>("InjRow").Visibility = sel.Injured ? Visibility.Visible : Visibility.Collapsed; G<TextBlock>("InjText").Text = sel.Injury; G<Button>("Heal").IsEnabled = game != null;
    int now = sel.NewOvr; var o = G<TextBlock>("POvr"); o.Text = now == sel.Ovr ? now.ToString() : sel.Ovr + " > " + now; o.Foreground = RatingBrush.Of(now);
    int n = sel.Pending.Count; G<Button>("Apply").IsEnabled = n > 0 && game != null && !game.Scanning; G<Button>("Clear").IsEnabled = n > 0;
    string extra = (tabs.SelectedIndex == 2 ? "Where each rating is heading. Together these make a " + sel.NewTarget + " overall.\n" : "");
    string bad = sel.XProblem(); if (n > 0 && bad != null && sel.Pending.Keys.Any(k => sel.Field(k).Partner != null)) { note.Text = bad; G<Button>("Apply").IsEnabled = false; return; }
    bad = sel.ContractProblem() ?? sel.PosProblem(); if (bad != null) { note.Text = bad; G<Button>("Apply").IsEnabled = false; return; }
    note.Text = ((n == 0 ? "" : n + (n == 1 ? " change" : " changes") + " not applied yet. After applying, close and reopen the player's card in the game.\n") + extra).Trim();
  }
  void ScoutOff() { if (game != null) game.ForgetScouting(); foreach (var c in scout) c.IsChecked = false; CoachChanged(); }
  void Scout(bool draft, bool asked = true) {
    var box = scout[draft ? 1 : 0]; bool on = box.IsChecked == true; if (game == null) return;
    if (asked && on && MessageBox.Show(W, draft
        ? "If you turn this on and then simulate 1 day, the whole draft class stays fully scouted in this franchise: potential, strengths, grades, everything. Turning it off after that may not bring the hidden reports back.\n\nMake a separate save first if you might want them back. Turn it on?"
        : "If you turn this on and then simulate 1 day, the game keeps these reports and every player stays fully scouted. Turning it off after that may not bring the old reports back.\n\nMake a separate save first if you might want them back. Turn it on?",
      "Full scouting", MessageBoxButton.YesNo, MessageBoxImage.Warning, MessageBoxResult.No) != MessageBoxResult.Yes) { box.IsChecked = false; return; }
    string err = game.Scout(draft, on, all.Values); var info = G<TextBlock>(draft ? "DraftInfo" : "ProInfo");
    if (err != null) { if (asked) box.IsChecked = !on; Say(err); return; }
    info.Text = on ? "On: " + game.Coverage + "." : "Off."; if (asked) Say(on ? "Full scouting is on. Close and reopen the player's card in the game." : "Full scouting is off. The scouts' own reports are back.");
  }
  void Chemistry() {
    if (game == null) return; int? want = chem.IsChecked == true ? 6 - chemBox.SelectedIndex : (int?)null; if (game.Chemistry() == want) { CoachChanged(); return; }
    string err = game.HoldChemistry(want); chem.IsChecked = game.Chemistry() != null; CoachChanged();
    Say(err ?? (want == null ? "Line chemistry is the game's own again." : "Line chemistry is locked at " + chemBox.SelectedItem + ". Leave the lines screen in the game and open it again."));
  }
  /// One card per coach. Choices not applied yet survive a new scan.
  void ShowStaff(List<Coach> now) {
    foreach (var c in now) { var old = staff.FirstOrDefault(x => x.Key == c.Key); if (old != null && old != c) foreach (var kv in old.Pending) c.Pending[kv.Key] = kv.Value; }
    staff = now; coachLines.Clear(); var box = G<WrapPanel>("Staff"); box.Children.Clear();
    foreach (var coach in staff) {
      var c = coach; var part = c.Fields.Select(f => new Line(c, f, CoachChanged)).ToList(); coachLines.AddRange(part);
      var best = new Button { Content = "All A+", VerticalAlignment = VerticalAlignment.Top }; best.Click += (o, e) => { foreach (var f in c.Fields.Where(f => f.Slot < 7)) c.Set(f, 0); CoachChanged(); };
      var top = new DockPanel { Margin = new Thickness(0, 0, 8, 8) }; DockPanel.SetDock(best, Dock.Right); top.Children.Add(best);
      var who = new StackPanel(); who.Children.Add(new TextBlock { Text = c.Name, FontSize = 16, FontWeight = FontWeights.SemiBold, TextTrimming = TextTrimming.CharacterEllipsis }); who.Children.Add(new TextBlock { Text = c.Role, Foreground = (Brush)W.FindResource("Dim") }); top.Children.Add(who);
      var card = new StackPanel(); card.Children.Add(top); card.Children.Add(new ItemsControl { ItemTemplate = (DataTemplate)W.FindResource("Row"), ItemsSource = part, Focusable = false });
      box.Children.Add(new Border { Background = (Brush)W.FindResource("Panel"), Padding = new Thickness(12, 10, 4, 10), Margin = new Thickness(0, 0, 8, 8), Child = card });
    }
    CoachChanged();
  }
  void CoachChanged() {
    foreach (var l in coachLines) l.Raise();
    foreach (var c in scout) { c.IsEnabled = game != null && !game.Scanning && all.Count > 0; if (c.IsChecked != true) G<TextBlock>(c == scout[1] ? "DraftInfo" : "ProInfo").Text = c.IsEnabled ? "Off." : "Open your franchise in the game first."; }
    chem.IsEnabled = chemBox.IsEnabled = game != null && all.Count > 0; G<TextBlock>("ChemInfo").Text = !chem.IsEnabled ? "Open your franchise in the game first." : chem.IsChecked == true ? "Locked at " + chemBox.SelectedItem + "." : "Off.";
    G<TextBlock>("THead").Text = staff.Count == 0 ? "Your team has not been found yet." : "Your team: " + Layout.Teams[staff[0].Team];
    int n = staff.Sum(c => c.Pending.Count); bool undo = game != null && game.Undo.Count > 0; G<Button>("UndoBtn").IsEnabled = G<Button>("CUndo").IsEnabled = G<Button>("TradeUndo").IsEnabled = G<Button>("SUndo").IsEnabled = undo;
    G<Button>("CApply").IsEnabled = n > 0 && game != null && !game.Scanning; G<Button>("CClear").IsEnabled = n > 0;
    G<TextBlock>("CHead").Text = staff.Count == 0 ? "Your coaching staff has not been found. Open your franchise in the game, then open this tab again." : "Your coaching staff: " + Layout.Teams[staff[0].Team];
    G<TextBlock>("CNote").Text = staff.Count == 0 ? "" : (n == 0 ? "" : n + (n == 1 ? " change" : " changes") + " not applied yet. After applying, leave the Coaching Staff screen in the game and open it again.");
  }
  readonly HashSet<string> tradeSel = new HashSet<string>(); List<Pick> picks = new List<Pick>();
  int TradeTeam(int side) { var c = G<ComboBox>(side == 0 ? "TradeA" : "TradeB"); return c.SelectedItem == null ? -1 : Array.IndexOf(Layout.Teams, (string)c.SelectedItem); }
  static int TeamOf(Player p) { return p.Raw[Layout.Pre + Layout.Team]; }
  /// Both teams' players and picks, each with a box to tick. Ticks survive a new look by player and pick.
  void TradeView() {
    if (game != null && !game.Scanning) picks = game.Picks();
    for (int side = 0; side < 2; side++) {
      var box = G<StackPanel>(side == 0 ? "ListA" : "ListB"); box.Children.Clear(); int t = TradeTeam(side); if (t < 0) continue;
      Action<string> head = s => box.Children.Add(new TextBlock { Text = s, Foreground = (Brush)W.FindResource("Accent"), FontWeight = FontWeights.SemiBold, Margin = new Thickness(0, 8, 0, 3) });
      Action<string, string> item = (key, text) => { var c = new CheckBox { Content = text, IsChecked = tradeSel.Contains(key), Margin = new Thickness(0, 2, 0, 2) }; c.Click += (o, e) => { if (c.IsChecked == true) tradeSel.Add(key); else tradeSel.Remove(key); TradeChanged(); }; box.Children.Add(c); };
      var team = all.Values.Where(p => TeamOf(p) == t).OrderByDescending(p => p.Ovr).ToList();
      foreach (var g in new[] { "NHL", "AHL", "Unsigned prospects" }) {
        var part = team.Where(p => { int c = p.Raw[Layout.Pre + Layout.Club]; return g == "NHL" ? c == t : g == "AHL" ? c == Layout.Farm[t] : c != t && c != Layout.Farm[t]; }).ToList(); if (part.Count == 0) continue;
        head(g + " (" + part.Count + ")"); foreach (var p in part) item("P" + p.Key, p.Ovr + "   " + p.Pos + "   " + p.Name + (game.Today == null ? "" : ", " + p.Age(game.Today.Value)) + "   " + p.Pot + (p["YRS"] > 0 ? "   $" + p["SAL"].ToString("N0", CultureInfo.InvariantCulture) + " x " + p["YRS"] : ""));
      }
      var own = picks.Where(k => k.Owner == t && !k.Used).OrderBy(k => k.Year).ThenBy(k => k.Round).ThenBy(k => k.From).ToList();
      head(picks.Count == 0 ? "Draft picks: not found in this game yet" : "Draft picks (" + own.Count + ")"); foreach (var k in own) item("D" + k.Addr.ToString("x"), k.ToString());
    }
    TradeChanged();
  }
  void TradeChanged() {
    int a = TradeTeam(0), b = TradeTeam(1); var n = new int[2];
    foreach (var p in all.Values) if (tradeSel.Contains("P" + p.Key)) { if (TeamOf(p) == a) n[0]++; else if (TeamOf(p) == b) n[1]++; }
    foreach (var k in picks) if (tradeSel.Contains("D" + k.Addr.ToString("x"))) { if (k.Owner == a) n[0]++; else if (k.Owner == b) n[1]++; }
    bool ok = a >= 0 && b >= 0 && a != b && n[0] + n[1] > 0 && game != null && !game.Scanning; G<Button>("TradeGo").IsEnabled = ok;
    G<TextBlock>("TradeNote").Text = a < 0 || b < 0 ? "Pick two teams. Tick what each one gives. Tick only one side to move assets for nothing." : a == b ? "Pick two different teams."
      : n[0] + n[1] == 0 ? "Tick what each team gives. Tick only one side to move assets for nothing." : Layout.Teams[a] + " gives " + n[0] + ", " + Layout.Teams[b] + " gives " + n[1] + (n[0] == 0 || n[1] == 0 ? ": a free transfer." : ".");
  }
  void Trade() {
    int a = TradeTeam(0), b = TradeTeam(1); if (game == null || a < 0 || b < 0 || a == b) return;
    if (game.Scanning || scanEnded) { Say("Still loading players. Try again in a few seconds."); return; }
    var pl = all.Values.Where(p => tradeSel.Contains("P" + p.Key) && (TeamOf(p) == a || TeamOf(p) == b)).Select(p => new KeyValuePair<Player, int>(p, TeamOf(p) == a ? b : a)).ToList();
    var pk = picks.Where(k => tradeSel.Contains("D" + k.Addr.ToString("x")) && (k.Owner == a || k.Owner == b)).Select(k => new KeyValuePair<Pick, int>(k, k.Owner == a ? b : a)).ToList();
    Batch done; string err = game.Trade(pl, pk, out done);
    if (err == "MOVED") { Say("The game moved its players or picks. Reading them again; press the button once more when that is done."); Scan(); return; }
    if (err != null) { Say(err); return; }
    tradeSel.Clear(); foreach (var kv in pl) Reread(kv.Key); TradeView(); Say("Done. " + done.What);
  }
  List<ScoutStaff> scouts = new List<ScoutStaff>(); ScoutStaff scoutSel; readonly List<Line> scoutLines = new List<Line>();
  /// Reads the scouts again each time the tab opens: hires and firings change the list. Choices not applied yet stay.
  void LoadScouts() {
    var now = game == null ? new List<ScoutStaff>() : game.Scouts();
    foreach (var c in now) { var old = scouts.FirstOrDefault(x => x.Key == c.Key); if (old != null) foreach (var kv in old.Pending) c.Pending[kv.Key] = kv.Value; }
    string keep = scoutSel == null ? null : scoutSel.Key; scouts = now; scoutSel = null;
    var list = G<ListBox>("ScoutList"); list.Items.Clear(); foreach (var c in scouts) list.Items.Add(new TextBlock { Foreground = (Brush)W.FindResource("Fg"), Padding = new Thickness(4, 3, 4, 3) });
    var pick = scouts.FirstOrDefault(x => x.Key == keep) ?? scouts.FirstOrDefault(); list.SelectedIndex = scouts.IndexOf(pick); ShowScout(pick);
  }
  /// The scout's card, laid out like the game's: overall and home region, the 23 regions by family, then the evaluation abilities.
  void ShowScout(ScoutStaff c) {
    scoutSel = c; scoutLines.Clear(); var card = G<StackPanel>("ScoutCard"); card.Children.Clear();
    if (c == null) { card.Children.Add(new TextBlock { Text = game == null ? "Start the game first." : "No scouts found. Open your franchise in the game, then come back to this tab.", TextWrapping = TextWrapping.Wrap }); ScoutChanged(); return; }
    card.Children.Add(new TextBlock { Text = c.Name, FontSize = 22, FontWeight = FontWeights.SemiBold });
    card.Children.Add(new TextBlock { Text = "Age " + c.Age + "   |   Salary $" + (c.Salary / 1e6).ToString("0.000", CultureInfo.InvariantCulture) + "M", Foreground = (Brush)W.FindResource("Dim"), Margin = new Thickness(0, 0, 0, 8) });
    Func<string, IEnumerable<Field>, Border> box = (title, fs) => {
      var part = fs.Select(f => new Line(c, f, ScoutChanged)).ToList(); scoutLines.AddRange(part); var sp = new StackPanel();
      sp.Children.Add(new TextBlock { Text = title, Foreground = (Brush)W.FindResource("Accent"), FontWeight = FontWeights.SemiBold, Margin = new Thickness(0, 0, 0, 4) });
      sp.Children.Add(new ItemsControl { ItemTemplate = (DataTemplate)W.FindResource("Row"), ItemsSource = part, Focusable = false });
      return new Border { Background = (Brush)W.FindResource("Panel"), Padding = new Thickness(12, 8, 4, 8), Margin = new Thickness(0, 0, 8, 8), Child = sp, VerticalAlignment = VerticalAlignment.Top };
    };
    Action<string> head = t => card.Children.Add(new TextBlock { Text = t, FontSize = 16, FontWeight = FontWeights.SemiBold, Margin = new Thickness(0, 6, 0, 6) });
    var wrap = new WrapPanel(); foreach (var g in ScoutStaff.Fields.GroupBy(f => f.Group).Where(g => g.Key != "Evaluation abilities")) wrap.Children.Add(box(g.Key == "Scout" ? "Overall" : g.Key, g)); 
    card.Children.Add(wrap); ((Border)wrap.Children[0]).Margin = new Thickness(0, 0, 400, 8);   // overall on its own line, the regions below it
    head("Evaluation abilities"); var ab = ScoutStaff.Fields.Where(f => f.Group == "Evaluation abilities").ToList(); var two = new WrapPanel(); two.Children.Add(box("Skaters and goalies", ab.Take(9))); two.Children.Add(box("Other", ab.Skip(9))); card.Children.Add(two);
    ScoutChanged();
  }
  void ScoutChanged() {
    foreach (var l in scoutLines) l.Raise();
    var list = G<ListBox>("ScoutList"); for (int i = 0; i < scouts.Count && i < list.Items.Count; i++) { var c = scouts[i]; ((TextBlock)list.Items[i]).Text = (c.Pending.Count > 0 ? "* " : "") + c.Grade("OVR") + "   " + c.Name + "   " + ScoutStaff.Regions[c.Want(ScoutStaff.Fields[1])]; }
    int n = scouts.Sum(c => c.Pending.Count); G<Button>("SApply").IsEnabled = n > 0 && game != null; G<Button>("SClear").IsEnabled = n > 0; G<Button>("SBest").IsEnabled = scoutSel != null;
    G<Button>("SUndo").IsEnabled = game != null && game.Undo.Count > 0;
    G<TextBlock>("SNote").Text = n == 0 ? "Pick a scout on the left. Each grade opens a list from A+ to E." : n + (n == 1 ? " change" : " changes") + " not applied yet. After applying, close and reopen the scout's card in the game.";
  }
  void ApplyScouts() {
    if (game == null) return; Batch b; string err = game.Apply(scouts.Where(c => c.Pending.Count > 0).ToList(), out b);
    if (err == "MOVED") { Say("The game moved its scouts. Read them again; press Apply once more."); LoadScouts(); return; }
    if (err != null) { Say(err); return; }
    foreach (var c in scouts) c.Pending.Clear(); LoadScouts(); Say("Applied. " + b.What);
  }
  void ApplyCoaches() {
    if (game == null) return; Batch b; string err = game.Apply(staff.Where(c => c.Pending.Count > 0).ToList(), out b);
    if (err == "MOVED") { Say("The game moved its coaches. Reading them again; press Apply once more when that is done."); Scan(); CoachChanged(); return; }
    if (err != null) { Say(err); return; }
    foreach (var c in b.Coaches) { c.Pending.Clear(); game.Reread(c); } CoachChanged(); Say("Applied. " + b.What);
  }
  void Want(Field f, int v) { v = Math.Max(f.Min, Math.Min(f.Max, v)); sel.Set(f, v); }
  void Bulk(Func<int, int> to) { foreach (var f in sel.Ratings) Want(f, to(sel.Want(f))); Changed(); }
  void Aim() { int v; if (!int.TryParse(aim.Text, out v)) return; sel.AimOverall(Math.Max(40, Math.Min(99, v))); foreach (var f in sel.Ratings) Want(f, sel.Want(f)); Changed(); aim.Text = sel.NewOvr.ToString(); }

  static readonly string[] LikeBars = { "ProBrand", "ProMgmt", "ProTeam" }; int[] likePct;
  static readonly string[] LineBars = { "ProLine", "ProPP", "ProPK", "ProExt", "ProShot" };
  void LineText(int i) { var s = G<Slider>(LineBars[i]); int p = (int)s.Value; G<TextBlock>(LineBars[i] + "T").Text = !s.IsEnabled ? "" : p + "%  " + Game.LinePlace(i, p * 100); }
  int[] likeHold; ulong likeHoldAt;
  // Likeability is held at the level it had when the switch was turned on or last set here; another career or launch starts over.
  void KeepPro() {
    if (G<CheckBox>("ProKeepHealth").IsChecked == true) game.KeepPro(Game.Health, 100); if (G<CheckBox>("ProKeepEnergy").IsChecked == true) game.KeepPro(Game.Energy, 12);
    if (G<CheckBox>("ProKeepLikes").IsChecked != true) { likeHold = null; return; }
    if (likeHold == null || likeHoldAt != game.LikeAt) { likeHold = game.Likes(); likeHoldAt = game.LikeAt; } if (likeHold != null) game.KeepLikes(likeHold);
  }
  void MaxPro() {
    if (game == null) return; Batch b; string err = game.MaxPro(out b); likeHold = null; LoadPro(); G<TextBlock>("ProNote").Text = err ?? "Everything is at the top. Leave the menu and come back in the game to see it.";
  }
  void LoadPro() {
    if (game == null) return; long e = game.Pro(Game.Energy), x = game.Pro(Game.XPoints); G<Button>("ProApply").IsEnabled = e >= 0; G<Button>("ProUndo").IsEnabled = game.Undo.Count > 0;
    G<TextBox>("ProEnergy").Text = e < 0 ? "" : e.ToString(); G<TextBox>("ProXF").Text = x < 0 ? "" : x.ToString(); long hp = game.Pro(Game.Health); G<TextBox>("ProHealth").Text = hp < 0 ? "" : hp.ToString(); long t = game.Pro(Game.Traits); G<TextBox>("ProTraits").Text = t < 0 ? "" : t.ToString(); G<TextBox>("ProTraits").IsEnabled = t >= 0; long m = game.Pro(Game.Money); G<TextBox>("ProMoney").Text = m < 0 ? "" : ((int)m).ToString("N0", CultureInfo.InvariantCulture); G<TextBox>("ProMoney").IsEnabled = m >= 0;
    var likes = game.Likes(); likePct = likes == null ? null : likes.Select(Game.LikePct).ToArray();
    for (int i = 0; i < 3; i++) { var s = G<Slider>(LikeBars[i]); s.IsEnabled = likes != null; s.Value = likes == null ? 0 : likePct[i]; }
    // Rounded down, so a score just under the next line is not shown as already there.
    var lines = game.Lines(); for (int i = 0; i < 5; i++) { var s = G<Slider>(LineBars[i]); s.IsEnabled = lines != null; s.Value = lines == null ? 0 : lines[i] / 100; LineText(i); }
    G<TextBlock>("ProNote").Text = e >= 0 ? "Change a value, press Apply, then leave the menu and come back in the game." : game.Scanning || !scanEnded ? "Still reading the game... press Reload in a moment." : "No Be a Pro career found. Load your career, then press Reload.";
  }
  void ApplyPro() {
    if (game == null) return; uint e, x, hp, t = 0, m = 0; bool traits = game.Pro(Game.Traits) >= 0, money = game.Pro(Game.Money) >= 0;
    // Below the game's 2,147,483,647 limit, so money earned later still fits.
    if (money && (!uint.TryParse(G<TextBox>("ProMoney").Text.Trim().TrimStart('$').Replace(",", ""), out m) || m > 999999999)) { G<TextBlock>("ProNote").Text = "Money goes from 0 to 999,999,999."; return; }
    if (!uint.TryParse(G<TextBox>("ProEnergy").Text.Trim(), out e) || !uint.TryParse(G<TextBox>("ProXF").Text.Trim(), out x) || traits && !uint.TryParse(G<TextBox>("ProTraits").Text.Trim(), out t) || !uint.TryParse(G<TextBox>("ProHealth").Text.Trim(), out hp) || e > 12 || x > 9999 || t > 999 || hp > 100) { G<TextBlock>("ProNote").Text = "Energy goes from 0 to 12 (the game resets anything higher). Health: 0 to 100. X-Factor points: 0 to 9999. Trait points: 0 to 999."; return; }
    Batch b; string err = game.SetPro(Game.Energy, e, "Energy", out b) ?? game.SetPro(Game.Health, hp, "Health", out b) ?? game.SetPro(Game.XPoints, x, "X-Factor points", out b) ?? (traits ? game.SetPro(Game.Traits, t, "Trait points", out b) : null) ?? (money ? game.SetPro(Game.Money, m, "Money", out b) : null);
    // Bars that were not moved keep their exact value.
    var likes = likePct == null ? null : game.Likes(); if (err == null && likes != null) err = game.SetLikes(likes.Select((v, i) => { int p = (int)G<Slider>(LikeBars[i]).Value; return p == likePct[i] ? v : Game.LikeFromPct(p); }).ToArray(), out b);
    var lines = game.Lines(); if (err == null && lines != null) err = game.SetLines(lines.Select((v, i) => { int p = (int)G<Slider>(LineBars[i]).Value; return G<Slider>(LineBars[i]).IsEnabled && p != v / 100 ? p * 100 : v; }).ToArray(), out b);
    likeHold = null; LoadPro(); G<TextBlock>("ProNote").Text = err ?? "Applied. Leave the menu and come back in the game to see it.";
  }
  void Heal() {
    if (game == null || sel == null) return; Batch b; string err = game.Heal(sel, out b);
    if (err == "MOVED") { Say("The game moved its players. Reading them again; press Heal once more when that is done."); Scan(); return; }
    if (err != null) { Say(err); return; }
    Reread(sel); Say("Healed. " + sel.Name + " is back after the next simulated day.");
  }
  void Apply() {
    if (game == null) return; if (game.Scanning || scanEnded) { Say("Still loading players. Try again in a few seconds."); return; } Batch b; string err = game.Apply(sel, out b);
    if (err == "MOVED") { Say("The game moved its players. Reading them again; press Apply once more when that is done."); Scan(); Changed(); return; }
    if (err != null) { Say(err); return; }
    sel.Pending.Clear(); Reread(sel); Say("Applied. " + b.What + (b.Reports.Count == 0 ? "  (no scouting report, so the card may not show the new numbers)" : ""));
  }
  void Undo() { if (game == null) return; Batch b; string err = game.UndoLast(out b); if (err != null) { Say(err); return; } Player p; foreach (var c in staff) game.Reread(c); CoachChanged(); if (b.P != null && all.TryGetValue(b.P.Addr, out p)) Reread(p); Say("Undone. " + b.What); }
  void Reread(Player p) { var n = game.ReadPlayer(p.Addr); if (n != null) p.Update(n.Raw); View(); Changed(); }

  /// Puts the window over the game, once.
  void Place() {
    Native.RECT r; var w = game.Proc.MainWindowHandle;
    if (placed || hwnd == IntPtr.Zero || w == IntPtr.Zero || !Native.GetWindowRect(w, out r) || r.R - r.L < 600) return; placed = true;
    var m = PresentationSource.FromVisual(W).CompositionTarget.TransformToDevice; int cw = Math.Min(r.R - r.L - 40, (int)(1240 * m.M11)), ch = Math.Min(r.B - r.T - 60, (int)(760 * m.M22));
    Native.SetWindowPos(hwnd, IntPtr.Zero, (r.L + r.R - cw) / 2, (r.T + r.B - ch) / 2, cw, ch, 0x14);
  }
  void Toggle() {
    if (W.IsVisible) { W.Hide(); if (game != null) Native.SetForegroundWindow(game.Proc.MainWindowHandle); return; }
    if (game != null) Place(); W.Show(); W.Activate(); Native.SetForegroundWindow(hwnd); Scan(); Changed();   // a sim may have changed ratings meanwhile
  }
  IntPtr Hook(IntPtr w, int msg, IntPtr wp, IntPtr lp, ref bool handled) { if (msg == 0x312) { handled = true; Toggle(); } return IntPtr.Zero; }

  /// Pictures of the remaining player tabs, one after the other.
  void FrTab(Action<string> shot, string png, int i) {
    var fr = G<TabControl>("FranchisePage"); if (i >= fr.Items.Count) { G<TabControl>("Pages").SelectedIndex = 0; CheckTab(shot, png, 2); return; }
    fr.SelectedIndex = i; W.Dispatcher.BeginInvoke(DispatcherPriority.ApplicationIdle, new Action(() => { shot(Path.ChangeExtension(png, "fr" + i + ".png")); FrTab(shot, png, i + 1); }));
  }
  void CheckTab(Action<string> shot, string png, int i) {
    if (i >= tabs.Items.Count) { Application.Current.Shutdown(); return; }
    tabs.SelectedIndex = i; W.Dispatcher.BeginInvoke(DispatcherPriority.ApplicationIdle, new Action(() => { shot(Path.ChangeExtension(png, "tab" + i + ".png")); CheckTab(shot, png, i + 1); }));
  }
  /// Read-only self-check against the running game: NHL27LiveEditor.exe --check out.txt out.png
  public void Check(string txt, string png) {
    var sw = Stopwatch.StartNew(); double worst = 0, last = 0; int picked = 0; string trace = "";
    var beat = new DispatcherTimer(DispatcherPriority.Background) { Interval = TimeSpan.FromMilliseconds(15) };
    beat.Tick += (o, e) => { double n = sw.Elapsed.TotalMilliseconds; if (all.Count > 0 && picked == 0) worst = Math.Max(worst, n - last); if (all.Count > 0 && picked == 0 && n - last > 60) trace += " " + (n - last).ToString("0") + "ms@" + all.Count; last = n; }; beat.Start();
    var t = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(300) };
    t.Tick += (o, e) => {
      if (game == null || game.Scanning || scanEnded || all.Count == 0) { if (sw.Elapsed.TotalSeconds > 60) { File.WriteAllText(txt, "nothing found; " + status.Text); Application.Current.Shutdown(); } return; }
      if (picked++ == 0) { Open(all.Values.First(p => p.Name == "Connor McDavid")); View(); return; }
      t.Stop(); int rep = -1; System.Collections.Concurrent.ConcurrentBag<ulong> bag; if (game.Reports.TryGetValue(sel.Index, out bag)) foreach (var r in bag) rep = game.Read(r + 24, 1)[0];
      int wra = sel["WRA"]; sel.AimOverall(90); int aimed = sel.NewOvr, touched = sel.Pending.Count; sel.Pending.Clear(); sel.Pending["WRA"] = 98; Changed();
      File.WriteAllLines(txt, new[] {
        "players " + all.Count + ", goalies " + all.Values.Count(p => p.IsGoalie) + ", reports " + game.Reports.Count,
        "first 500 after " + first500.ToString("0.00") + " s, all after " + game.LastScan.ToString("0.00") + " s, " + (game.Bytes / 1e9).ToString("0.0") + " GB",
        "longest UI pause while loading " + worst.ToString("0") + " ms; pauses over 60 ms:" + trace,
        "McDavid wrist accuracy " + wra + ", report " + rep + ", overall " + sel.Ovr + "; aim 90 -> " + aimed + " by moving " + touched + " ratings; wrist 98 -> overall " + sel.NewOvr,
        "staff " + string.Join(" | ", staff.Select(c => c.Role + " " + c.Name + ": " + string.Join(" ", c.Fields.Select(f => f.Options[c.Get(f)])))),
        "same index twice: " + string.Join(", ", all.Values.GroupBy(p => p.Index).Where(g => g.Count() > 1).Select(g => string.Join("/", g.Select(p => p.Name)))) });
      Action<string> shot = file => {
        var rt = new RenderTargetBitmap((int)W.ActualWidth, (int)W.ActualHeight, 96, 96, PixelFormats.Pbgra32); rt.Render((Visual)W.Content);
        var en = new PngBitmapEncoder(); en.Frames.Add(BitmapFrame.Create(rt)); using (var f = File.Create(file)) en.Save(f); };
      W.Dispatcher.BeginInvoke(DispatcherPriority.ApplicationIdle, new Action(() => { shot(png); foreach (var c in scout) c.IsEnabled = true; G<TabControl>("Pages").SelectedIndex = 1; FrTab(shot, png, 0); }));
    };
    t.Start();
  }
}

static class Program {
  [STAThread] static void Main(string[] a) {
    if (!Game.Running) { MessageBox.Show("Start NHL 27 first, then open the live editor.", "NHL 27 Live Editor"); return; }
    bool first;
    using (new Mutex(true, "NHL27LiveEditor", out first)) {
      if (!first) { MessageBox.Show("The live editor is already running. Press F9 in the game to show it.", "NHL 27 Live Editor"); return; }
      var app = new Application { ShutdownMode = ShutdownMode.OnExplicitShutdown }; app.DispatcherUnhandledException += (o, e) => { e.Handled = true; MessageBox.Show(e.Exception.Message, "NHL 27 Live Editor"); };
      var ed = new Editor(); if (a.Length == 3 && a[0] == "--check") ed.Check(a[1], a[2]); app.Run(ed.W);
    }
  }
}
