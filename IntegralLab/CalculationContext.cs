namespace IntegralLab;

/// <summary>Shared resources for one isolated calculation run.</summary>
internal sealed class CalculationContext {
  private CalculationBudget? activeBudget;

  public Problem Problem { get; }
  public FunctionAnalysis Analysis { get; }
  public CalculationLimits Limits { get; }
  public CalculationBudget Budget => activeBudget ?? throw new InvalidOperationException("Метод расчёта не активирован.");
  public Func<double, double> Function { get; }
  public IntegrationCache Cache { get; }
  public ReferenceIntegralProvider ReferenceProvider { get; }
  public double ReferenceTarget { get; }

  public CalculationContext(Problem problem, FunctionAnalysis analysis,
      double referenceTarget, CancellationToken cancellation,
      CalculationLimits? limits = null) {
    Problem = problem;
    Analysis = analysis;
    Limits = limits ?? CalculationLimits.Default;
    ReferenceTarget = referenceTarget;
    Function = x => Budget.Evaluate(problem.ValueAt, x);
    Cache = new IntegrationCache(Function, problem.A, problem.B,
        Limits.MaxIntegralCacheEntries, Limits.MaxFunctionCacheEntries);
    ReferenceProvider = new ReferenceIntegralProvider(problem, analysis, Function, Limits);
  }

  internal void BeginMethod(CancellationToken cancellation) {
    if (activeBudget is not null)
      throw new InvalidOperationException("Одновременные методы расчёта не поддерживаются.");
    activeBudget = new CalculationBudget(Limits, cancellation);
  }

  internal void EndMethod() => activeBudget = null;
}
