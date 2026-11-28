using System.Globalization;

namespace IntegralLab;

internal enum Method {
  Midpoint,
  Trapezoid,
  Simpson
}

internal sealed record Problem(CompiledFormula Formula, double A, double B, double Epsilon) {
  public double Left => Math.Min(A, B);
  public double Right => Math.Max(A, B);
  public double Direction => B < A ? -1 : 1;

  public static Problem Parse(string formula, string a, string b, string epsilon) {
    double left = ParseNumber(a, "границу a");
    double right = ParseNumber(b, "границу b");
    double precision = ParseNumber(epsilon, "точность ε");
    if (precision <= 0) {
      throw new InputException("Точность ε должна быть больше нуля.");
    }
    if (!double.IsFinite(right - left)) {
      throw new InputException("Интервал слишком широк для вычислений. Измените границы.");
    }
    return new(FormulaInput.compile(formula), left, right, precision);
  }

  public double ValueAt(double x) {
    double value = Formula.evaluate(x);
    if (!double.IsFinite(value)) {
      throw new InputException($"Функция не имеет конечного значения при x = {x:G12}.");
    }
    return value;
  }

  public void ValidateDomain(CancellationToken cancellation) {
    ValueAt(Left);
    ValueAt(Right);
    if (Left != Right) {
      CheckSegment(Left, Right, 0, cancellation);
    }
  }

  private void CheckSegment(double left, double right, int depth, CancellationToken cancellation) {
    cancellation.ThrowIfCancellationRequested();
    if (Formula.enclose(left, right).valid) {
      return;
    }
    double middle = left + (right - left) / 2;
    ValueAt(middle);
    if (depth == 16 || middle <= left || middle >= right) {
      throw new InputException(
          $"Не удалось подтвердить область определения около x = {middle:G12}. Проверьте функцию и границы.");
    }
    CheckSegment(left, middle, depth + 1, cancellation);
    CheckSegment(middle, right, depth + 1, cancellation);
  }

  private static double ParseNumber(string text, string label) {
    if (!double.TryParse(text.Trim().Replace(',', '.'), NumberStyles.Float,
        CultureInfo.InvariantCulture, out double value) || !double.IsFinite(value)) {
      throw new InputException($"Введите конечное число для поля «{label}».");
    }
    return value;
  }
}

internal sealed record Trial(int Panels, double Value, double Error, bool Accepted);
internal sealed record MethodResult(Method Method, IReadOnlyList<Trial> History, int BestIndex,
    string? Message);

internal static class Integration {
  private const int MaxPanels = 65_536;

  public static string Name(Method method) => method switch {
    Method.Midpoint => "Прямоугольники",
    Method.Trapezoid => "Трапеции",
    _ => "Симпсон"
  };

  public static MethodResult Search(Problem problem, Method method, ReferenceIntegral reference,
      CancellationToken cancellation) {
    int stride = method == Method.Simpson ? 2 : 1;
    if (problem.A == problem.B) {
      return new(method, [new(stride, 0, 0, true)], 0, null);
    }

    int order = method == Method.Simpson ? 4 : 2;
    var history = new List<Trial>();
    var tested = new Dictionary<int, int>();
    var values = new Dictionary<int, Sum>();
    Sum Uniform(int n) {
      if (!values.TryGetValue(n, out Sum value)) {
        value = Integrate(problem, method, problem.Left, problem.Right, n, cancellation);
        values.Add(n, value);
      }
      return value;
    }
    bool Check(int n) {
      cancellation.ThrowIfCancellationRequested();
      if (tested.TryGetValue(n, out int prior)) {
        return history[prior].Accepted;
      }
      Sum current = Uniform(n);
      Sum twice = Uniform(2 * n);
      Sum thrice = Uniform(3 * n);
      // Estimate the error of Q(n), the value shown to the user, on both refinements.
      double error = Math.Max(Math.Abs(current.Value - twice.Value) / (1 - Math.Pow(2, -order)),
          Math.Abs(current.Value - thrice.Value) / (1 - Math.Pow(3, -order)));
      double rounding = current.Magnitude * (4 * (Math.BitIncrement(1d) - 1));
      double referenceError = Math.Abs(current.Value - reference.Value) + reference.Error + rounding;
      error = Math.Max(error, referenceError);
      bool accepted = error <= problem.Epsilon;
      tested.Add(n, history.Count);
      history.Add(new(n, current.Value * problem.Direction, error, accepted));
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

  private readonly record struct Sum(double Value, double Magnitude);

  private static Sum Integrate(Problem problem, Method method, double left, double right,
      int panels, CancellationToken cancellation) {
    double step = (right - left) / panels;
    if (step == 0 || (method == Method.Midpoint &&
        (left + step / 2 == left || right - step / 2 == right)) ||
        left + step == left || right - step == right) {
      throw new InputException("Шаг разбиения слишком мал для этих границ.");
    }
    double value = 0;
    double compensation = 0;
    double magnitude = 0;
    int last = method == Method.Midpoint ? panels - 1 : panels;
    for (int i = 0; i <= last; i++) {
      if ((i & 1023) == 0) {
        cancellation.ThrowIfCancellationRequested();
      }
      double x = method == Method.Midpoint ? left + (i + 0.5) * step
          : i == panels ? right : left + i * step;
      double weight = method switch {
        Method.Midpoint => 1,
        Method.Trapezoid => i == 0 || i == panels ? 0.5 : 1,
        _ => i == 0 || i == panels ? 1d / 3 : i % 2 == 0 ? 2d / 3 : 4d / 3
      };
      double term = problem.ValueAt(x) * (step * weight);
      magnitude += Math.Abs(term);
      double corrected = term - compensation;
      double next = value + corrected;
      compensation = (next - value) - corrected;
      value = next;
    }
    if (!double.IsFinite(value) || !double.IsFinite(magnitude)) {
      throw new InputException("Значения слишком велики для вычисления интеграла.");
    }
    return new(value, magnitude);
  }
}
