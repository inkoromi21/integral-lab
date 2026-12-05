namespace IntegralLab;

internal enum AccuracyDecision { Achieved, NotAchieved, CannotDetermine }
internal enum AccuracyReliability { ConfirmedBounds, NumericalEstimate, Suspect, Unavailable }
internal enum AccuracyControlMethod { None, CoincidentBounds, ReferenceIntegral, AnalyticIntegral, ExactMethod, MonotonicBracket, CurvatureBracket, Runge }

internal sealed record AccuracyResult {
  public double Value { get; init; }
  public double? AbsoluteErrorEstimate { get; init; }
  public double? ErrorLowerBound { get; init; }
  public double? ErrorUpperBound { get; init; }
  public AccuracyControlMethod ControlMethod { get; init; }
  private AccuracyDecision StoredDecision { get; init; }
  public AccuracyReliability Reliability { get; init; }
  public AccuracyResult(double value, double? absoluteErrorEstimate, double? errorLowerBound,
      double? errorUpperBound, AccuracyControlMethod controlMethod, AccuracyDecision decision,
      AccuracyReliability reliability) => (Value, AbsoluteErrorEstimate, ErrorLowerBound, ErrorUpperBound,
          ControlMethod, StoredDecision, Reliability) = (value, absoluteErrorEstimate, errorLowerBound,
          errorUpperBound, controlMethod, decision, reliability);
  public AccuracyDecision Decision => IsCurrent ? StoredDecision : AccuracyDecision.CannotDetermine;
  internal AccuracyResult WithoutDecision() => this with { StoredDecision = AccuracyDecision.CannotDetermine };
  public IReadOnlyList<AccuracyControlMethod> UsedMethods { get; init; } = Array.Empty<AccuracyControlMethod>();
  public RungeEstimate? Runge { get; init; }
  public string? Reason { get; init; }
  public AccuracyResult? ReferenceComparison { get; init; }
  public Interval? SimpsonQuadratureEnclosure { get; init; }
  public int? ReferenceVersion { get; init; }
  internal ReferenceIntegralProvider? ReferenceProvider { get; init; }
  public bool IsCurrent => ReferenceProvider is null || ReferenceVersion == ReferenceProvider.Version;
  public AccuracyDecision CurrentDecision => Decision;
}

internal enum RungeConsistency { Consistent, RoundoffLimited, Inconsistent }
internal enum ObservedOrderStatus { Compatible, BelowExpected, Unavailable }

internal sealed record RungeEstimate(CalculationGrids Grids, IntegrationSum Current,
    IntegrationSum Intermediate, IntegrationSum Doubled, int Order,
    double FromDoubled, double FromIntermediate, double Maximum,
    RungeConsistency Consistency, double? ConsistencyRatio,
    ObservedOrderStatus ObservedOrderStatus, double? ObservedOrder);

