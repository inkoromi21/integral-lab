using IntegralLab;

var tests = new List<(string, Action)>();
foreach (Method method in Enum.GetValues<Method>()) {
  var m = method;
  tests.Add(($"{m}: polynomial oracle and exhaustive minimum", () => PolynomialSearch(m)));
  tests.Add(($"{m}: initial minimum and coincident bounds", () => InitialMinimum(m)));
}
tests.AddRange(new (string, Action)[] {
  ("prediction, growth and dichotomy", Stages),
  ("prediction guards and Simpson stride", Prediction),
  ("uncertainty at accuracy boundary", Boundary),
  ("validation and cancellation", Validation),
  ("numerical or budget limit", Limit),
  ("non-monotonic error and independent exhaustive oracle", NonMonotonic),
  ("x4 incomplete diagnostics", IncompleteDiagnostics)
});
int failures = 0;
foreach (var (name, test) in tests) {
  try { test(); Console.WriteLine($"PASS {name}"); }
  catch (Exception e) { failures++; Console.Error.WriteLine($"FAIL {name}: {e.Message}"); }
}
Console.WriteLine($"{tests.Count - failures}/{tests.Count} passed");
return failures == 0 ? 0 : 1;

static void Check(bool condition, string message) { if (!condition) throw new Exception(message); }
static Problem P(string f, double epsilon, double a = 0, double b = 1) =>
    new(FunctionAnalyzer.Compile(f), a, b, epsilon);
static MethodResult Search(Problem p, Method method) =>
    PartitionSearch.Search(p, method, p.Analyze(CancellationToken.None), CancellationToken.None);
