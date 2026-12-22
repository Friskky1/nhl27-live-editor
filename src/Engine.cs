using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;

static class Native {
  [StructLayout(LayoutKind.Sequential)] public struct MBI { public ulong Base, AllocBase; public uint AllocProtect, Pad1; public ulong Size; public uint State, Protect, Type, Pad2; }
  [StructLayout(LayoutKind.Sequential)] public struct RECT { public int L, T, R, B; }
  [DllImport("kernel32", SetLastError = true)] public static extern IntPtr OpenProcess(uint access, bool inherit, int pid);
  [DllImport("kernel32")] public static extern bool CloseHandle(IntPtr h);
  [DllImport("kernel32")] public static extern UIntPtr VirtualQueryEx(IntPtr h, UIntPtr addr, out MBI m, UIntPtr len);
  [DllImport("kernel32")] public static extern unsafe bool ReadProcessMemory(IntPtr h, UIntPtr addr, byte* buf, UIntPtr n, out UIntPtr got);
  [DllImport("kernel32")] public static extern bool WriteProcessMemory(IntPtr h, UIntPtr addr, byte[] buf, UIntPtr n, out UIntPtr put);
  [DllImport("kernel32")] public static extern UIntPtr VirtualAllocEx(IntPtr h, UIntPtr addr, UIntPtr n, uint type, uint protect);
  [DllImport("ntdll")] public static extern int NtSuspendProcess(IntPtr h);
  [DllImport("ntdll")] public static extern int NtResumeProcess(IntPtr h);
  [DllImport("user32")] public static extern bool RegisterHotKey(IntPtr w, int id, uint mod, uint vk);
  [DllImport("user32")] public static extern bool UnregisterHotKey(IntPtr w, int id);
  [DllImport("user32")] public static extern IntPtr GetForegroundWindow();
  [DllImport("user32")] public static extern bool SetForegroundWindow(IntPtr w);
  [DllImport("user32")] public static extern uint GetWindowThreadProcessId(IntPtr w, out int pid);
  [DllImport("user32")] public static extern bool GetWindowRect(IntPtr w, out RECT r);
  [DllImport("user32")] public static extern bool SetWindowPos(IntPtr w, IntPtr after, int x, int y, int cx, int cy, uint flags);
}

/// One editable value. Offsets count from the first letter of the surname in the player record.
class Field {
  public string Id, Label, Group; public int[] At; public int Next = -1, Rep = -1, Size = 1, Scale = 1, Add, Min, Max; public string[] Options; public int[] Codes;   // Codes: lowest game number for each option, or the exact one
  public bool Exact; public string[] Notes; public Field Partner; public int Slot, Season;   // Season: contract year of a clause, 1 = the current one
  public bool IsRating { get { return Next >= 0; } }
  public int Raw(byte[] b, int at) { int o = Layout.Pre + at; return Size == 4 ? BitConverter.ToInt32(b, o) : Size == 2 ? b[o] | b[o + 1] << 8 : b[o]; }
  public int Get(byte[] b) { int r = Raw(b, At[0]); return Codes == null ? r * Scale + Add : Exact ? Array.IndexOf(Codes, r) : Array.FindLastIndex(Codes, c => c <= r); }
  public string Say(int from, int to) { return (Group.StartsWith("X-F") ? Group + " " : "") + Label + " " + One(from) + " > " + One(to); }
  string One(int v) { return Options != null && v >= 0 && v < Options.Length ? Options[v] : v.ToString(); }
  public int ToRaw(int shown) { return Codes == null ? (shown - Add) / Scale : Codes[shown]; }
}

static class Layout {
  public const int Pre = 70, Len = 992;              // a record is read from surname-70
  public const ulong Ptr = 0x1074e2efa0; public const int PtrAt = 383;
  public const int Index = 75, Team = 366, Club = 217, Pos = 363, Pos2 = 364, Style = 426;   // Club: where he plays now: his team, its AHL club, or 255
  public static readonly int[] Ovr = { 398, 440, 477 };
  public static readonly string[] Teams = "ANA WPG BOS BUF CGY CAR CHI COL CBJ DAL DET EDM FLA LAK MIN MTL NSH NJD NYI NYR OTT PHI UTA PIT STL SJS TBL TOR VAN WSH VGK SEA".Split(' ');
  public static readonly int[] Farm = { 53, 47, 50, 51, 56, 37, 52, 39, 38, 58, 40, 33, 36, 49, 44, 45, 48, 61, 35, 41, 34, 46, 60, 62, 55, 54, 57, 59, 32, 43, 42, 63 };   // AHL team number of each NHL team
  public static readonly Field[] Skater, Goalie, Common, SkaterX, GoalieX, SkaterGrow, GoalieGrow;
  // The game's own skaters use 0-14; generated ones reach 15.
  public static readonly Field[] Habits = { Bias("SPB", "Shoot / pass bias", 563, 15, "0 = shooter, 15 = passer"), Bias("PCB", "Pass / carry bias", 544, 14, "0 = moves the puck, 14 = carries it"), Bias("ODB", "Defense / offense bias", 542, 14, "0 = stays back, 14 = joins the attack") };
  static Field Bias(string id, string label, int at, int max, string note) { return new Field { Id=id, Label=label, Group="Profile", At=new[]{at}, Max=max, Notes=Enumerable.Repeat(note, max + 1).ToArray() }; }
  // Numbers and order from the game's own PLAYERSTYLE list. Goalies are left out: their type changes nothing the editor can show.
  public static readonly Field[] Type = { PT("Grinder,Playmaker,Sniper,Power Forward,Two-Way Forward,Enforcer", 5), PT("Defensive Defenseman,Offensive Defenseman,Enforcer,Two-Way Defenseman", 1) };
  static Field PT(string names, int first) { var n = names.Split(','); return new Field { Id="PT", Label="Player type", Group="Profile", At=new[]{Style}, Max=n.Length - 1, Options=n, Codes=Enumerable.Range(first, n.Length).ToArray(), Exact=true }; }
  // A signed extension that starts when the current deal ends.
  public static readonly Field[] Signed = { new Field { Id="EYR", Label="Extension years", Group="Contract", At=new[]{278}, Min=1, Max=8 }, new Field { Id="ESA", Label="Extension ($ per year)", Group="Contract", At=new[]{101}, Size=2, Scale=5000, Max=30000000 } };
  // One clause and one number of blocked teams for each contract year. An extension's years follow straight after the current deal.
  public const int Status = 268, Extension = 278, Talks = 279;   // status 0 = under contract; talks above 0 = the game offers an extension
  public static readonly Field[] Clauses = Enumerable.Range(1, 10).SelectMany(y => new[] {
    new Field { Id="C" + y, Label="Year " + y + " clause", Group="Contract", At=new[]{245 + y}, Max=4, Season=y, Codes=new[]{0,1,2,3,4}, Exact=true, Options=new[]{"None","Limited no-trade","No-move + limited no-trade","Full no-trade","No-move"},
      Notes=new[]{"","Can block trades to some teams","Can't be sent down, can block some teams","Can't be traded without his OK","Can't be traded or sent down without his OK"} },
    new Field { Id="N" + y, Label="Year " + y + " blocked teams", Group="Contract", At=new[]{255 + y}, Max=32, Season=y } }).ToArray();
  public static readonly Field[][] Potential;   // forwards, defense, goalies
  // Pos (S+363) is the kind: 0 C, 1 LW, 2 RW, 3 D, 4 G. Pos2 (S+364) is the exact spot; S+365 a second one, 255 = none. Hand S+285: 0 left, 1 right (goalies: the catching hand).
  public static readonly Field[] Position = {
    new Field { Id="POS", Label="Position", Group="Profile", At=new[]{Pos2}, Max=4, Options=new[]{"C","LW","RW","LD","RD"}, Codes=new[]{0,1,2,3,4}, Exact=true },
    new Field { Id="POS2", Label="Second position", Group="Profile", At=new[]{365}, Max=5, Options=new[]{"None","C","LW","RW","LD","RD"}, Codes=new[]{255,0,1,2,3,4}, Exact=true } };
  public static readonly Field Hand = new Field { Id="HAND", Label="Shoots (goalies: catches)", Group="Profile", At=new[]{285}, Max=1, Options=new[]{"Left","Right"}, Codes=new[]{0,1}, Exact=true };

  static Field R(string id, string label, string group, int a, int b, int next, int rep) {
    return new Field { Id = id, Label = label, Group = group, At = new[] { a, b }, Next = next, Rep = rep, Min = 30, Max = 99 };
  }
  static Layout() {
    var s = new List<Field> {   // order matters: it is the order of the numbers in Weights.cs
      R("AGG","Aggressiveness","Physical",393,436,403,2), R("AGI","Agility","Skating",394,437,404,3), R("DUR","Durability","Physical",395,438,405,9),
      R("END","Endurance","Skating",396,439,406,10), R("PAS","Passing","Puck skills",399,441,408,15), R("POI","Poise","Senses",400,442,409,16), R("SPD","Speed","Skating",402,444,411,21) };
    string[] n = { "ACC|Acceleration|Skating|1","BAL|Balance|Skating|4","CHK|Body Checking|Physical|5","DAW|Def. Awareness|Defense|6","DEK|Deking|Puck skills|7","DIS|Discipline|Senses|8",
      "FO|Faceoffs|Defense|11","FGT|Fighting|Physical|12","HND|Hand-Eye|Puck skills|13","OAW|Off. Awareness|Senses|14","PUC|Puck Control|Puck skills|17","BLK|Shot Blocking|Defense|18",
      "SLA|Slap Shot Accuracy|Shooting|19","SLP|Slap Shot Power|Shooting|20","STK|Stick Checking|Defense|22","STR|Strength|Physical|23","WRA|Wrist Shot Accuracy|Shooting|24","WRP|Wrist Shot Power|Shooting|25" };
    for (int k = 0; k < 18; k++) { var p = n[k].Split('|'); s.Add(R(p[0], p[1], p[2], 485 + k, 564 + k, 503 + k, int.Parse(p[3]))); }
    Skater = s.ToArray();
    Goalie = new[] {
      R("AGG","Aggressiveness","Positioning",393,436,403,1), R("AGI","Agility","Movement",394,437,404,2), R("DUR","Durability","Physical",395,438,405,5), R("END","Endurance","Physical",396,439,406,6),
      R("PAS","Passing","Puck play",399,441,408,10), R("POI","Poise","Mental",400,442,409,11), R("SPD","Speed","Movement",402,444,411,16), R("5H","Five Hole","Saves",485,539,500,7),
      R("BRK","Breakaway","Mental",486,540,501,4), R("GSH","Glove Side High","Saves",488,542,503,8), R("GSL","Glove Side Low","Saves",489,543,504,9), R("PKC","Poke Check","Puck play",491,544,505,12),
      R("ANG","Angles","Positioning",492,545,506,3), R("PPF","Puck Playing Freq.","Puck play",493,546,507,13), R("REB","Rebound Control","Puck play",494,547,508,14), R("REC","Shot Recovery","Movement",495,548,509,15),
      R("SSH","Stick Side High","Saves",496,549,510,17), R("SSL","Stick Side Low","Saves",497,550,511,18), R("VIS","Vision","Mental",498,551,512,19) };
    Common = new[] {
      new Field { Id="NO", Label="Jersey number", Group="Profile", At=new[]{308}, Min=1, Max=99 },
      new Field { Id="HT", Label="Height (inches)", Group="Profile", At=new[]{287}, Add=54, Min=60, Max=85 },
      new Field { Id="WT", Label="Weight (lb)", Group="Profile", At=new[]{377}, Add=120, Min=140, Max=290 },
      new Field { Id="BD", Label="Birth day", Group="Profile", At=new[]{241}, Add=1, Min=1, Max=31 },
      new Field { Id="BM", Label="Birth month", Group="Profile", At=new[]{242}, Add=1, Min=1, Max=12 },
      new Field { Id="BY", Label="Birth year", Group="Profile", At=new[]{244}, Add=1900, Min=1975, Max=2016 },
      new Field { Id="SAL", Label="Salary ($ per year)", Group="Contract", At=new[]{95}, Size=2, Scale=5000, Min=0, Max=30000000 },
      new Field { Id="YRS", Label="Years left", Group="Contract", At=new[]{267}, Min=0, Max=8 } };
    Potential = new[] { "Top 6,Top 9,Bottom 6,AHL Top 6,AHL Bottom 6,AHL 4th Line,AHL Extra,AHL Other", "Top 4,Top 6,7th D,AHL Top 2,AHL Top 4,AHL Top 6,AHL 7th D,AHL Other", "Starter,Fringe Starter,Backup,AHL Starter,AHL Fringe,AHL Backup,AHL Extra,AHL Other" }.Select(x => new[] {
      new Field { Id="GT", Label="Potential", Group="Potential", At=new[]{416}, Max=9, Options=("Franchise,Elite," + x).Split(',') },
      // The game stores 0-5: 0 shows as High, 1-3 as Medium, 4-5 as Low.
      new Field { Id="GL", Label="Accuracy", Group="Potential", At=new[]{413}, Max=2, Options=new[]{"High","Med","Low"}, Codes=new[]{0,1,4} } }).ToArray();
    Func<Field[], Field[]> grow = a => a.Select(f => new Field { Id="G_" + f.Id, Label=f.Label, Group="Growth", At=new[]{f.Next}, Min=30, Max=99 }).ToArray(); SkaterGrow = grow(Skater); GoalieGrow = grow(Goalie);
    SkaterX = Slot(1, 691, 703, XF.Skater).Concat(Slot(2, 695, 707, XF.Skater)).Concat(Slot(3, 699, 711, XF.Skater)).ToArray();
    GoalieX = Slot(1, 559, 571, XF.Goalie).Concat(Slot(2, 563, 575, XF.Goalie)).Concat(Slot(3, 567, 579, XF.Goalie)).ToArray();
  }
  static Field[] Slot(int n, int ability, int tier, string[] list) {
    var rows = new[] { "-1|None|" }.Concat(list.OrderBy(x => x.Split('|')[1], StringComparer.Ordinal)).Select(x => x.Split('|')).ToArray(); string g = "X-Factor " + n;
    var a = new Field { Id="X" + n, Label="X-Factor", Group=g, At=new[]{ability}, Size=4, Max=rows.Length - 1, Options=rows.Select(x => x[1]).ToArray(), Codes=rows.Select(x => int.Parse(x[0])).ToArray(), Exact=true, Notes=rows.Select(x => x[2]).ToArray(), Slot=n };
    var t = new Field { Id="T" + n, Label="Tier", Group=g, At=new[]{tier}, Size=4, Max=3, Options=new[]{"None","Specialist","All-Star","Elite"}, Codes=new[]{0,1,2,3}, Exact=true, Partner=a }; a.Partner = t;
    return new[] { a, t };
  }
}