internal static class AccuracyController {
  internal const double RungeConsistencyThreshold = 1.5;
  private const double RungeRoundoffFactor = 16;
  public static RungeEstimate EstimateRunge(Func<double, double> function, double a, double b,
      Method method, int panels, int maxGridPanels, IntegrationCache? cache = null,
      CancellationToken cancellation = default) {
    ArgumentNullException.ThrowIfNull(function);
    CalculationGrids grids = CalculationGrids.Create(panels, method, maxGridPanels);
    int order = method switch {
      Method.LeftRectangle or Method.RightRectangle => 1,
      Method.Midpoint or Method.Trapezoid => 2,
      Method.Simpson => 4,
      _ => throw new InputException("Неизвестный метод интегрирования.")
    };
    cache ??= new IntegrationCache(function, a, b);
    IntegrationSum current = MathematicalIntegrator.Integrate(function, a, b, grids.Current, method, cache, cancellation);
    IntegrationSum intermediate = MathematicalIntegrator.Integrate(function, a, b, grids.Intermediate, method, cache, cancellation);
    IntegrationSum doubled = MathematicalIntegrator.Integrate(function, a, b, grids.Doubled, method, cache, cancellation);
    if (method is Method.LeftRectangle or Method.RightRectangle)
      return EstimateRectangleRunge(a, b, method, grids, current, intermediate, doubled, cache);
    double fromDoubled = Math.Abs(doubled.Value - current.Value) / (1 - Math.Pow(0.5, order));
    double fromIntermediate = Math.Abs(intermediate.Value - current.Value)
        / (1 - Math.Pow((double)grids.Current / grids.Intermediate, order));
    if (!double.IsFinite(fromDoubled) || !double.IsFinite(fromIntermediate)) {
      throw new InputException("Не удалось вычислить конечную оценку Рунге.");
    }
    double doubledDifference = doubled.Value - current.Value;
    double intermediateDifference = intermediate.Value - current.Value;
    double scale = Math.Max(Math.Max(Math.Abs(current.Value), Math.Abs(intermediate.Value)),
        Math.Max(Math.Abs(doubled.Value), Math.Max(current.Magnitude,
            Math.Max(intermediate.Magnitude, doubled.Magnitude))));
    double noise = RungeRoundoffFactor * (Math.BitIncrement(1d) - 1d) * scale;
    bool doubledSmall = Math.Abs(doubledDifference) <= noise;
    bool intermediateSmall = Math.Abs(intermediateDifference) <= noise;
    double min = Math.Min(fromDoubled, fromIntermediate);
    double max = Math.Max(fromDoubled, fromIntermediate);
    double? ratio = min > 0 && double.IsFinite(max / min) ? max / min : null;
    RungeConsistency consistency;
    if (doubledSmall && intermediateSmall) {
      consistency = RungeConsistency.RoundoffLimited;
    } else if (doubledSmall || intermediateSmall
        || Math.Sign(doubledDifference) != Math.Sign(intermediateDifference)
        || ratio is null || ratio > RungeConsistencyThreshold) {
      consistency = RungeConsistency.Inconsistent;
    } else {
      consistency = RungeConsistency.Consistent;
    }
    var (orderStatus, observedOrder) = FindObservedOrder(grids, order, doubledDifference,
        intermediateDifference, noise);
    if (consistency == RungeConsistency.Consistent && orderStatus == ObservedOrderStatus.BelowExpected
        && observedOrder is double observed && double.IsFinite(observed) && observed > 0) {
      double doubledDenominator = 1 - Math.Pow(.5, observed);
      double intermediateDenominator = 1 - Math.Pow((double)grids.Current / grids.Intermediate, observed);
      if (doubledDenominator > 0 && intermediateDenominator > 0) {
        double doubledEstimate = Math.Abs(doubledDifference) / doubledDenominator;
        double intermediateEstimate = Math.Abs(intermediateDifference) / intermediateDenominator;
        if (double.IsFinite(doubledEstimate) && double.IsFinite(intermediateEstimate)) {
          fromDoubled = doubledEstimate;
          fromIntermediate = intermediateEstimate;
          min = Math.Min(fromDoubled, fromIntermediate);
          max = Math.Max(fromDoubled, fromIntermediate);
          ratio = min > 0 && double.IsFinite(max / min) ? max / min : null;
          if (ratio is null || ratio > RungeConsistencyThreshold) consistency = RungeConsistency.Inconsistent;
        } else orderStatus = ObservedOrderStatus.Unavailable;
      } else orderStatus = ObservedOrderStatus.Unavailable;
    }
    return new(grids, current, intermediate, doubled, order, fromDoubled, fromIntermediate,
        max, consistency, ratio, orderStatus, observedOrder);
  }

