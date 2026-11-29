namespace IntegralLab;

internal static class MathematicalIntegrator {
  public static IntegrationSum Integrate(Problem problem, Method method, double left, double right,
      int panels, CancellationToken cancellation) =>
      Integrate(problem.ValueAt, left, right, panels, method, cancellation);

  public static IntegrationSum Integrate(Problem problem, Method method, double left, double right,
      int panels, FunctionAnalysis analysis, CancellationToken cancellation, IntegrationCache? cache = null) {
    if (!ReferenceEquals(analysis.Formula, problem.Formula) || analysis.Left != problem.Left
        || analysis.Right != problem.Right || analysis.HasErrors) {
      throw new InputException("Результат анализа не соответствует функции и границам или содержит ошибку.");
    }
    return IntegrateCore(problem.ValueAt, left, right, panels, method, cancellation, cache);
  }

  public static IntegrationSum Integrate(Func<double, double> function, double a, double b,
      int panels, Method method, CancellationToken cancellation = default) =>
      IntegrateCore(function, a, b, panels, method, cancellation, null);

  public static IntegrationSum Integrate(Func<double, double> function, double a, double b,
      int panels, Method method, IntegrationCache cache, CancellationToken cancellation = default) =>
      IntegrateCore(function, a, b, panels, method, cancellation, cache);

  private static IntegrationSum IntegrateCore(Func<double, double> function, double a, double b,
      int panels, Method method, CancellationToken cancellation, IntegrationCache? cache) {
    ArgumentNullException.ThrowIfNull(function);
    if (cache != null && !cache.Matches(function, a, b)) {
      throw new InputException("Кеш не соответствует функции или границам интегрирования.");
    }
    if (panels <= 0) {
      throw new InputException("Количество разбиений должно быть положительным.");
    }
    if (method != Method.Midpoint && method != Method.Trapezoid && method != Method.Simpson &&
        method != Method.LeftRectangle && method != Method.RightRectangle) {
      throw new InputException("Неизвестный метод интегрирования.");
    }
    if (method == Method.Simpson && (panels < 2 || (panels & 1) != 0)) {
      throw new InputException("Для метода Симпсона количество разбиений должно быть чётным и не меньше 2.");
    }
    if (!double.IsFinite(a) || !double.IsFinite(b)) {
      throw new InputException("Границы интегрирования должны быть конечными.");
    }
    cancellation.ThrowIfCancellationRequested();
    if (cache != null && cache.TryGet(method, panels, out IntegrationSum cached)) {
      return cached;
    }
    if (a == b) {
      IntegrationSum zero = new(0, 0);
      cache?.Store(method, panels, zero);
      return zero;
    }

    double width = b - a;
    double step = width / panels;
    if (!double.IsFinite(width) || !double.IsFinite(step)) {
      throw new InputException("Интервал слишком широк для вычислений.");
    }
    if (step == 0 || a + step == a || b - step == b) {
      throw new InputException("Шаг разбиения слишком мал для этих границ.", InputErrorKind.NumericalLimit);
    }

    var sum = new CompensatedSum();
    var magnitude = new CompensatedSum();
    double previous = a;
    for (long i = 0; i <= panels; i++) {
      if ((i & 1023) == 0) {
        cancellation.ThrowIfCancellationRequested();
      }
      double x = i == panels ? b : a + i * step;
      if (!double.IsFinite(x) || (i > 0 && (step > 0 ? x <= previous : x >= previous))) {
        throw new InputException("Шаг разбиения слишком мал для этих границ.", InputErrorKind.NumericalLimit);
      }

      if (method == Method.LeftRectangle) {
        if (i < panels) {
          Add(x, 1, i, panels);
        }
      } else if (method == Method.RightRectangle) {
        if (i > 0) {
          Add(x, 1, i, panels);
        }
      } else if (method == Method.Midpoint) {
        if (i < panels) {
          double midpoint = a + (i + 0.5) * step;
          double next = i + 1 == panels ? b : a + (i + 1) * step;
          if (!double.IsFinite(midpoint) || midpoint == x || midpoint == next) {
            throw new InputException("Шаг разбиения слишком мал для этих границ.", InputErrorKind.NumericalLimit);
          }
          Add(midpoint, 1, 2 * i + 1, 2L * panels);
        }
      } else if (method == Method.Trapezoid) {
        double weight = i == 0 || i == panels ? 0.5 : 1;
        Add(x, weight, i, panels);
      } else {
        // После умножения на h коэффициенты Симпсона равны 1/3, 2/3 и 4/3;
        // это сохраняет классическую формулу h/3 [f0 + fn + 4Σfнеч + 2Σfчет].
        double weight = i == 0 || i == panels
            ? 1d / 3
            : (i & 1) == 0 ? 2d / 3 : 4d / 3;
        Add(x, weight, i, panels);
      }
      previous = x;
    }
    cancellation.ThrowIfCancellationRequested();
    IntegrationSum result = new(sum.Value, magnitude.Value);
    cache?.Store(method, panels, result);
    return result;

    void Add(double x, double weight, long numerator, long denominator) {
      double value = cache == null ? function(x) : cache.FunctionValues.ValueAt(numerator, denominator, x);
      if (!double.IsFinite(value)) {
        throw new InputException($"Функция не имеет конечного значения при x = {x:G12}.");
      }
      double term = value * (step * weight);
      if (!double.IsFinite(term)) {
        throw new InputException("Значения слишком велики для вычисления интеграла.");
      }
      sum.Add(term);
      magnitude.Add(Math.Abs(term));
    }
  }

  private struct CompensatedSum {
    private double sum;
    private double compensation;

    public readonly double Value => sum;

    public void Add(double term) {
      double corrected = term - compensation;
      double next = sum + corrected;
      double nextCompensation = (next - sum) - corrected;
      if (!double.IsFinite(corrected) || !double.IsFinite(next) || !double.IsFinite(nextCompensation)) {
        throw new InputException("Значения слишком велики для вычисления интеграла.");
      }
      sum = next;
      compensation = nextCompensation;
    }
  }
}
