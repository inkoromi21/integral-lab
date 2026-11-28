using System.Globalization;
using System.Windows;
using System.Windows.Input;
using System.Windows.Media;

namespace IntegralLab;

public sealed class IntegralPlot : FrameworkElement {
  private static readonly Brush gray = brush(Color.FromRgb(107, 114, 128));
  private static readonly Brush intervalBrush = brush(Color.FromRgb(246, 249, 252));
  private static readonly Brush partitionFill = brush(Color.FromArgb(54, 13, 148, 136));
  private static readonly Pen partitionPen = pen(brush(Color.FromArgb(180, 13, 148, 136)), 1);
  private static readonly Pen curvePen = pen(brush(Color.FromRgb(37, 99, 235)), 2);
  private static readonly Pen gridPen = pen(brush(Color.FromRgb(229, 231, 235)), 1);
  private static readonly Pen axisPen = pen(gray, 1);
  private static readonly Pen boundaryPen = pen(Brushes.Orange, 1, true);

  private Point? dragStart;
  private PlotViewport? dragView;
  private PlotViewport? requestedView;
  private PlotViewport? fitted;
  private PlotViewport? view;
  private Problem? input;
  private Method method;
  private int panels;
  private Rect plotArea => new(86, 38, Math.Max(1, ActualWidth - 108), Math.Max(1, ActualHeight - 108));

  public IntegralPlot() {
    Focusable = true;
    ClipToBounds = true;
    Cursor = Cursors.Hand;
    SizeChanged += (_, _) => {
      view = requestedView?.withEqualScale(plotArea.Width, plotArea.Height);
      InvalidateVisual();
    };
  }

  internal void SetProblem(Problem? problem) {
    ReleaseMouseCapture();
    input = problem;
    panels = 0;
    fitted = problem is null ? null : PlotViewport.fit(problem);
    requestedView = fitted;
    view = fitted?.withEqualScale(plotArea.Width, plotArea.Height);
    InvalidateVisual();
  }

  internal void ShowPartition(Method selectedMethod, int count) {
    method = selectedMethod;
    panels = count;
    InvalidateVisual();
  }

  private void zoom(double factor, double horizontal = 0.5, double vertical = 0.5) {
    if (view is not null) {
      changeView(view.zoom(factor, horizontal, vertical));
    }
  }

  private void changeView(PlotViewport next) {
    if (next != view) {
      requestedView = view = next;
      InvalidateVisual();
    }
  }

  protected override void OnMouseWheel(MouseWheelEventArgs e) {
    base.OnMouseWheel(e);
    Point p = e.GetPosition(this);
    Rect area = plotArea;
    if (view is null || !area.Contains(p)) {
      return;
    }
    zoom(Math.Pow(1.25, -e.Delta / 120d), (p.X - area.Left) / area.Width,
            (p.Y - area.Top) / area.Height);
    e.Handled = true;
  }

  protected override void OnMouseLeftButtonDown(MouseButtonEventArgs e) {
    base.OnMouseLeftButtonDown(e);
    Focus();
    Point p = e.GetPosition(this);
    if (view is null || !plotArea.Contains(p)) {
      return;
    }
    if (e.ClickCount == 2 && fitted is not null) {
      requestedView = fitted;
      view = fitted.withEqualScale(plotArea.Width, plotArea.Height);
      InvalidateVisual();
      e.Handled = true;
      return;
    }
    dragStart = p;
    dragView = view;
    CaptureMouse();
    Cursor = Cursors.ScrollAll;
    e.Handled = true;
  }

  protected override void OnMouseMove(MouseEventArgs e) {
    base.OnMouseMove(e);
    if (dragStart is not Point start || dragView is null) {
      return;
    }
    if (e.LeftButton != MouseButtonState.Pressed) {
      ReleaseMouseCapture();
      return;
    }
    Point p = e.GetPosition(this);
    changeView(dragView.pan((start.X - p.X) / plotArea.Width,
        (p.Y - start.Y) / plotArea.Height));
    e.Handled = true;
  }

