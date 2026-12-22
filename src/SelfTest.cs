// Writes to a COPY of a player inside this test program, never to the game. Build and run with test.cmd while a franchise is open.
using System; using System.Collections.Concurrent; using System.Diagnostics; using System.Linq; using System.Runtime.InteropServices;
static class SelfTest {
  static void Ok(bool b, string what) { Console.WriteLine((b ? "ok    " : "FAIL  ") + what); if (!b) Environment.ExitCode = 1; }
  static void Main() {
    string err; var live = Game.Attach(out err); if (live == null) { Console.WriteLine("start the game first " + err); return; }
    Func<string, DateTime?> pd = t => Game.ParseDate(System.Text.Encoding.ASCII.GetBytes(t + "\0"));
    Ok(pd("09/18/2026") == new DateTime(2026, 9, 18) && pd("18/09/2026") == new DateTime(2026, 9, 18) && pd("02/30/2027") == null && pd("ab/cd/2026") == null, "reads the franchise date");
    live.Scan(); var ps = Game.Real(live.Found).ToArray(); Console.WriteLine(ps.Length + " players, " + (live.Found.Count - ps.Length) + " leftover records skipped");
    var mc = ps.First(x => x.Name == "Connor McDavid"); Ok(mc.Age(new DateTime(2027, 1, 12)) == 29 && mc.Age(new DateTime(2027, 1, 13)) == 30, "McDavid turns 30 on 13 January 2027; franchise date now " + live.Today + ", age " + (live.Today == null ? "-" : mc.Age(live.Today.Value).ToString()));
    foreach (var name in new[] { "Connor McDavid", "Connor Hellebuyck", "Landon DuPont" }) {
      var src = ps.FirstOrDefault(x => x.Name == name); if (src == null) { Console.WriteLine("no " + name); continue; }
      long m = Marshal.AllocHGlobal(4096).ToInt64() & ~7L; m += 8; Marshal.Copy(src.Raw, 0, new IntPtr(m), src.Raw.Length);
      var me = Game.Attach(Process.GetCurrentProcess(), out err); ulong rep = 0; ConcurrentBag<ulong> bag;
      if (live.Reports.TryGetValue(src.Index, out bag)) { rep = (ulong)m + 1500; Marshal.Copy(live.Read(bag.First() - 64, 224), 0, new IntPtr((long)rep - 64), 224); me.Reports[src.Index] = new ConcurrentBag<ulong> { rep }; }
      var p = me.ReadPlayer((ulong)m + Layout.Pre); var r0 = rep == 0 ? null : me.Read(rep - 64, 224); Batch b;
      var f = p.Ratings.Last(); int old = p[f.Id]; p.Pending[f.Id] = 50; p.Pending["GL"] = 2; p.Pending["GT"] = 4; p.Pending["SAL"] = 5000000; p.Pending["HT"] = 75; var xf = p.Field("X1"); int kind = (p["X1"] + 5) % 5 + 1; while (p.Fields.Any(z => z.Slot > 1 && z.Get(p.Raw) == kind)) kind++; p.Set(xf, kind); p.Set(xf.Partner, 2); int bias = p.IsGoalie ? 0 : (p["SPB"] + 7) % 16; if (!p.IsGoalie) p.Set(p.Field("SPB"), bias); int want = p.NewOvr;
      Ok(me.Apply(p, out b) == null, name + ": apply"); var q = me.ReadPlayer(p.Addr);
      Ok(q[f.Id] == 50 && q["GL"] == 2 && q["GT"] == 4 && q["SAL"] == 5000000 && q["HT"] == 75 && q["X1"] == kind && q["T1"] == 2 && q["SPB"] == bias && (q.Field("SPB") == null) == q.IsGoalie && q.Ovr == want, "  values read back; " + f.Label + " " + old + " > 50, overall " + src.Ovr + " > " + q.Ovr + ", shoot/pass " + src["SPB"] + " > " + q["SPB"] + ", X-Factors [" + src.XNames + "] > [" + q.XNames + "], potential " + src.Pot + " > " + q.Pot);
      Ok(f.At.All(o => f.Raw(q.Raw, o) == 50) && (rep == 0 || me.Read(rep + (ulong)f.Rep, 1)[0] == 50), "  every copy changed" + (rep == 0 ? " (no report)" : " and the report"));
      var touched = Enumerable.Range(0, Layout.Len).Where(i => q.Raw[i] != src.Raw[i]).Select(i => i - Layout.Pre).ToArray(); var allowed = f.At.Concat(new[] { f.Next, 413, 416, 563, 95, 96, 287, 407, 410 }).Concat(Enumerable.Range(xf.At[0], 4)).Concat(Enumerable.Range(xf.Partner.At[0], 4)).Concat(Layout.Ovr);
      Ok(touched.All(allowed.Contains), "  nothing else touched (" + touched.Length + " bytes)");
      if (rep != 0) { var r1 = me.Read(rep - 64, 224); var moved = Enumerable.Range(0, 224).Where(i => r0[i] != r1[i]).Select(i => i - 64).ToArray();
        Ok(r1[64 + 94] == xf.ToRaw(kind) && r1[64 + 97] == 4 && r1[64 + 112] == 2 && moved.All(new[] { 0, f.Rep, 94, 97, 112 }.Contains), "  the card's X-Factor changed and nothing else in the report (" + string.Join(" ", moved) + ")"); }
      Ok(me.UndoLast(out b) == null && me.ReadPlayer(p.Addr).Raw.SequenceEqual(src.Raw) && (rep == 0 || me.Read(rep - 64, 224).SequenceEqual(r0)), "  undo restores every byte");
      var u = me.ReadPlayer(p.Addr); u.Set(u.Field("X1"), 0); Ok(u.Want(u.Field("T1")) == 0, "  removing an X-Factor removes its tier");
      u.Pending.Clear(); u.Set(u.Field("X1"), 4); u.Set(u.Field("X2"), 4); Ok(u.XProblem() != null && me.Apply(u, out b) != null, "  refuses the same X-Factor twice");
      u.Pending.Clear(); for (int i = 1; i < 4; i++) { u.Set(u.Field("X" + i), i); u.Set(u.Field("T" + i), i); } var set = u.Pending.Keys.ToArray(); Ok(me.Apply(u, out b) == null, "  apply three X-Factors: " + b.What); var three = me.ReadPlayer(p.Addr);
      Ok(Enumerable.Range(1, 3).All(i => three["X" + i] == i && three["T" + i] == i && (rep == 0 || !set.Contains("X" + i) && !set.Contains("T" + i) || me.Read(rep + 93 + (ulong)i, 1)[0] == three.Field("X" + i).ToRaw(i) && me.Read(rep + 111 + (ulong)i, 1)[0] == i)) && me.UndoLast(out b) == null && me.ReadPlayer(p.Addr).Raw.SequenceEqual(src.Raw), "  all three read back, on the card too, and undo");
      Marshal.WriteByte(new IntPtr(m + Layout.Pre), (byte)'X'); p.Pending["NO"] = 5; Ok(me.Apply(p, out b) == "MOVED", "  refuses when another player sits there");
    }
    var gs = ps.Where(x => x.IsGoalie).ToArray(); Ok(gs.All(x => Enumerable.Range(1, 3).All(i => x["X" + i] >= 0 && x["T" + i] >= 0 && (x["X" + i] > 0) == (x["T" + i] > 0))), "every goalie's three X-Factor slots hold something we know; filled: " + string.Join("/", Enumerable.Range(1, 3).Select(i => gs.Count(x => x["X" + i] > 0))) + " of " + gs.Length);
    Ok(ps.Where(x => !x.IsGoalie).All(x => x["SPB"] <= 15), "every skater's shoot/pass bias is 0-15");
    Ok(live.Mode() != null, "the game is in " + (live.Mode() ?? "no mode we know") + (live.Mode() == "Be a Pro" ? "; table 1B389272 has " + live.Rows(0x1b389272) + " rows" : ""));
    if (live.Mode() == "Be a Pro") { DateTime a, z; Ok(live.Calendar(out a, out z) && live.Today >= a && live.Today <= z, "Be a Pro: today " + live.Today + " is inside the calendar " + a.ToString("yyyy-MM-dd") + " to " + z.ToString("yyyy-MM-dd")); }
    ProMap(); LikeTable(); LineScores(); if (live.Mode() == "Be a Pro") { var ln = live.Lines(); Ok(ln != null, "be a pro: line scores " + string.Join("/", ln ?? new int[0])); Ok(live.Pro(Game.Money) >= 0, "be a pro: money " + live.Pro(Game.Money)); } if (live.Mode() == "Be a Pro") { var lk = live.Likes(); Ok(lk != null && live.Pro(Game.Traits) >= 0, "be a pro: likeability " + string.Join("/", lk ?? new int[0]) + ", trait points " + live.Pro(Game.Traits)); } if (live.Mode() == "Be a Pro") Ok(live.Pro(Game.Energy) >= 0, "be a pro: career map found, energy " + live.Pro(Game.Energy) + ", X-Factor points " + live.Pro(Game.XPoints) + ", trait points " + live.Pro(Game.Traits));
    Heals(live, ps); Scouts(live); Contracts(live, ps); Positions(ps); Trades(live, ps); Fresh(live, ps); Scouting(live, ps);
    Coaches(live); Chemistry(live);
  }
  static void Heals(Game live, Player[] ps) {
    string err; Batch b; var hurt = ps.FirstOrDefault(p => p.Injured); if (hurt == null) { Console.WriteLine("skipped the heal test: nobody is injured"); return; }
    long m = (Marshal.AllocHGlobal(4096).ToInt64() & ~7L) + 8; Marshal.Copy(hurt.Raw, 0, new IntPtr(m), hurt.Raw.Length); var me = Game.Attach(Process.GetCurrentProcess(), out err); me.Today = live.Today;
    var c = me.ReadPlayer((ulong)(m + Layout.Pre)); Ok(c != null && c.Injured, "heal: " + hurt.Name + ", " + hurt.Injury);
    Ok(me.Heal(c, out b) == null, "  heal applies"); var q = me.ReadPlayer(c.Addr); var touched = Enumerable.Range(0, q.Raw.Length).Where(i => q.Raw[i] != hurt.Raw[i]).Select(i => i - Layout.Pre).ToArray();
    Ok(!q.Injured && touched.All(i => i == 0x93 || i == 0x94 || i == 0x121 || i == 0x122) && new DateTime(1900, 1, 1).AddDays(BitConverter.ToUInt16(q.Raw, Layout.Pre + 0x93)) == live.Today.Value.Date, "  back today, days left 0, nothing else touched");
    Ok(me.Heal(q, out b) != null, "  refuses a healthy player"); Ok(me.UndoLast(out b) == null && me.ReadPlayer(c.Addr).Raw.SequenceEqual(hurt.Raw), "  undo restores every byte");
  }
  // A copy of the career int map in our own memory: 97 buckets, energy (242) chained behind another key, X-Factor points (235) alone.
  static void ProMap() {
    string err; Batch b; var me = Game.Attach(Process.GetCurrentProcess(), out err); long m = (Marshal.AllocHGlobal(4096).ToInt64() + 15) & ~15L, bk = m + 0x40, en = bk + 97 * 8, other = en + 16, xf = other + 16;
    var z = new byte[4096 - 16]; Marshal.Copy(z, 0, new IntPtr(m), z.Length); Action<long, long> q = (at, v) => Marshal.WriteInt64(new IntPtr(at), v);
    q(m + 0x20, 0x400000003f800000); q(m + 0x10, bk); Marshal.WriteInt32(new IntPtr(m + 0x18), 97); q(bk + 242 % 97 * 8, other); q(other, 145 | 5L << 32); q(other + 8, en); q(en, 242 | 7L << 32); q(bk + 235 % 97 * 8, xf); q(xf, 235); q(bk + 189 % 97 * 8, xf + 16); q(xf + 16, 189 | 46162L << 32);
    var before = new byte[0x40 + 97 * 8 + 64]; Marshal.Copy(new IntPtr(m), before, 0, before.Length); me.ProMap = (ulong)m;
    Ok(me.Pro(Game.Energy) == 7 && me.Pro(Game.XPoints) == 0 && me.Pro(145) == 5 && me.Pro(1) == -1, "be a pro: reads energy 7 behind another key, X-Factor points 0");
    Ok(me.SetPro(Game.Energy, 20, "Energy", out b) == null && me.SetPro(Game.XPoints, 38, "X-Factor points", out b) == null && me.Pro(Game.Energy) == 20 && me.Pro(Game.XPoints) == 38 && me.Pro(145) == 5, "  sets energy 20 and X-Factor points 38, touches nothing else");
    me.TraitSlot = (ulong)(xf + 32); Ok(me.Pro(Game.Traits) == 0 && me.SetPro(Game.Traits, 9, "Trait points", out b) == null && me.Pro(Game.Traits) == 9 && me.Pro(Game.Energy) == 20, "  trait points: reads 0, sets 9, energy untouched"); me.UndoLast(out b); me.TraitSlot = 0;
    me.KeepPro(Game.Energy, 5); bool low = me.Pro(Game.Energy) == 20; me.KeepPro(Game.Energy, 25); Ok(low && me.Pro(Game.Energy) == 25, "  keep full: raises 20 to 25, never lowers"); q(en, 242 | 20L << 32);
    int undos = me.Undo.Count; me.TraitSlot = (ulong)(xf + 32); Ok(me.MaxPro(out b) == null && me.Pro(Game.Energy) == 12 + 8 && me.Pro(Game.XPoints) == 99 && me.Pro(Game.Traits) == 99 && me.Undo.Count == undos + 1, "  max everything: one edit, never lowers energy 20");
    me.UndoLast(out b); Ok(me.Pro(Game.XPoints) == 38 && me.Pro(Game.Traits) == 0, "  one undo takes all of it back"); me.TraitSlot = 0;
    q(xf + 16, 189 | 5L << 32); me.KeepPro(Game.Energy, 30); Ok(me.Pro(Game.Energy) == 20 && me.MaxPro(out b) != null, "  writes nothing when the career is no longer there"); q(xf + 16, 189 | 46162L << 32);
    me.UndoLast(out b); me.UndoLast(out b); var after = new byte[before.Length]; Marshal.Copy(new IntPtr(m), after, 0, after.Length); Ok(after.SequenceEqual(before), "  undo restores every byte");
  }
  static void LineScores() {
    string err; Batch b; var me = Game.Attach(Process.GetCurrentProcess(), out err); long m = (Marshal.AllocHGlobal(4096).ToInt64() + 15) & ~15L, bk = m + 0x40, en = bk + 97 * 8; Marshal.Copy(new byte[4000], 0, new IntPtr(m), 4000);
    Marshal.WriteInt64(new IntPtr(m + 0x10), bk); Marshal.WriteInt32(new IntPtr(m + 0x18), 97); long at = en;
    foreach (var kv in new[] { new[] { 242, 12 }, new[] { 235, 99 }, new[] { 189, 46162 }, new[] { 18, 8000 }, new[] { 19, 6200 }, new[] { 20, 7137 }, new[] { 21, 6565 }, new[] { 22, 6554 }, new[] { 23, 8000 }, new[] { 69, 50000 } }) { Marshal.WriteInt64(new IntPtr(at), kv[0] | (long)kv[1] << 32); Marshal.WriteInt64(new IntPtr(at + 8), Marshal.ReadInt64(new IntPtr(bk + kv[0] % 97 * 8))); Marshal.WriteInt64(new IntPtr(bk + kv[0] % 97 * 8), at); at += 16; }
    Func<byte[]> now = () => { var x = new byte[at - m]; Marshal.Copy(new IntPtr(m), x, 0, x.Length); return x; }; var was = now(); me.ProMap = (ulong)m; Func<string> l = () => string.Join("/", me.Lines() ?? new int[0]);
    Ok(l() == "8000/6200/7137/6565/6554" && string.Join(",", me.Lines().Select((v, i) => Game.LinePlace(i, v))) == "2nd line (F),2nd unit,1st unit,2nd unit,3rd shooter", "line scores: reads them, names the same spots as the game's screen (2/2/1/2/3)");
    Ok(Game.LinePlace(0, 0) == "4th line (F)" && Game.LinePlace(0, 6500) == "3rd line (F)" && Game.LinePlace(1, 3299) == "Not on it" && Game.LinePlace(4, 1999) == "Not picked" && Game.LinePlace(4, 2000) == "5th shooter" && Enumerable.Range(0, 5).All(i => Game.LinePlace(i, 10000).StartsWith("1st")), "  bottom and top of every bar");
    Ok(me.SetLines(new[] { 0, 6200, 10000, 6565, 6554 }, out b) == null && l() == "0/6200/10000/6565/6554" && me.Pro(23) == 8000 && me.Pro(Game.Energy) == 12, "  sets two, leaves the rest alone"); me.UndoLast(out b); bool back = now().SequenceEqual(was);
    Ok(me.MaxPro(out b) == null && l() == "10000/10000/10000/10000/10000", "  max everything fills all five"); me.UndoLast(out b); Ok(back && now().SequenceEqual(was), "  undo restores every byte");
    Ok(me.Pro(Game.Money) == 50000 && me.SetPro(Game.Money, 999999999, "Money", out b) == null && me.Pro(Game.Money) == 999999999 && l() == "8000/6200/7137/6565/6554", "money: reads 50000, sets 999999999, touches nothing else"); me.UndoLast(out b); Ok(now().SequenceEqual(was), "  undo restores every byte");
    Ok(me.SetLines(new[] { 10001, 0, 0, 0, 0 }, out b) != null && now().SequenceEqual(was), "  refuses values out of range"); Marshal.WriteInt64(new IntPtr(m + 0x10), 0); Ok(me.Lines() == null && me.SetLines(new int[5], out b) != null, "  refuses when no career is loaded");
  }
  static void LikeTable() {
    string err; Batch b; var me = Game.Attach(Process.GetCurrentProcess(), out err); int n = 4 + 100 * 28; var t = new byte[n]; BitConverter.GetBytes(100).CopyTo(t, 0); for (int r = 1; r < 100; r++) BitConverter.GetBytes(-1).CopyTo(t, 4 + r * 28);
    // Row 0 as the game had it: brand -139, management 419, teammates 1091.
    new uint[] { 0x0d100000, 0x4d0aa2cd, 0x5a9a32d4, 0xdf4a6694, 0xcd2715b3, 0xc7b453b4, 0x53000000 }.SelectMany(BitConverter.GetBytes).ToArray().CopyTo(t, 4);
    var m = Marshal.AllocHGlobal(n); Marshal.Copy(t, 0, m, n); me.LikeAt = (ulong)m.ToInt64(); Func<byte[]> now = () => { var x = new byte[n]; Marshal.Copy(m, x, 0, n); return x; };
    Func<string> l = () => string.Join("/", me.Likes() ?? new int[0]); Ok(l() == "-139/419/1091", "likeability: reads " + l());
    bool set = true; foreach (var w in new[] { new[] { -10000, 10000, -1 }, new[] { 10000, -10000, 10000 }, new[] { 0, 0, -10000 } }) { set &= me.SetLikes(w, out b) == null && l() == string.Join("/", w); me.UndoLast(out b); set &= now().SequenceEqual(t); }
    me.SetLikes(new[] { 3000, 419, 1091 }, out b); var one = now(); Ok(set && Enumerable.Range(0, n).Where(i => one[i] != t[i]).All(i => i == 10 || i == 11), "  sets all three across their range, undo restores every byte, brand alone changes only its own bytes");
    Ok(Game.LikePct(7500) == 79 && Game.LikePct(-881) == -10 && Game.LikeFromPct(100) == 10000 && Game.LikeFromPct(-100) == -10000 && Enumerable.Range(-100, 201).All(p => Game.LikePct(Game.LikeFromPct(p)) == p), "  7500 draws 79% of the bar, 100% is 10000, every slider step reads back the same");
    me.KeepLikes(new[] { 2999, 419, 1091 }); bool quiet = now().SequenceEqual(one); me.KeepLikes(new[] { 3000, 10000, 1091 }); Ok(quiet && l() == "3000/10000/1091", "  keep likeability: raises only the bar that dropped"); Marshal.Copy(one, 0, m, n);
    Ok(me.SetLikes(new[] { 10001, 0, 0 }, out b) != null && now().SequenceEqual(one), "  refuses values out of range"); Marshal.WriteInt32(m, 32, 5); Ok(me.Likes() == null && me.SetLikes(new[] { 0, 0, 0 }, out b) != null, "  refuses a table that no longer looks right");
  }
  static void Scouts(Game live) {
    var kk = live.Scouts().FirstOrDefault(x => x.Name == "Kamila Kotalik");
    if (kk != null) Ok(string.Join(" ", ScoutStaff.Fields.Where(f => f.Group == "Evaluation abilities").Select(f => f.Options[kk.Get(f)])) == "D B- D C- C- D C- C- C- C- C C- C- C-", "Kamila Kotalik: all 14 abilities as on her card");
    string err; Batch b; var all = live.Scouts(); Console.WriteLine(all.Count + " scouts: " + string.Join(", ", all.Select(x => x.Name + " " + x.Grade("OVR"))));
    var rs = all.FirstOrDefault(x => x.Name == "Rickard Sailio"); if (rs == null) { Console.WriteLine("skipped the scout test: Rickard Sailio is not on this team"); return; }
    if (rs.Grade("OVR") != "A") Console.WriteLine("skipped the card check: Rickard Sailio has been edited since his screenshot"); else
    Ok(string.Join(" ", ScoutStaff.Fields.Skip(3).Take(23).Select(f => f.Options[rs.Get(f)])) == "D- B- C E C- B- D- C C C- D C- E C D B- B A+ A+ A- A A- A" && rs.Grade("OVR") == "A" && ScoutStaff.Regions[rs.Get(ScoutStaff.Fields[1])] == "SHL", "Rickard Sailio: overall, home region and all 23 regions as on his card");
    long m = (Marshal.AllocHGlobal(4096).ToInt64() & ~7L) + 8; Marshal.Copy(rs.Raw, 0, new IntPtr(m), ScoutStaff.Len); var me = Game.Attach(Process.GetCurrentProcess(), out err);
    var c = ScoutStaff.Parse((ulong)m, rs.Raw.ToArray()); foreach (var f in ScoutStaff.Fields.Where(f => f.Id != "HOME" && f.Id != "TYPE")) c.Set(f, 0); var ty = ScoutStaff.Fields[2];
    Ok(c.Want(ty) == 0, "  Rickard is an amateur scout"); c.Set(ty, 1); Ok(c.Want(ty) == 1 && c.Want(ScoutStaff.Fields[1]) == 0, "  made pro: home region moves to his best NHL/AHL region"); c.Set(ty, 0); Ok(c.Want(ScoutStaff.Fields[1]) >= 8, "  and back to amateur"); c.Set(ScoutStaff.Fields[1], 0);
    Ok(me.Apply(new System.Collections.Generic.List<ScoutStaff> { c }, out b) == null, "  all A+ and home NHL Pacific: " + b.What.Length + " chars logged");
    var q = me.Read((ulong)m, ScoutStaff.Len); var touched = Enumerable.Range(0, ScoutStaff.Len).Where(i => q[i] != rs.Raw[i]).ToArray();
    Ok(ScoutStaff.Fields.All(f => q[f.At[0]] == (f.Id == "HOME" || f.Id == "TYPE" ? 0 : 10)) && touched.All(i => ScoutStaff.Fields.Any(f => f.At[0] == i)), "  every grade is A+, nothing else touched (" + touched.Length + " bytes)");
    Ok(me.UndoLast(out b) == null && me.Read((ulong)m, ScoutStaff.Len).SequenceEqual(rs.Raw), "  undo restores every byte");
  }
  static void Positions(Player[] ps) {
    string err; Batch b; var me = Game.Attach(Process.GetCurrentProcess(), out err);
    foreach (var name in ps.Where(p => !p.IsGoalie && p.Raw[Layout.Pre + 365] != 255).Take(1).Select(p => p.Name).Concat(new[] { "Connor McDavid", "Quinn Hughes" })) {
      var src = ps.First(x => x.Name == name); long m = (Marshal.AllocHGlobal(4096).ToInt64() & ~7L) + 8; Marshal.Copy(src.Raw, 0, new IntPtr(m), src.Raw.Length);
      var p = me.ReadPlayer((ulong)m + Layout.Pre); bool wasD = p.Group == 3; int to = wasD ? 0 : 4, hand = 1 - p["HAND"];
      p.Set(p.Field("POS"), to); p.Set(p.Field("HAND"), hand);
      Ok(p.PosProblem() == null && p["POS2"] >= 0 && p.Want(p.Field("POS2")) == 0 && p.Group == (wasD ? 0 : 3) && p.Field("PT").Options.Contains(wasD ? "Sniper" : "Offensive Defenseman"), name + ": " + src.Pos + " to " + p.Field("POS").Options[to] + " drops his second position and switches type list");
      Ok(me.Apply(p, out b) == null, "  apply: " + b.What); var q = me.ReadPlayer(p.Addr);
      var touched = Enumerable.Range(0, Layout.Len).Where(i => q.Raw[i] != src.Raw[i]).Select(i => i - Layout.Pre).ToArray();
      Ok(q.Raw[Layout.Pre + Layout.Pos] == (wasD ? 0 : 3) && q.Raw[Layout.Pre + Layout.Pos2] == to && q["HAND"] == hand && q.Pos == p.Field("POS").Options[to] && touched.All(new[] { 363, 364, 365, 285, Layout.Style, 407, 410 }.Concat(Layout.Ovr).Contains), "  stored, nothing else touched (" + string.Join(" ", touched) + "), overall " + src.Ovr + " > " + q.Ovr);
      Ok(me.UndoLast(out b) == null && me.ReadPlayer(p.Addr).Raw.SequenceEqual(src.Raw), "  undo restores every byte");
      q = me.ReadPlayer(p.Addr); q.Set(q.Field("POS2"), q.Group == 3 ? 1 : 4); Ok(q.PosProblem() != null, "  refuses a second position of the other kind");
    }
  }
  static void Trades(Game live, Player[] ps) {
    string err; Batch b; var me = Game.Attach(Process.GetCurrentProcess(), out err);
    var picks = live.Picks(); int y0 = picks.Count == 0 ? 0 : picks.Min(k => k.Year);
    Ok(picks.Count == 32 * 7 * 6 && picks.All(k => k.Round >= 1 && k.Round <= 7 && k.From >= 0 && k.From < 32 && k.Owner >= 0 && k.Owner < 32 && k.Year < y0 + 6)
      && picks.GroupBy(k => k.Year + "|" + k.Round + "|" + k.From).All(g => g.Count() == 1), "draft picks: one per team, round and year, " + y0 + " to " + (y0 + 5) + "; " + picks.Count(k => k.Owner != k.From) + " traded");
    var pk = picks.First(k => k.Owner == k.From); long m = (Marshal.AllocHGlobal(64).ToInt64() & ~7L) + 8; Marshal.WriteInt64(new IntPtr(m), (long)pk.Bits);
    var copy = new Pick { Addr = (ulong)m, Bits = pk.Bits, OwnerAt = pk.OwnerAt, Year = pk.Year, Round = pk.Round, From = pk.From, Owner = pk.Owner }; int to = (pk.Owner + 5) % 32;
    Ok(me.Trade(new System.Collections.Generic.List<System.Collections.Generic.KeyValuePair<Player, int>>(), new[] { new System.Collections.Generic.KeyValuePair<Pick, int>(copy, to) }.ToList(), out b) == null, "pick trade: " + b.What);
    ulong v = (ulong)Marshal.ReadInt64(new IntPtr(m)), mask = ((1UL << (pk.OwnerAt >> 16)) - 1) << (pk.OwnerAt & 0xffff);
    Ok((v & ~mask) == (pk.Bits & ~mask) && (int)((v & mask) >> (pk.OwnerAt & 0xffff)) == to + 1, "  only the owner changed");
    Ok(me.UndoLast(out b) == null && (ulong)Marshal.ReadInt64(new IntPtr(m)) == pk.Bits, "  undo restores the pick");
    foreach (bool farm in new[] { false, true }) {
      var src = ps.First(p => p.Raw[Layout.Pre + Layout.Team] < 32 && p.Raw[Layout.Pre + Layout.Club] == (farm ? Layout.Farm[p.Raw[Layout.Pre + Layout.Team]] : p.Raw[Layout.Pre + Layout.Team]));
      long q = (Marshal.AllocHGlobal(4096).ToInt64() & ~7L) + 8; Marshal.Copy(src.Raw, 0, new IntPtr(q), src.Raw.Length); var p0 = me.ReadPlayer((ulong)q + Layout.Pre);
      int from = p0.Raw[Layout.Pre + Layout.Team], dest = (from + 7) % 32;
      Ok(me.Trade(new[] { new System.Collections.Generic.KeyValuePair<Player, int>(p0, dest) }.ToList(), new System.Collections.Generic.List<System.Collections.Generic.KeyValuePair<Pick, int>>(), out b) == null, "player trade: " + b.What);
      var p1 = me.ReadPlayer(p0.Addr); var touched = Enumerable.Range(0, Layout.Len).Where(i => p1.Raw[i] != src.Raw[i]).Select(i => i - Layout.Pre).ToArray();
      Ok(p1.Raw[Layout.Pre + Layout.Team] == dest && p1.Raw[Layout.Pre + Layout.Club] == (farm ? Layout.Farm[dest] : dest) && touched.All(new[] { Layout.Team, Layout.Club }.Contains), "  new team" + (farm ? ", still in the AHL" : "") + ", nothing else touched");
      Ok(me.UndoLast(out b) == null && me.ReadPlayer(p0.Addr).Raw.SequenceEqual(src.Raw), "  undo restores every byte");
    }
  }
  static void Contracts(Game live, Player[] ps) {
    string err; Batch b; Func<Player, int, int> at = (p, o) => p.Raw[Layout.Pre + o];
    Ok(ps.All(p => Enumerable.Range(1, 10).All(y => p["C" + y] >= 0 && (p["N" + y] > 0) == (p["C" + y] == 1 || p["C" + y] == 2))), "every clause in the game is one we know, and only limited ones have teams");
    Func<Player, Player> copy = s => { long m = (Marshal.AllocHGlobal(4096).ToInt64() & ~7L) + 8; Marshal.Copy(s.Raw, 0, new IntPtr(m), s.Raw.Length); return Game.Attach(Process.GetCurrentProcess(), out err).ReadPlayer((ulong)m + Layout.Pre); };
    var me = Game.Attach(Process.GetCurrentProcess(), out err);
    var signed = ps.First(p => at(p, Layout.Status) == 0 && at(p, Layout.Extension) == 0 && p["YRS"] == 3 && p["C3"] == 1); var c = copy(signed); var raw = c.Raw;
    c.Set(c.Field("YRS"), 6); c.Set(c.Field("C6"), 4); c.Set(c.Field("C5"), 2); c.Set(c.Field("C1"), 0); Ok(c.Shows(c.Field("C6")) && !c.Shows(c.Field("C7")) && c.Shows(c.Field("N5")) && !c.Shows(c.Field("N6")), "contract: rows follow the years and the clause");
    Ok(me.Apply(c, out b) == null, "  apply: " + b.What); var q = me.ReadPlayer(c.Addr);
    Ok(q["YRS"] == 6 && q["C1"] == 0 && q["N1"] == 0 && q["C5"] == 2 && q["N5"] == 10 && q["C6"] == 4 && q["N6"] == 0 && q["C3"] == 1 && q["N3"] == signed["N3"], "  years and clauses read back");
    Ok(Enumerable.Range(0, Layout.Len).Where(i => q.Raw[i] != raw[i]).Select(i => i - Layout.Pre).All(o => o >= 246 && o <= 265 || o == 267), "  nothing else touched");
    Ok(me.UndoLast(out b) == null && me.ReadPlayer(c.Addr).Raw.SequenceEqual(raw), "  undo restores every byte");
    c = copy(signed); c.Set(c.Field("YRS"), 1); Ok(c.Want(c.Field("C3")) == 0 && c.Want(c.Field("N3")) == 0, "  cutting years removes their clauses"); c.Set(c.Field("YRS"), 3); Ok(c.Pending.Count == 0, "  and putting them back restores them");
    c.Set(c.Field("N3"), 0); Ok(c.Want(c.Field("N3")) == 1, "  a limited clause keeps at least one team");
    var last = ps.FirstOrDefault(p => at(p, Layout.Status) == 0 && p["YRS"] == 1 && at(p, Layout.Talks) > 0);   // none in the off-season
    if (last != null) { c = copy(last); raw = c.Raw; c.Set(c.Field("SAL"), 2000000); me.Apply(c, out b); Ok(at(me.ReadPlayer(c.Addr), Layout.Talks) == at(last, Layout.Talks), "extension talks stay open in the last year: " + last.Name); me.UndoLast(out b);
    c.Pending.Clear(); c.Set(c.Field("YRS"), 3); Ok(me.Apply(c, out b) == null && at(me.ReadPlayer(c.Addr), Layout.Talks) == 0, "  and close when years are added"); Ok(me.UndoLast(out b) == null && me.ReadPlayer(c.Addr).Raw.SequenceEqual(raw), "  undo restores every byte"); }
    var unsigned = ps.FirstOrDefault(p => at(p, Layout.Status) == 1); if (unsigned != null) { var free = copy(unsigned); free.Set(free.Field("YRS"), 3); Ok(me.Apply(free, out b) != null, "  refuses a player without a contract"); }
    var ext = ps.FirstOrDefault(p => at(p, Layout.Status) == 0 && at(p, Layout.Extension) > 0); if (ext == null) return;
    var e = copy(ext); e.Set(e.Field("YRS"), 4); Ok(me.Apply(e, out b) != null, "  refuses new years when an extension is signed"); e.Pending.Clear(); e.Set(e.Field("C2"), 4); Ok(me.Apply(e, out b) == null, "  but takes its clauses: " + ext.Name);
    ext = ps.FirstOrDefault(p => at(p, Layout.Status) == 0 && p["EYR"] > 1); if (ext == null) return; int end = ext["YRS"] + ext["EYR"]; e = copy(ext); e.Set(e.Field("C" + end), 4); me.Apply(e, out b); e = me.ReadPlayer(e.Addr); raw = e.Raw;
    e.Set(e.Field("EYR"), 8); e.Set(e.Field("ESA"), 12500000); Ok(e.Shows(e.Field("C" + (ext["YRS"] + 8))) && !e.Shows(e.Field("C10")), "extension of " + ext.Name + ": clause rows follow its years");
    e.Set(e.Field("EYR"), 1); Ok(e.Want(e.Field("C" + end)) == 0 && me.Apply(e, out b) == null, "  apply: " + b.What); q = me.ReadPlayer(e.Addr); Ok(q["EYR"] == 1 && q["ESA"] == 12500000 && q["SAL"] == ext["SAL"] && q["YRS"] == ext["YRS"] && q["C" + end] == 0, "  reads back");
    Ok(me.UndoLast(out b) == null && me.ReadPlayer(e.Addr).Raw.SequenceEqual(raw), "  undo restores every byte");
    c = copy(signed); Ok(!c.Shows(c.Field("EYR")) && !c.Shows(c.Field("ESA")), "  no extension rows without one"); c.Pending["EYR"] = 3; Ok(me.Apply(c, out b) != null, "  and refuses to make one");
  }
  /// Growth targets, the extra tendencies and the player type.
  static void Fresh(Game live, Player[] ps) {
    string err; Batch b; var me = Game.Attach(Process.GetCurrentProcess(), out err);
    var sk = ps.Where(p => !p.IsGoalie).ToArray(); Ok(sk.All(p => p["PCB"] <= 14 && p["ODB"] <= 14 && p["PT"] >= 0) && ps.All(p => p["GT"] <= 9), "every skater's type, tendencies and potential are ones we know");
    Func<string, string> type = n => { var p = ps.FirstOrDefault(x => x.Name == n); return p == null ? "retired" : p.Field("PT").Options[p["PT"]]; }; foreach (var t in new[] { "Connor McDavid:Playmaker", "Auston Matthews:Sniper", "Cale Makar:Offensive Defenseman", "Jaccob Slavin:Two-Way Defenseman" }) { var x = t.Split(':'); Ok(type(x[0]) == x[1] || type(x[0]) == "retired", t + " (" + type(x[0]) + ")"); }
    foreach (var name in new[] { "Connor McDavid", "Cale Makar", "Connor Hellebuyck" }) {
      var src = ps.FirstOrDefault(x => x.Name == name); if (src == null) { Console.WriteLine("skipped " + name + ": retired"); continue; } long m = (Marshal.AllocHGlobal(4096).ToInt64() & ~7L) + 8; Marshal.Copy(src.Raw, 0, new IntPtr(m), src.Raw.Length); var p = me.ReadPlayer((ulong)m + Layout.Pre);
      foreach (var g in p.Fields.Where(f => f.Group == "Growth").ToArray()) p.Set(g, 95); var f0 = p.Ratings[3]; p.Set(p.Field("G_" + f0.Id), 60); p.Set(f0, 70);
      if (!p.IsGoalie) { p.Set(p.Field("PT"), p["PT"] == 2 ? 1 : 2); p.Set(p.Field("PCB"), 3); p.Set(p.Field("ODB"), 13); } int want = p.NewTarget, ovr = p.NewOvr; var shown = p.Fields.Where(f => f.Group == "Growth").Select(p.Want).ToArray();
      Ok(me.Apply(p, out b) == null, name + ": apply growth, type and tendencies"); var q = me.ReadPlayer(p.Addr);
      Ok(q.Fields.Where(f => f.Group == "Growth").Select(f => f.Get(q.Raw)).SequenceEqual(shown) && q["G_" + f0.Id] == 60 && q.Raw[Layout.Pre + 407] == want && want > src.Raw[Layout.Pre + 407] && q.Ovr == ovr && (q.IsGoalie || q["PCB"] == 3 && q["ODB"] == 13 && q["PT"] == p.Want(p.Field("PT"))), "  reads back; overall " + src.Ovr + " > " + q.Ovr + ", growing toward " + src.Raw[Layout.Pre + 407] + " > " + want);
      Ok(me.UndoLast(out b) == null && me.ReadPlayer(p.Addr).Raw.SequenceEqual(src.Raw), "  undo restores every byte");
      p.Pending.Clear(); p.Set(f0, f0.Get(p.Raw) - 5); var gr = p.Field("G_" + f0.Id); Ok(p.Want(gr) == Math.Max(30, gr.Get(p.Raw) - 5), "  a target moves along with its rating"); 
    }
  }
  /// Full scouting on copies of the game's real pages, rebuilt as a small tree in this program.
  static void Scouting(Game live, Player[] ps) {
    string err; var me = Game.Attach(Process.GetCurrentProcess(), out err); var by = ps.ToDictionary(p => p.Index);
    foreach (bool draft in new[] { false, true }) {
      var all = draft ? Page.Draft : Page.Pro; long obj = Marshal.AllocHGlobal(0x400).ToInt64() & ~7L; long slot = Marshal.AllocHGlobal(16).ToInt64() & ~7L; slot += 8; obj += 8; Marshal.WriteInt64(new IntPtr(slot), obj);
      var real = all.Select(g => live.Pages(g)).ToArray(); Ok(real.All(x => x != null && x.Count > 0 && x.Keys.Count(by.ContainsKey) == x.Count), (draft ? "draft" : "pro") + " pages: every one belongs to a player, " + string.Join("/", real.Select(x => x == null ? -1 : x.Count)));
      var at = new System.Collections.Generic.List<long>[all.Length]; var was = new System.Collections.Generic.List<byte[]>[all.Length];
      for (int k = 0; k < all.Length; k++) {
        long prev = 0; at[k] = new System.Collections.Generic.List<long>(); was[k] = new System.Collections.Generic.List<byte[]>();
        foreach (var x in real[k]) { var raw = live.Read(x.Value, all[k].Size); Array.Clear(raw, 0, 32); BitConverter.GetBytes(prev).CopyTo(raw, 0); long n = (Marshal.AllocHGlobal(all[k].Size + 16).ToInt64() & ~7L) + 8; Marshal.Copy(raw, 0, new IntPtr(n), raw.Length); prev = n; at[k].Add(n); was[k].Add(raw); }
        long head = obj + all[k].Map * 0x40; Marshal.WriteInt64(new IntPtr(head + 16), prev); Marshal.WriteInt32(new IntPtr(head + 32), real[k].Count);
      }
      long cls = Marshal.AllocHGlobal(0x100).ToInt64() & ~15L, cslot = Marshal.AllocHGlobal(16).ToInt64() & ~7L; cslot += 8; cls += 16; Marshal.WriteInt64(new IntPtr(cslot), cls); long up = 0; var inClass = live.StaffList(Page.ClassList);
      foreach (var x in inClass) { long n = (Marshal.AllocHGlobal(80).ToInt64() & ~7L) + 8; Marshal.Copy(live.Read(x.Value, 64), 0, new IntPtr(n), 64); Marshal.WriteInt64(new IntPtr(n), up); Marshal.WriteInt64(new IntPtr(n + 8), 0); up = n; } Marshal.WriteInt64(new IntPtr(cls + 16), up);
      ulong cl = Page.ClassList; Page.ClassList = (ulong)cslot; ulong list = all[0].List; foreach (var g in all) g.List = (ulong)slot; var sw = Stopwatch.StartNew(); err = me.Scout(draft, true, ps); Ok(err == null, "  on: " + (err ?? me.Coverage) + ", " + sw.ElapsedMilliseconds + " ms");
      Func<int, int, byte[]> now = (k, i) => me.Read((ulong)at[k][i], all[k].Size); Func<int, int, Player> who = (k, i) => by[BitConverter.ToInt32(now(k, i), 32)];
      if (draft) Ok(Enumerable.Range(0, at[1].Count).All(i => now(1, i)[0x3a] == who(1, i).Raw[Layout.Pre + 413] && now(1, i)[0x3b] == who(1, i).Raw[Layout.Pre + 416] && now(1, i)[0x3c] == 4), "  every potential report is the real potential");
      else Ok(Enumerable.Range(0, at[0].Count).All(i => { var n = now(0, i); var p = who(0, i); return n[88] == p.Ovr && n[88 + 124] == 4 && p.Ratings.All(f => n[88 + f.Rep] == f.Get(p.Raw) && n[88 + 26 + f.Rep] == 4); }) && Enumerable.Range(0, at[1].Count).All(i => now(1, i)[0x37] == who(1, i).Raw[Layout.Pre + 416]), "  every rating and potential is the real one");
      int skip = draft ? 32 : 0; Ok(Enumerable.Range(0, all.Length).All(k => Enumerable.Range(0, at[k].Count).All(i => now(k, i).Skip(skip).Take(36 - skip).SequenceEqual(was[k][i].Skip(skip).Take(36 - skip)))), "  " + (draft ? "" : "links and ") + "player numbers untouched");
      Func<int, int, bool> sound = (k, count) => Sound(me, (ulong)(obj + all[k].Map * 0x40), count);
      if (draft) {
        var made = new[] { 0, 1, 3 }; var ids = inClass.Keys.ToArray(); var pg = made.Select(k => me.Pages(all[k])).ToArray(); Ok(made.All(k => sound(k, real[k].Keys.Union(ids).Count())), "  the three lists hold every prospect and are sound: " + string.Join("/", made.Select(k => real[k].Count + " > " + me.Pages(all[k]).Count)));
        Ok(ids.All(id => { var p = by[id]; byte[] f0 = me.Read(pg[0][id], 0x38), p0 = me.Read(pg[1][id], 0x44), s0 = me.Read(pg[2][id], 0x3c); int rank = BitConverter.ToUInt16(live.Read(inClass[id] + 0x2c, 2), 0);
          return BitConverter.ToUInt16(f0, 0x30) == id && BitConverter.ToUInt16(f0, 0x2e) == rank && f0[0x32] == p.ScoutedStyle && f0[0x33] == 4 && f0[0x34] == 4 && BitConverter.ToUInt16(p0, 0x38) == id && p0[0x3a] == p.Raw[Layout.Pre + 413] && p0[0x3b] == p.Raw[Layout.Pre + 416] && p0[0x3c] == 4
            && BitConverter.ToUInt16(s0, 0x38) == id && s0[0x3b] == (p.IsGoalie ? 3 : 6) && Enumerable.Range(0, 6).All(i => s0[0x24 + i] == Page.Grade(p, i) && s0[0x2a + i] == (Page.Grade(p, i) > 0 ? 4 : 0)); }), "  every prospect: real potential, type, rank and grades, all certain");
      }
      err = me.Scout(draft, true, ps); Ok(err == null, "  again while on: no harm"); if (draft) Ok(sound(0, real[0].Keys.Union(inClass.Keys).Count()), "  and nobody is added twice"); Marshal.WriteByte(new IntPtr(at[0][0] + 0x33), 2); byte mine = now(0, 0)[0x33];
      err = me.Scout(draft, false, ps); Ok(err == null && mine == 2 && now(0, 0)[0x33] == 2, "  off: leaves what changed since"); Marshal.WriteByte(new IntPtr(at[0][0] + 0x33), was[0][0][0x33]);
      Ok(Enumerable.Range(0, all.Length).All(k => Enumerable.Range(0, at[k].Count).All(i => now(k, i).Skip(skip).SequenceEqual(was[k][i].Skip(skip)))), "  off: every other byte is back");
      if (draft) { Ok(new[] { 0, 1, 3 }.All(k => sound(k, real[k].Count) && me.Pages(all[k]).Keys.All(real[k].ContainsKey)), "  off: the added pages are out again and the lists are sound"); }
      Marshal.WriteInt32(new IntPtr(obj + all[0].Map * 0x40 + 32), 1); Ok(me.Scout(draft, true, ps) != null, "  refuses when the list does not add up"); foreach (var g in all) g.List = list; Page.ClassList = cl;
    }
  }
  /// Walks a tree the way the game does: order, parents, first and last, count, and the red-black rules.
  static bool Sound(Game me, ulong head, int count) {
    Func<ulong, ulong> ptr = a => BitConverter.ToUInt64(me.Read(a, 8), 0); int n = 0, last = -1; ulong first = 0, end = 0; bool ok = true;
    Func<ulong, ulong, bool, int> walk = null; walk = (at, parent, red) => {
      if (at == 0) return 1; bool mine = me.Read(at + 24, 1)[0] == 0; ok &= ptr(at + 16) == parent && !(red && mine); int l = walk(ptr(at + 8), at, mine);
      int id = BitConverter.ToInt32(me.Read(at + 32, 4), 0); ok &= id > last; last = id; n++; if (first == 0) first = at; end = at;
      int r = walk(ptr(at), at, mine); ok &= l == r; return l + (mine ? 0 : 1); };
    walk(ptr(head + 16), head, true); return ok && n == count && BitConverter.ToInt32(me.Read(head + 32, 4), 0) == n && ptr(head + 8) == (n == 0 ? head : first) && ptr(head) == (n == 0 ? head : end);
  }
  [DllImport("kernel32")] static extern IntPtr VirtualAlloc(IntPtr at, IntPtr n, uint type, uint protect);
  delegate int Run(long arg);
  /// Runs the real lines of code at the game's own addresses, inside this test program, with stand-ins for the game's functions.
  static void Chemistry(Game live) {
    string err; var me = Game.Attach(Process.GetCurrentProcess(), out err); ulong[] sites = { 0x903c84faf, 0x903c8537b, 0x903c857af, 0x903c85bdb, 0x903f340a8, 0x903846e65 };
    foreach (long p in new[] { 0x903840000, 0x9038c0000, 0x903c70000, 0x903c80000, 0x903f30000, 0x90bfa0000, 0x90fa70000, 0x90c000000 }) if (VirtualAlloc(new IntPtr(p), new IntPtr(0x10000), 0x3000, 0x40).ToInt64() != p) { Ok(false, "no room for the chemistry test at " + p.ToString("x")); return; }
    Action<long, string> put = (a, x) => { var b = x.Split(' ').Select(y => Convert.ToByte(y, 16)).ToArray(); Marshal.Copy(b, 0, new IntPtr(a), b.Length); };
    Func<long, long, string> jump = (at, to) => "e9 " + BitConverter.ToString(BitConverter.GetBytes((int)(to - at - 5))).Replace('-', ' ');
    bool real = live.Chemistry() == null; foreach (var a in sites) { var b = live.Read(a, 5); real &= b != null; if (b != null) Marshal.Copy(b, 0, new IntPtr((long)a), 5); }
    if (!real) { Console.WriteLine("skipped the chemistry test: turn the lock off first"); return; }
    Ok(live.Read(0x90bfade00, 512).All(x => x == 0), "the game's unused bytes are unused");
    put(0x9038c3220, "b8 03 00 00 00 c3");                                    // bonus 3
    put(0x903c74710, "c7 82 98 00 00 00 03 00 00 00 31 d2 31 f6 c3");         // three lines, and forgets its arguments
    put(0x903f360e0, "b8 28 00 00 00 31 f6 31 d2 c3");                        // score 40
    var run = new Run[6]; long t = 0x90c000000;
    for (int i = 0; i < 6; i++) {
      long site = (long)sites[i];
      if (i < 4) { put(t, "55 48 89 e5 41 57 49 89 cf 48 83 ec 28 e8 08 00 00 00 48 83 c4 28 41 5f 5d c3"); put(t + 25, "c3 55 48 89 e5 41 57 48 83 ec 08 " + jump(t + 36, site)); put(site + 5, "48 83 c4 08 41 5f 5d c3"); }
      else { put(t, "56 57 48 89 ca 48 89 ce 48 83 ec 28 " + jump(t + 12, site)); put(site + 5, "48 83 c4 28 5f 5e c3"); }
      run[i] = (Run)Marshal.GetDelegateForFunctionPointer(new IntPtr(t), typeof(Run)); t += 64;
    }
    long fr = Marshal.AllocHGlobal(0x2000).ToInt64(), lines = Marshal.AllocHGlobal(96).ToInt64(), box = Marshal.AllocHGlobal(0xa0).ToInt64(); Marshal.Copy(new byte[0x2000], 0, new IntPtr(fr), 0x2000);
    Action<int> club = n => { Marshal.WriteInt64(new IntPtr(0x90fa79900), n < 0 ? 0 : fr); Marshal.WriteInt32(new IntPtr(fr + 0x1c), n); Marshal.WriteByte(new IntPtr(fr + 0x1bc9), 1); Marshal.WriteByte(new IntPtr(fr + 0x1641), 1); };
    Func<string> screen = () => {
      for (int i = 0; i < 4; i++) { Marshal.WriteInt32(new IntPtr(lines + i * 24 + 8), i == 1 ? 0 : 1); Marshal.WriteInt32(new IntPtr(lines + i * 24 + 12), 2); Marshal.WriteInt32(new IntPtr(lines + i * 24 + 16), 70); }
      Marshal.WriteInt64(new IntPtr(box + 16), lines); run[4](box); return string.Join(" ", Enumerable.Range(0, 4).Select(i => Marshal.ReadInt32(new IntPtr(lines + i * 24 + 12)) + "/" + Marshal.ReadInt32(new IntPtr(lines + i * 24 + 16)))); };
    Func<string> all = () => string.Join(" ", run.Take(4).Select(x => x(28))) + " | " + string.Join(" ", run.Take(4).Select(x => x(11))) + " | " + screen() + " | " + run[5](28) + " " + run[5](11);
    const string own = "3 3 3 3 | 3 3 3 3 | 2/70 2/70 2/70 2/70 | 40 40"; var before = sites.Select(a => me.Read(a, 5)).ToArray(); club(28);
    Ok(all() == own && me.Chemistry() == null, "chemistry is the game's own before the lock");
    for (int v = -6; v <= 6; v += 3) {
      err = me.HoldChemistry(v); int sc = new[] { 0, 36, 56, 80, 99 }[(v + 6) / 3]; string l = v + "/" + sc, want = v + " " + v + " " + v + " " + v + " | 3 3 3 3 | " + l + " 2/70 " + l + " 2/70 | " + sc + " 40", got = all();
      Ok(err == null && me.Chemistry() == v && got == want, "locked at " + v + ": only team 28 (yours) has it, empty and extra lines stay" + (got == want ? "" : " - got " + got + " " + err));
    }
    club(11); Ok(run[0](11) == 6 && run[0](28) == 3, "follows you to another team"); club(-1); Ok(all() == own, "does nothing without a franchise"); club(28); Marshal.WriteByte(new IntPtr(fr + 0x1641), 0); Ok(all() == own, "does nothing while the franchise is closed"); club(28);
    put(0x903f360e0 + 1, "00"); Ok(run[5](28) == 0, "a line that is not filled stays that way"); put(0x903f360e0 + 1, "28");
    Ok(me.HoldChemistry(null) == null && me.Chemistry() == null && sites.Select(a => me.Read(a, 5)).Zip(before, (a, b) => a.SequenceEqual(b)).All(x => x) && all() == own, "turning it off puts every byte of the game's code back"); Ok(me.HoldChemistry(2) == null && me.Chemistry() == 2 && me.HoldChemistry(null) == null && me.HoldChemistry(7) != null, "turns on again; refuses +7");
    put((long)sites[2], "90"); Ok(me.HoldChemistry(5) != null && me.Read(sites[0], 5).SequenceEqual(before[0]), "refuses when the game's code is different, and changes nothing");
  }
  static void Coaches(Game live) {
    var t = new byte[0x1bca]; t[0x1c] = 28; t[0x1641] = 1; bool shut = Game.TeamOf(t) == -1; t[0x1bc9] = 1; bool open = Game.TeamOf(t) == 28; t[0x1c] = 40; Ok(shut && open && Game.TeamOf(t) == -1 && Game.TeamOf(null) == -1, "reads your team only while a franchise is open");
    string err; Batch b; var found = live.Staff; Ok(found.Count > 0 && found.All(c => c.Team == found[0].Team || c.Team == Layout.Farm[found[0].Team]) && Layout.Farm.Distinct().Count() == 32, "your staff: " + string.Join(", ", found.Select(c => c.Name + " (" + c.Role + ")")));
    foreach (var src in found) {
      long m = Marshal.AllocHGlobal(512).ToInt64() & ~7L; m += 8; Marshal.Copy(src.Raw, 0, new IntPtr(m), Coach.RateLen); Marshal.Copy(live.Read(src.Bio, Coach.BioLen), 0, new IntPtr(m + 200), Coach.BioLen);
      var me = Game.Attach(Process.GetCurrentProcess(), out err); ulong at = (ulong)m;
      Func<Coach> read = () => Coach.Parse(at, at + 200, me.Read(at, Coach.RateLen), me.Read(at + 200, Coach.BioLen));
      bool ok = true;
      for (int spec = 0; spec < src.Fields[7].Options.Length; spec++) for (int g = 0; g < 10; g++) {
        var c = read(); foreach (var f in c.Fields) c.Set(f, f.Slot == 7 ? spec : (g + f.Slot) % 10); var edit = new System.Collections.Generic.List<Coach> { c };
        if (c.Pending.Count == 0) continue; ok &= me.Apply(edit, out b) == null; var q = read();
        ok &= q != null && q.Fields.All(f => q.Get(f) == (f.Slot == 7 ? spec : (g + f.Slot) % 10));
        ok &= Enumerable.Range(0, Coach.RateLen).Where(i => q.Raw[i] != src.Raw[i]).All(i => i >= 48 && i < 60 || i == 75 || i == 79 || i == 82);
        ok &= me.UndoLast(out b) == null && read().Raw.SequenceEqual(src.Raw);
      }
      Ok(ok, src.Name + ": every grade and specialty sets, touches nothing else and undoes");
      var w = read(); w.Set(w.Fields[0], w.Want(w.Fields[0]) == 0 ? 1 : 0); Marshal.WriteByte(new IntPtr(m + 248), (byte)'#'); Ok(me.Apply(new System.Collections.Generic.List<Coach> { w }, out b) == "MOVED", "  refuses when another coach sits there");
    }
  }
}
