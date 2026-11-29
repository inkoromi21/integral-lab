namespace IntegralLab;

internal enum AnalysisCertainty { Established, Suspected }
internal enum AnalysisKind { InvalidValue, DomainRisk, Discontinuity, Boundary, RapidChange, Oscillation }
internal sealed record AnalysisFinding(AnalysisKind Kind, AnalysisCertainty Certainty, string Message);
internal sealed record PreliminaryAnalysis(IReadOnlyList<AnalysisFinding> Findings, FunctionShape Shape);

internal static class FunctionPreanalysis {
  private const int Samples = 256;
  private const int IntervalSegments = 64;

  public static PreliminaryAnalysis Analyze(Problem problem, CancellationToken cancellation) {
    var findings = new List<AnalysisFinding>();
    double left = problem.Left, right = problem.Right;
    double width = right - left;
    var values = new double[Samples + 1];
    bool uncertain = false, structuralJump = false;
    int reversals = 0, previousDirection = 0;
    double largestStep = 0, totalStep = 0, scale = 0;

    for (int i = 0; i <= Samples; i++) {
      cancellation.ThrowIfCancellationRequested();
      double x = i == Samples ? right : left + width * (i / (double)Samples);
      double y = problem.Formula.evaluate(x);
      values[i] = y;
      if (!double.IsFinite(y)) {
        string location = i == 0 || i == Samples ? "на границе" : "в точке";
        string reason = DescribeFailure(problem.Formula.Root, x) ?? "неопределённое или неконечное значение";
        findings.Add(new(AnalysisKind.InvalidValue, AnalysisCertainty.Established,
            $"Ошибка вычисления {location} x = {x:G12}: {reason}."));
        return new(findings, FunctionShape.Unknown);
      }
      scale = Math.Max(scale, Math.Abs(y));
      if (i > 0) {
        double delta = y - values[i - 1];
        double step = Math.Abs(delta);
        largestStep = Math.Max(largestStep, step);
        totalStep += step;
        int direction = delta > 0 ? 1 : delta < 0 ? -1 : 0;
        if (direction != 0) {
          if (previousDirection != 0 && direction != previousDirection) reversals++;
          previousDirection = direction;
        }
      }
    }

    if (left != right) {
      for (int i = 0; i < IntervalSegments; i++) {
        cancellation.ThrowIfCancellationRequested();
        double a = left + width * (i / (double)IntervalSegments);
        double b = i == IntervalSegments - 1 ? right : left + width * ((i + 1d) / IntervalSegments);
        var range = new Interval(a, b);
        if (!problem.Formula.Root.over(range).valid) uncertain = true;
        if (MayJump(problem.Formula.Root, range)) structuralJump = true;
      }
      if (uncertain) findings.Add(new(AnalysisKind.DomainRisk, AnalysisCertainty.Suspected,
          "Интервальная оценка не исключает недопустимый аргумент, деление на ноль или разрыв. Это не доказательство ошибки."));
      if (structuralJump) findings.Add(new(AnalysisKind.Discontinuity, AnalysisCertainty.Suspected,
          "Возможно скачкообразное изменение sign или разрыв тангенса на отрезке."));
      if (scale > 0 && largestStep / scale > 0.5 && largestStep / totalStep > 0.2)
        findings.Add(new(AnalysisKind.RapidChange, AnalysisCertainty.Suspected,
            "На сетке обнаружено резкое изменение значений; возможен разрыв или узкая особенность."));
      if (reversals >= 16) findings.Add(new(AnalysisKind.Oscillation, AnalysisCertainty.Suspected,
          "На сетке обнаружены частые изменения направления функции: возможны сильные осцилляции."));
      if (scale > 0 && (Math.Abs(values[0]) / scale > 0.9 || Math.Abs(values[Samples]) / scale > 0.9)
          && largestStep / scale > 0.25)
        findings.Add(new(AnalysisKind.Boundary, AnalysisCertainty.Suspected,
            "Вблизи границы наблюдаются большие или быстро меняющиеся значения; возможна граничная особенность."));
    }
    return new(findings, FunctionShapeAnalyzer.Analyze(problem.Formula.Root, left, right, values, cancellation));
  }

  private static string? DescribeFailure(FormulaNode node, double x) {
    if (node.left is not null) {
      string? failure = DescribeFailure(node.left, x);
      if (failure is not null) return failure;
    }
    if (node.right is not null) {
      string? failure = DescribeFailure(node.right, x);
      if (failure is not null) return failure;
    }
    double a = node.left?.at(x) ?? 0;
    double b = node.right?.at(x) ?? 0;
    if (node.operation == "/" && b == 0) return "деление на ноль";
    if (node.operation == "sqrt" && a < 0) return "отрицательный аргумент квадратного корня";
    if ((node.operation == "ln" || node.operation == "log") && a <= 0)
      return "неположительный аргумент логарифма";
    if (node.operation == "^" && a == 0 && b < 0) return "ноль в отрицательной степени";
    if (node.operation == "^" && a < 0 && b != Math.Truncate(b))
      return "отрицательное основание в нецелой степени";
    return !double.IsFinite(node.at(x)) ? "неопределённое или неконечное значение операции" : null;
  }

  private static bool MayJump(FormulaNode node, Interval x) {
    if (node.left is not null) {
      Interval argument = node.left.over(x);
      if (node.operation == "sign" && (!argument.valid || argument.containsZero)) return true;
      if (node.operation == "tan" && (!argument.valid || argument.cosine().containsZero
          || !argument.cosine().valid)) return true;
      if (MayJump(node.left, x)) return true;
    }
    return node.right is not null && MayJump(node.right, x);
  }
}
