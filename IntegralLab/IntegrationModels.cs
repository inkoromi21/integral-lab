namespace IntegralLab;

internal enum Method {
  Midpoint,
  Trapezoid,
  Simpson,
  LeftRectangle,
  RightRectangle
}

internal readonly record struct IntegrationSum(double Value, double Magnitude);

internal readonly record struct ErrorEstimate(double Refinement, double Reference, double Rounding) {
  public double Total => Math.Max(Refinement, Reference + Rounding);
}

internal enum Reliability {
  NotConfirmed,
  Accepted
}

internal sealed record Trial(int Panels, double Value, ErrorEstimate Estimate, Reliability Reliability) {
  public AccuracyResult? Accuracy { get; init; }
  public double Error => Accuracy is null ? Estimate.Total
      : Accuracy.IsCurrent ? Accuracy.ErrorUpperBound ?? Accuracy.AbsoluteErrorEstimate ?? Accuracy.Runge?.Maximum ?? double.NaN
      : double.NaN;
  public bool Accepted => Accuracy is null ? Reliability == IntegralLab.Reliability.Accepted
      : Accuracy.Decision == AccuracyDecision.Achieved;
}

internal enum PartitionSearchStatus { InitialCandidatesComplete, RangeFound, NoLowerBound, BudgetExhausted, DichotomyComplete, Incomplete, NumericalLimit }

internal sealed record MethodResult(Method Method, IReadOnlyList<Trial> History, int BestIndex,
    string? Message) {
  public string MethodName => Integration.Name(Method);
  public Trial? Selected => BestIndex >= 0 && BestIndex < History.Count
      && History[BestIndex] is { Accepted: true } trial
      && (trial.Accuracy is null || trial.Accuracy.IsCurrent)
      ? trial : null;
  public bool HasCurrentResult => Selected is not null;
  private bool StoredMinimumConfirmed { get; init; }
  public bool MinimumConfirmed { get => StoredMinimumConfirmed && History.All(trial => trial.Accuracy?.IsCurrent != false); init => StoredMinimumConfirmed = value; }
  public AccuracyDecision AccuracyStatus => Selected?.Accuracy?.Decision ?? AccuracyDecision.CannotDetermine;
  public AccuracyReliability AccuracyReliability => Selected?.Accuracy?.Reliability ?? IntegralLab.AccuracyReliability.Unavailable;
  public bool SearchComplete => Selected is not null && History.All(trial => trial.Accuracy?.IsCurrent != false)
      && (Status is PartitionSearchStatus.InitialCandidatesComplete or PartitionSearchStatus.DichotomyComplete);
  public IReadOnlyList<string> Warnings { get; init; } = Array.Empty<string>();
  public int FunctionEvaluations { get; init; }
  public int ControllerCalls { get; init; }
  public int? PredictedCandidate { get; init; }
  public bool NonMonotonicityDetected { get; init; }
  public PartitionSearchStatus Status { get; init; }
  public int? LowIndex { get; init; }
  public int? HighIndex { get; init; }
  public int? LowPanels => LowIndex is int i && History[i].Accuracy?.Decision == AccuracyDecision.NotAchieved
      ? History[i].Panels : null;
  public int? HighPanels => HighIndex is int i && History[i].Accuracy?.Decision == AccuracyDecision.Achieved
      ? History[i].Panels : null;
}
