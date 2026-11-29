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
  private PlotTransform? transform;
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
    transform = new PlotTransform(view, area);
    var labels = new List<Rect>();
    dc.PushClip(new RectangleGeometry(area));
    double left = Math.Max(input.Left, view.left);
    double right = Math.Min(input.Right, view.right);
    if (left < right) {
      dc.DrawRectangle(intervalBrush, null, transform.Value.ToScreenRect(left, right, view.bottom, view.top));
    }
    drawGrid(dc, labels, false);
    if (panels > 0 && left < right) {
      DrawPartitions(dc, input, left, right);
    }
    line(dc, axisPen, view.left, 0, view.right, 0);
    line(dc, axisPen, 0, view.bottom, 0, view.top);
    DrawCurve(dc, input.Formula);
    if (panels > 0 && method == Method.Midpoint && left < right) {
      DrawZeroMidpointBases(dc, input, left, right);
    }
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

  private void DrawZeroMidpointBases(DrawingContext dc, Problem problem, double left, double right) {
    double step = (problem.B - problem.A) / panels;
    if (step == 0 || Math.Abs(step) * transform!.Value.HorizontalScale < 2) return;
    var (first, last) = VisibleGroups(problem, left, right, panels);
    for (int i = first; i <= last; i++) {
      double x0 = problem.A + i * step;
      double x1 = i == panels - 1 ? problem.B : problem.A + (i + 1) * step;
      if (Math.Max(x0, x1) > left && Math.Min(x0, x1) < right
          && problem.Formula.evaluate(problem.A + (i + 0.5) * step) == 0) {
        line(dc, partitionPen, x0, 0, x1, 0);
      }
    }
  }

  private void DrawRectangles(DrawingContext dc, Problem problem, double left, double right) {
    if (panels < 1 || problem.Left == problem.Right) {
      return;
    }

    double step = (problem.B - problem.A) / panels;
    PlotViewport viewport = view!;
    var (first, last) = VisibleGroups(problem, left, right, panels);
    for (int i = first; i <= last; i++) {
      double x0 = problem.A + i * step;
      double x1 = i == panels - 1 ? problem.B : problem.A + (i + 1) * step;
      double panelLeft = Math.Min(x0, x1), panelRight = Math.Max(x0, x1);
      if (panelRight <= left || panelLeft >= right) {
        continue;
      }

      double sample = method switch {
        Method.RightRectangle => x1,
        Method.Midpoint => problem.A + (i + 0.5) * step,
        _ => x0
      };
      double y = problem.Formula.evaluate(sample);
      if (!double.IsFinite(y)) {
        continue;
      }

      double visibleLeft = Math.Max(panelLeft, viewport.left);
      double visibleRight = Math.Min(panelRight, viewport.right);
      double visibleBottom = Math.Max(Math.Min(0, y), viewport.bottom);
      double visibleTop = Math.Min(Math.Max(0, y), viewport.top);
      if (visibleBottom < visibleTop) {
        dc.DrawRectangle(partitionFill, null,
            transform!.Value.ToScreenRect(visibleLeft, visibleRight, visibleBottom, visibleTop));
      }
    }
    for (int i = first; i <= last; i++) {
      double x0 = problem.A + i * step;
      double x1 = i == panels - 1 ? problem.B : problem.A + (i + 1) * step;
      if (Math.Max(x0, x1) <= left || Math.Min(x0, x1) >= right) continue;
      double sample = method switch {
        Method.RightRectangle => x1,
        Method.Midpoint => problem.A + (i + 0.5) * step,
        _ => x0
      };
      double y = problem.Formula.evaluate(sample);
      if (!double.IsFinite(y)) continue;
      line(dc, partitionPen, x0, 0, x0, y);
      line(dc, partitionPen, x0, y, x1, y);
      line(dc, partitionPen, x1, y, x1, 0);
      line(dc, partitionPen, x1, 0, x0, 0);
    }
  }

  private void DrawTrapezoids(DrawingContext dc, Problem problem, double left, double right) {
    if (panels < 1 || problem.A == problem.B) {
      return;
    }

    double step = (problem.B - problem.A) / panels;
    var (first, last) = VisibleGroups(problem, left, right, panels);
    for (int i = first; i <= last; i++) {
      double x0 = problem.A + i * step;
      double x1 = i == panels - 1 ? problem.B : problem.A + (i + 1) * step;
      if (Math.Max(x0, x1) <= left || Math.Min(x0, x1) >= right) {
        continue;
      }
      double y0 = problem.Formula.evaluate(x0);
      double y1 = problem.Formula.evaluate(x1);
      if (!double.IsFinite(y0) || !double.IsFinite(y1)) {
        continue;
      }

      if ((y0 < 0 && y1 > 0) || (y0 > 0 && y1 < 0)) {
        double ratio = Math.Abs(y0) / Math.Max(Math.Abs(y0), Math.Abs(y1));
        double other = Math.Abs(y1) / Math.Max(Math.Abs(y0), Math.Abs(y1));
        double t = ratio / (ratio + other);
        double crossing = x0 + (x1 - x0) * t;
        FillTrapezoidPart(dc, x0, y0, crossing, 0);
        FillTrapezoidPart(dc, crossing, 0, x1, y1);
      } else {
        FillTrapezoidPart(dc, x0, y0, x1, y1);
      }
    }
    for (int i = first; i <= last; i++) {
      double x0 = problem.A + i * step;
      double x1 = i == panels - 1 ? problem.B : problem.A + (i + 1) * step;
      if (Math.Max(x0, x1) <= left || Math.Min(x0, x1) >= right) continue;
      double y0 = problem.Formula.evaluate(x0), y1 = problem.Formula.evaluate(x1);
      if (!double.IsFinite(y0) || !double.IsFinite(y1)) continue;
      line(dc, partitionPen, x0, 0, x0, y0);
      line(dc, partitionPen, x0, y0, x1, y1);
      if (i == last || i == panels - 1) line(dc, partitionPen, x1, y1, x1, 0);
      line(dc, partitionPen, x1, 0, x0, 0);
    }
  }

  private void FillTrapezoidPart(DrawingContext dc, double x0, double y0, double x1, double y1) {
    var vertices = new List<(double X, double Y)> { (x0, 0), (x0, y0), (x1, y1), (x1, 0) };
    PlotViewport viewport = view!;
    vertices = ClipPolygon(vertices, true, viewport.left, true);
    vertices = ClipPolygon(vertices, true, viewport.right, false);
    vertices = ClipPolygon(vertices, false, viewport.bottom, true);
    vertices = ClipPolygon(vertices, false, viewport.top, false);
    if (vertices.Count < 3) {
      return;
    }
    var shape = new StreamGeometry();
    using (StreamGeometryContext path = shape.Open()) {
      path.BeginFigure(point(vertices[0].X, vertices[0].Y), true, true);
      foreach (var vertex in vertices.Skip(1)) {
        path.LineTo(point(vertex.X, vertex.Y), true, false);
      }
    }
    dc.DrawGeometry(partitionFill, null, shape);
  }

  private static List<(double X, double Y)> ClipPolygon(List<(double X, double Y)> vertices,
      bool horizontal, double boundary, bool keepGreater) {
    var result = new List<(double X, double Y)>();
    if (vertices.Count == 0) {
      return result;
    }
    var previous = vertices[^1];
    double previousValue = horizontal ? previous.X : previous.Y;
    bool previousInside = keepGreater ? previousValue >= boundary : previousValue <= boundary;
    foreach (var current in vertices) {
      double currentValue = horizontal ? current.X : current.Y;
      bool currentInside = keepGreater ? currentValue >= boundary : currentValue <= boundary;
      if (currentInside != previousInside) {
        double scale = Math.Max(Math.Abs(boundary), Math.Max(Math.Abs(previousValue), Math.Abs(currentValue)));
        double t = scale == 0 ? 0 : (boundary / scale - previousValue / scale)
            / (currentValue / scale - previousValue / scale);
        t = Math.Clamp(t, 0, 1);
        double x = (1 - t) * previous.X + t * current.X;
        double y = (1 - t) * previous.Y + t * current.Y;
        result.Add(horizontal ? (boundary, y) : (x, boundary));
      }
      if (currentInside) {
        result.Add(current);
      }
      previous = current;
      previousValue = currentValue;
      previousInside = currentInside;
    }
    return result;
  }

  private void DrawSimpson(DrawingContext dc, Problem problem, double left, double right) {
    if (panels < 2 || (panels & 1) != 0 || problem.A == problem.B) {
      return;
    }

    double h = (problem.B - problem.A) / panels;
    var (first, last) = VisibleGroups(problem, left, right, panels / 2);
    for (int group = first; group <= last; group++) {
      int i = group * 2;
      double x0 = problem.A + i * h;
      double x1 = problem.A + (i + 1) * h;
      double x2 = i + 2 == panels ? problem.B : problem.A + (i + 2) * h;
      if (Math.Max(x0, x2) <= left || Math.Min(x0, x2) >= right) {
        continue;
      }
      double y0 = problem.Formula.evaluate(x0);
      double y1 = problem.Formula.evaluate(x1);
      double y2 = problem.Formula.evaluate(x2);
      if (!double.IsFinite(y0) || !double.IsFinite(y1) || !double.IsFinite(y2)) {
        continue;
      }

      double visibleLeft = Math.Max(Math.Min(x0, x2), left);
      double visibleRight = Math.Min(Math.Max(x0, x2), right);
      double start = h > 0 ? visibleLeft : visibleRight;
      double end = h > 0 ? visibleRight : visibleLeft;
      double startT = Math.Clamp((start - x0) / h, 0, 2);
      double endT = Math.Clamp((end - x0) / h, 0, 2);
      int samples = Math.Clamp((int)Math.Ceiling((visibleRight - visibleLeft) * transform!.Value.HorizontalScale * 2), 24, 4096);
      double Value(double t) => t == 0 ? y0 : t == 1 ? y1 : t == 2 ? y2
          : y0 * ((t - 1) * (t - 2) / 2)
              - y1 * (t * (t - 2)) + y2 * (t * (t - 1) / 2);
      double previousX = start, previousY = Value(startT);
      for (int k = 1; k <= samples; k++) {
        double fraction = k / (double)samples;
        double t = startT + (endT - startT) * fraction;
        double x = k == samples ? end : start + (end - start) * fraction;
        double y = Value(t);
        if (double.IsFinite(previousY) && double.IsFinite(y)) {
          if ((previousY < 0 && y > 0) || (previousY > 0 && y < 0)) {
            double scale = Math.Max(Math.Abs(previousY), Math.Abs(y));
            double a = Math.Abs(previousY) / scale, b = Math.Abs(y) / scale;
            double crossing = previousX + (x - previousX) * (a / (a + b));
            FillTrapezoidPart(dc, previousX, previousY, crossing, 0);
            FillTrapezoidPart(dc, crossing, 0, x, y);
          } else {
            FillTrapezoidPart(dc, previousX, previousY, x, y);
          }
          line(dc, partitionPen, previousX, previousY, x, y);
        }
        previousX = x;
        previousY = y;
      }
      line(dc, partitionPen, x0, 0, x0, y0);
      line(dc, partitionPen, x1, 0, x1, y1);
      line(dc, partitionPen, x2, 0, x2, y2);
    }
  }

  private static (int First, int Last) VisibleGroups(Problem problem, double left, double right, int groups) {
    double width = problem.Right - problem.Left;
    double start = problem.B >= problem.A ? (left - problem.A) / width : (problem.A - right) / width;
    double end = problem.B >= problem.A ? (right - problem.A) / width : (problem.A - left) / width;
    int first = Math.Clamp((int)Math.Floor(start * groups) - 1, 0, groups - 1);
    int last = Math.Clamp((int)Math.Floor(end * groups) + 1, 0, groups - 1);
    return (first, last);
  }

  private void DrawDensePartitions(DrawingContext dc, Problem problem, double left, double right) {
    int columns = Math.Clamp((int)Math.Ceiling(plotArea.Width), 1, 4096);
    int groups = method == Method.Simpson ? panels / 2 : panels;
    double h = (problem.B - problem.A) / panels;
    double pixelWidth = (view!.right - view.left) / columns;
    var (first, last) = VisibleGroups(problem, left, right, groups);
    var low = new double[columns];
    var high = new double[columns];
    var occupied = new bool[columns];

    void Include(double x, double y) {
      if (!double.IsFinite(y)) return;
      int column = Math.Clamp((int)((x - view.left) / (view.right - view.left) * columns), 0, columns - 1);
      if (!occupied[column]) {
        low[column] = Math.Min(0, y);
        high[column] = Math.Max(0, y);
        occupied[column] = true;
      } else {
        low[column] = Math.Min(low[column], y);
        high[column] = Math.Max(high[column], y);
      }
    }

    for (int group = first; group <= last; group++) {
      int i = method == Method.Simpson ? group * 2 : group;
      int count = method == Method.Simpson ? 2 : 1;
      double x0 = problem.A + i * h;
      double x1 = i + count == panels ? problem.B : problem.A + (i + count) * h;
      double lo = Math.Max(left, Math.Min(x0, x1)), hi = Math.Min(right, Math.Max(x0, x1));
      if (hi <= lo) continue;
      double y0, y1, ym = 0;
      if (method is Method.LeftRectangle or Method.RightRectangle or Method.Midpoint) {
        double sample = method == Method.LeftRectangle ? x0 : method == Method.RightRectangle ? x1
            : problem.A + (i + 0.5) * h;
        y0 = y1 = problem.Formula.evaluate(sample);
      } else {
        y0 = problem.Formula.evaluate(x0);
        y1 = problem.Formula.evaluate(x1);
        if (method == Method.Simpson) ym = problem.Formula.evaluate(problem.A + (i + 1) * h);
      }
      if (!double.IsFinite(y0) || !double.IsFinite(y1) || (method == Method.Simpson && !double.IsFinite(ym))) continue;
      double Value(double x) {
        double t = (x - x0) / (x1 - x0);
        return method == Method.Simpson
            ? y0 * ((2 * t - 1) * (t - 1)) - ym * (4 * t * (t - 1)) + y1 * (t * (2 * t - 1))
            : (1 - t) * y0 + t * y1;
      }
      int start = Math.Clamp((int)((lo - view.left) / (view.right - view.left) * columns), 0, columns - 1);
      int end = Math.Clamp((int)((hi - view.left) / (view.right - view.left) * columns), 0, columns - 1);
      for (int column = start; column <= end; column++) {
        double a = Math.Max(lo, view.left + column * pixelWidth);
        double b = Math.Min(hi, view.left + (column + 1) * pixelWidth);
        if (b <= a) continue;
        double columnCenter = view.left + (column + 0.5) * pixelWidth;
        Include(columnCenter, Value(a));
        Include(columnCenter, Value(b));
        if (method == Method.Simpson) {
          double scale = Math.Max(Math.Abs(y0), Math.Max(Math.Abs(ym), Math.Abs(y1)));
          if (scale > 0) {
            double v0 = y0 / scale, v1 = ym / scale, v2 = y1 / scale;
            double quadratic = 2 * (v0 - 2 * v1 + v2);
            double linear = -3 * v0 + 4 * v1 - v2;
            if (quadratic != 0) {
              double t = -linear / (2 * quadratic);
              double extremum = x0 + (x1 - x0) * t;
              if (t > 0 && t < 1 && extremum > a && extremum < b) Include(columnCenter, Value(extremum));
            }
          }
        }
      }
    }
    for (int column = 0; column < columns; column++) {
      if (!occupied[column]) continue;
      double bottom = Math.Max(low[column], view.bottom), top = Math.Min(high[column], view.top);
      double x0 = Math.Max(left, view.left + column * pixelWidth);
      double x1 = Math.Min(right, view.left + (column + 1) * pixelWidth);
      if (bottom <= top && x0 < x1) {
        dc.DrawRectangle(partitionFill, null, transform!.Value.ToScreenRect(x0, x1, bottom, top));
      }
    }
  }

  private void DrawPartitions(DrawingContext dc, Problem problem, double left, double right) {
    int groups = method == Method.Simpson ? panels / 2 : panels;
    if (groups <= 0 || problem.A == problem.B) return;
    double groupPixels = (problem.Right - problem.Left) / groups * transform!.Value.HorizontalScale;
    if (groupPixels < 2) {
      DrawDensePartitions(dc, problem, left, right);
      return;
    }
    if (method == Method.Simpson) {
      DrawSimpson(dc, problem, left, right);
      return;
    }
    if (method == Method.Trapezoid) {
      DrawTrapezoids(dc, problem, left, right);
      return;
    }
    if (method is Method.LeftRectangle or Method.RightRectangle or Method.Midpoint) {
      DrawRectangles(dc, problem, left, right);
      return;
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

  private Point point(double x, double y) => transform?.ToScreen(x, y)
      ?? throw new InvalidOperationException("Графическое преобразование не инициализировано.");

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
