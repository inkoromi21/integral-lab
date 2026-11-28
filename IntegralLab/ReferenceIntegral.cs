namespace IntegralLab;

/// <summary>Independent numerical estimate on an adaptive, nonuniform grid.</summary>
internal readonly record struct ReferenceIntegral(double Value, double Error) {
  private const int SeedPanels = 32;
  private const int MaxDepth = 35;
  private const int MaxWork = 200_000;

  public static ReferenceIntegral Calculate(Problem problem, CancellationToken cancellation) {
    double left = problem.Left;
    double right = problem.Right;
    double width = right - left;
    if (width == 0) {
      return new(0, 0);
    }

    double budget = problem.Epsilon / 32;
    double value = 0;
    double error = 0;
    double compensation = 0;
    int work = 0;
    double start = left;
    double fStart = problem.ValueAt(start);
    for (int i = 1; i <= SeedPanels; i++) {
      double end = i == SeedPanels ? right
          : left + width * ((i + 0.2 * Math.Sin(i)) / SeedPanels);
      if (end <= start) {
        throw new InputException("Границы слишком близки для контрольного разбиения.");
      }
      double middle = start + (end - start) / 2;
      double fMiddle = problem.ValueAt(middle);
      double fEnd = problem.ValueAt(end);
      double whole = Simpson(start, end, fStart, fMiddle, fEnd);
      double term = Refine(start, end, fStart, fMiddle, fEnd, whole, 0);
      double corrected = term - compensation;
      double next = value + corrected;
      compensation = (next - value) - corrected;
      value = next;
      start = end;
      fStart = fEnd;
    }
    if (!double.IsFinite(value) || !double.IsFinite(error) || error >= problem.Epsilon) {
      throw PrecisionError();
    }
    return new(value, error);

    double Refine(double a, double b, double fa, double fm, double fb, double whole, int depth) {
      if ((work & 1023) == 0) {
        cancellation.ThrowIfCancellationRequested();
      }
      if (++work > MaxWork) {
        throw PrecisionError();
      }
      double m = a + (b - a) / 2;
      double q1 = a + (m - a) / 2;
      double q3 = m + (b - m) / 2;
      if (!(a < q1 && q1 < m && m < q3 && q3 < b)) {
        throw PrecisionError();
      }
      double f1 = problem.ValueAt(q1);
      double f3 = problem.ValueAt(q3);
      double first = Simpson(a, m, fa, f1, fm);
      double second = Simpson(m, b, fm, f3, fb);
      double fine = first + second;
      double delta = fine - whole;
      if (!double.IsFinite(delta)) {
        throw PrecisionError();
      }
      // Use the full discrepancy for the allowance. The usual Simpson divisor
      // assumes a smooth integrand, which is not true at a corner or a jump.
      double difference = Math.Abs(delta);
      double goal = Math.Max(budget * ((b - a) / width), budget / 4096);
      if (depth >= MaxDepth || difference <= goal) {
        error += difference + (Math.Abs(first) + Math.Abs(second)) * (Math.BitIncrement(1d) - 1);
        return fine;
      }
      return Refine(a, m, fa, f1, fm, first, depth + 1)
          + Refine(m, b, fm, f3, fb, second, depth + 1);
    }
  }

  private static double Simpson(double a, double b, double fa, double fm, double fb) {
    double step = b - a;
    return fa * (step / 6) + fm * (step * (2d / 3)) + fb * (step / 6);
  }

  private static InputException PrecisionError() =>
      new("Не удалось подтвердить заданную точность на контрольной сетке. Увеличьте ε или уточните интервал.");
}
