using IntegralLab;

var tests = new (string Name, Action Run)[] {
  ("prediction orders, rounding, limits and invalid inputs", Prediction),
  ("aliased grids do not prove a false minimum", Aliasing),
  ("uncertainty at threshold prevents a proven minimum", Uncertainty),
  ("budget exact boundary and cancellation", Budget),
  ("search respects panel budget", SearchBudget),
  ("search controller and function limits preserve candidates", SearchLimits),
  ("search work counters for representative cases", SearchCounters),
  ("integration cache avoids duplicate evaluations", Cache),
  ("reference failure is bounded and candidates remain current", RefinementFailure)
};
int failures = 0;
foreach (var (name, run) in tests) {
  try { run(); Console.WriteLine($"PASS {name}"); }
  catch (Exception e) { failures++; Console.Error.WriteLine($"FAIL {name}: {e}"); }
}
Console.WriteLine($"{tests.Length - failures}/{tests.Length} passed");
return failures == 0 ? 0 : 1;

static void Check(bool ok, string message) { if (!ok) throw new Exception(message); }
static void Throws<T>(Action action) where T : Exception {
  try { action(); } catch (T) { return; }
  throw new Exception($"Expected {typeof(T).Name}");
}
static Problem P(string expression, double epsilon) => new(FunctionAnalyzer.Compile(expression), 0, 1, epsilon);
static MethodResult Search(Problem p, Method method) => PartitionSearch.Search(p, method, p.Analyze(default), default);
static AccuracyResult Error(double error) => new(0, error, error, error, AccuracyControlMethod.ReferenceIntegral,
    AccuracyDecision.NotAchieved, AccuracyReliability.ConfirmedBounds);
static void Prediction() {
  foreach (var (method, n, error, expected) in new[] {
    (Method.LeftRectangle, 3, 2d, 6), (Method.RightRectangle, 3, 2d, 6),
    (Method.Trapezoid, 3, 4d, 6), (Method.Midpoint, 3, 4d, 6),
    (Method.Simpson, 2, 16d, 4), (Method.Simpson, 2, 2d, 4),
    (Method.Trapezoid, 3, 2d, 5) })
    Check(PartitionSearch.PredictCandidate(method, n, Error(error), 1) == expected, $"{method}, n={n}, error={error}");
  Check(PartitionSearch.PredictCandidate(Method.Simpson, 2, Error(1e300), 1e-300, 15) == 14, "even capped budget");
  Check(PartitionSearch.PredictCandidate(Method.Simpson, 2, Error(2), 1, 1) is null, "insufficient budget");
  Check(PartitionSearch.PredictCandidate(Method.Trapezoid, 3, Error(double.NaN), 1) is null, "NaN estimate");
  Check(PartitionSearch.PredictCandidate(Method.Trapezoid, 3, new AccuracyResult(0, 2, 2, 2, AccuracyControlMethod.ReferenceIntegral, AccuracyDecision.CannotDetermine, AccuracyReliability.ConfirmedBounds), 1) is null, "uncertain decision");
}
static void Aliasing() {
  // Every node of grids 1, 2, 3, 4 and 6 samples an integer period.
  var r = Search(P("cos(24*pi*x)", .01), Method.Trapezoid);
  foreach (var t in r.History.Where(t => Math.Abs(t.Value) > .9))
    Check(t.Accuracy!.Decision != AccuracyDecision.Achieved, $"n={t.Panels} falsely accepted: value={t.Value:R}");
  Check(!r.MinimumConfirmed || r.Selected is { } selected && Math.Abs(selected.Value) <= .01,
      $"false minimum: {r.Selected}");
  Console.WriteLine($"  status={r.Status}, selected={r.Selected?.Panels}, trials={r.History.Count}");
}
static void Uncertainty() {
  var r = Search(P("x^2", 1d / 24), Method.Trapezoid);
  var t = r.History.Single(x => x.Panels == 2);
  Check(t.Accuracy!.Decision == AccuracyDecision.CannotDetermine, $"boundary: {t.Accuracy.Decision}");
  Check(!r.MinimumConfirmed, "uncertain candidate excluded from minimum proof");
  Check(r.Selected is null || r.Selected.Panels != 2, "uncertain candidate accepted");
}
static void Budget() {
  var budget = new CalculationBudget(new CalculationLimits { MaxFunctionEvaluations = 2, MaxControllerCalls = 1 }, default);
  int calls = 0;
  double F(double x) { calls++; return x; }
  budget.Evaluate(F, 1); budget.Evaluate(F, 2);
  Throws<CalculationLimitException>(() => budget.Evaluate(F, 3));
  Check(calls == 2, "function executed beyond budget");
  budget.ControllerCall(); Throws<CalculationLimitException>(budget.ControllerCall);
  using var c = new CancellationTokenSource(); c.Cancel();
  var cancelled = new CalculationBudget(new CalculationLimits(), c.Token);
  Throws<OperationCanceledException>(() => cancelled.Evaluate(F, 1));
  Throws<OperationCanceledException>(cancelled.ControllerCall);
}
static void SearchBudget() {
  var r = Search(P("x^2", 1e-30), Method.Trapezoid);
  Check(r.Status is PartitionSearchStatus.BudgetExhausted or PartitionSearchStatus.NumericalLimit or PartitionSearchStatus.Incomplete, $"status={r.Status}");
  Check(r.Selected is null && !r.MinimumConfirmed, "false success at limit");
  Check(r.History.All(t => t.Panels <= CalculationLimits.Default.MaxPanels), "panel budget exceeded");
  Console.WriteLine($"  status={r.Status}, trials={r.History.Count}");
}
static MethodResult LimitedSearch(Problem p, Method method, CalculationLimits limits) =>
    PartitionSearch.Search(p, method, p.Analyze(default), default, calculationLimits: limits);
