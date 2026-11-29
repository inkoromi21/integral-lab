namespace IntegralLab;

internal sealed class IntegrationCache {
  private readonly Func<double, double> function;
  private readonly double a;
  private readonly double b;
  private readonly int capacity;
  private readonly Dictionary<(Method Method, int Panels), IntegrationSum> integrals = new();
  private readonly Dictionary<(CompiledFormula Formula, int Panels), (Interval Midpoint, Interval Trapezoid)> enclosures = new();

  public FunctionValueCache FunctionValues { get; }

  public IntegrationCache(Func<double, double> function, double a, double b,
      int integralCapacity = 1024, int functionCapacity = 262_144) {
    ArgumentNullException.ThrowIfNull(function);
    if (integralCapacity < 0) {
      throw new ArgumentOutOfRangeException(nameof(integralCapacity));
    }
    this.function = function;
    this.a = a;
    this.b = b;
    capacity = integralCapacity;
    FunctionValues = new(function, a, b, functionCapacity);
  }

  public bool Matches(Func<double, double> candidate, double left, double right) =>
      function.Equals(candidate) && a.Equals(left) && b.Equals(right);

  public bool TryGet(Method method, int panels, out IntegrationSum result) =>
      integrals.TryGetValue((method, panels), out result);

  public bool TryGetEnclosures(CompiledFormula formula, int panels, out (Interval Midpoint, Interval Trapezoid) result) =>
      enclosures.TryGetValue((formula, panels), out result);

  public void StoreEnclosures(CompiledFormula formula, int panels, Interval midpoint, Interval trapezoid) {
    if (enclosures.Count < capacity) enclosures.TryAdd((formula, panels), (midpoint, trapezoid));
  }

  public void Store(Method method, int panels, IntegrationSum result) {
    if (integrals.Count < capacity) {
      integrals.TryAdd((method, panels), result);
    }
  }
}
