namespace IntegralLab;

internal sealed class FunctionValueCache {
  private readonly Func<double, double> function;
  private readonly double a;
  private readonly double b;
  private readonly int capacity;
  private readonly Dictionary<(long Numerator, long Denominator), double> values = new();

  public FunctionValueCache(Func<double, double> function, double a, double b, int capacity) {
    ArgumentNullException.ThrowIfNull(function);
    if (!double.IsFinite(a) || !double.IsFinite(b) || capacity < 0) {
      throw new ArgumentException("Некорректные границы или размер кеша.");
    }
    this.function = function;
    this.a = a;
    this.b = b;
    this.capacity = capacity;
  }

  public bool Matches(Func<double, double> candidate, double left, double right) =>
      function.Equals(candidate) && a.Equals(left) && b.Equals(right);

  public double ValueAt(long numerator, long denominator, double coordinate) {
    if (denominator <= 0 || numerator < 0 || numerator > denominator) {
      throw new ArgumentOutOfRangeException(nameof(numerator));
    }
    long divisor = GreatestCommonDivisor(numerator, denominator);
    var key = (numerator / divisor, denominator / divisor);
    if (values.TryGetValue(key, out double value)) {
      return value;
    }
    value = function(coordinate);
    if (double.IsFinite(value) && values.Count < capacity) {
      values.Add(key, value);
    }
    return value;
  }

  private static long GreatestCommonDivisor(long a, long b) {
    while (b != 0) {
      long remainder = a % b;
      a = b;
      b = remainder;
    }
    return a;
  }
}