  private static RungeEstimate EstimateRectangleRunge(double a, double b, Method method,
      CalculationGrids grids, IntegrationSum current, IntegrationSum intermediate,
      IntegrationSum doubled, IntegrationCache cache) {
      double fa = cache.FunctionValues.ValueAt(0, 1, a);
      double fb = cache.FunctionValues.ValueAt(1, 1, b);
      double correction = (b - a) / grids.Current / 2 * (fb - fa);
      double intermediateCorrection = (b - a) / grids.Intermediate / 2 * (fb - fa);
      double doubledCorrection = (b - a) / grids.Doubled / 2 * (fb - fa);
      double sign = method == Method.LeftRectangle ? 1 : -1;
      double trapezoidDifference = (current.Value - doubled.Value)
          + sign * (correction - doubledCorrection);
      double intermediateTrapezoidDifference = (current.Value - intermediate.Value)
          + sign * (correction - intermediateCorrection);
      double q = (double)grids.Intermediate / grids.Current;
      double trapezoidError = 4d / 3 * trapezoidDifference;
      double intermediateTrapezoidError = q * q / (q * q - 1) * intermediateTrapezoidDifference;
      double fromDoubled = Math.Abs(trapezoidError + (method == Method.LeftRectangle ? -correction : correction));
      double fromIntermediate = Math.Abs(intermediateTrapezoidError
          + (method == Method.LeftRectangle ? -correction : correction));
      if (!double.IsFinite(fromDoubled) || !double.IsFinite(fromIntermediate))
        throw new InputException("Не удалось вычислить конечную оценку Рунге.");

      double scale = Math.Max(Math.Max(Math.Abs(current.Value), Math.Abs(intermediate.Value)),
          Math.Max(Math.Abs(doubled.Value), Math.Max(current.Magnitude,
              Math.Max(intermediate.Magnitude, doubled.Magnitude))));
      double noise = RungeRoundoffFactor * (Math.BitIncrement(1d) - 1d) * scale;
      bool doubledSmall = Math.Abs(trapezoidDifference) <= noise;
      bool intermediateSmall = Math.Abs(intermediateTrapezoidDifference) <= noise;
      double min = Math.Min(fromDoubled, fromIntermediate);
      double max = Math.Max(fromDoubled, fromIntermediate);
      double? ratio = min > 0 && double.IsFinite(max / min) ? max / min : null;
      RungeConsistency consistency = doubledSmall && intermediateSmall
          ? RungeConsistency.RoundoffLimited
          : doubledSmall || intermediateSmall || Math.Sign(trapezoidDifference)
              != Math.Sign(intermediateTrapezoidDifference) || ratio is null
              || ratio > RungeConsistencyThreshold
            ? RungeConsistency.Inconsistent : RungeConsistency.Consistent;
      var (orderStatus, observedOrder) = FindObservedOrder(grids, 2,
          trapezoidDifference, intermediateTrapezoidDifference, noise);
      if (consistency == RungeConsistency.Consistent && orderStatus == ObservedOrderStatus.BelowExpected
          && observedOrder is double observed && double.IsFinite(observed) && observed > 0) {
        double doubledDenominator = 1 - Math.Pow(.5, observed);
        double intermediateDenominator = 1 - Math.Pow((double)grids.Current / grids.Intermediate, observed);
        if (doubledDenominator > 0 && intermediateDenominator > 0) {
          double doubledEstimate = Math.Abs(trapezoidDifference / doubledDenominator - sign * correction);
          double intermediateEstimate = Math.Abs(intermediateTrapezoidDifference / intermediateDenominator - sign * correction);
          if (double.IsFinite(doubledEstimate) && double.IsFinite(intermediateEstimate)) {
            fromDoubled = doubledEstimate;
            fromIntermediate = intermediateEstimate;
            min = Math.Min(fromDoubled, fromIntermediate);
            max = Math.Max(fromDoubled, fromIntermediate);
            ratio = min > 0 && double.IsFinite(max / min) ? max / min : null;
            if (ratio is null || ratio > RungeConsistencyThreshold) consistency = RungeConsistency.Inconsistent;
          } else orderStatus = ObservedOrderStatus.Unavailable;
        } else orderStatus = ObservedOrderStatus.Unavailable;
      }
      return new(grids, current, intermediate, doubled, 2, fromDoubled,
          fromIntermediate, max, consistency, ratio, orderStatus, observedOrder);
  }

  private static (ObservedOrderStatus Status, double? Order) FindObservedOrder(
      CalculationGrids grids, int theoreticalOrder, double doubledDifference,
      double intermediateDifference, double noise) {
    if (Math.Abs(doubledDifference) <= noise || Math.Abs(intermediateDifference) <= noise
        || Math.Sign(doubledDifference) != Math.Sign(intermediateDifference)) {
      return (ObservedOrderStatus.Unavailable, null);
    }
    double observedRatio = intermediateDifference / doubledDifference;
    double logRatio = Math.Log((double)grids.Intermediate / grids.Current);
    double logTwo = Math.Log(2);
    double Model(double p) => (1 - Math.Exp(-logRatio * p)) / (1 - Math.Exp(-logTwo * p));
    const double minOrder = 0.01, maxOrder = 16;
    double first = Model(minOrder), last = Model(maxOrder);
    if (!double.IsFinite(observedRatio) || observedRatio < Math.Min(first, last)
        || observedRatio > Math.Max(first, last)) return (ObservedOrderStatus.Unavailable, null);

    double lo = minOrder, hi = maxOrder;
    bool increasing = last > first;
    for (int i = 0; i < 64; i++) {
      double middle = (lo + hi) / 2;
      if ((Model(middle) < observedRatio) == increasing) lo = middle;
      else hi = middle;
    }
    double observed = (lo + hi) / 2;
    // Reject orders whose uncertainty from the two differences spans a substantial range.
    double relativeNoise = noise / Math.Abs(intermediateDifference) + noise / Math.Abs(doubledDifference);
    double ratioUncertainty = Math.Abs(observedRatio) * relativeNoise;
    double lowRatio = Math.Min(Model(Math.Max(minOrder, observed - 0.5)), Model(Math.Min(maxOrder, observed + 0.5)));
    double highRatio = Math.Max(Model(Math.Max(minOrder, observed - 0.5)), Model(Math.Min(maxOrder, observed + 0.5)));
    if (!double.IsFinite(ratioUncertainty) || observedRatio - ratioUncertainty <= lowRatio
        || observedRatio + ratioUncertainty >= highRatio) return (ObservedOrderStatus.Unavailable, null);
    return (observed >= theoreticalOrder * 0.75 ? ObservedOrderStatus.Compatible
        : ObservedOrderStatus.BelowExpected, observed);
  }

