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
    for (int pass = 0; pass < results.Length; pass++) {
      bool stale = false;
      for (int i = 0; i < results.Length; i++) {
        cancellation.ThrowIfCancellationRequested();
        context.BeginMethod(cancellation);
        try {
          MethodResult refreshed = PartitionSearch.Revalidate(context, results[i], cancellation);
          stale |= !ReferenceEquals(refreshed, results[i]);
          results[i] = refreshed;
        } finally {
          context.EndMethod();
        }
      }
      if (!stale || results.All(result => result.History.All(trial => trial.Accuracy?.IsCurrent != false)))
        break;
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
