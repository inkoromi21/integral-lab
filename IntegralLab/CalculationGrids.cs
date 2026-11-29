namespace IntegralLab;

internal readonly record struct CalculationGrids(int Current, int Intermediate, int Doubled) {
  public static CalculationGrids Create(int panels, Method method, int maxGridPanels) {
    if (panels <= 0) {
      throw new InputException("Количество разбиений должно быть положительным.");
    }
    if (method != Method.Midpoint && method != Method.Trapezoid && method != Method.Simpson &&
        method != Method.LeftRectangle && method != Method.RightRectangle) {
      throw new InputException("Неизвестный метод интегрирования.");
    }
    int stride = method == Method.Simpson ? 2 : 1;
    if (panels % stride != 0) {
      throw new InputException("Для метода Симпсона количество разбиений должно быть чётным и не меньше 2.");
    }
    if (maxGridPanels <= 0 || 2L * panels > maxGridPanels) {
      throw new InputException("Число разбиений расчётной сетки превышает допустимый предел.");
    }

    long doubled = 2L * panels;
    // При минимальном n внутренней допустимой сетки нет.
    if (panels == stride) {
      long fallback = method == Method.Midpoint ? 4 : doubled + stride;
      if (fallback > maxGridPanels) {
        throw new InputException("Число разбиений расчётной сетки превышает допустимый предел.");
      }
      return new(panels, (int)fallback, (int)doubled);
    }

    bool requireCoprime = method == Method.LeftRectangle || method == Method.RightRectangle
        || method == Method.Trapezoid;
    long targetTwice = 3L * panels;
    long lower = (targetTwice / (2 * stride)) * stride;
    long upper = lower + stride;
    while (lower > panels || upper < doubled) {
      bool lowerAvailable = lower > panels;
      bool upperAvailable = upper < doubled;
      long candidate;
      if (lowerAvailable && (!upperAvailable || targetTwice - 2 * lower <= 2 * upper - targetTwice)) {
        candidate = lower;
        lower -= stride;
      } else {
        candidate = upper;
        upper += stride;
      }
      bool midpointAllowed = method != Method.Midpoint || (panels % 2 == 0
          ? candidate % 2 == 1 : candidate % 4 == 0);
      bool simpsonAllowed = method != Method.Simpson || GreatestCommonDivisor(doubled, candidate) == 2;
      if (midpointAllowed && simpsonAllowed && (!requireCoprime || GreatestCommonDivisor(doubled, candidate) == 1)) {
        return new(panels, (int)candidate, (int)doubled);
      }
    }
    throw new InputException("Не удалось подобрать промежуточную расчётную сетку.");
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