  protected override void OnMouseLeftButtonUp(MouseButtonEventArgs e) {
    base.OnMouseLeftButtonUp(e);
    if (!dragStart.HasValue) {
      return;
    }
    ReleaseMouseCapture();
    e.Handled = true;
  }

  protected override void OnLostMouseCapture(MouseEventArgs e) {
    base.OnLostMouseCapture(e);
    dragStart = null;
    dragView = null;
    Cursor = Cursors.Hand;
  }

  protected override void OnKeyDown(KeyEventArgs e) {
    base.OnKeyDown(e);
    switch (e.Key) {
      case Key.Add or Key.OemPlus:
        zoom(0.8);
        break;
      case Key.Subtract or Key.OemMinus:
        zoom(1.25);
        break;
      default:
        return;
    }
    e.Handled = true;
  }

  protected override void OnRender(DrawingContext dc) {
    base.OnRender(dc);
    dc.DrawRectangle(Brushes.White, null, new Rect(RenderSize));
    if (view is null || input is null) {
      return;
    }
    Rect area = plotArea;
    var labels = new List<Rect>();
    dc.PushClip(new RectangleGeometry(area));
    double left = Math.Max(input.Left, view.left);
    double right = Math.Min(input.Right, view.right);
    if (left < right) {
      dc.DrawRectangle(intervalBrush, null, new Rect(point(left, view.top), point(right, view.bottom)));
    }
    drawGrid(dc, labels, false);
    if (panels > 0 && left < right) {
      DrawPartitions(dc, input, left, right);
    }
    DrawCurve(dc, input.Formula);
    line(dc, axisPen, view.left, 0, view.right, 0);
    line(dc, axisPen, 0, view.bottom, 0, view.top);
    line(dc, boundaryPen, input.Left, view.bottom, input.Left, view.top);
    if (input.Left != input.Right) {
      line(dc, boundaryPen, input.Right, view.bottom, input.Right, view.top);
    }
    dc.Pop();
    dc.DrawRectangle(null, gridPen, area);
    drawGrid(dc, labels, true);
    drawText(dc, "x", new Point(area.Right + 8, area.Bottom - 8), gray);
    drawText(dc, "y", new Point(area.Left - 16, area.Top - 23), gray);
  }

  private void DrawCurve(DrawingContext dc, CompiledFormula formula) {
    PlotViewport viewport = view!;
    int count = Math.Clamp((int)plotArea.Width * 2, 256, 4096);
    double width = viewport.right - viewport.left;
    double height = viewport.top - viewport.bottom;
    double previousX = viewport.left;
    double previousY = formula.evaluate(previousX);
    for (int i = 1; i <= count; i++) {
      double x = viewport.left + width * (i / (double)count);
      double y = formula.evaluate(x);
      if (double.IsFinite(previousY) && double.IsFinite(y) && Math.Abs(y - previousY) <= height) {
        line(dc, curvePen, previousX, previousY, x, y);
      }
      previousX = x;
      previousY = y;
    }
  }