/// The game's own X-Factor numbers. Checked against the holders EA lists for NHL 27 (One T and Unstoppable by elimination).
static class XF {
  public static readonly string[] Skater = {
    "0|Wheels|Extra speed and acceleration at top speed", "1|Elite Edges|Quicker in tight turns and direction changes", "2|Second Wind|Gets energy back when exhausted", "3|Rocket|Harder, more accurate slap shots",
    "4|Quick Release|Faster release that catches goalies unready", "5|One T|Harder, more accurate one-timers", "6|Pressure+|Shots build more pressure", "7|Backhand Beauty|Better backhand shots and passes",
    "8|Send It|Passes give the receiver a burst of speed", "9|Tape to Tape|Harder, more accurate passes", "11|Ankle Breaker|Speed boost after beating a man with a deke", "12|Big Rig|Stronger puck protection and net drives",
    "13|Unstoppable|Stronger reverse hits, harder to push off the puck", "15|Big Tipper|Better screens and deflections", "16|Quick Draw|Faster, stronger faceoff wins", "17|Born Leader|Hits, blocks and shots give the team energy",
    "18|Truculence|Punishing shoulder checks", "19|Spark Plug|Hits give pressure and a speed boost", "21|Hipster|Punishing hip checks", "22|Stick Em Up|Better poke checks and stick work",
    "23|Quick Pick|Cuts off and picks up more passes", "24|No Contest|Wins puck battles and leaves with speed", "25|Warrior|Shrugs off hits and blocked shots" };
  public static readonly string[] Goalie = { "26|Post to Post|Faster, better cross-crease saves", "27|Sponge|Fewer rebounds, quicker covers", "28|Dialed In|Gets better with every save in a row", "29|Show Stopper|Better reflex saves, sees through screens", "30|Recharge|Tires less, big saves give the team energy" };
}

interface IEdit { int Want(Field f); void Set(Field f, int v); bool Dirty(Field f); }

class Player : IEdit {
  public ulong Addr; public byte[] Raw; public string Key; public int Seen, Rank;   // Rank: place in the draft class, 0 = not in it
  public readonly Dictionary<string, int> Pending = new Dictionary<string, int>();
  public int Index { get { return BitConverter.ToInt32(Raw, Layout.Pre + Layout.Index); } }
  public string First { get; private set; } public string Last { get; private set; } public string Name { get; private set; } public string Plain { get; private set; } public string City { get; private set; }
  public bool IsGoalie { get { return B(Layout.Pos) == 4; } }
  public string Pos { get { return IsGoalie ? "G" : "C LW RW LD RD G".Split(' ')[Math.Min((int)B(Layout.Pos2), 5)]; } }
  public string Team { get { return B(Layout.Team) < 32 ? Layout.Teams[B(Layout.Team)] : "-"; } }
  public int Ovr { get { return B(398); } }
  public string Pot { get { return Field("GT").Options[Math.Min((int)B(416), 9)] + " " + Field("GL").Options[this["GL"]]; } }
  public Field[] Ratings { get { return IsGoalie ? Layout.Goalie : Layout.Skater; } }
  public IEnumerable<Field> Fields { get { return Ratings.Concat(Layout.Potential[IsGoalie ? 2 : Group == 3 ? 1 : 0]).Concat(Layout.Common).Concat(new[] { Layout.Hand }).Concat(IsGoalie ? Layout.GoalieX : Layout.Position.Concat(new[] { Layout.Type[Group == 3 ? 1 : 0] }).Concat(Layout.Habits).Concat(Layout.SkaterX)).Concat(Layout.Signed).Concat(Layout.Clauses).Concat(IsGoalie ? Layout.GoalieGrow : Layout.SkaterGrow); } }
  byte B(int o) { return Raw[Layout.Pre + o]; }
  /// The kind of player after the edit (0 C, 1 LW, 2 RW, 3 D, 4 G): what the overall formula, type list and potential names go by.
  public int Group { get { int v; return IsGoalie || !Pending.TryGetValue("POS", out v) ? B(Layout.Pos) : Math.Min(v, 3); } }
  static int Kind(int pos) { return pos < 0 || pos > 4 ? -1 : pos < 3 ? 0 : 1; }   // forward 0, defense 1
  /// Why the positions can't be set like this, or null.
  public string PosProblem() {
    if (IsGoalie) return null; int a = Want(Layout.Position[0]), b = Want(Layout.Position[1]) - 1;
    return b < 0 ? null : b == a ? "The second position is the same as the first. Pick another or None." : Kind(b) != Kind(a) ? "A second position must be the same kind as the first: forward with forward, defense with defense." : null;
  }
  public Field Field(string id) { return Fields.FirstOrDefault(f => f.Id == id); }
  public int this[string id] { get { var f = Field(id); return f == null ? 0 : f.Get(Raw); } }
  public int Want(Field f) { int v; return Pending.TryGetValue(f.Id, out v) ? v : f.Group == "Growth" ? Target(Field(f.Id.Substring(2))) : f.Get(Raw); }
  /// What a rating grows toward after the edit: the chosen number, or the old one moved along with the rating, otherwise he would drift back.
  public int Target(Field f) { int v; return Pending.TryGetValue("G_" + f.Id, out v) ? v : Pending.TryGetValue(f.Id, out v) ? Math.Max(f.Min, Math.Min(99, f.Raw(Raw, f.Next) + v - f.Get(Raw))) : f.Raw(Raw, f.Next); }
  public bool Dirty(Field f) { return Pending.ContainsKey(f.Id); }

  bool Extended { get { return B(Layout.Extension) > 0; } }
  int Years { get { return Want(Field("YRS")) + (Extended ? Want(Field("EYR")) : 0); } }
  bool Limited(int year) { int c = Want(Field("C" + year)); return c == 1 || c == 2; }
  /// Whether a clause row means anything for the contract as it would be after the edit.
  // Injury, in the player's own record: +0x91 day it happened, +0x93 day he is back (days since 1900), +0x121 days left, +0x122 1 = pending evaluation, +0x125 days in all.
  public bool Injured { get { return Raw[Layout.Pre + 0x121] != 0 || Raw[Layout.Pre + 0x122] != 0; } }
  public string Injury { get { return !Injured ? null : (Raw[Layout.Pre + 0x122] == 1 ? "Injured, pending evaluation" : "Injured, " + Raw[Layout.Pre + 0x121] + " days left") + " (back " + new DateTime(1900, 1, 1).AddDays(BitConverter.ToUInt16(Raw, Layout.Pre + 0x93)).ToString("MMM d", System.Globalization.CultureInfo.InvariantCulture) + ")"; } }
  public bool Shows(Field f) { if (Layout.Signed.Contains(f)) return Extended; return f.Season == 0 || (f.Options == null ? Limited(f.Season) : f.Season <= Years || Want(f) != 0); }
  /// Why the years or clauses can't be changed like this, or null.
  public string ContractProblem() {
    if (!Extended && Layout.Signed.Any(Dirty)) return "He has not signed an extension.";
    if (!Pending.Keys.Any(k => k == "YRS" || Field(k).Season > 0)) return null;
    if (B(Layout.Status) != 0) return "He is not under contract, so years and clauses can't be set. Sign him in the game first.";
    if (Pending.ContainsKey("YRS") && Extended) return "He has already signed an extension, so the years left can't be changed. His extension and clauses can.";
    return Want(Field("YRS")) == 0 ? "A contract needs at least 1 year." : null;
  }

  public void Set(Field f, int v) {
    if (f.Id == "POS") {
      var oldType = Field("PT"); int t = Want(oldType), g = Group; Pending.Remove("POS"); if (v != Want(f)) Pending["POS"] = v;
      if ((g == 3) != (Group == 3)) { bool enforcer = oldType.Options[Math.Max(0, t)] == "Enforcer"; var nt = Field("PT"); Pending["PT"] = Array.IndexOf(nt.Options, enforcer ? "Enforcer" : Group == 3 ? "Two-Way Defenseman" : "Two-Way Forward"); }
      if (Kind(Group) == Kind(B(Layout.Pos))) Pending.Remove("PT");   // back to his own kind: his own type again
      if (PosProblem() != null) Set(Layout.Position[1], 0); return;
    }
    int was = Years; if (f.Season > 0 && f.Options == null && v == 0 && Limited(f.Season)) v = 1;
    Pending.Remove(f.Id); if (v != Want(f)) Pending[f.Id] = v;
    // Only a limited clause has a team count, and years that are cut off take their clauses with them.
    if (f.Season > 0 && f.Options != null) { var n = Field("N" + f.Season); if (!Limited(f.Season)) Set(n, 0); else if (Want(n) == 0) Set(n, 10); }
    if (f.Id == "YRS" || f.Id == "EYR") { int now = Math.Min(10, Years); for (int y = now + 1; y <= was && y <= 10; y++) Set(Field("C" + y), 0); for (int y = was + 1; y <= now; y++) { Pending.Remove("C" + y); Pending.Remove("N" + y); } }
    // An X-Factor always has a tier and the other way round.
    var p = f.Partner; if (p == null) return;
    if (v == 0 && Want(p) != 0) Set(p, 0); else if (v != 0 && Want(p) == 0 && f.Slot > 0) Set(p, 1);
  }
  /// What is wrong with the X-Factors as they would be after the edit, or null.
  public string XProblem() {
    var want = (IsGoalie ? Layout.GoalieX : Layout.SkaterX).Where(f => f.Slot > 0).Select(f => new { v = Want(f), t = Want(f.Partner), n = f.Options[Math.Max(0, Want(f))] }).ToList();
    if (want.Any(x => x.v == 0 && x.t != 0)) return "Pick an X-Factor for that tier first.";
    var used = want.Where(x => x.v != 0).ToList(); if (used.Select(x => x.n).Distinct().Count() < used.Count) return "The same X-Factor is in two slots. Pick a different one.";
    for (int i = 1; i < want.Count; i++) if (want[i].v != 0 && want[i - 1].v == 0) return "X-Factor " + i + " is empty. Fill the slots from the top.";
    return null;
  }
  public string XNames { get { return string.Join(", ", (IsGoalie ? Layout.GoalieX : Layout.SkaterX).Where(f => f.Slot > 0 && f.Get(Raw) > 0).Select(f => f.Options[f.Get(Raw)] + " (" + f.Partner.Options[Math.Max(0, f.Partner.Get(Raw))] + ")")); } }

  public int Age(DateTime now) { int m = this["BM"], d = this["BD"]; return now.Year - this["BY"] - (now.Month < m || now.Month == m && now.Day < d ? 1 : 0); }

