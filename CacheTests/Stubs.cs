namespace IntegralLab;

// Only the unrelated analysis-facing overload needs these types.
internal sealed class Problem {
  public object Formula { get; } = new();
  public double Left { get; init; }
  public double Right { get; init; }
  public double ValueAt(double x) => x;
}
internal sealed class FunctionAnalysis {
  public object? Formula { get; init; }
  public double Left { get; init; }
  public double Right { get; init; }
  public bool HasErrors { get; init; }
}