  private void DrawPartitions(DrawingContext dc, Problem problem, double left, double right) {
    int groups = panels / (method == Method.Simpson ? 2 : 1);
    double width = problem.Right - problem.Left;
    double step = width / groups;
    double screenWidth = plotArea.Width * (step / (view!.right - view.left));
    double baseline = Math.Clamp(0, view.bottom, view.top);
    int At(double x) => Math.Clamp((int)((x - problem.Left) / width * groups), 0, groups - 1);
    int first = At(left), last = At(right);
    if (screenWidth < 2) {
      int pixels = Math.Clamp((int)Math.Ceiling(point(right, baseline).X - point(left, baseline).X), 1, 4096);
      double band = (right - left) / pixels;
      for (int i = 0; i < pixels; i++) {
        double x0 = left + i * band;
        double x = x0 + band / 2;
        var panel = Build(At(x));
        if (!(panel.Right > panel.Left)) {
          continue;
        }
        double y = Math.Clamp(panel.ValueAt(x, method), view.bottom, view.top);
        if (double.IsFinite(y)) {
          dc.DrawRectangle(partitionFill, null, new Rect(point(x0, baseline), point(x0 + band, y)));
        }
      }
      return;
    }

    for (int index = first; index <= last; index++) {
      var panel = Build(index);
      double start = Math.Max(left, panel.Left), end = Math.Min(right, panel.Right);
      if (!(end > start)) {
        continue;
      }
      int samples = method == Method.Simpson ? 24 : 1;
      var shape = new StreamGeometry();
      using (StreamGeometryContext path = shape.Open()) {
        path.BeginFigure(point(start, baseline), true, true);
        for (int i = 0; i <= samples; i++) {
          double x = start + (end - start) * (i / (double)samples);
          double y = panel.ValueAt(x, method);
          if (double.IsNaN(y)) {
            y = baseline;
          }
          path.LineTo(point(x, Math.Clamp(y, view.bottom, view.top)), true, false);
        }
        path.LineTo(point(end, baseline), true, false);
      }
      dc.DrawGeometry(partitionFill, partitionPen, shape);
      if (method == Method.Simpson) {
        double middle = panel.Left + (panel.Right - panel.Left) / 2;
        if (middle > start && middle < end) {
          line(dc, partitionPen, middle, 0, middle, panel.Middle);
        }
      }
    }

    PanelValues Build(int index) {
      double a = problem.Left + width * (index / (double)groups);
      double b = index == groups - 1 ? problem.Right : problem.Left + width * ((index + 1) / (double)groups);
      var formula = problem.Formula;
      double middle = method == Method.Trapezoid ? 0 : formula.evaluate(a + (b - a) / 2);
      return method == Method.Midpoint ? new(a, b, middle, middle, middle)
          : new(a, b, formula.evaluate(a), middle, formula.evaluate(b));
    }
  }

  private readonly record struct PanelValues(double Left, double Right, double Start, double Middle, double End) {
    public double ValueAt(double x, Method method) {
      double t = Math.Clamp((x - Left) / (Right - Left), 0, 1);
      return method switch {
        Method.Midpoint => Middle,
        Method.Trapezoid => (1 - t) * Start + t * End,
        _ => (1 - t) * (1 - 2 * t) * Start + 4 * (1 - t) * t * Middle + t * (2 * t - 1) * End
      };
    }
  }

  private static Brush brush(Color color) {
    var result = new SolidColorBrush(color);
    result.Freeze();
    return result;
  }

  private void drawGrid(DrawingContext dc, List<Rect> labels, bool text) {
    if (view is null) {
      return;
    }
    Rect area = plotArea;
    double rawStep = (view.right - view.left) / Math.Max(1, area.Width / 90);
    foreach (double x in ticks(view.left, view.right, rawStep)) {
      Point p = point(x, view.bottom);
      if (text) {
        addLabel(dc, labels, number(x, view.right - view.left), p.X, area.Bottom + 5, gray);
      } else {
        line(dc, gridPen, x, view.bottom, x, view.top);
      }
    }
    foreach (double y in ticks(view.bottom, view.top, rawStep)) {
      Point p = point(view.left, y);
      if (text) {
        var label = formatted(number(y, view.top - view.bottom), gray);
        var box = new Rect(area.Left - label.Width - 9, p.Y - label.Height / 2,
            label.Width, label.Height);
        if (box.Left >= 0 && !labels.Any(r => r.IntersectsWith(box))) {
          dc.DrawText(label, box.TopLeft);
          labels.Add(box);
        }
      } else {
        line(dc, gridPen, view.left, y, view.right, y);
      }
    }
  }