  static string Str(byte[] b, int o, int n) { int e = Array.IndexOf(b, (byte)0, o, n); return Encoding.UTF8.GetString(b, o, (e < 0 ? o + n : e) - o); }
  static bool Ok(string s) { return s.Length > 0 && s.All(c => c != '\uFFFD' && !char.IsControl(c)); }
  public static string Fold(string s) { return new string(s.Normalize(NormalizationForm.FormD).Where(c => CharUnicodeInfo.GetUnicodeCategory(c) != UnicodeCategory.NonSpacingMark).ToArray()).ToLowerInvariant(); }

  /// Null unless the bytes really look like a player.
  public static Player Parse(ulong addr, byte[] b) {
    if (BitConverter.ToUInt64(b, Layout.Pre + Layout.PtrAt) != Layout.Ptr) return null;
    var p = new Player { Addr = addr }; p.Last = Str(b, Layout.Pre, 30); p.First = Str(b, Layout.Pre - 25, 25);
    if (!Ok(p.Last) || !Ok(p.First) || b[Layout.Pre + Layout.Pos] > 4 || b[Layout.Pre + Layout.Pos2] > 5) return null;
    p.Raw = b; if (p.Index < 0 || p.Index > 20000 || p.Ratings.Any(f => f.Get(b) < 1 || f.Get(b) > 99)) return null;
    p.City = Str(b, Layout.Pre - 65, 40); p.Name = p.First + " " + p.Last; p.Plain = Fold(p.Name); p.Key = p.Index + "|" + p.Name; return p;
  }
  public void Update(byte[] raw) { Raw = raw; }

  double[] W(int style, int grp = -1) { if (grp < 0) grp = Group; double[] w; int g = (grp == 2 ? 1 : grp) * 100; return Weights.T.TryGetValue(g + style, out w) ? w : Weights.T[g + 99]; }
  int Style { get { int v; return Pending.TryGetValue("PT", out v) ? Field("PT").ToRaw(v) : B(Layout.Style); } }
  /// The same type as scouting reports number it: forwards 0-5, defense 6-9, goalies 11 and up.
  public int ScoutedStyle { get { return IsGoalie ? Style + 10 : Group == 3 ? Style + 5 : Style - 5; } }
  double Formula(int style, Func<Field, int> val, int grp = -1) {
    var w = W(style, grp); double t = w[w.Length - 1]; for (int i = 0; i < Ratings.Length; i++) t += w[i] * val(Ratings[i]); return t;
  }
  int Moved(int from, Func<Field, int> now, Func<Field, int> old) { return Math.Max(30, Math.Min(99, from + (int)Math.Round(Formula(Style, now)) - (int)Math.Round(Formula(B(Layout.Style), old, B(Layout.Pos))))); }
  /// Overall after the pending edits: moves the game's own number by what the formula moves.
  public int NewOvr { get {
    return Ratings.Any(Dirty) || Pending.ContainsKey("PT") || Pending.ContainsKey("POS") ? Moved(Ovr, Want, f => f.Get(Raw)) : Ovr;
  } }
  /// The overall he grows toward, moved the same way.
  public int NewTarget { get { return Pending.Keys.Any(k => k == "PT" || k == "POS" || Field(k).IsRating || Field(k).Group == "Growth") ? Moved(B(407), Target, f => f.Raw(Raw, f.Next)) : B(407); } }
  /// Moves ratings one point at a time, most important first, until the overall is reached.
  public void AimOverall(int target) {
    var w = W(Style); var fixedIds = new[] { "DIS", "DUR", "FO", "FGT", "PPF" };
    var order = Ratings.Select((f, i) => new { f, w = w[i] }).Where(x => !fixedIds.Contains(x.f.Id)).OrderByDescending(x => x.w).Select(x => x.f).ToList();
    for (int guard = 0; guard < 80 && NewOvr != target; guard++) foreach (var f in order) {
      int d = Math.Sign(target - NewOvr); if (d == 0) break;
      int v = Want(f) + d; if (v >= f.Min && v <= f.Max) Pending[f.Id] = v;
    }
  }
}

/// One coach: a ratings record and a name record, both found through the game's own staff lists.
class Coach : IEdit {
  public const ulong RateList = 0x91054b950, BioList = 0x91054b970, UserTeam = 0x90fa79900;   // fixed places in the game's own data
  public const int RateLen = 96, BioLen = 128;
  public ulong Rate, Bio; public byte[] Raw; public int Id, Stock; public string Name, Key; public Field[] Fields;
  public readonly Dictionary<string, int> Pending = new Dictionary<string, int>();
  static readonly string[] Grades = "A+ A A- B B- C C- D D- E".Split(' ');   // 10 down to 1
  static readonly int[] Floor = { 0, 1001, 2001, 3001, 4001, 5001, 6001, 7001, 8001, 9201 }, OvrPoints = { 1, 14, 35, 53, 71, 85, 91, 93, 97, 100 };
  // The game's tables: preset number (0-232) to teaching specialty and to coaching style, and the specialty of real head coaches by coach number.
  const string Spec = "22222222222222222222222222222222222222221111111111111111111111111111111111111111000000000000000000000000000000000000000022222222222222222222222222222223333333334444444444444444444444444444444444444444410231023102310231023102310231023",
    Style = "00000000000000000000000000000000000000002222222222222222222222222222222222222222111111111111111111111111111111111111111133333333333333333333333333333333333333334444444444444444444444444444444444444444402134021340213402134021340213433", Real = "242102-141224113204240-4022202402200242102";
  static readonly string[] Specs = { "Defensemen", "Forwards", "Generalist", "Goalies", "Veterans" }, SpecNotes = { "Develops defensemen", "Develops forwards", "Develops everyone", "Develops goalies", "Slows the decline of veterans" };

  public string Role { get { return (Team < 32 ? "NHL " : "AHL ") + new[] { "Head Coach", "Associate Coach", "Assistant Coach", "Goalie Coach" }[Raw[80]]; } }
  public int Team { get { return Raw[36]; } }
  bool Fixed { get { return Stock >= 0 && Stock < Real.Length && Real[Stock] != '-'; } }
  public int Points(int i) { return BitConverter.ToInt16(Raw, 48 + 2 * i); }
  // shortcut: 200 is the bonus for good staff morale, as seen on every coach checked. Very high or low morale shifts a borderline grade by one.
  public int Get(Field f) {
    if (f.Slot < 6) return 9 - Array.FindLastIndex(Floor, x => x <= Math.Max(0, Points(f.Slot) + 200));
    return f.Slot == 6 ? 10 - Raw[75] : Fixed ? 0 : Spec[Raw[82]] - '0';
  }
  public int Want(Field f) { int v; return Pending.TryGetValue(f.Id, out v) ? v : Get(f); }
  public void Set(Field f, int v) { if (v == Get(f)) Pending.Remove(f.Id); else Pending[f.Id] = v; }
  public bool Dirty(Field f) { return Pending.ContainsKey(f.Id); }
  /// Points that stay inside the grade whatever the staff morale (-200 to +400).
  public static int PointsFor(int shown) { return shown == 0 ? 10800 : Floor[9 - shown] + 300; }
  public static int OverallFor(int shown) { return OvrPoints[9 - shown]; }
  /// The preset with this specialty, keeping the coaching style where the game has that pair.
  public int PresetFor(int spec) { return Enumerable.Range(0, Spec.Length).Where(i => Spec[i] == '0' + spec).OrderBy(i => Style[i] == Style[Raw[82]] ? 0 : 1).First(); }

  static string Str(byte[] b, int o) { int e = Array.IndexOf(b, (byte)0, o, 26); return e < 0 ? "" : Encoding.UTF8.GetString(b, o, e - o); }
  /// Null unless both records really look like the same coach.
  public static Coach Parse(ulong rate, ulong bio, byte[] r, byte[] b) {
    if (r == null || b == null) return null;
    int id = BitConverter.ToInt32(r, 32); if (id < 0 || id > 100000 || r[36] != r[44] || id != BitConverter.ToInt32(r, 40) || id != BitConverter.ToInt32(b, 32) || BitConverter.ToInt32(r, 60) != -1) return null;
    var c = new Coach { Rate = rate, Bio = bio, Raw = r, Id = id, Stock = BitConverter.ToInt16(b, 112), Name = Str(b, 48) + " " + Str(b, 74) };
    if (c.Name.Length < 3 || c.Name.Any(x => x == '\uFFFD' || char.IsControl(x)) || Enumerable.Range(0, 6).Any(i => c.Points(i) < -30 || c.Points(i) > 11000) || r[75] < 1 || r[75] > 10 || r[79] > 100 || r[80] > 3 || r[82] >= Spec.Length) return null;
    c.Key = id + "|" + c.Name + "|" + c.Team;
    var f = "Offense,Defense,Power Play,Penalty Kill,Teaching,Coach Influence,Overall".Split(',').Select((n, i) => new Field { Id = n, Label = n, Group = "Coach", Slot = i, Max = 9, Options = Grades }).ToList();
    var sp = new Field { Id = "Teaching Specialty", Label = "Teaching Specialty", Group = "Coach", Slot = 7, Max = 4, Options = Specs, Notes = SpecNotes.ToArray() };
    if (c.Fixed) { int s = Real[c.Stock] - '0'; sp.Max = 0; sp.Options = new[] { Specs[s] }; sp.Notes = new[] { "The game ties this to the real coach, so it can't be changed." }; }
    else for (int i = 0; i < 5; i++) if (Style[c.PresetFor(i)] != Style[r[82]]) sp.Notes[i] += ". Also changes the coaching style.";
    f.Add(sp); c.Fields = f.ToArray(); return c;
  }
}

class Batch { public Player P; public List<Coach> Coaches = new List<Coach>(); public string What; public List<KeyValuePair<ulong, byte[]>> Old = new List<KeyValuePair<ulong, byte[]>>(), New = new List<KeyValuePair<ulong, byte[]>>(); public List<ulong> Reports = new List<ulong>(), Pages = new List<ulong>(); }