static int Stride(Method method) => method == Method.Simpson ? 2 : 1;
static double Oracle(Method method, int n) {
  // Exact integral of x^4 is 1/5. Closed-form quadrature errors on [0,1].
  double d = n;
  return method switch {
    Method.LeftRectangle => Math.Abs(-1/(2*d) + 1/(3*d*d) - 1/(30*d*d*d*d)),
    Method.RightRectangle => 1/(2*d) + 1/(3*d*d) - 1/(30*d*d*d*d),
    Method.Midpoint => Math.Abs(-1/(6*d*d) + 7/(240*d*d*d*d)),
    Method.Trapezoid => 1/(3*d*d) - 1/(30*d*d*d*d),
    Method.Simpson => 2/(15*d*d*d*d),
    _ => throw new Exception("unknown method")
  };
}
static void Verify(MethodResult r, double epsilon, bool reverse = false) {
  int stride = Stride(r.Method);
  Check(r.History.Count > 0 && r.History.Select(t => t.Panels).Distinct().Count() == r.History.Count, "empty or duplicate trials");
  Method oracleMethod = reverse ? r.Method switch {
    Method.LeftRectangle => Method.RightRectangle,
    Method.RightRectangle => Method.LeftRectangle,
    _ => r.Method
  } : r.Method;
  foreach (var t in r.History) {
    Check(t.Panels >= stride && t.Panels % stride == 0 && t.Panels <= 65536, $"invalid n={t.Panels}");
    var a = t.Accuracy!;
    double error = Oracle(oracleMethod, t.Panels);
    Check(Math.Abs(Math.Abs(t.Value - (reverse ? -.2 : .2)) - error) < 2e-12, $"{r.Method} n={t.Panels}: formula disagrees with integral");
    if (a.Decision == AccuracyDecision.Achieved) Check(error <= epsilon + 2e-12, $"false achievement n={t.Panels} error={error:R}");
    if (a.Decision == AccuracyDecision.NotAchieved) Check(error + 2e-12 >= epsilon, $"false rejection n={t.Panels} error={error:R}");
  }
  if (r.Selected is { } selected) {
    int brute = Enumerable.Range(1, selected.Panels / stride).Select(i => i * stride).First(n => Oracle(oracleMethod, n) <= epsilon);
    Check(selected.Panels >= brute, $"n={selected.Panels}, exact minimum={brute}");
    if (r.MinimumConfirmed) Check(selected.Panels == brute, $"false minimum n={selected.Panels}, exact={brute}");
    Check(r.HighPanels == selected.Panels, "high/selected inconsistent");
  }
  if (r.MinimumConfirmed) Check(r.Selected is not null && r.Selected.Accuracy!.Reliability == AccuracyReliability.ConfirmedBounds, "unjustified minimum");
  if (r.LowPanels is int low && r.HighPanels is int high) Check(low < high, "invalid bracket");
}
static void PolynomialSearch(Method method) {
  foreach (bool reverse in new[] { false, true }) {
    const double epsilon = .002;
    var r = Search(P("x^4", epsilon, reverse ? 1 : 0, reverse ? 0 : 1), method);
    Verify(r, epsilon, reverse);
    Console.WriteLine($"  {method} reverse={reverse}: status={r.Status}, n={r.Selected?.Panels}, minimumConfirmed={r.MinimumConfirmed}, trials={r.History.Count}; " + string.Join(", ", r.History.Select(t => $"{t.Panels}:{t.Accuracy!.Decision}/{t.Accuracy.Reliability}/current={t.Accuracy.IsCurrent}")));
    if (r.Selected is null) Check(!r.MinimumConfirmed && !r.SearchComplete, $"{method}: missing candidate reported complete");
  }
}
static void InitialMinimum(Method method) {
  {
    var r = Search(P("x^2", 1), method);
    Check(r.Status == PartitionSearchStatus.InitialCandidatesComplete && r.MinimumConfirmed && r.Selected?.Panels == Stride(method), $"{method}: {r.Status}, selected={r.Selected?.Panels}, min={r.MinimumConfirmed}, trials=" + string.Join(",", r.History.Select(t => $"{t.Panels}:{t.Accuracy!.Decision}/{t.Accuracy.Reliability}/current={t.Accuracy.IsCurrent}")));
    var zero = Search(P("sin(x)", .001, 1, 1), method);
    Check(zero.MinimumConfirmed && zero.Selected?.Panels == Stride(method) && zero.Selected.Value == 0, $"{method}: coincident bounds");
  }
}
static void Stages() {
  var r = Search(P("x^4", .002), Method.Trapezoid);
  Verify(r, .002);
  Check(r.PredictedCandidate is not null && r.Status == PartitionSearchStatus.DichotomyComplete, $"prediction/status: {r.PredictedCandidate}/{r.Status}");
  Check(r.LowPanels + 1 == r.HighPanels, $"bracket {r.LowPanels}/{r.HighPanels}");
  Check(!r.MinimumConfirmed && r.Warnings.Any(w => w.Contains("минимальност")), "unverified global minimum must be reported");
  Check(r.History.Any(t => t.Panels == r.HighPanels + 1), "neighbor missing");
}
static void Prediction() {
  var a = new AccuracyResult(0, .4, .4, .4, AccuracyControlMethod.ReferenceIntegral, AccuracyDecision.NotAchieved, AccuracyReliability.ConfirmedBounds);
  Check(PartitionSearch.PredictCandidate(Method.Trapezoid, 10, a, .1) == 20, "second order prediction");
  Check(PartitionSearch.PredictCandidate(Method.Simpson, 2, a, .1) == 4, "Simpson rounding");
  Check(PartitionSearch.PredictCandidate(Method.Trapezoid, 10, a, .1, 15) == 15, "budget cap");
  Check(PartitionSearch.PredictCandidate(Method.Simpson, 3, a, .1) is null, "odd Simpson n accepted");
  Check(PartitionSearch.PredictCandidate(Method.Trapezoid, 10, a, 0) is null, "zero epsilon accepted");
  Check(PartitionSearch.PredictCandidate(Method.Trapezoid, 10, a with { Reliability = AccuracyReliability.Suspect }, .1) is null, "suspect prediction accepted");
}
static void Boundary() {
  var r = Search(P("x^4", Oracle(Method.Trapezoid, 2)), Method.Trapezoid);
  var boundary = r.History.Single(t => t.Panels == 2);
  Check(boundary.Accuracy!.Decision == AccuracyDecision.CannotDetermine, $"boundary unexpectedly decided: {boundary.Accuracy.Decision}");
  Check(!r.MinimumConfirmed, "uncertain smaller candidate must preclude confirmed minimum");
}
static void Validation() {
  var p = P("x^2", .01); var other = P("x^3", .01);
  try { PartitionSearch.Search(p, Method.Trapezoid, other.Analyze(default), default); throw new Exception("mismatched analysis accepted"); } catch (InputException) { }
  using var c = new CancellationTokenSource(); c.Cancel();
  try { PartitionSearch.Search(p, Method.Trapezoid, p.Analyze(default), c.Token); throw new Exception("cancellation ignored"); } catch (OperationCanceledException) { }
}
static void Limit() {
  var r = Search(P("x^2", 1e-30), Method.Trapezoid);
  Check(r.Status is PartitionSearchStatus.BudgetExhausted or PartitionSearchStatus.NumericalLimit or PartitionSearchStatus.Incomplete, $"unexpected status {r.Status}");
  Check(!r.MinimumConfirmed && r.Selected is null, "false success at numerical limit");
  Console.WriteLine($"  limit status={r.Status}, trials={r.History.Count}");
}
static void NonMonotonic() {
  // Integral x^4 - 39/20*x^2 is -9/20; signed trapezoid error is (5*n²-20)/(600*n⁴).
  const double epsilon = .00045;
  static double Error(int n) => Math.Abs((5d*n*n - 20) / (600d*n*n*n*n));
  var p = P("x^4-1.95*x^2", epsilon);
  var r = Search(p, Method.Trapezoid);
  int[] exact = Enumerable.Range(1, 64).Where(n => Error(n) <= epsilon).ToArray();
  Check(exact[0] == 2 && Error(3) > epsilon && Error(4) < epsilon, "oracle does not exhibit nonmonotonicity");
  foreach (var t in r.History) {
    double actual = Math.Abs(t.Value - (-.45));
    Check(Math.Abs(actual - Error(t.Panels)) < 2e-12, $"nonmonotonic oracle n={t.Panels}, actual={actual:R}, expected={Error(t.Panels):R}");
    if (t.Accuracy!.Decision == AccuracyDecision.Achieved) Check(Error(t.Panels) <= epsilon + 2e-12, "false achievement");
    if (t.Accuracy.Decision == AccuracyDecision.NotAchieved) Check(Error(t.Panels) >= epsilon - 2e-12, "false rejection");
  }
  Console.WriteLine($"  nonmonotonic: exact first={exact[0]}, error(2)={Error(2):R}, error(3)={Error(3):R}, error(4)={Error(4):R}; status={r.Status}, selected={r.Selected?.Panels}, detected={r.NonMonotonicityDetected}; trials=" + string.Join(", ", r.History.Select(t => $"{t.Panels}:{t.Accuracy!.Decision}")));
  if (r.MinimumConfirmed) Check(r.Selected?.Panels == exact[0], "false confirmed minimum");
}
static void IncompleteDiagnostics() {
  foreach (Method m in new[] { Method.LeftRectangle, Method.RightRectangle, Method.Simpson }) {
    var p = P("x^4", .002); var r = Search(p, m);
    Console.WriteLine($"  diagnosis {m}: {r.Status}, selected={r.Selected?.Panels}");
    foreach (var t in r.History.Take(4)) Console.WriteLine($"    n={t.Panels}: decision={t.Accuracy!.Decision}, current={t.Accuracy.IsCurrent}, version={t.Accuracy.ReferenceVersion}, reason={t.Accuracy.Reason}, comparison={t.Accuracy.ReferenceComparison?.Decision}/{t.Accuracy.ReferenceComparison?.Reliability}, runge={t.Accuracy.Runge?.Consistency}/{t.Accuracy.Runge?.ObservedOrderStatus}");
    var provider = r.History.First().Accuracy!.ReferenceProvider;
    if (provider is not null) {
      var reference = provider.Get(p.Epsilon / 16, default);
      Console.WriteLine($"    provider: version={provider.Version}, reliability={reference.Reliability}, targetReached={reference.TargetReached}, error={reference.Error:R}, target={reference.Target:R}");
    }
    Check(!r.MinimumConfirmed, "unexpectedly confirmed global minimum");
  }
}
