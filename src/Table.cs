using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;

class Col { public string Head, Sort, Tip; public double Width; public bool Left; public Func<Player, string> Text; public Func<Player, int> Rating; }

/// The player list, painted in one go. WPF's DataGrid needs 200-700 ms for every refresh of a table this wide.
class Table : FrameworkElement {
  const double RowH = 24, HeadH = 28; const int Frozen = 2;
  public List<Col> Cols = new List<Col>(); List<Player> rows = new List<Player>(); Player selected;
  public string Sort; public bool Desc; public event Action<string> HeaderClick; public event Action<Player> Picked;
  ScrollBar v, h; int first, hover = -1; double dx;
  static readonly Typeface Face = new Typeface(new FontFamily("Segoe UI"), FontStyles.Normal, FontWeights.Normal, FontStretches.Normal), Bold = new Typeface(new FontFamily("Segoe UI"), FontStyles.Normal, FontWeights.SemiBold, FontStretches.Normal);
  static readonly Brush Fg = RatingBrush.B("#E8ECF1"), Panel = RatingBrush.B("#171C23"), Alt = RatingBrush.B("#141920"), Over = RatingBrush.B("#1E2A3A"), Sel = RatingBrush.B("#264C7D"), Head = RatingBrush.B("#1F3350"), Accent = RatingBrush.B("#4296FA");
  readonly Dictionary<string, FormattedText> cache = new Dictionary<string, FormattedText>();

  public Table() { Focusable = true; ClipToBounds = true; FocusVisualStyle = null; System.Windows.Automation.AutomationProperties.SetName(this, "Players"); SizeChanged += (o, e) => Fit(); }
  public void Bars(ScrollBar vertical, ScrollBar horizontal) { v = vertical; h = horizontal; v.ValueChanged += (o, e) => { first = (int)v.Value; InvalidateVisual(); }; h.ValueChanged += (o, e) => { dx = Math.Round(h.Value); InvalidateVisual(); }; }
  public int Count { get { return rows.Count; } }
  public void Set(List<Player> r, Player sel) { rows = r; selected = sel; Fit(); InvalidateVisual(); }
  int Page { get { return Math.Max(1, (int)((ActualHeight - HeadH) / RowH)); } }
  public void Fit() {
    v.Maximum = Math.Max(0, rows.Count - Page); v.ViewportSize = Page; v.LargeChange = Page; v.SmallChange = 1; v.Visibility = v.Maximum > 0 ? Visibility.Visible : Visibility.Hidden; first = (int)Math.Min(first, v.Maximum);
    h.Maximum = Math.Max(0, Cols.Sum(c => c.Width) - ActualWidth); h.ViewportSize = ActualWidth; h.LargeChange = ActualWidth / 2; h.SmallChange = 42; h.Visibility = h.Maximum > 0 ? Visibility.Visible : Visibility.Collapsed; dx = Math.Min(dx, h.Maximum);
  }