/// One kind of scouting page. The game keeps each kind in a search tree by player number; Fill writes what the player really is.
class Page {
  const ulong ProList = 0x91054ba70, DraftList = 0x91054ba20;   // fixed places in the game's own data
  public static ulong ClassList = 0x91054b8e0;   // every prospect of the coming drafts, with his real rank at +2c
  public ulong List; public int Map, Size; public Action<Player, byte[]> Fill;
  public Action<Player, byte[], byte[], byte[]> New;   // a page for a prospect nobody reported on: player, page, scout number, date
  const byte Exact = 4;   // how sure the scouts are: 0-2 a small to large margin, 3 unknown, 4 exact
  static void Put(byte[] b, int at, int v) { b[at] = (byte)v; b[at + 1] = Exact; }
  static void Put(byte[] b, int at, byte[] v) { v.CopyTo(b, at); }
  // The game's own tables: a letter grade is the average of these ratings (Field.Rep), looked up in the highest average for each grade.
  static readonly int[][] SkaterSkills = { new[]{19,20,24,25}, new[]{7,13,15,17}, new[]{8,14,16}, new[]{1,3,4,10,21}, new[]{2,5,9,12,23}, new[]{6,11,18,22} }, GoalieSkills = { new[]{3,4,7,8,9,17,18}, new[]{10,11,12,13,14,15}, new[]{1,2,5,6,16,19} };
  static readonly int[] Top = {60,63,66,69,72,75,78,80,83,99}, TopSkating = {70,72,75,77,79,81,83,85,87,99}, TopGoalie = {60,63,65,67,69,71,73,75,77,99}, TopGoalie3 = {65,67,69,71,73,75,78,81,83,99};
  /// Letter grade 1-10 of a skill group, or 0 for a group goalies don't have.
  public static int Grade(Player p, int i) {
    var skills = p.IsGoalie ? GoalieSkills : SkaterSkills; if (i >= skills.Length) return 0;
    int avg = p.Ratings.Where(f => skills[i].Contains(f.Rep)).Sum(f => f.Get(p.Raw)) / skills[i].Length;
    return Array.FindIndex(p.IsGoalie ? i == 2 ? TopGoalie3 : TopGoalie : i == 3 ? TopSkating : Top, t => avg <= t) + 1;
  }
  static void Grades(Player p, byte[] b, int at) { for (int i = 0; i < 6; i++) { int g = Grade(p, i); if (g > 0) { b[at + i] = (byte)g; b[at + 6 + i] = Exact; } } }
  // shortcut: his NHL role goes by overall, read off the scouts' own guesses. Upgrade when the game's table for it is found.
  static byte Role(int ovr) { return (byte)(ovr > 75 ? 0 : ovr > 71 ? 1 : ovr > 67 ? 2 : ovr > 62 ? 3 : ovr > 59 ? 4 : 5); }
  public static readonly Page Card = new Page { List = ProList, Map = 1, Size = 0x3c, Fill = (p, b) => { Put(b, 0x32, p.Ovr); Put(b, 0x34, p.ScoutedStyle); b[0x36] = p.Raw[Layout.Pre + 413]; b[0x37] = p.Raw[Layout.Pre + 416]; b[0x38] = Exact; Put(b, 0x39, p.Raw[Layout.Pre + 478]); } };
  public static readonly Page Found = new Page { List = DraftList, Map = 0, Size = 0x38,
    Fill = (p, b) => { Put(b, 0x32, p.ScoutedStyle); if (p.Rank > 0) { var r = BitConverter.GetBytes((ushort)p.Rank); Put(b, 0x28, r); Put(b, 0x2e, r); b[0x34] = Exact; } },
    New = (p, b, scout, date) => { Put(b, 0x24, scout); Put(b, 0x2a, date); Put(b, 0x2c, date); Put(b, 0x30, BitConverter.GetBytes((ushort)p.Index)); b[0x36] = 4; } };
  // The scouts' guess at his NHL role (+3d) stays what it is, and counts as certain.
  public static readonly Page Potential = new Page { List = DraftList, Map = 4, Size = 0x44, Fill = (p, b) => { b[0x3a] = p.Raw[Layout.Pre + 413]; b[0x3b] = p.Raw[Layout.Pre + 416]; b[0x3c] = b[0x3e] = Exact; },
    New = (p, b, scout, date) => { b[0x24] = b[0x25] = b[0x26] = 255; Put(b, 0x30, scout); Put(b, 0x34, date); Put(b, 0x36, date); Put(b, 0x38, BitConverter.GetBytes((ushort)p.Index)); b[0x3d] = Role(p.Ovr); b[0x40] = 3; } };
  static readonly Page Ratings = new Page { List = ProList, Map = 0, Size = 216, Fill = (p, b) => {
    const int r = 88; b[r] = (byte)p.Ovr; b[r + 124] = Exact;
    foreach (var f in p.Ratings) { b[r + f.Rep] = (byte)f.Get(p.Raw); b[r + 26 + f.Rep] = Exact; }
    Grades(p, b, r + 82);
    foreach (var f in (p.IsGoalie ? Layout.GoalieX : Layout.SkaterX).Where(f => f.Slot > 0)) { int kind = f.Raw(p.Raw, f.At[0]), o = r + f.Slot - 1; b[o + 94] = (byte)kind; b[o + 97] = kind < 0 ? (byte)0 : Exact; b[o + 112] = kind < 0 ? (byte)0 : (byte)f.Partner.Raw(p.Raw, f.Partner.At[0]); }
  } };
  public static readonly Page[] Pro = { Ratings, Card }, Draft = { Found, Potential,
    new Page { List = DraftList, Map = 1, Size = 0x40, Fill = (p, b) => { for (int i = 0; i < 3; i++) foreach (int o in new[] { 0x37, 0x3d }) if (b[o + i] != 255) b[o + i] = Exact; } },   // strengths and weaknesses; 255 = empty
    new Page { List = DraftList, Map = 2, Size = 0x3c, Fill = (p, b) => Grades(p, b, 0x24),   // skill grades
      New = (p, b, scout, date) => { Put(b, 0x30, scout); Put(b, 0x34, date); Put(b, 0x36, date); Put(b, 0x38, BitConverter.GetBytes((ushort)p.Index)); b[0x3a] = (byte)(p.IsGoalie ? 0 : 1); b[0x3b] = (byte)(p.IsGoalie ? 3 : 6); } },
    new Page { List = DraftList, Map = 3, Size = 0x32, Fill = (p, b) => b[0x31] = Exact } };   // character
}


class Game : IDisposable {
  public readonly Process Proc; readonly IntPtr h;
  public readonly ConcurrentQueue<Player> Found = new ConcurrentQueue<Player>();
  public ConcurrentDictionary<int, ConcurrentBag<ulong>> Reports = new ConcurrentDictionary<int, ConcurrentBag<ulong>>();
  public volatile bool Scanning; public double LastScan; public long Bytes;
  public readonly Stack<Batch> Undo = new Stack<Batch>();
  const int RepLead = 56, RepTail = 112;

  Game(Process p, IntPtr handle) { Proc = p; h = handle; }
  /// The date inside the franchise, or null while the game does not hold it.
  public DateTime? Today;
  /// "09/18/2026" as the game writes it on the franchise screens, or null.
  public static DateTime? ParseDate(byte[] b) {
    if (b == null || b.Length < 11 || b[10] != 0) return null;
    int x, y, z; var s = Encoding.ASCII.GetString(b, 0, 10); if (s[2] != '/' || s[5] != '/' || !int.TryParse(s.Substring(0, 2), out x) || !int.TryParse(s.Substring(3, 2), out y) || !int.TryParse(s.Substring(6), out z) || z < 2026 || z > 2099) return null;
    if (x > 12) { int t = x; x = y; y = t; }   // day first
    return x < 1 || x > 12 || y < 1 || y > DateTime.DaysInMonth(z, x) ? (DateTime?)null : new DateTime(z, x, y);
  }
  public static bool Running { get { return Process.GetProcessesByName("kyty_emulator").Length > 0; } }
  public static Game Attach(out string error) {
    error = null; var p = Process.GetProcessesByName("kyty_emulator").OrderByDescending(x => x.WorkingSet64).FirstOrDefault(); return p == null ? null : Attach(p, out error);
  }
  public static Game Attach(Process p, out string error) {
    error = null; var handle = Native.OpenProcess(0xc38, false, p.Id);   // query, read, write, suspend
    if (handle == IntPtr.Zero) { error = "The game is running, but Windows won't let the editor open it. Run the editor as administrator."; return null; }
    return new Game(p, handle);
  }
  public bool Alive { get { try { return !Proc.HasExited; } catch { return false; } } }
  public void Dispose() { while (Scanning) Thread.Sleep(5); Native.CloseHandle(h); }

  public unsafe byte[] Read(ulong a, int n) { var b = new byte[n]; UIntPtr got; fixed (byte* q = b) return Native.ReadProcessMemory(h, (UIntPtr)a, q, (UIntPtr)(uint)n, out got) && (uint)got == n ? b : null; }
  bool Write(ulong a, byte[] b) { UIntPtr put; return Native.WriteProcessMemory(h, (UIntPtr)a, b, (UIntPtr)(uint)b.Length, out put) && (uint)put == b.Length; }
  public Player ReadPlayer(ulong addr) { var b = Read(addr - Layout.Pre, Layout.Len); return b == null ? null : Player.Parse(addr, b); }

