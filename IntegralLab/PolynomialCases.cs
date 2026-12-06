namespace IntegralLab;

internal static class PolynomialCases {
  // A structural upper bound, not an approximate coefficient fit.
  public static int? Degree(FormulaNode node) {
    switch (node.operation) {
      case "number":
      case "pi":
      case "e": return 0;
      case "x": return 1;
      case "neg": return Degree(node.left!);
      case "+":
      case "-": {
        int? a = Degree(node.left!), b = Degree(node.right!);
        return a.HasValue && b.HasValue ? Math.Max(a.Value, b.Value) : null;
      }
      case "*": {
        int? a = Degree(node.left!), b = Degree(node.right!);
        return a.HasValue && b.HasValue && a.Value + b.Value <= 3 ? a.Value + b.Value : null;
      }
      case "^": {
        int? degree = Degree(node.left!);
        FormulaNode exponent = node.right!;
        if (!degree.HasValue || exponent.operation != "number" || exponent.number < 0
            || exponent.number > 3 || exponent.number != Math.Truncate(exponent.number)) return null;
        int product = degree.Value * (int)exponent.number;
        return product <= 3 ? product : null;
      }
      default: return null;
    }
  }

  public static MethodResult Calculate(Problem problem, Method method, FunctionAnalysis analysis,
      CancellationToken cancellation) {
    int panels = method == Method.Simpson ? 2 : 1;
    if (problem.A == problem.B) {
      cancellation.ThrowIfCancellationRequested();
      return new(method, [new(panels, 0, new(0, 0, 0), Reliability.Accepted)], 0, null);
    }
    IntegrationSum sum = MathematicalIntegrator.Integrate(problem, method, problem.A, problem.B, panels, analysis, cancellation);
    Interval exact = EncloseQuadrature(problem, method);
    Interval difference = (Interval.point(sum.Value) - exact).absolute();
    double error = difference.valid ? difference.upper : double.PositiveInfinity;
    var estimate = new ErrorEstimate(0, 0, error);
    bool accepted = double.IsFinite(error) && error <= problem.Epsilon;
    var trial = new Trial(panels, sum.Value, estimate,
        accepted ? Reliability.Accepted : Reliability.NotConfirmed);
    return new(method, [trial], accepted ? 0 : -1,
        accepted ? null : "Метод математически точен для этого многочлена, но заданная точность не подтверждена с учётом численного округления.");
  }

  public static ReferenceIntegral? TryReference(Problem problem, FunctionAnalysis analysis,
      double target, CancellationToken cancellation) {
    if (!analysis.AnalyticCases.IsExact(Method.Simpson) || analysis.Formula is null
        || !analysis.Formula.Root.HasConservativeArithmeticEnclosure) return null;
    cancellation.ThrowIfCancellationRequested();
    if (problem.Left == problem.Right) {
      return new ReferenceIntegral(0, 0, target, true, ReferenceReliability.Exact, null);
    }
    Problem ordered = problem with { A = problem.Left, B = problem.Right };
    Interval enclosure = EncloseQuadrature(ordered, Method.Simpson);
    if (!enclosure.valid || !double.IsFinite(enclosure.lower) || !double.IsFinite(enclosure.upper)) return null;
    IntegrationSum sum = MathematicalIntegrator.Integrate(ordered, Method.Simpson,
        ordered.A, ordered.B, 2, analysis, cancellation);
    Interval difference = (Interval.point(sum.Value) - enclosure).absolute();
    if (!difference.valid) return null;
    double error = difference.upper;
    return error <= target
        ? new ReferenceIntegral(sum.Value, error, target, true, ReferenceReliability.Exact, null)
        : null;
  }

  public static Interval EncloseIntegral(FunctionAnalysis analysis, double a, double b) {
    if (!analysis.AnalyticCases.PolynomialDegreeUpperBound.HasValue || analysis.Formula is null) {
      return Interval.invalid;
    }
    var left = Interval.point(a);
    var width = Interval.point(b) - left;
    var middle = left + width / Interval.point(2);
    Interval f(Interval x) => analysis.Formula.Root.over(x);
    return width * (f(left) + Interval.point(4) * f(middle) + f(Interval.point(b)))
        / Interval.point(6);
  }

  // For a quadratic the signed composite error is A/n + B/n².
  // If the error and its derivative in t = 1/n keep the same sign,
  // the absolute error grows with t throughout (0, 1/2].
  // Check n = 1 separately because its error may fall outside this monotone part.
  public static bool ProvesMinimum(Problem problem, FunctionAnalysis analysis, Method method, int panels) {
    if (panels <= 1 || analysis.AnalyticCases.PolynomialDegreeUpperBound is not (>= 0 and <= 2)
        || analysis.Formula is not { } formula || method == Method.Simpson) {
      return false;
    }

    var left = Interval.point(problem.A);
    var right = Interval.point(problem.B);
    var width = right - left;
    Interval fa = formula.Root.over(left);
    Interval fb = formula.Root.over(right);
    Interval fm = formula.Root.over(left + width / Interval.point(2));
    Interval correction = width * (fa - Interval.point(2) * fm + fb) / Interval.point(3);
    (Interval first, Interval second) = method switch {
      Method.LeftRectangle => (width * (fa - fb) / Interval.point(2), correction),
      Method.RightRectangle => (width * (fb - fa) / Interval.point(2), correction),
      Method.Midpoint => (Interval.point(0), -correction / Interval.point(2)),
      Method.Trapezoid => (Interval.point(0), correction),
      _ => (Interval.invalid, Interval.invalid)
    };
    Interval derivativeAtHalf = first + second;
    if (!first.valid || !derivativeAtHalf.valid ||
        !((first.lower >= 0 && derivativeAtHalf.lower >= 0) ||
          (first.upper <= 0 && derivativeAtHalf.upper <= 0))) {
      return false;
    }

    Interval ErrorAt(int n) {
      Interval t = Interval.point(1) / Interval.point(n);
      return (t * (first + second * t)).absolute();
    }

    Interval single = ErrorAt(1);
    Interval previous = ErrorAt(panels - 1);
    Interval selected = ErrorAt(panels);
    return single.valid && single.lower > problem.Epsilon
        && previous.valid && previous.lower > problem.Epsilon
        && selected.valid && selected.upper <= problem.Epsilon;
  }

  private static Interval EncloseQuadrature(Problem problem, Method method) {
    var a = Interval.point(problem.A);
    var b = Interval.point(problem.B);
    var width = b - a;
    Interval f(Interval x) => problem.Formula.Root.over(x);
    if (method == Method.LeftRectangle) return width * f(a);
    if (method == Method.RightRectangle) return width * f(b);
    var middle = a + width / Interval.point(2);
    if (method == Method.Midpoint) return width * f(middle);
    if (method == Method.Trapezoid) return width * (f(a) + f(b)) / Interval.point(2);
    return width * (f(a) + Interval.point(4) * f(middle) + f(b)) / Interval.point(6);
  }
}