  public static AccuracyResult EvaluateWithProvider(Func<double, double> function, double a, double b,
      FunctionAnalysis analysis, Method method, int panels, double epsilon,
      ReferenceIntegralProvider provider, double referenceTarget, IntegrationCache? cache = null,
      CancellationToken cancellation = default, int maxGridPanels = 131072) {
    ArgumentNullException.ThrowIfNull(provider);
    if (!double.IsFinite(referenceTarget) || referenceTarget < 0)
      throw new ArgumentOutOfRangeException(nameof(referenceTarget));
    if (!provider.Matches(function, a, b, analysis))
      throw new InputException("Провайдер не соответствует функции, анализу или границам.");
    return EvaluateCore(function, a, b, analysis, method, panels, epsilon,
        null, cache, cancellation, maxGridPanels, provider, referenceTarget);
  }

  // The analysis and optional reference must belong to the supplied function and interval.
  // ReferenceIntegral uses the ascending orientation, irrespective of the requested direction.
  public static AccuracyResult Evaluate(Func<double, double> function, double a, double b,
      FunctionAnalysis analysis, Method method, int panels, double epsilon,
      ReferenceIntegral? reference = null, IntegrationCache? cache = null,
      CancellationToken cancellation = default, int maxGridPanels = 131072) =>
      EvaluateCore(function, a, b, analysis, method, panels, epsilon, reference, cache,
          cancellation, maxGridPanels, null, 0);