static void SearchLimits() {
  var p = P("x^2", 1);
  foreach (var (label, limits, calls, evals, candidate) in new[] {
    ("controller zero", new CalculationLimits { MaxControllerCalls = 0 }, 0, 0, false),
    ("function zero", new CalculationLimits { MaxFunctionEvaluations = 0 }, 1, 0, false),
    ("controller after candidate", new CalculationLimits { MaxControllerCalls = 1 }, 1, -1, true),
  }) {
    var r = LimitedSearch(p, Method.Trapezoid, limits);
    Check(r.Status == PartitionSearchStatus.BudgetExhausted, $"{label}: {r.Status}");
    Check(r.ControllerCalls == calls && (evals < 0 || r.FunctionEvaluations == evals), $"{label}: calls={r.ControllerCalls}, evals={r.FunctionEvaluations}");
    Check((r.Selected is not null) == candidate, $"{label}: selected={r.Selected?.Panels}");
    if (candidate) Check(r.Selected!.Panels == 1 && !r.SearchComplete, $"{label}: candidate lost or search complete");
    Console.WriteLine($"  {label}: evaluations={r.FunctionEvaluations}, controller={r.ControllerCalls}, selected={r.Selected?.Panels}");
  }
  var first = LimitedSearch(p, Method.Trapezoid, new CalculationLimits { MaxControllerCalls = 1 });
  Check(first.FunctionEvaluations > 0, "first candidate needs evaluations");
  var functionLimited = LimitedSearch(p, Method.Trapezoid, new CalculationLimits { MaxFunctionEvaluations = first.FunctionEvaluations });
  Check(functionLimited.Status == PartitionSearchStatus.BudgetExhausted, $"function after candidate: {functionLimited.Status}");
  Check(functionLimited.FunctionEvaluations == first.FunctionEvaluations && functionLimited.Selected?.Panels == 1 && !functionLimited.SearchComplete,
      $"function after candidate: evaluations={functionLimited.FunctionEvaluations}, selected={functionLimited.Selected?.Panels}");
  Console.WriteLine($"  function after candidate: evaluations={functionLimited.FunctionEvaluations}, controller={functionLimited.ControllerCalls}, selected={functionLimited.Selected?.Panels}");
}
static void SearchCounters() {
  foreach (var (name, expression, epsilon, method) in new[] {
    ("initial", "x^2", 1d, Method.Trapezoid),
    ("dichotomy", "x^4", .002, Method.Trapezoid),
    ("alias", "cos(24*pi*x)", .01, Method.Trapezoid),
    ("tight", "x^2", 1e-30, Method.Trapezoid)
  }) {
    var r = Search(P(expression, epsilon), method);
    Check(r.FunctionEvaluations > 0 && r.ControllerCalls > 0, $"{name}: missing counters");
    Check(r.FunctionEvaluations <= CalculationLimits.Default.MaxFunctionEvaluations && r.ControllerCalls <= CalculationLimits.Default.MaxControllerCalls, $"{name}: counters exceed limits");
    Console.WriteLine($"  {name}: status={r.Status}, evaluations={r.FunctionEvaluations}, controller={r.ControllerCalls}, trials={r.History.Count}");
  }
}
static void RefinementFailure() {
  var p = P("x^4", .002);
  foreach (var method in new[] { Method.LeftRectangle, Method.RightRectangle }) {
    var r = Search(p, method);
    Check(r.History.Count < 30, $"{method}: refinement loop");
    Check(r.History.All(t => t.Accuracy!.IsCurrent), $"{method}: stale candidate");
    Check(!r.MinimumConfirmed, $"{method}: unsupported minimum proof");
    Check(r.Selected is null || r.Selected.Accuracy!.Decision == AccuracyDecision.Achieved,
        $"{method}: selected candidate is not confirmed");
  }
}
static void Cache() {
  int calls = 0;
  double F(double x) { calls++; return x*x; }
  Func<double, double> f = F;
  var cache = new IntegrationCache(f, 0, 1);
  var first = MathematicalIntegrator.Integrate(f, 0, 1, 16, Method.Trapezoid, cache);
  int after = calls;
  var second = MathematicalIntegrator.Integrate(f, 0, 1, 16, Method.Trapezoid, cache);
  Check(first == second && calls == after, "repeated grid was recomputed");
  MathematicalIntegrator.Integrate(f, 0, 1, 32, Method.Trapezoid, cache);
  Check(calls - after <= 16, $"nested grid recomputed too many points: {calls-after}");
  Throws<InputException>(() => MathematicalIntegrator.Integrate(f, 0, 2, 16, Method.Trapezoid, cache));
}
