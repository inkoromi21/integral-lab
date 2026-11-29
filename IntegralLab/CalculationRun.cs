namespace IntegralLab;

internal sealed record CalculationResult(MethodResult[] Methods);

/// <summary>Calculates each requested method using the shared function analysis.</summary>
internal sealed class CalculationRun {
  private readonly Problem problem;
  private readonly FunctionAnalysis analysis;

  public CalculationRun(Problem problem, FunctionAnalysis analysis) {
    this.problem = problem;
    this.analysis = analysis;
  }

  public CalculationResult Calculate(IReadOnlyList<Method> methods, double referenceTarget,
      CancellationToken cancellation) {
    cancellation.ThrowIfCancellationRequested();
    if (!double.IsFinite(referenceTarget) || referenceTarget < 0)
      throw new ArgumentOutOfRangeException(nameof(referenceTarget));
    MethodResult[] results = methods.Select(method =>
        PartitionSearch.Search(problem, method, analysis, cancellation, referenceTarget)).ToArray();
    return new(results);
  }
}