  private static AccuracyResult EvaluateCore(Func<double, double> function, double a, double b,
      FunctionAnalysis analysis, Method method, int panels, double epsilon,
      ReferenceIntegral? reference, IntegrationCache? cache, CancellationToken cancellation,
      int maxGridPanels, ReferenceIntegralProvider? provider, double referenceTarget) {
    ArgumentNullException.ThrowIfNull(function);
    ArgumentNullException.ThrowIfNull(analysis);
    if (!double.IsFinite(epsilon) || epsilon <= 0) {
      throw new InputException("Точность ε должна быть конечной и больше нуля.");
    }
    if (analysis.HasErrors || analysis.Left != Math.Min(a, b) || analysis.Right != Math.Max(a, b)) {
      throw new InputException("Результат анализа не соответствует границам или содержит ошибку.");
    }

    cache ??= new IntegrationCache(function, a, b);
    IntegrationSum sum = MathematicalIntegrator.Integrate(function, a, b, panels, method, cache, cancellation);
    if (a == b) {
      return new(sum.Value, 0, 0, 0, AccuracyControlMethod.CoincidentBounds,
          AccuracyDecision.Achieved, AccuracyReliability.ConfirmedBounds) {
        UsedMethods = [AccuracyControlMethod.CoincidentBounds], Reason = "Границы интегрирования совпадают."
      };
    }
    if (analysis.AnalyticCases.PolynomialDegreeUpperBound.HasValue && analysis.Formula is not null) {
      cancellation.ThrowIfCancellationRequested();
      Interval integral = PolynomialCases.EncloseIntegral(analysis, a, b);
      if (integral.valid) {
        Interval difference = Interval.point(sum.Value) - integral;
        if (difference.valid) {
          Interval error = difference.absolute();
          if (error.valid) {
            double midpoint = integral.lower / 2 + integral.upper / 2;
            double estimate = Math.Abs(sum.Value - midpoint);
            AccuracyDecision decision = error.upper <= epsilon ? AccuracyDecision.Achieved
                : error.lower > epsilon ? AccuracyDecision.NotAchieved : AccuracyDecision.CannotDetermine;
            AccuracyControlMethod analyticMethod = analysis.AnalyticCases.IsExact(method)
                ? AccuracyControlMethod.ExactMethod : AccuracyControlMethod.AnalyticIntegral;
            return new(sum.Value, double.IsFinite(estimate) ? estimate : null,
                error.lower, error.upper, analyticMethod, decision, AccuracyReliability.ConfirmedBounds) {
              UsedMethods = [analyticMethod],
              Reason = decision == AccuracyDecision.CannotDetermine
                  ? "Аналитический охват ошибки пересекает заданную точность."
                  : "Решение основано на аналитическом охвате ошибки."
            };
          }
        }
      }
    }
    AccuracyResult? bracket = TryMonotonicBracket(sum.Value, a, b, panels, epsilon, analysis, cancellation);
    if (bracket?.Decision == AccuracyDecision.Achieved)
      return bracket with { UsedMethods = [AccuracyControlMethod.MonotonicBracket],
        Reason = "Верхняя граница ошибки монотонной вилки не превышает ε." };
    AccuracyResult? curvatureBracket = TryCurvatureBracket(sum.Value, a, b, panels, method,
        epsilon, analysis, cache, cancellation);
    if (curvatureBracket?.Decision == AccuracyDecision.Achieved)
      return curvatureBracket with { UsedMethods = bracket is null
          ? [AccuracyControlMethod.CurvatureBracket]
          : [AccuracyControlMethod.MonotonicBracket, AccuracyControlMethod.CurvatureBracket],
          Reason = "Верхняя граница ошибки вилки выпуклости не превышает ε." };
    var used = new List<AccuracyControlMethod>();
    if (bracket is not null) used.Add(bracket.ControlMethod);
    if (curvatureBracket is not null) used.Add(curvatureBracket.ControlMethod);
    if (curvatureBracket is not null && (bracket is null
        || curvatureBracket.ErrorUpperBound < bracket.ErrorUpperBound)) bracket = curvatureBracket;
    AccuracyResult? comparison = null;
    ReferenceIntegral? control = provider is null ? reference : provider.Get(referenceTarget, cancellation);
    AccuracyResult Attach(AccuracyResult result) => provider is null ? result : result with {
      ReferenceVersion = provider.Version, ReferenceProvider = provider
    };
    if (control is { } initial && initial.TargetReached
        && initial.Reliability is not (ReferenceReliability.Unavailable or ReferenceReliability.CannotDetermine)
        && double.IsFinite(initial.Value) && double.IsFinite(initial.Error) && initial.Error >= 0) {
      used.Add(AccuracyControlMethod.ReferenceIntegral);
      comparison = CompareReference(sum.Value, b < a, epsilon, initial, analysis);
      if (comparison.Reliability == AccuracyReliability.ConfirmedBounds
          && comparison.Decision != AccuracyDecision.CannotDetermine)
        return Attach(comparison with { UsedMethods = used.ToArray(), Reason = "Решение основано на подтверждённом контрольном охвате." });
    }

    RungeEstimate? runge = null;
    string? rungeFailure = null;
    try {
      runge = EstimateRunge(function, a, b, method, panels, maxGridPanels, cache, cancellation);
      used.Add(AccuracyControlMethod.Runge);
    } catch (InputException error) {
      rungeFailure = error.Message;
    }
    bool reliableRunge = runge is not null && runge.Consistency == RungeConsistency.Consistent
        && runge.ObservedOrderStatus == ObservedOrderStatus.Compatible;
    double? rungeError = reliableRunge ? runge!.Maximum : null;
    if (!reliableRunge && runge is { Consistency: RungeConsistency.Consistent,
        ObservedOrderStatus: ObservedOrderStatus.BelowExpected, ObservedOrder: double observed }
        && double.IsFinite(observed) && observed > 0) {
      rungeError = runge.Maximum;
      reliableRunge = true;
    }
    bool conflict = reliableRunge && comparison is not null
        && comparison.Decision != AccuracyDecision.CannotDetermine
        && (rungeError <= epsilon) != (comparison.Decision == AccuracyDecision.Achieved);
    if (!reliableRunge && comparison?.Reliability == AccuracyReliability.NumericalEstimate
        && comparison.Decision == AccuracyDecision.Achieved && analysis.Findings.Count == 0
        && control is { } independentControl) {
      AccuracyDecision doubledDecision = CompareReference(runge!.Doubled.Value, b < a, epsilon,
          independentControl, analysis).Decision;
      AccuracyDecision intermediateDecision = CompareReference(runge.Intermediate.Value, b < a, epsilon,
          independentControl, analysis).Decision;
      if (doubledDecision == AccuracyDecision.Achieved
          && intermediateDecision == AccuracyDecision.NotAchieved
          && runge.Current.Value == runge.Doubled.Value)
        return Attach(comparison with { UsedMethods = used.ToArray(), Runge = runge,
            ReferenceComparison = comparison,
            Reason = "Контроль подтверждает точную чётную сетку при несогласованной нечётной уточняющей сетке." });
    }
    // Check a conflict once; repeated tightening cannot resolve a persistent model disagreement.
    bool conflictRefined = false;
    while (provider?.FreezeRefinement != true && comparison is not null && control is { } current && current.CanRefine
        && comparison.Reliability != AccuracyReliability.Suspect
        && (comparison.Decision == AccuracyDecision.CannotDetermine || (conflict && !conflictRefined))) {
      if (conflict) conflictRefined = true;
      cancellation.ThrowIfCancellationRequested();
      double scale = Math.Max(Math.Abs(sum.Value), Math.Max(Math.Abs(current.Value), epsilon));
      double roundoffFloor = 64 * (Math.BitIncrement(1d) - 1d) * scale;
      double target = Math.Min(current.Target, current.Error) / 2;
      if (!(target > roundoffFloor) || target >= current.Target || target >= current.Error) break;
      ReferenceIntegral refined = provider is null ? current.Refine(target, cancellation)
          : provider.Get(target, cancellation);
      if (provider?.LastAttempt is { FailureKind: ReferenceFailureKind.ResourceLimit }
          && refined.Equals(current)) break;
      if (!refined.TargetReached || !double.IsFinite(refined.Value)
          || !double.IsFinite(refined.Error) || refined.Error < 0
          || refined.Reliability is ReferenceReliability.Unavailable or ReferenceReliability.CannotDetermine) {
        comparison = null;
        conflict = false;
        break;
      }
      control = refined;
      comparison = CompareReference(sum.Value, b < a, epsilon, refined, analysis);
      conflict = reliableRunge && comparison.Decision != AccuracyDecision.CannotDetermine
          && (rungeError <= epsilon) != (comparison.Decision == AccuracyDecision.Achieved);
    }
    if (comparison?.Reliability == AccuracyReliability.ConfirmedBounds
        && comparison.Decision != AccuracyDecision.CannotDetermine)
      return Attach(comparison with { UsedMethods = used.ToArray(), Runge = runge,
          Reason = "Решение основано на подтверждённом контрольном охвате." });
    if (!conflict && reliableRunge && comparison?.Reliability == AccuracyReliability.NumericalEstimate
        && comparison.Decision != AccuracyDecision.CannotDetermine && analysis.Findings.Count == 0
        && rungeError is double acceptedRungeError
        && (acceptedRungeError <= epsilon) == (comparison.Decision == AccuracyDecision.Achieved))
      return Attach(comparison with { UsedMethods = used.ToArray(), Runge = runge, ReferenceComparison = comparison,
          Reason = "Численные оценки контрольного интеграла и Рунге согласованы." });
    if (provider is not null && control is { CanRefine: true, Error: > 0 } confirmedControl
        && comparison?.Reliability == AccuracyReliability.NumericalEstimate
        && comparison.Decision == AccuracyDecision.Achieved && analysis.Findings.Count == 0
        && runge is { Consistency: RungeConsistency.RoundoffLimited,
            ObservedOrderStatus: ObservedOrderStatus.Unavailable }
        && CompareReference(runge.Intermediate.Value, b < a, epsilon, confirmedControl, analysis).Decision == AccuracyDecision.Achieved
        && CompareReference(runge.Doubled.Value, b < a, epsilon, confirmedControl, analysis).Decision == AccuracyDecision.Achieved)
      return Attach(comparison with { UsedMethods = used.ToArray(), Runge = runge, ReferenceComparison = comparison,
          Reason = "Независимый численный контроль подтверждает сетки при разностях на уровне округления." });
    string reason = conflict ? "Оценка Рунге противоречит контрольному интегралу."
        : analysis.Findings.Count > 0 ? "Анализатор обнаружил предупреждения о функции."
        : rungeFailure ?? (runge is null ? "Оценка Рунге недоступна."
        : !reliableRunge ? "Сходимость Рунге не подтверждена или не определяется устойчиво."
        : "Контрольный интеграл не позволяет принять надёжное решение.");
    AccuracyResult result = bracket ?? comparison ?? new(sum.Value, null, null, null,
        AccuracyControlMethod.None, AccuracyDecision.CannotDetermine, AccuracyReliability.Unavailable);
    AccuracyResult uncertain = result.WithoutDecision() with {
        Reliability = bracket is null ? AccuracyReliability.Suspect : AccuracyReliability.ConfirmedBounds,
        UsedMethods = used.ToArray(), Runge = runge, Reason = reason, ReferenceComparison = comparison };
    return Attach(uncertain);
  }

