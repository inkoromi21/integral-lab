using IntegralLab;

internal static class ProviderTests {
  public static void Run() {
    var problem = new Problem(FunctionAnalyzer.Compile("exp(x)"), 0, 1, 1e-6);
    var analysis = problem.Analyze(CancellationToken.None);
    var provider = new ReferenceIntegralProvider(problem, analysis);
    var result = AccuracyController.EvaluateWithProvider(problem.ValueAt, 0, 1, analysis,
        Method.Trapezoid, 8, 1e-5, provider, 1e-6);
    if (!result.IsCurrent || result.ReferenceVersion != provider.Version) throw new Exception("Initial version mismatch");
    int version = provider.Version;
    provider.Get(1e-6, CancellationToken.None);
    if (provider.Version != version || !result.IsCurrent) throw new Exception("Cached snapshot changed version");
    provider.Get(1e-12, CancellationToken.None);
    if (provider.Version <= version || result.IsCurrent || result.Decision != AccuracyDecision.CannotDetermine
        || result.CurrentDecision != AccuracyDecision.CannotDetermine) throw new Exception("Stale result was not blocked");
    var updated = AccuracyController.EvaluateWithProvider(problem.ValueAt, 0, 1, analysis,
        Method.Trapezoid, 8, 1e-5, provider, 1e-12);
    if (!updated.IsCurrent || updated.ReferenceVersion != provider.Version) throw new Exception("Updated result is stale");
  }
}
