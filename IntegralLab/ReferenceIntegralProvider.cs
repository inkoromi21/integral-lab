namespace IntegralLab;

/// <summary>Owns the reference calculation for one problem and its analysis.</summary>
internal sealed class ReferenceIntegralProvider {
  private readonly Problem problem;
  private readonly FunctionAnalysis analysis;
  private readonly Func<double, double> function;
  private readonly CalculationLimits limits;
  private ReferenceIntegral current;
  private bool hasCurrent;
  private ReferenceIntegral failure;
  private bool hasFailure;
  internal ReferenceIntegral? LastAttempt { get; private set; }
  public int Version { get; private set; }
  internal bool FreezeRefinement { get; set; }

  public ReferenceIntegralProvider(Problem problem, FunctionAnalysis analysis,
      Func<double, double>? function = null, CalculationLimits? limits = null) {
    this.problem = problem;
    this.analysis = analysis;
    this.function = function ?? problem.ValueAt;
    this.limits = limits ?? CalculationLimits.Default;
  }

  public bool Matches(Func<double, double> function, double a, double b, FunctionAnalysis candidate) =>
      function.Equals(this.function) && ReferenceEquals(candidate, analysis)
      && Math.Min(a, b) == problem.Left && Math.Max(a, b) == problem.Right;

  internal Interval ConfirmedEnclosure() {
    if (!hasCurrent || current.Reliability != ReferenceReliability.Exact || !current.TargetReached
        || !double.IsFinite(current.Error) || current.Error < 0) {
      return Interval.invalid;
    }
    double value = problem.A > problem.B ? -current.Value : current.Value;
    return Interval.point(value) + new Interval(-current.Error, current.Error);
  }

  public ReferenceIntegral Get(double target, CancellationToken cancellation) {
    if (!double.IsFinite(target) || target < 0) {
      throw new ArgumentOutOfRangeException(nameof(target));
    }
    cancellation.ThrowIfCancellationRequested();
    if (FreezeRefinement && hasFailure && failure.FailureKind != ReferenceFailureKind.ResourceLimit)
      return failure;
    if (FreezeRefinement && hasCurrent) return current;
    if (FreezeRefinement && hasFailure) return failure;
    if (hasCurrent && current.TargetReached && current.Error <= target) {
      return current;
    }
    if (hasFailure && target <= failure.Target) {
      return failure.FailureKind == ReferenceFailureKind.ResourceLimit && hasCurrent ? current : failure;
    }

    ReferenceIntegral next;
    LastAttempt = null;
    if (!hasCurrent) {
      ReferenceIntegral? analytic = PolynomialCases.TryReference(problem, analysis, target, cancellation);
      next = analytic ?? new ReferenceIntegrationSession(problem, analysis, function, limits).Refine(target, cancellation);
    } else if (current.Reliability != ReferenceReliability.Exact && !hasFailure) {
      try {
        next = current.Refine(target, cancellation);
      } catch {
        Version++;
        throw;
      }
    } else {
      next = new ReferenceIntegrationSession(problem, analysis, function, limits).Refine(target, cancellation);
    }
    LastAttempt = next;
    if (next.FailureKind == ReferenceFailureKind.ResourceLimit && hasCurrent
        && current.TargetReached && (current.Reliability is ReferenceReliability.NumericalEstimate or ReferenceReliability.Exact)) {
      failure = next;
      hasFailure = true;
      return current;
    }
    Version++;
    if (next.Reliability == ReferenceReliability.CannotDetermine) {
      failure = next;
      hasFailure = true;
    } else {
      current = next;
      hasCurrent = true;
      hasFailure = false;
    }
    return next;
  }
}
