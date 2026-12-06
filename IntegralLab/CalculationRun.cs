namespace IntegralLab;

internal sealed record CalculationResult(MethodResult[] Methods);

/// <summary>Coordinates one isolated calculation with shared analysis, cache and reference control.</summary>
internal sealed class CalculationRun {
  private readonly CalculationContext context;

  public CalculationRun(CalculationContext context) {
    this.context = context;
  }

  public CalculationResult Calculate(IReadOnlyList<Method> methods, CancellationToken cancellation) {
    cancellation.ThrowIfCancellationRequested();
    MethodResult[] results = methods.Select(method => Search(method, cancellation)).ToArray();
    context.ReferenceProvider.FreezeRefinement = true;
    try {
      for (int i = 0; i < results.Length; i++) {
        cancellation.ThrowIfCancellationRequested();
        context.BeginMethod(cancellation);
        try {
          bool hadCandidate = results[i].BestIndex >= 0;
          MethodResult refreshed = PartitionSearch.Revalidate(context, results[i], cancellation);
          if (hadCandidate && refreshed.Selected is null)
            refreshed = PartitionSearch.Search(context, refreshed.Method, cancellation);
          results[i] = refreshed;
        } finally {
          context.EndMethod();
        }
      }
    } finally {
      context.ReferenceProvider.FreezeRefinement = false;
    }
    return new(results);
  }

  public CalculationResult CalculateManual(IReadOnlyList<Method> methods, int panels, CancellationToken cancellation) {
    if (panels <= 0 || panels > context.Limits.MaxPanels)
      throw new InputException($"Количество разбиений должно быть целым числом от 1 до {context.Limits.MaxPanels}.");
    var results = new List<MethodResult>();
    foreach (Method method in methods) {
      cancellation.ThrowIfCancellationRequested();
      if (method == Method.Simpson && (panels & 1) != 0) {
        results.Add(new MethodResult(method, [], -1, "Для метода Симпсона необходимо чётное количество разбиений."));
        continue;
      }
      context.BeginMethod(cancellation);
      try {
        IntegrationSum sum = MathematicalIntegrator.Integrate(context.Function, context.Problem.A,
            context.Problem.B, panels, method, context.Cache, cancellation);
        var trial = new Trial(panels, sum.Value, new ErrorEstimate(0, 0, 0), Reliability.Accepted);
        results.Add(new MethodResult(method, [trial], 0, null));
      } catch (CalculationLimitException error) {
        results.Add(new MethodResult(method, [], -1, error.Message));
      } catch (InputException error) {
        results.Add(new MethodResult(method, [], -1, error.Message));
      } finally {
        context.EndMethod();
      }
    }
    return new(results.ToArray());
  }

  private MethodResult Search(Method method, CancellationToken cancellation) {
    context.BeginMethod(cancellation);
    try {
      return PartitionSearch.Search(context, method, cancellation);
    } finally {
      context.EndMethod();
    }
  }
}