  FormattedText Txt(string s, Brush b, bool bold, double width) {
    string k = s + "|" + b.GetHashCode() + (bold ? "b" : "n") + width; FormattedText t; if (cache.TryGetValue(k, out t)) return t;
    if (cache.Count > 20000) cache.Clear();
    #pragma warning disable 618
    return cache[k] = new FormattedText(s, CultureInfo.InvariantCulture, FlowDirection.LeftToRight, bold ? Bold : Face, 12.5, b, null, TextFormattingMode.Display) { MaxTextWidth = width, MaxLineCount = 1, Trimming = TextTrimming.CharacterEllipsis };
    #pragma warning restore 618
  }
  void Cell(DrawingContext d, string s, Brush b, bool bold, Col c, double x, double y, double rowH) {
    if (s.Length == 0) return; var t = Txt(s, b, bold, c.Width - 6); d.DrawText(t, new Point(Math.Round(c.Left ? x + 6 : x + (c.Width - t.Width) / 2), Math.Round(y + (rowH - t.Height) / 2)));
  }
  protected override void OnRender(DrawingContext d) {
    double w = ActualWidth, ht = ActualHeight; d.DrawRectangle(Panel, null, new Rect(0, 0, w, ht)); if (Cols.Count == 0) return;
    double split = Cols.Take(Frozen).Sum(c => c.Width); int shown = (int)Math.Min(rows.Count - first, Math.Ceiling((ht - HeadH) / RowH));
    for (int i = 0; i < shown; i++) { int r = first + i; var b = rows[r] == selected ? Sel : r == hover ? Over : r % 2 == 1 ? Alt : null; if (b != null) d.DrawRectangle(b, null, new Rect(0, HeadH + i * RowH, w, RowH)); }
    d.DrawRectangle(Head, null, new Rect(0, 0, w, HeadH));
    for (int part = 0; part < 2; part++) {   // frozen columns, then the scrolling ones cut off at the split
      double x = part == 0 ? 0 : split - dx; d.PushClip(new RectangleGeometry(part == 0 ? new Rect(0, 0, Math.Min(split, w), ht) : new Rect(split, 0, Math.Max(0, w - split), ht)));
      foreach (var c in part == 0 ? Cols.Take(Frozen) : Cols.Skip(Frozen)) {
        if (x + c.Width > (part == 0 ? 0 : split) && x < w) {
          Cell(d, c.Head, Fg, c.Sort == Sort, c, x, 0, HeadH); if (c.Sort == Sort) d.DrawRectangle(Accent, null, new Rect(x, Desc ? HeadH - 2 : 0, c.Width, 2));
          for (int i = 0; i < shown; i++) { var p = rows[first + i]; if (c.Rating != null) { int n = c.Rating(p); Cell(d, n.ToString(), RatingBrush.Of(n), true, c, x, HeadH + i * RowH, RowH); } else Cell(d, c.Text(p), Fg, false, c, x, HeadH + i * RowH, RowH); }
        }
        x += c.Width;
      }
      d.Pop();
    }
  }

  Col ColAt(double px) { double x = 0; for (int i = 0; i < Cols.Count; i++) { if (i == Frozen) { if (px < x) return null; x -= dx; } if (px >= x && px < x + Cols[i].Width) return Cols[i]; x += Cols[i].Width; } return null; }
  int RowAt(double y) { int r = first + (int)((y - HeadH) / RowH); return y < HeadH || r >= rows.Count ? -1 : r; }
  protected override void OnMouseMove(MouseEventArgs e) { var m = e.GetPosition(this); int r = RowAt(m.Y); if (r != hover) { hover = r; InvalidateVisual(); } var c = m.Y < HeadH ? ColAt(m.X) : null; var tip = c == null ? null : c.Tip; if (!Equals(ToolTip, tip)) ToolTip = tip; }
  protected override void OnMouseLeave(MouseEventArgs e) { hover = -1; InvalidateVisual(); }
  protected override void OnMouseLeftButtonDown(MouseButtonEventArgs e) {
    Focus(); var m = e.GetPosition(this); if (m.Y < HeadH) { var c = ColAt(m.X); if (c != null) HeaderClick(c.Sort); } else Pick(RowAt(m.Y)); e.Handled = true;
  }
  protected override void OnMouseWheel(MouseWheelEventArgs e) { if (Keyboard.Modifiers == ModifierKeys.Shift) h.Value -= e.Delta; else v.Value -= e.Delta / 40; e.Handled = true; }
  protected override void OnKeyDown(KeyEventArgs e) {
    int at = rows.IndexOf(selected), to = e.Key == Key.Down ? at + 1 : e.Key == Key.Up ? at - 1 : e.Key == Key.PageDown ? at + Page : e.Key == Key.PageUp ? at - Page : e.Key == Key.Home ? 0 : e.Key == Key.End ? rows.Count - 1 : -2;
    if (e.Key == Key.Left) h.Value -= 84; else if (e.Key == Key.Right) h.Value += 84; else if (to == -2 || rows.Count == 0) return; else Pick(Math.Max(0, Math.Min(rows.Count - 1, to)));
    e.Handled = true;
  }
  void Pick(int r) { if (r < 0) return; selected = rows[r]; if (r < first) v.Value = r; else if (r >= first + Page) v.Value = r - Page + 1; InvalidateVisual(); Picked(selected); }
}