  private static AccuracyResult CompareReference(double value, bool reverse, double epsilon,
      ReferenceIntegral control, FunctionAnalysis analysis) {
    double referenceValue = reverse ? -control.Value : control.Value;
    Interval distance = (Interval.point(value) - Interval.point(referenceValue)).absolute();
    if (!distance.valid) {
      return new(value, null, null, null, AccuracyControlMethod.ReferenceIntegral,
          AccuracyDecision.CannotDetermine, AccuracyReliability.Unavailable);
    }
    double lower = Math.Max(0, Math.BitDecrement(distance.lower - control.Error));
    double upper = Math.BitIncrement(distance.upper + control.Error);
    if (!double.IsFinite(upper)) {
      return new(value, null, null, null, AccuracyControlMethod.ReferenceIntegral,
          AccuracyDecision.CannotDetermine, AccuracyReliability.Unavailable);
    }
    double difference = Math.Abs(value - referenceValue);
    AccuracyReliability reliability = control.Reliability == ReferenceReliability.Exact
        ? AccuracyReliability.ConfirmedBounds
        : control.Reliability == ReferenceReliability.NumericalEstimate
            && analysis.Accuracy.ReferenceEstimate != Applicability.NotApplicable
            ? AccuracyReliability.NumericalEstimate : AccuracyReliability.Suspect;
    AccuracyDecision decision = reliability == AccuracyReliability.Suspect
        ? AccuracyDecision.CannotDetermine
        : upper <= epsilon ? AccuracyDecision.Achieved
        : lower > epsilon ? AccuracyDecision.NotAchieved : AccuracyDecision.CannotDetermine;
    return new(value, double.IsFinite(difference) ? difference : null, lower, upper,
        AccuracyControlMethod.ReferenceIntegral, decision, reliability);
  }

