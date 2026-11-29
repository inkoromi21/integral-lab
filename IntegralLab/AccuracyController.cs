namespace IntegralLab;

internal static class AccuracyController {
  public static ReferenceIntegral CalculateReference(Problem problem, CancellationToken cancellation) =>
      ReferenceIntegral.Calculate(problem, cancellation);

  public static ErrorEstimate Estimate(IntegrationSum current, IntegrationSum twice,
      IntegrationSum thrice, int order, ReferenceIntegral reference) {
    double refinement = Math.Max(Math.Abs(current.Value - twice.Value) / (1 - Math.Pow(2, -order)),
        Math.Abs(current.Value - thrice.Value) / (1 - Math.Pow(3, -order)));
    double rounding = current.Magnitude * (4 * (Math.BitIncrement(1d) - 1));
    double referenceError = Math.Abs(current.Value - reference.Value) + reference.Error;
    return new(refinement, referenceError, rounding);
  }
}
