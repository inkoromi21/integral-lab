namespace IntegralLab;

internal enum Monotonicity { Unknown, Increasing, Decreasing, Constant, NonMonotonic }
internal enum Curvature { Unknown, Convex, Concave, Linear, Changing }
internal sealed record ShapeProperty<T>(T Value, AnalysisCertainty? Certainty) where T : struct, Enum;
internal sealed record FunctionShape(ShapeProperty<Monotonicity> Monotonicity,
    ShapeProperty<Curvature> Curvature) {
  public static FunctionShape Unknown => new(new(IntegralLab.Monotonicity.Unknown, null),
      new(IntegralLab.Curvature.Unknown, null));
}

internal static class FunctionShapeAnalyzer {
  private const int Segments = 64;
  private readonly record struct Jet(Interval Value, Interval First, Interval Second);

  public static FunctionShape Analyze(FormulaNode root, double left, double right,
      double[] samples, CancellationToken cancellation) {
    if (!double.IsFinite(left) || !double.IsFinite(right) || left >= right
        || !double.IsFinite(right - left)) return FunctionShape.Unknown;
    bool firstNonnegative = true, firstNonpositive = true;
    bool secondNonnegative = true, secondNonpositive = true;
    bool firstPositive = false, firstNegative = false, secondPositive = false, secondNegative = false;
    bool valid = true;
    double width = right - left;
    for (int i = 0; i < Segments; i++) {
      cancellation.ThrowIfCancellationRequested();
      double a = left + width * (i / (double)Segments);
      double b = i == Segments - 1 ? right : left + width * ((i + 1d) / Segments);
      if (!TryJet(root, new Interval(a, b), out Jet jet)) {
        valid = false;
        break;
      }
      firstNonnegative &= jet.First.lower >= 0;
      firstNonpositive &= jet.First.upper <= 0;
      secondNonnegative &= jet.Second.lower >= 0;
      secondNonpositive &= jet.Second.upper <= 0;
      firstPositive |= jet.First.lower > 0;
      firstNegative |= jet.First.upper < 0;
      secondPositive |= jet.Second.lower > 0;
      secondNegative |= jet.Second.upper < 0;
    }

    Monotonicity monotonicity = !valid ? Monotonicity.Unknown
        : firstNonnegative && firstNonpositive ? Monotonicity.Constant
        : firstNonnegative ? Monotonicity.Increasing
        : firstNonpositive ? Monotonicity.Decreasing
        : firstPositive && firstNegative ? Monotonicity.NonMonotonic : Monotonicity.Unknown;
    Curvature curvature = !valid ? Curvature.Unknown
        : secondNonnegative && secondNonpositive ? Curvature.Linear
        : secondNonnegative ? Curvature.Convex
        : secondNonpositive ? Curvature.Concave
        : secondPositive && secondNegative ? Curvature.Changing : Curvature.Unknown;
    var monotonicityCertainty = monotonicity == Monotonicity.Unknown ? (AnalysisCertainty?)null : AnalysisCertainty.Established;
    var curvatureCertainty = curvature == Curvature.Unknown ? (AnalysisCertainty?)null : AnalysisCertainty.Established;

    bool up = false, down = false, convex = false, concave = false;
    for (int i = 1; i < samples.Length; i++) {
      cancellation.ThrowIfCancellationRequested();
      double delta = samples[i] - samples[i - 1];
      double tolerance = 1e-12 * Math.Max(Math.Abs(samples[i]), Math.Abs(samples[i - 1]));
      up |= delta > tolerance;
      down |= delta < -tolerance;
      if (i >= 2) {
        double previous = samples[i - 1] - samples[i - 2];
        double change = delta - previous;
        double threshold = 1e-12 * Math.Max(Math.Abs(delta), Math.Abs(previous));
        double x0 = left + width * ((i - 2d) / (samples.Length - 1));
        double x1 = left + width * ((i - 1d) / (samples.Length - 1));
        double x2 = i == samples.Length - 1 ? right : left + width * (i / (double)(samples.Length - 1));
        double h1 = x1 - x0, h2 = x2 - x1;
        if (h1 > 0 && h1 == h2) {
          convex |= change > threshold;
          concave |= change < -threshold;
        }
      }
    }
    if (monotonicity == Monotonicity.Unknown && (up || down)) {
      monotonicity = up && down ? Monotonicity.NonMonotonic : up ? Monotonicity.Increasing : Monotonicity.Decreasing;
      monotonicityCertainty = AnalysisCertainty.Suspected;
    }
    if (curvature == Curvature.Unknown && (convex || concave)) {
      curvature = convex && concave ? Curvature.Changing : convex ? Curvature.Convex : Curvature.Concave;
      curvatureCertainty = AnalysisCertainty.Suspected;
    }
    return new(new(monotonicity, monotonicityCertainty), new(curvature, curvatureCertainty));
  }

  private static bool TryJet(FormulaNode node, Interval x, out Jet result) {
    var zero = Interval.point(0);
    var one = Interval.point(1);
    result = default;
    switch (node.operation) {
      case "x": result = new(x, one, zero); return true;
      case "number": result = new(Interval.literal(node.number), zero, zero); return result.Value.valid;
      case "pi": result = new(Interval.pi, zero, zero); return true;
      case "e": result = new(new(Math.BitDecrement(Math.E), Math.BitIncrement(Math.E)), zero, zero); return true;
    }
    if (node.left is null || !TryJet(node.left, x, out Jet a)) return false;
    if (node.operation == "neg") {
      result = new(-a.Value, -a.First, -a.Second);
    } else if (node.operation is "sin" or "cos" or "exp") {
      Interval value = node.operation switch {
        "sin" => a.Value.sine(),
        "cos" => a.Value.cosine(),
        _ => a.Value.exponential()
      };
      Interval outerFirst = node.operation switch {
        "sin" => a.Value.cosine(),
        "cos" => -a.Value.sine(),
        _ => value
      };
      Interval outerSecond = node.operation == "exp" ? value : -value;
      result = new(value, outerFirst * a.First,
          outerSecond * a.First * a.First + outerFirst * a.Second);
    } else if (node.right is not null && TryJet(node.right, x, out Jet b)) {
      result = node.operation switch {
        "+" => new(a.Value + b.Value, a.First + b.First, a.Second + b.Second),
        "-" => new(a.Value - b.Value, a.First - b.First, a.Second - b.Second),
        "*" => Multiply(a, b),
        "^" when node.right.operation == "number" && node.right.number >= 0
            && node.right.number <= 32 && node.right.number == Math.Truncate(node.right.number)
            => Power(a, (int)node.right.number),
        _ => default
      };
      if (node.operation != "+" && node.operation != "-" && node.operation != "*"
          && !(node.operation == "^" && node.right.operation == "number" && node.right.number >= 0
              && node.right.number <= 32 && node.right.number == Math.Truncate(node.right.number))) return false;
    } else {
      return false;
    }
    return result.Value.valid && result.First.valid && result.Second.valid;
  }

  private static Jet Multiply(Jet a, Jet b) => new(a.Value * b.Value,
      a.First * b.Value + a.Value * b.First,
      a.Second * b.Value + Interval.point(2) * a.First * b.First + a.Value * b.Second);

  private static Jet Power(Jet a, int n) {
    var result = new Jet(Interval.point(1), Interval.point(0), Interval.point(0));
    for (int i = 0; i < n; i++) result = Multiply(result, a);
    return result;
  }
}