  /// The coaches of the team the user runs and its AHL club, NHL staff first. Empty when that team can't be told for certain.
  public List<Coach> Staff = new List<Coach>();
  Coach ReadCoach(ulong rate, ulong bio) { return Coach.Parse(rate, bio, Read(rate, Coach.RateLen), Read(bio, Coach.BioLen)); }
  ulong Ptr(ulong a) { var b = a == 0 ? null : Read(a, 8); return b == null ? 0 : BitConverter.ToUInt64(b, 0); }
  /// Staff number to record, from one of the game's lists (a search tree).
  public Dictionary<int, ulong> StaffList(ulong list) { return Tree(Ptr(list)); }
  Dictionary<int, ulong> Tree(ulong head) {
    var d = new Dictionary<int, ulong>(); var todo = new Stack<ulong>(); var seen = new HashSet<ulong>(); if (head != 0) todo.Push(Ptr(head + 16));
    while (todo.Count > 0 && seen.Count < 20000) { ulong n = todo.Pop(); if (n == 0 || !seen.Add(n)) continue; var b = Read(n, 40); if (b == null) continue; d[BitConverter.ToInt32(b, 32)] = n; todo.Push(BitConverter.ToUInt64(b, 0)); todo.Push(BitConverter.ToUInt64(b, 8)); }
    return d;
  }
  /// The game gives a retired player's number to a new prospect and leaves the old record lying in memory. The youngest is the real one.
  public static IEnumerable<Player> Real(IEnumerable<Player> players) { return players.GroupBy(p => p.Index).Select(g => g.OrderByDescending(p => p["BY"]).First()); }
  /// Player number to page. Null when the tree does not add up, as while the game is changing it.
  public Dictionary<int, ulong> Pages(Page g) {
    ulong head = Ptr(g.List); if (head == 0) return null; head += (ulong)g.Map * 0x40; var n = Read(head + 32, 4); var d = Tree(head); return n != null && BitConverter.ToInt32(n, 0) == d.Count ? d : null;
  }
  struct Was { public ulong At; public int Id; public byte[] Old, New; }
  readonly List<Was>[] kept = { new List<Was>(), new List<Was>() };
  public string Coverage = "";
  /// Forget what was there before full scouting: another save is open, or the old pages are gone.
  public void ForgetScouting() { foreach (var k in kept) k.Clear(); added.Clear(); }
  /// Pages this editor added to the game's lists, by address, as they were written.
  readonly Dictionary<ulong, byte[]> added = new Dictionary<ulong, byte[]>();
  const int Stride = 0x50;
  /// Gives every prospect without a page his own. The pages live in memory of their own inside the game, which stays there until the game closes.
  string AddPages(Player[] prospects) {
    var found = Pages(Page.Found); if (found == null) return Unread;
    // Filed by the scout who filed last, on that day.
    var last = found.Values.Select(a => Read(a, Page.Found.Size)).Where(b => b != null).OrderByDescending(b => BitConverter.ToUInt16(b, 0x2a)).FirstOrDefault(); if (last == null) return "Your scouts have not filed a report yet. Simulate until the first one comes in, then turn this on.";
    var fresh = new Dictionary<Page, List<byte[]>>();
    foreach (var g in Page.Draft.Where(g => g.New != null)) {
      var pages = Pages(g); if (pages == null) return Unread;
      fresh[g] = prospects.Where(p => !pages.ContainsKey(p.Index)).Select(p => { var b = new byte[g.Size]; BitConverter.GetBytes(p.Index).CopyTo(b, 32); g.New(p, b, last.Skip(0x24).Take(4).ToArray(), last.Skip(0x2a).Take(2).ToArray()); g.Fill(p, b); return b; }).ToList();
    }
    int n = fresh.Values.Sum(x => x.Count); if (n == 0) return null;
    ulong at = (ulong)Native.VirtualAllocEx(h, UIntPtr.Zero, (UIntPtr)(uint)(n * Stride), 0x3000, 4); if (at == 0) return "The game has no room for more reports. Nothing was changed.";
    // The game's own memory manager must not think this memory is its own, or it would break when the game deletes a page. It looks up 256 MB blocks here.
    if (!Self) foreach (ulong a in new[] { at, at + (ulong)(n * Stride) }) { var e = Read(0x90f2d26a8 + ((a >> 28) & 0x7fff) * 4, 4); if (e == null || (BitConverter.ToUInt32(e, 0) & 0x7fffffff) != 0) return "The game has no safe room for more reports. Nothing was changed."; }
    var place = new Dictionary<Page, Dictionary<int, ulong>>(); var all = new byte[n * Stride]; int k = 0; var mine = new Dictionary<ulong, byte[]>();
    foreach (var x in fresh) { place[x.Key] = new Dictionary<int, ulong>(); foreach (var b in x.Value) { ulong a = at + (ulong)(k * Stride); b.CopyTo(all, k++ * Stride); mine[a] = b; place[x.Key][BitConverter.ToInt32(b, 32)] = a; } }
    if (!Write(at, all)) return "The game did not take the change. Nothing was changed.";
    string err = Relink(place, null); if (err == null) foreach (var x in mine) added[x.Key] = x.Value; return err;
  }
  /// Takes the added pages out again, except those the scouts have written to since.
  string DropPages() {
    if (added.Count == 0) return null;
    var gone = new HashSet<ulong>(added.Where(x => { var b = Read(x.Key, x.Value.Length); return b != null && b.Skip(32).SequenceEqual(x.Value.Skip(32)); }).Select(x => x.Key));
    string err = Relink(Page.Draft.Where(g => g.New != null).ToDictionary(g => g, g => new Dictionary<int, ulong>()), gone); if (err == null) added.Clear(); return err;
  }
  const string Unread = "The scouting reports could not be read. Open your franchise, stay on a menu and try again.";
  bool Self { get { return Proc.Id == Process.GetCurrentProcess().Id; } }   // the self-test works on its own memory
  /// Puts pages into the game's search trees and takes others out, all in one go while the game stands still.
  // shortcut: a tree the game is turning around at this very moment only shows when its count is off. Upgrade if a crash ever points here.
  string Relink(Dictionary<Page, Dictionary<int, ulong>> put, HashSet<ulong> gone) {
    if (!Self && Native.NtSuspendProcess(h) != 0) return "Windows won't let the editor pause the game. Run the editor as administrator.";
    try {
      var to = new List<KeyValuePair<ulong, byte[]>>(); var from = new List<KeyValuePair<ulong, byte[]>>(); bool ok = true;
      Action<ulong, byte[]> set = (a, v) => { var old = Read(a, v.Length); if (old == null) ok = false; else if (!old.SequenceEqual(v)) { to.Add(new KeyValuePair<ulong, byte[]>(a, v)); from.Add(new KeyValuePair<ulong, byte[]>(a, old)); } };
      foreach (var x in put) {
        var pages = Pages(x.Key); if (pages == null) return Unread;
        foreach (var p in x.Value) if (!pages.ContainsKey(p.Key)) pages[p.Key] = p.Value;
        var nodes = pages.Where(p => gone == null || !gone.Contains(p.Value)).OrderBy(p => p.Key).Select(p => p.Value).ToArray(); ulong head = Ptr(x.Key.List) + (ulong)x.Key.Map * 0x40;
        // Halving gives a tree that is full down to its last row. With that row red and the rest black it follows the game's red-black rules.
        int full = 0; while ((2 << full) - 1 <= nodes.Length) full++;
        Func<int, int, ulong, int, ulong> build = null; build = (lo, hi, parent, depth) => {
          if (lo >= hi) return 0; int mid = (lo + hi) / 2; ulong me = nodes[mid];
          set(me, BitConverter.GetBytes(build(mid + 1, hi, me, depth + 1)).Concat(BitConverter.GetBytes(build(lo, mid, me, depth + 1))).Concat(BitConverter.GetBytes(parent)).Concat(new[] { (byte)(depth == full ? 0 : 1) }).ToArray()); return me;
        };
        ulong root = build(0, nodes.Length, head, 0);
        set(head, new[] { nodes.Length == 0 ? head : nodes[nodes.Length - 1], nodes.Length == 0 ? head : nodes[0], root }.SelectMany(BitConverter.GetBytes).ToArray()); set(head + 32, BitConverter.GetBytes(nodes.Length));
      }
      return ok ? Commit(to, from) : Unread;
    } finally { if (!Self) Native.NtResumeProcess(h); }
  }
  /// Makes every page the scouts have written exact, or puts back what they wrote. Returns an error text or null.
  public string Scout(bool draft, bool on, IEnumerable<Player> players) {
    var keep = kept[draft ? 1 : 0]; var add = new List<Was>(); var to = new List<KeyValuePair<ulong, byte[]>>(); var from = new List<KeyValuePair<ulong, byte[]>>();
    if (on) {
      var by = Real(players).ToDictionary(p => p.Index); var counts = new List<int>(); var prospects = new Player[0];
      if (draft) {
        foreach (var p in by.Values) p.Rank = 0; Player q; foreach (var x in StaffList(Page.ClassList)) { var r = Read(x.Value + 0x2c, 2); if (r != null && by.TryGetValue(x.Key, out q)) q.Rank = BitConverter.ToUInt16(r, 0); }
        prospects = by.Values.Where(p => p.Rank > 0).ToArray(); if (prospects.Length == 0) return "There is no draft class yet.";
      }
      foreach (var g in draft ? Page.Draft : Page.Pro) {
        var pages = Pages(g); if (pages == null) return Unread; counts.Add(pages.Count);
        foreach (var x in pages) { Player p; var old = Read(x.Value, g.Size); if (old == null || !by.TryGetValue(x.Key, out p) || BitConverter.ToInt32(old, 32) != x.Key) continue; var b = (byte[])old.Clone(); g.Fill(p, b); if (!b.SequenceEqual(old)) { add.Add(new Was { At = x.Value, Id = x.Key, Old = old, New = b }); Runs(x.Value, old, b, to, from); } }
      }
      if (!draft && counts[0] == 0) return "There are no scouting reports yet.";
      if (draft) { string no = AddPages(prospects); if (no != null) return no; }
      Coverage = draft ? "all " + prospects.Length + " prospects. Strengths and character for the " + Math.Max(counts[2], counts[4]) + " your scouts reported on" : counts[0] + " player reports";
    } else foreach (var w in Enumerable.Reverse(keep)) {
      // Only what is still ours goes back: the scouts or an edit may have changed the rest since.
      var b = Read(w.At, w.Old.Length); if (b == null || BitConverter.ToInt32(b, 32) != w.Id) continue; var back = (byte[])b.Clone();
      for (int i = 36; i < b.Length; i++) if (w.Old[i] != w.New[i] && b[i] == w.New[i]) back[i] = w.Old[i]; Runs(w.At, b, back, to, from);
    }
    string err = Commit(to, from); if (err != null) { if (on && draft && keep.Count == 0) DropPages(); return err; }
    if (!on && draft && (err = DropPages()) != null) return err;
    if (on) keep.AddRange(add); else keep.Clear();
    Log("FULL SCOUTING " + (draft ? "draft class" : "pro") + (on ? " on" : " off") + ", " + to.Count + " places written" + (draft ? ", " + added.Count + " pages added" : ""), null); return null;
  }
  /// Only the bytes that differ, so nothing else the game may be changing gets written over.
  static void Runs(ulong at, byte[] old, byte[] now, List<KeyValuePair<ulong, byte[]>> to, List<KeyValuePair<ulong, byte[]>> from) {
    for (int i = 0, n; i < old.Length; i += n + 1) { for (n = 0; i + n < old.Length && old[i + n] != now[i + n]; n++) { } if (n > 0) { to.Add(new KeyValuePair<ulong, byte[]>(at + (ulong)i, now.Skip(i).Take(n).ToArray())); from.Add(new KeyValuePair<ulong, byte[]>(at + (ulong)i, old.Skip(i).Take(n).ToArray())); } }
  }

  /// Team number of the club the user runs, from the place the game itself asks, or -1 when no franchise is open.
  public static int TeamOf(byte[] t) { if (t == null || t[0x1bc9] != 1 || t[0x1641] != 1) return -1; int n = BitConverter.ToInt32(t, 0x1c); return n < 0 || n > 31 ? -1 : n; }
  // shortcut: the first user only, upgrade if the game ever lets two people run teams in one franchise.
  List<Coach> FindStaff() {
    ulong at = Ptr(Coach.UserTeam); int team = at == 0 ? -1 : TeamOf(Read(at, 0x1bca)); if (team < 0) return new List<Coach>();
    Dictionary<int, ulong> rate = StaffList(Coach.RateList), bio = StaffList(Coach.BioList);
    // Go by the team in the record: hired coaches get new numbers and keep them when they change teams.
    return rate.Keys.Where(bio.ContainsKey).Select(id => ReadCoach(rate[id], bio[id])).Where(c => c != null && (c.Team == team || c.Team == Layout.Farm[team])).OrderBy(c => c.Team).ThenBy(c => c.Raw[80]).ToList();
  }

