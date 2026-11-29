using System.Globalization;

namespace IntegralLab;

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
    return new(FunctionAnalyzer.Compile(formula), left, right, precision);
  }

  public double ValueAt(double x) {
    double value = Formula.evaluate(x);
    if (!double.IsFinite(value)) {
      throw new InputException($"Ошибка вычисления функции при x = {x:G12}: значение не определено или не является конечным.",
          InputErrorKind.FunctionEvaluation);
    }
    return value;
  }

  public FunctionAnalysis Analyze(CancellationToken cancellation) =>
      FunctionAnalyzer.Analyze(this, cancellation);

  private static double ParseNumber(string text, string label) {
    if (!double.TryParse(text.Trim().Replace(',', '.'), NumberStyles.Float,
        CultureInfo.InvariantCulture, out double value) || !double.IsFinite(value)) {
      throw new InputException($"Введите конечное число для поля «{label}».");
    }
    return value;
  }
}

internal static class Integration {
  public static string Name(Method method) => method switch {
    Method.LeftRectangle => "Левые прямоугольники",
    Method.RightRectangle => "Правые прямоугольники",
    Method.Midpoint => "Средние прямоугольники",
    Method.Trapezoid => "Трапеции",
    Method.Simpson => "Симпсон",
    _ => throw new InputException("Неизвестный метод интегрирования.")
  };
}
