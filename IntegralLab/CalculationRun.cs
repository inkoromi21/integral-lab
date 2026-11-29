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

  private MethodResult Search(Method method, CancellationToken cancellation) {
    context.BeginMethod(cancellation);
    try {
      return PartitionSearch.Search(context, method, cancellation);
    } finally {
      context.EndMethod();
    }
  }
}
