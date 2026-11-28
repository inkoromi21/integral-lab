namespace IntegralLab;

internal sealed record PlotViewport(double left, double right, double bottom, double top) {
  public static PlotViewport fit(Problem input) {
    double width = input.Right - input.Left;
    double margin = width / 4;
    if (width == 0) {
      margin = Math.Max(1, Math.Abs(input.Left) * 0.05);
    }
    double left = input.Left - margin;
    double right = input.Right + margin;
    if (!double.IsFinite(right - left)) {
      left = input.Left;
      right = input.Right;
    }
    if (left >= right) {
      left = input.Left > 0 ? input.Left * 0.9 : input.Left;
      right = input.Right < 0 ? input.Right * 0.9 : input.Right;
    }

    double bottom = 0, top = 0;
    for (int i = 0; i <= 512; i++) {
      double x = input.Left + width * (i / 512d);
      double y = input.Formula.evaluate(x);
      if (double.IsFinite(y)) {
        bottom = Math.Min(bottom, y);
        top = Math.Max(top, y);
      }
    }

    double span = top - bottom;
    if (!double.IsFinite(span)) {
      bottom = Math.Max(bottom, -double.MaxValue / 2);
      top = Math.Min(top, double.MaxValue / 2);
      span = top - bottom;
    }
    double pad = span > 0 ? span * 0.1 : Math.Max(1, width * 0.1);
    return double.IsFinite(span + pad + pad)
        ? new(left, right, bottom - pad, top + pad) : new(left, right, bottom, top);
  }

  public PlotViewport withEqualScale(double width, double height) {
    double xScale = (right - left) / width;
    double yScale = (top - bottom) / height;
    var expanded = centeredAtScale(Math.Max(xScale, yScale), width, height);
    if (expanded.usable) {
      return expanded;
    }
    var cropped = centeredAtScale(Math.Min(xScale, yScale), width, height);
    return cropped.usable ? cropped : this;
  }

  private PlotViewport centeredAtScale(double scale, double width, double height) {
    double centerX = left + (right - left) / 2;
    double centerY = bottom + (top - bottom) / 2;
    double halfWidth = scale * (width / 2);
    double halfHeight = scale * (height / 2);
    return new PlotViewport(centerX - halfWidth, centerX + halfWidth,
        centerY - halfHeight, centerY + halfHeight);
  }

  public PlotViewport zoom(double factor, double horizontal, double vertical) {
    double anchorX = left + (right - left) * Math.Clamp(horizontal, 0, 1);
    double anchorY = top - (top - bottom) * Math.Clamp(vertical, 0, 1);
    var next = new PlotViewport(anchorX + (left - anchorX) * factor,
        anchorX + (right - anchorX) * factor, anchorY + (bottom - anchorY) * factor,
        anchorY + (top - anchorY) * factor);
    return next.usable ? next : this;
  }

  public PlotViewport pan(double horizontal, double vertical) {
    double dx = (right - left) * horizontal;
    double dy = (top - bottom) * vertical;
    var next = new PlotViewport(left + dx, right + dx, bottom + dy, top + dy);
    return next.usable ? next : this;
  }

  public bool usable {
    get {
      var next = this;
      double width = next.right - next.left;
      double height = next.top - next.bottom;
      if (!double.IsFinite(next.left) || !double.IsFinite(next.right)
          || !double.IsFinite(next.bottom) || !double.IsFinite(next.top)
          || !double.IsFinite(width) || !double.IsFinite(height) || width <= 0 || height <= 0
          || next.left + width / 256 <= next.left || next.right - width / 256 >= next.right
          || next.bottom + height / 256 <= next.bottom || next.top - height / 256 >= next.top) {
        return false;
      }

      return true;
    }
  }
}