  /// Reads the whole game once, on several low-priority threads. Players go into Found as they turn up.
  public unsafe void Scan() {
    var sw = Stopwatch.StartNew(); var reps = new ConcurrentDictionary<int, ConcurrentBag<ulong>>(); var chunks = new List<KeyValuePair<ulong, int>>(); var dates = new ConcurrentBag<DateTime>(); var heads = new ConcurrentBag<ulong>(); var likes = new ConcurrentBag<ulong>(); var maps = new ConcurrentBag<ulong>(); const int C = 1 << 21;
    Native.MBI m; ulong a = 0x10000;
    // Above 0xf000000000 the emulator shows the same memory a second time.
    while (a < 0xf000000000 && Native.VirtualQueryEx(h, (UIntPtr)a, out m, (UIntPtr)48u) != UIntPtr.Zero && m.Size > 0) {
      if (m.State == 0x1000 && (m.Protect == 4 || m.Protect == 0x40)) for (ulong o = 0; o < m.Size; o += C) chunks.Add(new KeyValuePair<ulong, int>(m.Base + o, (int)Math.Min((ulong)C, m.Size - o)));
      a = m.Base + m.Size;
    }
    // Game data lives from 0x1000000000 up; look there first so the list fills at once.
    var list = chunks.Where(c => c.Key >= 0x1000000000).Concat(chunks.Where(c => c.Key < 0x1000000000)).ToArray(); int next = -1; long total = 0;
    var ts = Enumerable.Range(0, Math.Max(2, Math.Min(8, Environment.ProcessorCount / 2))).Select(_ => new Thread(() => {
      var buf = new byte[C];
      fixed (byte* q = buf) for (int i; (i = Interlocked.Increment(ref next)) < list.Length; ) {
        UIntPtr got; ulong at = list[i].Key; Native.ReadProcessMemory(h, (UIntPtr)at, q, (UIntPtr)(uint)list[i].Value, out got); int n = (int)(uint)got & ~7; Interlocked.Add(ref total, n);
        for (int o = 0; o < n; o += 8) {
          ulong v = *(ulong*)(q + o);
          if (v == Layout.Ptr) { ulong s = at + (ulong)o - Layout.PtrAt; var p = ReadPlayer(s); if (p != null) Found.Enqueue(p); }
          else if (v >> 32 == 0x3fffffff) { ulong r = at + (ulong)o + 4 - 100; int id = ReportId(r); if (id >= 0) reps.GetOrAdd(id, k => new ConcurrentBag<ulong>()).Add(r); }
          else if ((v & 0xffffff0000ff0000) == 0x30322f00002f0000) { var d = ParseDate(Read(at + (ulong)o, 11)); if (d != null) dates.Add(d.Value); }
          else if (v == MapLoad && o >= 0x20) maps.Add(at + (ulong)o - 0x20);
          else if (v >> 32 == 0x61a9e09e) heads.Add(at + (ulong)o);
          // An empty row of the likeability table: the table starts 32 or 60 bytes earlier, whichever is a multiple of 8 away.
          else if (v == 0xffffffff) { if (o < 32 || *(uint*)(q + o - 32) == 100) likes.Add(at + (ulong)o - 32); if (o < 60 || *(uint*)(q + o - 60) == 100) likes.Add(at + (ulong)o - 60); }
        }
      }
    }) { IsBackground = true, Priority = ThreadPriority.BelowNormal }).ToArray();
    foreach (var t in ts) t.Start(); foreach (var t in ts) t.Join();
    // shortcut: the newest date wins if the game ever holds several; only one was seen.
    // Date text from a franchise played earlier stays in memory; in Be a Pro only dates inside its own calendar count.
    DateTime ca, cz; var use = Mode() == "Be a Pro" && Calendar(out ca, out cz) ? dates.Where(d => d >= ca && d <= cz).ToList() : dates.ToList(); if (use.Count > 0) Today = use.Max();
    // Other maps also carry keys 242 and 235 (all values 16); only the career map's key 189 holds a day number (days since 1900, 46024 = Jan 2026).
    ProMap = maps.FirstOrDefault(IsCareer);
    // The career record starts with a u32 (0x13B3 here), 61A9E09E, then bytes 01 01; trait points are at +0x197C. The same across two launches.
    // shortcut: 61A9E09E was only ever seen in one career; if the box stays empty in another career, find what that record starts with.
    TraitSlot = heads.Where(r => { var b = Read(r + 8, 2); var t = Read(r + 0x197c, 4); return b != null && t != null && b[0] == 1 && b[1] == 1 && BitConverter.ToUInt32(t, 0) < 1000; }).Select(r => r + 0x197c).FirstOrDefault();
    LikeAt = likes.FirstOrDefault(IsLikeTable);
    Reports = reps; Staff = FindStaff(); LastScan = sw.Elapsed.TotalSeconds; Bytes = total;
  }
  // Be a Pro: the career's numbers sit in one of the game's int maps (+0x10 buckets, +0x18 bucket count, +0x20 floats 1.0 and 2.0; entry = key u32, value u32, next u64).
  // The map's first pointer differs between launches, so maps are found by those two floats. Only the career map has both keys. The game takes energy above its usual 12.
  const ulong MapLoad = 0x400000003f800000; public const uint Energy = 242, XPoints = 235, Health = 241, Money = 69, Traits = 0xffff0001; public ulong ProMap, TraitSlot;
  // Traits is not a map key: trait points live in the career record (TraitSlot), not in the map.
  ulong Slot(uint key) { return key == Traits ? TraitSlot : ProMap == 0 ? 0 : MapSlot(ProMap, key); }
  /// Address of the value for key in the int map at map, or 0.
  ulong MapSlot(ulong map, uint key) {
    var h = Read(map, 0x20); if (h == null) return 0; ulong bk = BitConverter.ToUInt64(h, 0x10); uint nb = BitConverter.ToUInt32(h, 0x18); if (nb == 0 || nb > 100000) return 0;
    var p8 = Read(bk + key % nb * 8, 8); if (p8 == null) return 0;
    for (ulong p = BitConverter.ToUInt64(p8, 0), hop = 0; p != 0 && hop < 64; hop++) { var e = Read(p, 16); if (e == null) return 0; if (BitConverter.ToUInt32(e, 0) == key) return p + 4; p = BitConverter.ToUInt64(e, 8); }
    return 0;
  }
  /// The Be a Pro value for key, or -1 when no career is loaded.
  public long Pro(uint key) { ulong s = Slot(key); var b = s == 0 ? null : Read(s, 4); return b == null ? -1L : (long)BitConverter.ToUInt32(b, 0); }
  long Pro(ulong map, uint key) { ulong s = map == 0 ? 0 : MapSlot(map, key); var b = s == 0 ? null : Read(s, 4); return b == null ? -1L : (long)BitConverter.ToUInt32(b, 0); }
  // Likeability (Brand, Management, Teammates): a table of 100 rows of 28 bytes behind a u32 100; only row 0 is used, the others are FFFFFFFF and zeros.
  // Row 0 is packed from the top bit of each u32 down: 32 bits, then three 15-bit values stored + 10000. -10000 is full Outcast, 0 Neutral, 10000 full Trusted. Confirmed 2026-12-21.
  public ulong LikeAt; public const int LikeMin = -10000, LikeMax = 10000;
  // The game's own section ends, three equal thirds of the bar on each side of Neutral.
  static readonly int[] LikeUp = { 0, 2500, 6000, 10000 }, LikeDown = { 0, 3000, 7000, 10000 };
  /// How full the game draws the bar, -100 to 100.
  public static int LikePct(int v) { var k = v < 0 ? LikeDown : LikeUp; int a = Math.Abs(v), i = a >= k[2] ? 2 : a >= k[1] ? 1 : 0; return Math.Sign(v) * (int)Math.Round((i + (a - k[i]) / (double)(k[i + 1] - k[i])) * 100 / 3); }
  public static int LikeFromPct(int p) { var k = p < 0 ? LikeDown : LikeUp; double x = Math.Abs(p) * 3 / 100.0; int i = Math.Min(2, (int)x); return Math.Sign(p) * (int)Math.Round(k[i] + (x - i) * (k[i + 1] - k[i])); }
  static int[] UnpackLikes(byte[] b, int at) { uint x = BitConverter.ToUInt32(b, at), y = BitConverter.ToUInt32(b, at + 4); return new[] { (int)(x >> 17) - 10000, (int)(x >> 2 & 0x7fff) - 10000, (int)((x & 3) << 13 | y >> 19) - 10000 }; }
  bool IsLikeTable(ulong t) {
    var b = Read(t, 4 + 100 * 28); if (b == null || BitConverter.ToUInt32(b, 0) != 100 || UnpackLikes(b, 8).Any(v => v < LikeMin || v > LikeMax)) return false;
    for (int o = 32; o < b.Length; o += 4) if (BitConverter.ToInt32(b, o) != ((o - 4) % 28 == 0 ? -1 : 0)) return false;
    return true;
  }
  /// Brand, Management and Teammates likeability, or null when no career is loaded.
  public int[] Likes() { return LikeAt != 0 && IsLikeTable(LikeAt) ? UnpackLikes(Read(LikeAt + 8, 8), 0) : null; }
  byte[] PackLikes(int[] to) { var u = to.Select(v => (uint)(v + 10000)).ToArray(); uint y = BitConverter.ToUInt32(Read(LikeAt + 12, 4), 0); return BitConverter.GetBytes((ulong)(u[0] << 17 | u[1] << 2 | u[2] >> 13) | (ulong)(u[2] << 19 | y & 0x7ffff) << 32); }
  public string SetLikes(int[] to, out Batch done) {
    done = null; var was = Likes(); if (was == null) return "Likeability was not found. Load your career, then press Reload."; if (to.Any(v => v < LikeMin || v > LikeMax)) return "Likeability is out of range.";
    var b = new Batch { What = "Likeability " + string.Join("/", was) + " > " + string.Join("/", to) }; Put(b, LikeAt + 8, PackLikes(to));
    if (b.New.Count == 0) return null; return Finish(b, out done);
  }
  /// Raises key to value when it is lower, with no undo entry: used by "Keep health full" every few seconds.
  public void KeepPro(uint key, uint value) { if (!IsCareer(ProMap)) return; ulong s = Slot(key); var b = s == 0 ? null : Read(s, 4); if (b != null && BitConverter.ToUInt32(b, 0) < value) Write(s, BitConverter.GetBytes(value)); }
  /// Raises any likeability bar that fell below floor, with no undo entry.
  public void KeepLikes(int[] floor) { var was = Likes(); if (was == null) return; var to = was.Zip(floor, Math.Max).ToArray(); if (!to.SequenceEqual(was)) Write(LikeAt + 8, PackLikes(to)); }
  // Line scores 0-10000 in the career map: even strength, power play, penalty kill, extra attacker, shootout. Confirmed 2026-12-21.
  public static readonly uint[] LineKeys = { 18, 19, 20, 21, 22 }; public const int LineMax = 10000;
  // Where the game starts the next section of each bar. Measured, except the forward ones: round numbers that fit four readings.
  static readonly int[] FwdCuts = { 6500, 7500, 9000 }, UnitCuts = { 3300, 6600 }, ShotCuts = { 2000, 3600, 5200, 6800, 8400 };
  /// The spot a score gives, as the number the game writes above the bar. i is the index in LineKeys.
  // shortcut: names forward lines only, add the defense pairs once a defenseman's career has been measured.
  public static string LinePlace(int i, int score) {
    var cuts = i == 0 ? FwdCuts : i == 4 ? ShotCuts : UnitCuts; int n = cuts.Length + (i == 0 ? 1 : 0) - cuts.Count(c => score >= c); if (i > 0 && n == cuts.Length) return i == 4 ? "Not picked" : "Not on it";
    return new[] { "1st", "2nd", "3rd", "4th", "5th" }[n - (i == 0 ? 1 : 0)] + (i == 0 ? " line (F)" : i == 4 ? " shooter" : " unit");
  }
  /// The five line scores, or null when no career is loaded.
  public int[] Lines() { if (!IsCareer(ProMap)) return null; var v = LineKeys.Select(k => Pro(k)).ToArray(); return v.All(x => x >= 0 && x <= LineMax) ? v.Select(x => (int)x).ToArray() : null; }
  public string SetLines(int[] to, out Batch done) {
    done = null; var was = Lines(); if (was == null) return "Line scores were not found. Load your career, then press Reload."; if (to.Any(v => v < 0 || v > LineMax)) return "Line scores are out of range.";
    var b = new Batch { What = "Line scores " + string.Join("/", was) + " > " + string.Join("/", to) }; for (int i = 0; i < to.Length; i++) if (to[i] != was[i]) Put(b, Slot(LineKeys[i]), BitConverter.GetBytes(to[i]));
    return b.New.Count == 0 ? null : Finish(b, out done);
  }
  bool IsCareer(ulong map) { if (map == 0 || MapSlot(map, Energy) == 0 || MapSlot(map, XPoints) == 0) return false; long d = Pro(map, 189); return d > 36525 && d < 73050; }
  /// Energy, health, likeability and line scores to the top, X-Factor and trait points to 99 (never lowered), as one edit.
  public string MaxPro(out Batch done) {
    done = null; if (!IsCareer(ProMap)) return "No Be a Pro career found. Load your career, then press Reload.";
    var b = new Batch { What = "Max everything" }; Action<uint, uint> up = (k, v) => { ulong s = Slot(k); if (s != 0 && Pro(k) < v) Put(b, s, BitConverter.GetBytes(v)); };
    up(Energy, 12); up(Health, 100); up(XPoints, 99); up(Traits, 99); if (Lines() != null) foreach (var k in LineKeys) up(k, LineMax); if (Likes() != null) Put(b, LikeAt + 8, PackLikes(new[] { LikeMax, LikeMax, LikeMax }));
    if (b.New.Count == 0) return null; return Finish(b, out done);
  }
  public string SetPro(uint key, uint value, string what, out Batch done) {
    done = null; ulong s = Slot(key); if (s == 0) return "No Be a Pro career found. Load your career, then press Reload.";
    var b = new Batch { What = what + " " + Pro(key) + " > " + value }; Put(b, s, BitConverter.GetBytes(value)); if (b.New.Count == 0) return null; return Finish(b, out done);
  }
  /// Player index of the coach's report (what the player card shows) whose ratings start at r, or -1.
  int ReportId(ulong r) {
    var b = Read(r - RepLead, RepLead + RepTail); if (b == null) return -1;
    int id = BitConverter.ToInt32(b, 0); if (id < 0 || id > 20000 || id != BitConverter.ToInt32(b, RepLead + 108) || BitConverter.ToInt32(b, RepLead + 100) != 0x3fffffff) return -1;
    if (b[RepLead] < 30) return -1;
    for (int i = 0; i < 26; i++) if (b[RepLead + i] > 99 || b[RepLead + 26 + i] > 5) return -1;
    return id;
  }

