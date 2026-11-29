using IntegralLab;
using System.Windows;

int checks = 0;
void Check(bool condition, string message) {
  checks++;
  if (!condition) throw new Exception(message);
}
void Near(double actual, double expected, string message, double tolerance = 1e-10) {
  Check(Math.Abs(actual - expected) <= tolerance, $"{message}: {actual} != {expected}");
}
void PointNear(Point actual, Point expected, string message) {
  Near(actual.X, expected.X, $"{message} X");
  Near(actual.Y, expected.Y, $"{message} Y");
}

var viewport = new PlotViewport(-10, 30, -5, 15);
var area = new Rect(100, 40, 800, 400);
var transform = new PlotTransform(viewport, area);

// Screen coordinates use the plot rectangle edges and invert the mathematical Y axis.
PointNear(transform.ToScreen(-10, 15), new Point(100, 40), "top-left mapping");
PointNear(transform.ToScreen(30, -5), new Point(900, 440), "bottom-right mapping");
PointNear(transform.Origin, new Point(300, 340), "origin mapping");
Near(transform.HorizontalScale, 20, "horizontal scale");
Near(transform.VerticalScale, 20, "vertical scale");

foreach (var point in new[] { (-9d, -4d), (0d, 0d), (29d, 14d) }) {
  var screen = transform.ToScreen(point.Item1, point.Item2);
  Near((screen.X - area.Left) / transform.HorizontalScale + viewport.left, point.Item1, "x round trip");
  Near(viewport.top - (screen.Y - area.Top) / transform.VerticalScale, point.Item2, "y round trip");
}
var screenRect = transform.ToScreenRect(-2, 8, -1, 7);
Near(screenRect.Left, 260, "screen rectangle left");
Near(screenRect.Right, 460, "screen rectangle right");
Near(screenRect.Top, 200, "screen rectangle top");
Near(screenRect.Bottom, 360, "screen rectangle bottom");

var fitted = PlotViewport.fit(new Problem(-2, 6, new TestFormula(_ => 3)));
Check(fitted.left < -2 && fitted.right > 6, "fitted viewport has horizontal padding");
Check(fitted.bottom < 0 && fitted.top > 3, "fitted viewport contains baseline and curve");
Check(fitted.usable, "fitted viewport is usable");

var equal = new PlotViewport(0, 10, 0, 4).withEqualScale(200, 100);
Near(equal.right - equal.left, 10, "equal-scale width");
Near(equal.top - equal.bottom, 5, "equal-scale height");
Near((equal.left + equal.right) / 2, 5, "equal-scale x center");
Near((equal.bottom + equal.top) / 2, 2, "equal-scale y center");

var zoomed = viewport.zoom(0.5, 0.25, 0.75);
Near(zoomed.left, -5, "zoom anchor left");
Near(zoomed.right, 15, "zoom anchor right");
Near(zoomed.bottom, -2.5, "zoom anchor bottom");
Near(zoomed.top, 7.5, "zoom anchor top");
var panned = viewport.pan(0.1, -0.25);
Near(panned.left, -6, "horizontal pan");
Near(panned.right, 34, "horizontal pan right");
Near(panned.bottom, -10, "vertical pan");
Near(panned.top, 10, "vertical pan top");

var invalid = new PlotViewport(1, 1, 0, 1);
Check(!invalid.usable, "zero-width viewport rejected");
Check(invalid.zoom(0.01, 0.5, 0.5) == invalid, "invalid zoom leaves viewport unchanged");
Check(invalid.pan(1, 1) == invalid, "invalid pan leaves viewport unchanged");

Console.WriteLine($"Plot geometry: {checks} checks passed.");
