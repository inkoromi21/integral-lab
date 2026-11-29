using IntegralLab;

int checks = 0;

void Check(bool condition, string message) {
  checks++;
  if (!condition) throw new Exception(message);
}

void Reject(int panels, Method method, int limit) {
  checks++;
  try {
    CalculationGrids.Create(panels, method, limit);
  } catch (InputException) {
    return;
  }
  throw new Exception($"Expected InputException: n={panels}, method={method}, limit={limit}");
}

static int Gcd(int a, int b) {
  while (b != 0) (a, b) = (b, a % b);
  return a;
}

// Deliberately enumerate the entire open interval, independently of the production search order.
static int? Oracle(int n, Method method) {
  if (n == (method == Method.Simpson ? 2 : 1))
    return method == Method.Midpoint ? 4 : 2 * n + (method == Method.Simpson ? 2 : 1);

  int? best = null;
  for (int k = n + 1; k < 2 * n; k++) {
    bool allowed = method switch {
      Method.Midpoint => n % 2 == 0 ? k % 2 == 1 : k % 4 == 0,
      Method.Simpson => k % 2 == 0 && Gcd(2 * n, k) == 2,
      _ => Gcd(2 * n, k) == 1
    };
    if (allowed && (best == null || Math.Abs(2 * k - 3 * n) < Math.Abs(2 * best.Value - 3 * n)))
      best = k;
  }
  return best;
}

foreach (Method method in Enum.GetValues<Method>()) {
  Reject(0, method, 100);
  Reject(-1, method, 100);
  Reject(int.MinValue, method, int.MaxValue);
  Reject(1, method, 0);
  Reject(1, method, -1);
  Reject(int.MaxValue, method, int.MaxValue);
  for (int n = 1; n <= 600; n++) {
    if (method == Method.Simpson && n % 2 != 0) {
      Reject(n, method, 2 * n + 10);
      continue;
    }
    int? expected = Oracle(n, method);
    int minimumLimit = Math.Max(2 * n, expected ?? 0);
    Reject(n, method, minimumLimit - 1);
    foreach (int limit in new[] { minimumLimit, minimumLimit + 1, int.MaxValue }) {
      if (expected == null) {
        Reject(n, method, limit);
        continue;
      }
      CalculationGrids actual = CalculationGrids.Create(n, method, limit);
      Check(actual.Current == n && actual.Doubled == 2 * n && actual.Intermediate == expected,
          $"n={n}, method={method}, limit={limit}: expected ({n},{expected},{2 * n}), got {actual}");
      Check(actual.Intermediate <= limit && actual.Doubled <= limit,
          $"Grid exceeds limit: n={n}, method={method}, limit={limit}");
    }
  }
}
Reject(2, (Method)(-1), 100);
Reject(2, (Method)int.MaxValue, 100);
Console.WriteLine($"Grid selection: {checks} checks passed.");
