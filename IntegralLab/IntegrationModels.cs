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
  public double Error => Estimate.Total;
  public bool Accepted => Reliability == IntegralLab.Reliability.Accepted;
}

internal sealed record MethodResult(Method Method, IReadOnlyList<Trial> History, int BestIndex,
    string? Message);
