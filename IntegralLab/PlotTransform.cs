using System.Windows;

namespace IntegralLab;

internal readonly record struct PlotTransform(PlotViewport Viewport, Rect Area) {
  public double HorizontalScale => Area.Width / (Viewport.right - Viewport.left);
  public double VerticalScale => Area.Height / (Viewport.top - Viewport.bottom);
  public Point Origin => ToScreen(0, 0);

  public Point ToScreen(double x, double y) => new(
      Area.Left + (x - Viewport.left) * HorizontalScale,
      Area.Top + (Viewport.top - y) * VerticalScale);

  public Rect ToScreenRect(double left, double right, double bottom, double top) {
    Point a = ToScreen(left, top);
    Point b = ToScreen(right, bottom);
    return new Rect(a, b);
  }
}
