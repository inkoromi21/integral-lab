namespace IntegralLab {
  internal sealed record Problem(double Left, double Right, TestFormula Formula);
  internal sealed record TestFormula(Func<double, double> Function) {
    public double evaluate(double x) => Function(x);
  }
}

namespace System.Windows {
  internal readonly record struct Point(double X, double Y);
  internal readonly struct Rect {
    public Rect(double x, double y, double width, double height) {
      Left = x; Top = y; Width = width; Height = height;
    }
    public Rect(Point a, Point b) {
      Left = Math.Min(a.X, b.X); Top = Math.Min(a.Y, b.Y);
      Width = Math.Abs(a.X - b.X); Height = Math.Abs(a.Y - b.Y);
    }
    public double Left { get; }
    public double Top { get; }
    public double Width { get; }
    public double Height { get; }
    public double Right => Left + Width;
    public double Bottom => Top + Height;
  }
}