  private static AccuracyResult? TryMonotonicBracket(double value, double a, double b,
      int panels, double epsilon, FunctionAnalysis analysis, CancellationToken cancellation) {
    var property = analysis.Shape.Monotonicity;
    if (analysis.Formula is null || !analysis.Formula.Root.HasConservativeArithmeticEnclosure
        || property.Certainty != AnalysisCertainty.Established
        || property.Value is not (Monotonicity.Increasing or Monotonicity.Decreasing or Monotonicity.Constant)) {
      return null;
    }

    double left = Math.Min(a, b), right = Math.Max(a, b);
    Interval start = Interval.point(left);
    Interval width = Interval.point(right) - start;
    Interval count = Interval.point(panels);
    Interval step = width / count;
    if (!step.valid) return null;
    Interval leftSum = Interval.point(0), rightSum = Interval.point(0);
    Interval previous = analysis.Formula.Root.over(start);
    if (!previous.valid) return null;
    for (long i = 1; i <= panels; i++) {
      if ((i & 1023) == 0) cancellation.ThrowIfCancellationRequested();
      Interval node = i == panels ? Interval.point(right)
          : start + width * (Interval.point(i) / count);
      Interval current = analysis.Formula.Root.over(node);
      if (!current.valid) return null;
      leftSum += previous * step;
      rightSum += current * step;
      if (!leftSum.valid || !rightSum.valid) return null;
      previous = current;
    }
    cancellation.ThrowIfCancellationRequested();
    Interval integral = new(Math.Min(leftSum.lower, rightSum.lower),
        Math.Max(leftSum.upper, rightSum.upper));
    if (b < a) integral = -integral;
    Interval error = (Interval.point(value) - integral).absolute();
    if (!error.valid) return null;
    double center = integral.lower / 2 + integral.upper / 2;
    double estimate = Math.Abs(value - center);
    return new(value, double.IsFinite(estimate) ? estimate : null, error.lower, error.upper,
        AccuracyControlMethod.MonotonicBracket,
        error.upper <= epsilon ? AccuracyDecision.Achieved : AccuracyDecision.CannotDetermine,
        AccuracyReliability.ConfirmedBounds);
  }

