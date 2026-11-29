namespace IntegralLab;

// Records the snapshot supplied by CalculationRun; partition selection is deliberately not tested here.
internal static class PartitionSearch {
  public static readonly List<(Method Method, ReferenceIntegral Reference)> Calls = new();

  public static MethodResult Search(Problem problem, Method method,
      FunctionAnalysis analysis, CancellationToken cancellation, double? referenceTarget = null) {
    cancellation.ThrowIfCancellationRequested();
    Calls.Add((method, default));
    return new(method, [], -1, null);
  }
}