  /// Writes the pending edits of one player. Returns an error text, or null when every byte reads back right.
  public string Apply(Player p, out Batch done) {
    done = null; var now = ReadPlayer(p.Addr); if (now == null || now.Key != p.Key) return "MOVED";
    foreach (var kv in p.Pending) now.Pending[kv.Key] = kv.Value;
    if (p.Pending.Keys.Any(k => now.Field(k).Partner != null)) { string x = now.XProblem(); if (x != null) return x; }
    string bad = now.ContractProblem() ?? now.PosProblem(); if (bad != null) return bad;
    var b = new Batch { P = p, What = p.Name + ": " + string.Join(", ", p.Pending.Select(kv => now.Field(kv.Key).Say(now[kv.Key], kv.Value))) };
    ConcurrentBag<ulong> bag; var reps = Reports.TryGetValue(p.Index, out bag) ? bag.Where(r => ReportId(r) == p.Index).ToArray() : new ulong[0];
    b.Reports.AddRange(reps);
    Action<ulong, byte[]> put = (at, v) => Put(b, at, v);
    foreach (var f in now.Fields) {
      int want; if (!p.Pending.TryGetValue(f.Id, out want)) continue;
      int raw = f.ToRaw(want); var v = f.Size == 4 ? BitConverter.GetBytes(raw) : f.Size == 2 ? new[] { (byte)raw, (byte)(raw >> 8) } : new[] { (byte)raw };
      foreach (int o in f.At) put(p.Addr + (ulong)o, v);
      if (!f.IsRating) continue;
      put(p.Addr + (ulong)f.Next, new[] { (byte)now.Target(f) });
      foreach (var r in reps) put(r + (ulong)f.Rep, v);
    }
    if (now.Group != now.Raw[Layout.Pre + Layout.Pos]) put(p.Addr + Layout.Pos, new[] { (byte)now.Group });
    // The game opens extension talks in the last contract year and never closes them when the years go up.
    if (now.Raw[Layout.Pre + Layout.Talks] != 0 && now.Want(now.Field("YRS")) > 1) put(p.Addr + Layout.Talks, new byte[] { 0 });
    // The card draws its X-Factor icons from the report: type at 94-96, confidence at 97-99 (4 = fully scouted), tier at 112-114.
    foreach (var f in now.Fields.Where(f => f.Slot > 0 && (p.Pending.ContainsKey(f.Id) || p.Pending.ContainsKey(f.Partner.Id)))) foreach (var r in reps) {
      int kind = now.Want(f), tier = now.Want(f.Partner); ulong at = r + (ulong)f.Slot - 1;
      put(at + 94, new[] { (byte)f.ToRaw(kind) }); put(at + 97, new[] { (byte)(kind == 0 ? 0 : 4) }); put(at + 112, new[] { (byte)tier });
    }
    int ovr = now.NewOvr, target = now.NewTarget;
    if (target != now.Raw[Layout.Pre + 407] || ovr != now.Ovr) {
      put(p.Addr + 407, new[] { (byte)target });
      put(p.Addr + 410, new[] { (byte)Math.Max(Math.Max(ovr, target), (int)now.Raw[Layout.Pre + 410]) });
    }
    if (ovr != now.Ovr) {
      foreach (int o in Layout.Ovr) put(p.Addr + (ulong)o, new[] { (byte)ovr });
      foreach (var r in reps) put(r, new[] { (byte)ovr });
    }
    // The scouts' pages also hold his overall, type and potential. What they don't know yet (0 or 255) stays unknown.
    bool type = now.Pending.ContainsKey("PT"); var pot = new[] { "GL", "GT" }.Select(now.Field).ToArray();
    if (type || ovr != now.Ovr || pot.Any(now.Dirty)) foreach (var g in new[] { Page.Card, Page.Found, Page.Potential }) {
      var pages = Pages(g); ulong n; if (pages == null || !pages.TryGetValue(p.Index, out n)) continue; var page = Read(n, g.Size); if (page == null) continue; b.Pages.Add(n);
      if (g == Page.Card && ovr != now.Ovr && page[0x32] != 0) put(n + 0x32, new[] { (byte)ovr });
      if (g == Page.Card && type && page[0x35] != 3 || g == Page.Found && type) put(n + (g == Page.Card ? 0x34u : 0x32u), new[] { (byte)now.ScoutedStyle });
      if (g != Page.Found) for (uint i = 0; i < 2; i++) { uint at = (g == Page.Card ? 0x36u : 0x3au) + i; if (now.Dirty(pot[i]) && page[at] != 255) put(n + at, new[] { (byte)pot[i].ToRaw(now.Want(pot[i])) }); }
    }
    return Finish(b, out done);
  }
  void Put(Batch b, ulong at, byte[] v) { var old = Read(at, v.Length); if (old != null && !old.SequenceEqual(v)) { b.Old.Add(new KeyValuePair<ulong, byte[]>(at, old)); b.New.Add(new KeyValuePair<ulong, byte[]>(at, v)); } }
  /// Brings the return day forward to today and clears the days left and the evaluation, so the game's next day heals him its own way.
  public string Heal(Player p, out Batch done) {
    done = null; var now = ReadPlayer(p.Addr); if (now == null || now.Key != p.Key) return "MOVED";
    if (!now.Injured) return p.Name + " is not injured."; if (Today == null) return "Today's date in the game isn't known yet. Try again after the players have loaded.";
    var b = new Batch { P = p, What = p.Name + ": injury healed" };
    Put(b, p.Addr + 0x93, BitConverter.GetBytes((ushort)(Today.Value.Date - new DateTime(1900, 1, 1)).TotalDays)); Put(b, p.Addr + 0x121, new byte[] { 0, 0 });
    return Finish(b, out done);
  }
  string Finish(Batch b, out Batch done) {
    done = null; Log("EDIT " + b.What, b); string err = Commit(b.New, b.Old); if (err != null) return err;
    Undo.Push(b); done = b; return null;
  }
  /// Writes the pending edits of all given coaches, as one edit to undo.
  public string Apply(List<Coach> edited, out Batch done) {
    done = null; var b = new Batch(); var what = new List<string>();
    foreach (var c in edited) {
      var now = ReadCoach(c.Rate, c.Bio); if (now == null || now.Key != c.Key) return "MOVED";
      foreach (var f in now.Fields) {
        int v; if (!c.Pending.TryGetValue(f.Id, out v)) continue; ulong n = c.Rate;
        if (f.Slot < 6) Put(b, n + 48 + 2 * (ulong)f.Slot, BitConverter.GetBytes((ushort)Coach.PointsFor(v)));
        else if (f.Slot == 6) { Put(b, n + 75, new[] { (byte)(10 - v) }); Put(b, n + 79, new[] { (byte)Coach.OverallFor(v) }); }
        else Put(b, n + 82, new[] { (byte)now.PresetFor(v) });
      }
      b.Coaches.Add(c); what.Add(c.Name + ": " + string.Join(", ", now.Fields.Where(c.Dirty).Select(f => f.Say(now.Get(f), c.Pending[f.Id]))));
    }
    b.What = string.Join("; ", what); return Finish(b, out done);
  }
  // Draft picks: one 8-byte row per pick in the game's franchise database, found by the table's hash. Fields are bit runs named by 4-letter tags.
  const ulong Database = 0x90fa476a8;   // fixed place in the game's own data
  const uint PickTable = 0xf30185e2;
  /// The first len bytes of the schema of the database table with this hash, or null when it is not there.
  byte[] Schema(uint hash, int len) {
    ulong tables = Ptr(Ptr(Ptr(Database) + 0x68) + 8), list = Ptr(tables + 0x30); var nb = Read(tables + 0x38, 4); if (list == 0 || nb == null) return null;
    for (int i = 0, n = BitConverter.ToInt32(nb, 0); i < n && i < 1000; i++) {
      var t = Read(list + (ulong)i * 0x68, 0x68); if (t != null && BitConverter.ToUInt32(t, 0x10) == hash) return Read(BitConverter.ToUInt64(t, 0x28), len);
    }
    return null;
  }
  /// Rows in the database table with this hash, or -1 when it is not there.
  public int Rows(uint hash) { var s = Schema(hash, 0x8a); return s == null ? -1 : BitConverter.ToUInt16(s, 0x88); }
  /// First and last day of the game's calendar table 01269689 (ZPUX = bits 0-15, vHhZ = bits 16-31, days since 1900). Jan 3 to Sep 30, 2026 in a new Be a Pro career.
  public bool Calendar(out DateTime from, out DateTime to) {
    from = to = DateTime.MinValue; var s = Schema(0x01269689, 0x94 + 16 * 5); if (s == null || s[6] != 5) return false;
    Func<int, string> name = k => Encoding.ASCII.GetString(s, 0x94 + 16 * k + 4, 4); Func<int, int> bit = k => BitConverter.ToInt32(s, 0x94 + 16 * k), width = k => BitConverter.ToInt32(s, 0x9c + 16 * k);
    if (name(1) != "ZPUX" || bit(1) != 0 || width(1) != 16 || name(2) != "vHhZ" || bit(2) != 16 || width(2) != 16 || BitConverter.ToInt32(s, 0x10) != 8) return false;
    int count = BitConverter.ToUInt16(s, 0x88); var data = count > 0 && count <= 4096 ? Read(BitConverter.ToUInt64(s, 0x68), count * 8) : null; if (data == null) return false;
    var day0 = new DateTime(1900, 1, 1); var rows = Enumerable.Range(0, count).Select(k => BitConverter.ToUInt64(data, k * 8)).ToList();
    from = day0.AddDays(rows.Min(v => (int)(v >> 16 & 0xffff))); to = day0.AddDays(rows.Max(v => (int)(v & 0xffff))); return true;
  }
  /// "Franchise" when the franchise's scouts are loaded, "Be a Pro" when its table 1B389272 has rows (empty in a franchise; also empty in a fresh launch) or the career map was found, else null.
  public string Mode() { return StaffList(ScoutStaff.List).Count > 0 ? "Franchise" : Rows(0x1b389272) > 0 || ProMap != 0 && MapSlot(ProMap, Energy) != 0 ? "Be a Pro" : null; }
  /// Every pick of the coming six drafts, or an empty list when the table is not where it should be.
  public List<Pick> Picks() {
    var r = new List<Pick>(); ulong tables = Ptr(Ptr(Ptr(Database) + 0x68) + 8), list = Ptr(tables + 0x30); var nb = Read(tables + 0x38, 4); if (list == 0 || nb == null) return r;
    for (int i = 0, n = BitConverter.ToInt32(nb, 0); i < n && i < 1000; i++) {
      var t = Read(list + (ulong)i * 0x68, 0x68); if (t == null || BitConverter.ToUInt32(t, 0x10) != PickTable) continue;
      var s = Read(BitConverter.ToUInt64(t, 0x28), 0x90 + 16 * 16); if (s == null || s[6] > 16 || BitConverter.ToInt32(s, 0x10) != 8) return r;
      var at = new Dictionary<string, int>(); for (int k = 0; k < s[6]; k++) at[Encoding.ASCII.GetString(s, 0x94 + 16 * k + 4, 4)] = BitConverter.ToInt32(s, 0x94 + 16 * k) | BitConverter.ToInt32(s, 0x9c + 16 * k) << 16;
      if (!new[] { "qFnd", "KWpX", "GFcg", "Uwdb", "XSWT" }.All(at.ContainsKey)) return r;
      ulong rows = BitConverter.ToUInt64(s, 0x68); int count = BitConverter.ToUInt16(s, 0x88); var data = count > 0 && count <= 4096 ? Read(rows, count * 8) : null; if (data == null) return r;
      for (int k = 0; k < count; k++) {
        ulong v = BitConverter.ToUInt64(data, k * 8); Func<string, int> f = id => (int)(v >> (at[id] & 0xffff) & ((1UL << (at[id] >> 16)) - 1));
        r.Add(new Pick { Addr = rows + (ulong)k * 8, Bits = v, OwnerAt = at["Uwdb"], Year = 1900 + f("qFnd"), Round = f("KWpX"), From = f("GFcg") - 1, Owner = f("Uwdb") - 1, Used = f("XSWT") != 0 });
      }
      return r;
    }
    return r;
  }
  /// Moves players and picks to other teams, as one edit to undo. Players keep their contract; one in the AHL stays in the AHL of his new club.
  public string Trade(List<KeyValuePair<Player, int>> players, List<KeyValuePair<Pick, int>> picks, out Batch done) {
    done = null; var b = new Batch(); var what = new List<string>();
    foreach (var kv in players) {
      var now = ReadPlayer(kv.Key.Addr); if (now == null || now.Key != kv.Key.Key) return "MOVED"; int from = now.Raw[Layout.Pre + Layout.Team], to = kv.Value, club = now.Raw[Layout.Pre + Layout.Club];
      if (from >= 32 || to >= 32 || from == to) continue;
      Put(b, now.Addr + Layout.Team, new[] { (byte)to }); if (club == from) Put(b, now.Addr + Layout.Club, new[] { (byte)to }); else if (club == Layout.Farm[from]) Put(b, now.Addr + Layout.Club, new[] { (byte)Layout.Farm[to] });
      what.Add(now.Name + " " + Layout.Teams[from] + " > " + Layout.Teams[to]);
    }
    foreach (var kv in picks) {
      var p = kv.Key; var now = Read(p.Addr, 8); if (now == null || BitConverter.ToUInt64(now, 0) != p.Bits) return "MOVED";
      ulong mask = ((1UL << (p.OwnerAt >> 16)) - 1) << (p.OwnerAt & 0xffff), v = p.Bits & ~mask | (ulong)(kv.Value + 1) << (p.OwnerAt & 0xffff);
      Put(b, p.Addr, BitConverter.GetBytes(v)); what.Add(p + " " + Layout.Teams[p.Owner] + " > " + Layout.Teams[kv.Value]);
    }
    if (b.New.Count == 0) return "Nothing to move.";
    b.What = "Trade: " + string.Join("; ", what); return Finish(b, out done);
  }
  /// Your team's scouts, best first. Empty when the list is not there (no franchise open).
  public List<ScoutStaff> Scouts() { return StaffList(ScoutStaff.List).Values.Select(n => ScoutStaff.Parse(n, Read(n, ScoutStaff.Len))).Where(x => x != null).OrderByDescending(x => x.Raw[0x95]).ThenBy(x => x.Name).ToList(); }
  public string Apply(List<ScoutStaff> edited, out Batch done) {
    done = null; var b = new Batch(); var what = new List<string>();
    foreach (var c in edited) {
      var now = ScoutStaff.Parse(c.Addr, Read(c.Addr, ScoutStaff.Len)); if (now == null || now.Key != c.Key) return "MOVED";
      foreach (var f in ScoutStaff.Fields) { int v; if (c.Pending.TryGetValue(f.Id, out v)) Put(b, c.Addr + (ulong)f.At[0], new[] { (byte)f.ToRaw(v) }); }
      what.Add(c.Name + ": " + string.Join(", ", ScoutStaff.Fields.Where(c.Dirty).Select(f => f.Say(now.Get(f), c.Pending[f.Id]))));
    }
    b.What = string.Join("; ", what); return Finish(b, out done);
  }
  public bool Reread(Coach c) { var n = ReadCoach(c.Rate, c.Bio); if (n == null || n.Key != c.Key) return false; c.Raw = n.Raw; return true; }
  public string UndoLast(out Batch b) {
    b = Undo.Peek(); var now = b.P == null ? null : ReadPlayer(b.P.Addr);
    if (b.P == null && b.Coaches.Count == 0) { if (b.New.Any(kv => { var x = Read(kv.Key, kv.Value.Length); return x == null || !x.SequenceEqual(kv.Value); })) return "The game has changed this since the edit, so it can't be undone here."; }
    else if (b.P == null) { if (!b.Coaches.All(Reread)) return "That coach has moved in memory since the edit, so it can't be undone here. Set the old value by hand."; }
    else if (now == null || now.Key != b.P.Key || b.Reports.Any(r => ReportId(r) != now.Index) || b.Pages.Any(n => { var x = Read(n + 32, 4); return x == null || BitConverter.ToInt32(x, 0) != now.Index; })) return "That player has moved in memory since the edit, so it can't be undone here. Set the old value by hand.";
    Log("UNDO " + b.What, null); string err = Commit(b.Old, b.New); if (err == null) Undo.Pop(); return err;
  }
  string Commit(List<KeyValuePair<ulong, byte[]>> to, List<KeyValuePair<ulong, byte[]>> from) {
    for (int i = 0; i < to.Count; i++) {
      byte[] back = null; if (Write(to[i].Key, to[i].Value)) back = Read(to[i].Key, to[i].Value.Length);
      if (back != null && back.SequenceEqual(to[i].Value)) continue;
      for (; i >= 0; i--) Write(from[i].Key, from[i].Value);
      return "The game did not take the change. Everything was put back.";
    }
    return null;
  }