  private static AccuracyResult? TryCurvatureBracket(double value, double a, double b,
      int panels, Method method, double epsilon, FunctionAnalysis analysis, IntegrationCache cache,
      CancellationToken cancellation) {
    var property = analysis.Shape.Curvature;
    if (analysis.Formula is null || !analysis.Formula.Root.HasConservativeArithmeticEnclosure
        || property.Certainty != AnalysisCertainty.Established
        || property.Value is not (Curvature.Convex or Curvature.Concave or Curvature.Linear)) return null;

    int countValue = method == Method.Simpson ? panels / 2 : panels;
    double left = Math.Min(a, b), right = Math.Max(a, b);
    Interval start = Interval.point(left);
    Interval width = Interval.point(right) - start;
    Interval count = Interval.point(countValue);
    Interval step = width / count;
    if (!step.valid) return null;
    Interval trapezoid, midpoint;
    if (cache.TryGetEnclosures(analysis.Formula, countValue, out var cached)) {
      midpoint = cached.Midpoint;
      trapezoid = cached.Trapezoid;
    } else {
    trapezoid = Interval.point(0); midpoint = Interval.point(0);
    Interval previous = analysis.Formula.Root.over(start);
    if (!previous.valid) return null;
    for (long i = 0; i < countValue; i++) {
      if ((i & 1023) == 0) cancellation.ThrowIfCancellationRequested();
      Interval end = i + 1 == countValue ? Interval.point(right)
          : start + width * (Interval.point(i + 1) / count);
      Interval middle = start + width * (Interval.point(2 * i + 1) / Interval.point(2L * countValue));
      Interval next = analysis.Formula.Root.over(end);
      Interval middleValue = analysis.Formula.Root.over(middle);
      if (!next.valid || !middleValue.valid) return null;
      trapezoid += (previous + next) * step / Interval.point(2);
      midpoint += middleValue * step;
      if (!trapezoid.valid || !midpoint.valid) return null;
      previous = next;
    }
    cancellation.ThrowIfCancellationRequested();
    cache.StoreEnclosures(analysis.Formula, countValue, midpoint, trapezoid);
    }
    Interval integral = new(Math.Min(midpoint.lower, trapezoid.lower),
        Math.Max(midpoint.upper, trapezoid.upper));
    if (b < a) integral = -integral;
    Interval error = (Interval.point(value) - integral).absolute();
    if (!error.valid) return null;
    double center = integral.lower / 2 + integral.upper / 2;
    double estimate = Math.Abs(value - center);
    Interval simpson = (trapezoid + Interval.point(2) * midpoint) / Interval.point(3);
    if (b < a) simpson = -simpson;
    return new(value, double.IsFinite(estimate) ? estimate : null, error.lower, error.upper,
        AccuracyControlMethod.CurvatureBracket,
        error.upper <= epsilon ? AccuracyDecision.Achieved : AccuracyDecision.CannotDetermine,
        AccuracyReliability.ConfirmedBounds) {
      SimpsonQuadratureEnclosure = simpson.valid ? simpson : null
    };
  }

  public static ErrorEstimate Estimate(IntegrationSum current, IntegrationSum intermediate,
      IntegrationSum doubled, CalculationGrids grids, int order, ReferenceIntegral reference,
      FunctionAnalysis analysis) {
    double ratio = (double)grids.Intermediate / grids.Current;
    double refinement = Math.Max(Math.Abs(current.Value - intermediate.Value) / (1 - Math.Pow(ratio, -order)),
        Math.Abs(current.Value - doubled.Value) / (1 - Math.Pow(2, -order)));
    double rounding = current.Magnitude * (4 * (Math.BitIncrement(1d) - 1));
    double referenceError = Math.Abs(current.Value - reference.Value) + reference.Error;
    return new(refinement, referenceError, rounding);
  }
}
