namespace IntegralLab;

internal enum ExpressionValidity { ValidSyntax, SyntaxError, InvalidValue }
internal enum Applicability { Applicable, NotApplicable, Unconfirmed }
internal sealed record DomainRestriction(string Operation, string Requirement);
internal sealed record AnalyticCases(bool CoincidentBounds, int? PolynomialDegreeUpperBound) {
  public bool IsExact(Method method) {
    if (CoincidentBounds) return true;
    int? degree = PolynomialDegreeUpperBound;
    return degree.HasValue && (degree == 0
        || degree <= 1 && (method == Method.Midpoint || method == Method.Trapezoid)
        || degree <= 3 && method == Method.Simpson);
  }
}
internal sealed record AccuracyApplicability(Applicability MonotonicBracket,
    Applicability CurvatureBracket, Applicability RefinementEstimate,
    Applicability ReferenceEstimate);
internal sealed record FunctionAnalysis(ExpressionValidity Validity, string? Error,
    IReadOnlyList<DomainRestriction> DomainRestrictions, FunctionShape Shape,
    IReadOnlyList<AnalysisFinding> Findings, AnalyticCases AnalyticCases,
    AccuracyApplicability Accuracy, CompiledFormula? Formula, double Left, double Right) {
  public bool HasErrors => Validity != ExpressionValidity.ValidSyntax;
  public FunctionShape EstablishedProperties => new(
      Shape.Monotonicity.Certainty == AnalysisCertainty.Established ? Shape.Monotonicity : FunctionShape.Unknown.Monotonicity,
      Shape.Curvature.Certainty == AnalysisCertainty.Established ? Shape.Curvature : FunctionShape.Unknown.Curvature);
  public FunctionShape SuspectedProperties => new(
      Shape.Monotonicity.Certainty == AnalysisCertainty.Suspected ? Shape.Monotonicity : FunctionShape.Unknown.Monotonicity,
      Shape.Curvature.Certainty == AnalysisCertainty.Suspected ? Shape.Curvature : FunctionShape.Unknown.Curvature);
}

internal static class FunctionAnalysisBuilder {
  public static FunctionAnalysis Analyze(Problem problem, CancellationToken cancellation) {
    cancellation.ThrowIfCancellationRequested();
    var preliminary = FunctionPreanalysis.Analyze(problem, cancellation);
    var cases = new AnalyticCases(problem.A == problem.B, PolynomialCases.Degree(problem.Formula.Root));
    var restrictions = new List<DomainRestriction>();
    CollectRestrictions(problem.Formula.Root, restrictions);
    bool invalid = preliminary.Findings.Any(f => f.Kind == AnalysisKind.InvalidValue);
    var monotonicity = preliminary.Shape.Monotonicity;
    var curvature = preliminary.Shape.Curvature;
    bool polynomial = !invalid && cases.PolynomialDegreeUpperBound.HasValue;
    var accuracy = new AccuracyApplicability(
        polynomial && monotonicity.Certainty == AnalysisCertainty.Established
            && monotonicity.Value is Monotonicity.Increasing or Monotonicity.Decreasing or Monotonicity.Constant
            ? Applicability.Applicable : Applicability.Unconfirmed,
        polynomial && curvature.Certainty == AnalysisCertainty.Established
            && curvature.Value is Curvature.Convex or Curvature.Concave or Curvature.Linear
            ? Applicability.Applicable : Applicability.Unconfirmed,
        Applicability.Unconfirmed, Applicability.Unconfirmed);
    return new(invalid ? ExpressionValidity.InvalidValue : ExpressionValidity.ValidSyntax,
        preliminary.Findings.FirstOrDefault(f => f.Kind == AnalysisKind.InvalidValue)?.Message,
        restrictions.AsReadOnly(), preliminary.Shape, preliminary.Findings.ToArray(), cases,
        accuracy, problem.Formula, problem.Left, problem.Right);
  }

  public static FunctionAnalysis SyntaxError(string message) => new(ExpressionValidity.SyntaxError,
      message, Array.Empty<DomainRestriction>(), FunctionShape.Unknown, Array.Empty<AnalysisFinding>(),
      new(false, null), new(Applicability.Unconfirmed, Applicability.Unconfirmed,
          Applicability.Unconfirmed, Applicability.Unconfirmed), null, double.NaN, double.NaN);

  private static void CollectRestrictions(FormulaNode node, List<DomainRestriction> result) {
    string? requirement = node.operation switch {
      "/" => "знаменатель не равен нулю",
      "sqrt" => "аргумент неотрицателен",
      "ln" or "log" => "аргумент положителен",
      "tan" => "cos аргумента не равен нулю",
      "^" => "степень должна быть определена в действительных числах; ноль с отрицательной степенью запрещён",
      _ => null
    };
    if (requirement is not null) result.Add(new(node.operation, requirement));
    if (node.left is not null) CollectRestrictions(node.left, result);
    if (node.right is not null) CollectRestrictions(node.right, result);
  }
}