  private void addLabel(DrawingContext dc, List<Rect> labels, string value,
      double x, double y, Brush color) {
    if (!double.IsFinite(x) || x < plotArea.Left - 1 || x > plotArea.Right + 1) {
      return;
    }
    var text = formatted(value, color);
    double left = Math.Clamp(x - text.Width / 2, plotArea.Left, Math.Max(plotArea.Left,
        plotArea.Right - text.Width));
    var rect = new Rect(left - 3, y, text.Width + 6, text.Height + 3);
    if (labels.Any(r => r.IntersectsWith(rect))) {
      return;
    }
    dc.DrawText(text, new Point(left, y));
    labels.Add(rect);
  }

  private Point point(double x, double y) => new(
      plotArea.Left + (x - view!.left) / (view.right - view.left) * plotArea.Width,
      plotArea.Top + (view.top - y) / (view.top - view.bottom) * plotArea.Height);

  private void line(DrawingContext dc, Pen style, double x1, double y1,
      double x2, double y2) {
    Point a = point(x1, y1), b = point(x2, y2);
    if (!double.IsFinite(a.X) || !double.IsFinite(a.Y)
        || !double.IsFinite(b.X) || !double.IsFinite(b.Y)) {
      return;
    }
    // Clip before sending coordinates to WPF, including lines far outside the viewport.
    double dx = b.X - a.X, dy = b.Y - a.Y, lo = 0, hi = 1;
    if (!double.IsFinite(dx) || !double.IsFinite(dy)) {
      return;
    }
    bool clip(double p, double q) {
      if (p == 0) {
        return q >= 0;
      }
      double t = q / p;
      if (p < 0) {
        lo = Math.Max(lo, t);
      } else {
        hi = Math.Min(hi, t);
      }
      return lo <= hi;
    }
    Rect area = plotArea;
    if (clip(-dx, a.X - area.Left) && clip(dx, area.Right - a.X)
        && clip(-dy, a.Y - area.Top) && clip(dy, area.Bottom - a.Y)) {
      dc.DrawLine(style, new Point(a.X + lo * dx, a.Y + lo * dy),
        new Point(a.X + hi * dx, a.Y + hi * dy));
    }
  }

  private FormattedText formatted(string text, Brush color) => new(text,
      CultureInfo.CurrentCulture, FlowDirection.LeftToRight, new Typeface("Segoe UI"),
      12, color, VisualTreeHelper.GetDpi(this).PixelsPerDip);

  private void drawText(DrawingContext dc, string text, Point p, Brush color) =>
      dc.DrawText(formatted(text, color), p);

  private static string number(double x, double span) {
    int digits = (int)Math.Clamp(Math.Ceiling(Math.Log10(Math.Max(Math.Abs(x), span))
        - Math.Log10(span)) + 3, 4, 17);
    return (x == 0 ? 0d : x).ToString("G" + digits, CultureInfo.CurrentCulture);
  }

  private static IEnumerable<double> ticks(double min, double max, double rawStep) {
    double power = Math.Pow(10, Math.Floor(Math.Log10(rawStep)));
    if (!double.IsFinite(power) || power == 0) {
      yield break;
    }
    double step = new[] { 1d, 2d, 5d, 10d }.Select(n => n * power).FirstOrDefault(n => n >= rawStep);
    if (!double.IsFinite(step) || step <= 0) {
      yield break;
    }
    double start = Math.Ceiling(min / step) * step;
    for (int i = 0; i < 1000; i++) {
      double value = start + i * step;
      if (!double.IsFinite(value) || value > max) {
        yield break;
      }
      if (value >= min) {
        yield return value;
      }
    }
  }

  private static Pen pen(Brush color, double width, bool dash = false) {
    var result = new Pen(color, width);
    if (dash) {
      result.DashStyle = DashStyles.Dash;
    }
    result.Freeze();
    return result;
  }
}
