namespace IntegralLab;

internal static class PartitionSearch {
  private const int MaxPanels = 65_536;

  public static MethodResult Search(Problem problem, Method method, ReferenceIntegral reference,
      CancellationToken cancellation) {
    int stride = method == Method.Simpson ? 2 : 1;
    if (problem.A == problem.B) {
      return new(method, [new(stride, 0, new(0, 0, 0), Reliability.Accepted)], 0, null);
    }

    int order = method == Method.Simpson ? 4
        : method == Method.LeftRectangle || method == Method.RightRectangle ? 1 : 2;
    var history = new List<Trial>();
    var tested = new Dictionary<int, int>();
    var values = new Dictionary<int, IntegrationSum>();
    IntegrationSum Uniform(int n) {
      if (!values.TryGetValue(n, out IntegrationSum value)) {
        value = MathematicalIntegrator.Integrate(problem, method, problem.Left, problem.Right, n, cancellation);
        values.Add(n, value);
      }
      return value;
    }
    bool Check(int n) {
      cancellation.ThrowIfCancellationRequested();
      if (tested.TryGetValue(n, out int prior)) {
        return history[prior].Accepted;
      }
      IntegrationSum current = Uniform(n);
      IntegrationSum twice = Uniform(2 * n);
      IntegrationSum thrice = Uniform(3 * n);
      ErrorEstimate estimate = AccuracyController.Estimate(current, twice, thrice, order, reference);
      bool accepted = estimate.Total <= problem.Epsilon;
      tested.Add(n, history.Count);
      history.Add(new(n, current.Value * problem.Direction, estimate,
          accepted ? Reliability.Accepted : Reliability.NotConfirmed));
      return accepted;
    }

    try {
      int lower = 0;
      int upper = stride;
      while (!Check(upper)) {
        if (upper == MaxPanels) {
          return new(method, history, -1,
              $"Заданная точность не подтверждена при n до {MaxPanels:N0}.");
        }
        lower = upper;
        upper *= 2;
      }

      // Search within the last bracket. Acceptance need not be monotonic.
      while (upper - lower > stride) {
        int middle = ((lower + upper) / (2 * stride)) * stride;
        if (Check(middle)) {
          upper = middle;
        } else {
          lower = middle;
        }
      }
      return new(method, history, tested[upper], null);
    } catch (InputException error) {
      return new(method, history, -1, error.Message);
    }
  }
}
