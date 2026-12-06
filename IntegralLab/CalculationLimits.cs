namespace IntegralLab;

internal sealed record CalculationLimits {
  public static CalculationLimits Default { get; } = new();
  // First-order rectangle rules may need more than 65,536 panels for ordinary three-digit accuracy.
  public int MaxPanels { get; init; } = 131_072;
  public int MaxFunctionEvaluations { get; init; } = 2_000_000;
  public int MaxControllerCalls { get; init; } = 256;
  public int MaxIntegralCacheEntries { get; init; } = 1_024;
  public int MaxFunctionCacheEntries { get; init; } = 262_144;
  public int MaxReferencePanels { get; init; } = 200_000;
  public int MaxReferenceEvaluations { get; init; } = 400_000;
  public int MaxReferenceDepth { get; init; } = 35;
}

internal sealed class CalculationLimitException(string message) : Exception(message);

internal sealed class CalculationBudget(CalculationLimits limits, CancellationToken cancellation) {
  private int evaluations;
  private int controllerCalls;
  public int FunctionEvaluations => evaluations;
  public int ControllerCalls => controllerCalls;

  public double Evaluate(Func<double, double> function, double x) {
    cancellation.ThrowIfCancellationRequested();
    if (evaluations >= limits.MaxFunctionEvaluations)
      throw new CalculationLimitException("Исчерпан общий бюджет вычислений функции.");
    evaluations++;
    return function(x);
  }

  public void ControllerCall() {
    cancellation.ThrowIfCancellationRequested();
    if (controllerCalls >= limits.MaxControllerCalls)
      throw new CalculationLimitException("Исчерпан бюджет обращений к контролёру точности.");
    controllerCalls++;
  }
}