  // Line chemistry is worked out anew each time from player types and the coach's system, so there is no number to overwrite.
  // Six calls in the game's code go through a few lines of our own instead. Those put in the chosen bonus for the user's team and leave every other team alone.
  const ulong Cave = 0x90bfade00;   // unused bytes at the end of the game's code; bonus, then score, then our lines from +0x10
  const ulong Lookup = 0x9038c3220, Screen = 0x903c74710, Roster = 0x903f360e0;
  static readonly ulong[] ChemCalls = { 0x903c84faf, 0x903c8537b, 0x903c857af, 0x903c85bdb, 0x903f340a8, 0x903846e65 };   // simulated games: forwards, defence, power play, penalty kill; lines screen; line score
  static readonly ulong[] ChemWas = { Lookup, Lookup, Lookup, Lookup, Screen, Roster };
  static readonly byte[] Scores = { 0, 15, 31, 36, 42, 47, 56, 66, 73, 80, 86, 94, 99 };   // the game's own 0-99 score that goes with a bonus of -6 to +6
  static byte[] Call(ulong at, ulong to) { return new byte[] { 0xe8 }.Concat(BitConverter.GetBytes((int)(long)(to - at - 5))).ToArray(); }
  static byte[] ChemCode(out ulong[] entry) {
    var c = new List<byte>(); Action<string> b = s => c.AddRange(s.Split(' ').Select(x => Convert.ToByte(x, 16)));
    Action<string, ulong> r = (s, to) => { b(s); c.AddRange(BitConverter.GetBytes((int)(long)(to - (Cave + 0x10 + (ulong)c.Count + 4)))); };   // ends in a distance from here
    Func<ulong> here = () => Cave + 0x10 + (ulong)c.Count;
    // eax = the user's team, or the lowest number when no franchise is open. Touches nothing else. Same checks as TeamOf.
    ulong team = here(); r("48 8b 05", Coach.UserTeam); b("48 85 c0 74 16 80 b8 c9 1b 00 00 01 75 0d 80 b8 41 16 00 00 01 75 04 8b 40 1c c3 b8 00 00 00 80 c3");
    // Simulated games. The caller keeps its own caller's r15, the team being worked out, at rbp-8.
    ulong sim = here(); r("e8", team); b("3b 45 f8"); r("0f 85", Lookup); r("0f be 05", Cave); b("c3");
    // Lines screen: let the game fill in its list, then put bonus (+c) and score (+10) into each line that has one (+8).
    ulong screen = here(); b("52"); r("e8", Screen); b("5a"); r("e8", team); b("85 c0 78 30 8b 8a 98 00 00 00 48 8b 52 10"); r("0f be 05", Cave); r("44 0f b6 05", Cave + 1); b("ff c9 78 13 83 7a 08 00 74 07 89 42 0c 44 89 42 10 48 83 c2 18 eb e9 c3");
    // Score of one line of any team (esi). 0 means the line is not filled, and stays.
    ulong line = here(); b("56"); r("e8", Roster); b("5e 85 c0 7e 14 89 c1"); r("e8", team); b("39 f0 89 c8 75 07"); r("0f b6 05", Cave + 1); b("c3");
    entry = new[] { sim, sim, sim, sim, screen, line }; return c.ToArray();
  }
  /// The bonus the game is held at right now, or null when its own chemistry counts.
  public int? Chemistry() {
    ulong[] entry; ChemCode(out entry); var v = Read(Cave, 1); if (v == null) return null;
    for (int i = 0; i < ChemCalls.Length; i++) { var b = Read(ChemCalls[i], 5); if (b == null || !b.SequenceEqual(Call(ChemCalls[i], entry[i]))) return null; }
    return (sbyte)v[0];
  }
  /// Holds every filled line of the user's team at this bonus (-6 to +6), or gives the game its own chemistry back with null. Returns an error text or null.
  public string HoldChemistry(int? bonus) {
    ulong[] entry; var code = ChemCode(out entry); var to = new List<KeyValuePair<ulong, byte[]>>(); var from = new List<KeyValuePair<ulong, byte[]>>();
    if (bonus < -6 || bonus > 6) return "Chemistry goes from -6 to +6.";
    if (!Self && Native.NtSuspendProcess(h) != 0) return "Windows won't let the editor pause the game. Run the editor as administrator.";
    try {
      Action<ulong, byte[], byte[]> set = (a, old, v) => { to.Add(new KeyValuePair<ulong, byte[]>(a, v)); from.Add(new KeyValuePair<ulong, byte[]>(a, old)); };
      const string other = "This version of the game or emulator is different here, so chemistry can't be held. Nothing was changed.";
      // Our lines stay behind when it is turned off: the game may be in the middle of them.
      if (bonus != null) {
        var was = Read(Cave, 16 + code.Length); if (was == null || was.Any(x => x != 0) && !was.Skip(16).SequenceEqual(code)) return other;
        set(Cave, was, new[] { (byte)(sbyte)bonus.Value, Scores[bonus.Value + 6] }.Concat(new byte[14]).Concat(code).ToArray());
      }
      for (int i = 0; i < ChemCalls.Length; i++) {
        ulong a = ChemCalls[i]; byte[] now = Read(a, 5), game = Call(a, ChemWas[i]), ours = Call(a, entry[i]); if (now == null || !now.SequenceEqual(game) && !now.SequenceEqual(ours)) return other;
        set(a, now, bonus == null ? game : ours);
      }
      string err = Commit(to, from); if (err == null) Log("LINE CHEMISTRY " + (bonus == null ? "off" : "held at " + bonus.Value.ToString("+0;-0;0")), null); return err;
    } finally { if (!Self) Native.NtResumeProcess(h); }
  }
  public static readonly string LogPath = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "NHL27 Live Editor log.txt");
  static void Log(string s, Batch b) {
    try { File.AppendAllText(LogPath, DateTime.Now.ToString("s") + " " + s + "\r\n" + (b == null ? "" : string.Concat(b.Old.Select((o, i) => "    " + o.Key.ToString("x") + " " + BitConverter.ToString(o.Value) + " > " + BitConverter.ToString(b.New[i].Value) + "\r\n")))); } catch (IOException) { } catch (UnauthorizedAccessException) { }
  }
}

/// One draft pick: a row in the game's pick table. OwnerAt is the bit offset of the owner, with its width in the high half.
class Pick {
  public ulong Addr, Bits; public int OwnerAt, Year, Round, From, Owner; public bool Used;
  public override string ToString() { return Year + " round " + Round + (From >= 0 && From < 32 ? " (" + Layout.Teams[From] + ")" : ""); }
}

/// One of your team's scouts: a node in the game's scout tree, read whole (0xa0 bytes). Grades are 1 (E) to 10 (A+).
class ScoutStaff : IEdit {
  public const ulong List = 0x91054baa0;   // fixed place in the game's own data
  public const int Len = 0xa0;
  public static readonly string[] Regions = { "NHL Pacific", "NHL Central", "NHL Metropolitan", "NHL Atlantic", "AHL Pacific", "AHL Central", "AHL North", "AHL Atlantic", "WHL", "OHL", "QMJHL",
    "USA West", "USA Central", "USA East", "DEL", "NLA", "Extraliga", "ICE", "SHL", "Liiga", "Allsvenskan", "Russia", "Rest of the World" };
  static readonly string[] Families = "NHL NHL NHL NHL AHL AHL AHL AHL CHL CHL CHL USA USA USA Europe Europe Europe Europe Nordic Nordic Nordic Russia Russia".Split(' ');
  // In the card's order, each with its byte: matched against three scouts' cards (Sailio, Johnsson, Kotalik).
  static readonly string[] Abilities = { "Skater - Shooting", "Skater - Senses", "Skater - Puck Skills", "Skater - Physical", "Skater - Defense", "Skater - Skating",
    "Goalie - Reflexes", "Goalie - Athletics", "Goalie - Puck Control", "Character Assessment", "Team Strengths", "Scout Efficiency", "Prospect Discovery", "X-Factor Attribute" };
  static readonly int[] AbilityAt = { 0, 2, 1, 4, 5, 3, 6, 8, 7, 9, 10, 11, 12, 13 };
  static readonly string[] Grades = "A+ A A- B B- C C- D D- E".Split(' ');
  static readonly int[] Down = Enumerable.Range(1, 10).Reverse().ToArray();
  static Field G(string id, string label, string group, int at) { return new Field { Id = id, Label = label, Group = group, At = new[] { at }, Max = 9, Options = Grades, Codes = Down, Exact = true }; }
  public static readonly Field[] Fields = new[] { G("OVR", "Scout overall", "Scout", 0x95), new Field { Id = "HOME", Label = "Home region", Group = "Scout", At = new[] { 0x97 }, Max = 22, Options = Regions, Codes = Enumerable.Range(0, 23).ToArray(), Exact = true },
    // The game has no type byte: a scout whose home region is in the NHL or AHL is a pro scout (every amateur and every NHL-region hire seen agrees).
    new Field { Id = "TYPE", Label = "Type", Group = "Scout", At = new[] { 0x97 }, Max = 1, Options = new[] { "Amateur", "Pro" }, Codes = new[] { 8, 0 } } }
    .Concat(Regions.Select((r, i) => G("R" + i, r, Families[i], 0x58 + i))).Concat(Abilities.Select((a, i) => G("A" + i, a, "Evaluation abilities", 0x72 + AbilityAt[i]))).ToArray();

  public ulong Addr; public byte[] Raw; public int Id; public string Name, Key;
  public readonly Dictionary<string, int> Pending = new Dictionary<string, int>();
  public int Get(Field f) { return f.Id == "TYPE" ? (Raw[0x97] < 8 ? 1 : 0) : Array.IndexOf(f.Codes, (int)Raw[f.At[0]]); }
  public int Want(Field f) { int v; return f.Id == "TYPE" ? (Want(Fields[1]) < 8 ? 1 : 0) : Pending.TryGetValue(f.Id, out v) ? v : Get(f); }
  /// Type moves the home region to the scout's best-known region of the other kind.
  public void Set(Field f, int v) {
    if (f.Id == "TYPE") { if (v != Want(f)) Set(Fields[1], Enumerable.Range(v == 1 ? 0 : 8, v == 1 ? 8 : 15).OrderByDescending(r => Want(Fields[3 + r])).First()); return; }
    if (v == Get(f)) Pending.Remove(f.Id); else Pending[f.Id] = v; }
  public bool Dirty(Field f) { return Pending.ContainsKey(f.Id); }
  public int Age { get { return Raw[0x8e]; } }
  public int Salary { get { return BitConverter.ToInt32(Raw, 0x88); } }
  public string Grade(string id) { var f = Fields.First(x => x.Id == id); return f.Options[Math.Max(0, Want(f))]; }

  static string Str(byte[] b, int o) { int e = Array.IndexOf(b, (byte)0, o, 26); return e < 0 ? "" : Encoding.UTF8.GetString(b, o, e - o); }
  /// Null unless the bytes really look like a scout.
  public static ScoutStaff Parse(ulong at, byte[] b) {
    if (b == null || b.Length < Len) return null; int id = BitConverter.ToInt32(b, 0x20);
    if (id <= 0 || id > 100000 || BitConverter.ToInt32(b, 0x84) != id || b[0x97] > 22) return null;
    var s = new ScoutStaff { Addr = at, Raw = b, Id = id, Name = Str(b, 0x24) + " " + Str(b, 0x3e) };
    if (s.Name.Length < 3 || s.Name.Any(c => c == '\uFFFD' || char.IsControl(c)) || Fields.Any(f => s.Get(f) < 0)) return null;
    s.Key = id + "|" + s.Name; return s;
  }
}
