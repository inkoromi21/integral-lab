using IntegralLab;

var tests = new (string Name, Action Run)[] {
  ("analytic polynomial and reversed bounds", Polynomial),
  ("smooth analytic oracles", Smooth),
  ("integrable endpoint cusp", EndpointCusp),
  ("refinement and provider reuse", Reuse),
  ("zero interval and invalid targets", EdgeCases),
  ("cancellation including cache hit", Cancellation),
  ("machine precision and resource limits", Precision),
  ("roundoff included in error and target", Roundoff),
  ("Calculate target and session node reuse", CalculateAndNodes),
  ("forced depth limit and exhausted global queue (reflection)", ActualLimit),
  ("singularity and discontinuity uncertainty", Discontinuities),
  ("narrow peak adversarial oracle", NarrowPeak),
  ("forced evaluation and panel limits (reflection)", ForcedLimits),
  ("overflow fails safely", Overflow),
  ("provider snapshot reuse and refinement", SharedReference),
  ("additional endpoint singularities", EndpointSingularities),
  ("global error sum and priority", GlobalError)
};
int failures = 0;
foreach (var (name, run) in tests) {
  try { run(); Console.WriteLine($"PASS {name}"); }
  catch (Exception e) { failures++; Console.Error.WriteLine($"FAIL {name}: {e.Message}"); }
}
Console.WriteLine($"{tests.Length - failures}/{tests.Length} passed");
return failures == 0 ? 0 : 1;

static void Check(bool condition, string message) {
  if (!condition) throw new Exception(message);
}
static void Throws<T>(Action action) where T : Exception {
  try { action(); } catch (T) { return; }
  throw new Exception($"Expected {typeof(T).Name}");
}
static Problem P(string expression, double a, double b) => new(FunctionAnalyzer.Compile(expression), a, b, 1e-6);
static ReferenceIntegralProvider Provider(Problem p) => new(p, p.Analyze(CancellationToken.None));
static ReferenceIntegral Get(ReferenceIntegralProvider p, double target) => p.Get(target, CancellationToken.None);
static void Oracle(ReferenceIntegral r, double expected, double tolerance) {
  Check(double.IsFinite(r.Value), $"non-finite value, status={r.Reliability}");
  Check(Math.Abs(r.Value - expected) <= tolerance, $"value={r.Value:R}, expected={expected:R}, error={r.Error:R}, status={r.Reliability}");
  Check(double.IsFinite(r.Error) && r.Error >= 0, $"invalid error {r.Error:R}");
  Check(r.TargetReached == (r.Error <= r.Target), "target/status mismatch");
}
static void Polynomial() {
  foreach (var (a, b) in new[] { (0d, 2d), (2d, 0d) }) {
    var r = Get(Provider(P("x^3+2*x+1", a, b)), 1e-10);
    Oracle(r, 10, 1e-12);
    Check(r.Reliability == ReferenceReliability.Exact && r.TargetReached, $"unexpected status {r.Reliability}");
  }
}
static void Smooth() {
  foreach (var (f, a, b, expected) in new[] {
    ("sin(x)", 0d, Math.PI, 2d), ("exp(x)", 0d, 1d, Math.E - 1),
    ("1/(1+x^2)", 0d, 1d, Math.PI / 4),
    ("sin(100*x)", 0d, 1d, (1 - Math.Cos(100)) / 100)
  }) {
    var r = Get(Provider(P(f, a, b)), 1e-9);
    try { Oracle(r, expected, 2e-8); }
    catch (Exception e) { throw new Exception($"{f}: {e.Message}"); }
    Check(r.Reliability is ReferenceReliability.NumericalEstimate or ReferenceReliability.Suspect, $"{f}: {r.Reliability}");
    Check(r.TargetReached, $"{f}: target not reached, error={r.Error:R}");
  }
}
static void EndpointCusp() {
  var r = Get(Provider(P("sqrt(x)", 0, 1)), 1e-9);
  Oracle(r, 2d / 3, 2e-8);
  Check(r.TargetReached, $"target not reached: {r}");
}
static void Reuse() {
  var p = Provider(P("exp(x)", 0, 1));
  var coarse = Get(p, 1e-5); int version = p.Version;
  var again = Get(p, 1e-5);
  Check(p.Version == version && again.Equals(coarse), "same target did not reuse result");
  var finer = Get(p, 1e-11);
  Check(p.Version > version, "finer target did not refine");
  Oracle(finer, Math.E - 1, 1e-10);
  Check(finer.Error <= coarse.Error, $"error grew: {coarse.Error:R} -> {finer.Error:R}");
  version = p.Version;
  Get(p, 1e-5);
  Check(p.Version == version, "looser target did not reuse refinement");
}
static void EdgeCases() {
  var p = Provider(P("sin(x)", 2, 2));
  var r = Get(p, 0);
  Check(r.Value == 0 && r.Error == 0 && r.TargetReached && r.Reliability == ReferenceReliability.Exact, "zero interval not exact");
  foreach (double target in new[] { -1d, double.NaN, double.PositiveInfinity })
    Throws<ArgumentOutOfRangeException>(() => Get(p, target));
  Throws<InvalidOperationException>(() => default(ReferenceIntegral).Refine(1, CancellationToken.None));
}
static void Cancellation() {
  var p = Provider(P("exp(x)", 0, 1));
  Get(p, 1e-6);
  using var c = new CancellationTokenSource(); c.Cancel();
  Throws<OperationCanceledException>(() => p.Get(1e-6, c.Token));
  Throws<OperationCanceledException>(() => Provider(P("sin(x)", 0, 1)).Get(1e-6, c.Token));
}
static void Precision() {
  var p = Provider(P("exp(x)", 0, 1));
  var r = Get(p, 0);
  Check(!r.TargetReached && r.Reliability != ReferenceReliability.Exact, $"zero target falsely confirmed: {r}");
  var tiny = Get(Provider(P("sin(x)", 1, Math.BitIncrement(1))), 1e-12);
  Check(!tiny.TargetReached || tiny.Error > 0 || tiny.Reliability != ReferenceReliability.Exact, "adjacent bounds falsely exact");
}
static int Field(ReferenceIntegrationSession s, string name) => (int)(typeof(ReferenceIntegrationSession)
    .GetField(name, System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance)!
    .GetValue(s)!);
static void CalculateAndNodes() {
  var p = P("exp(x)", 0, 1);
  var analysis = p.Analyze(CancellationToken.None);
  var calculated = ReferenceIntegral.Calculate(p, analysis, CancellationToken.None);
  Check(calculated.Target == p.Epsilon / 16, $"Calculate target={calculated.Target:R}");
  Oracle(calculated, Math.E - 1, 1e-7);
  var session = new ReferenceIntegrationSession(p, analysis);
  var first = session.Refine(1e-5, CancellationToken.None);
  int initial = Field(session, "evaluations");
  Check(initial == 129, $"expected 129 seed evaluations, got {initial}");
  session.Refine(1e-5, CancellationToken.None);
  Check(Field(session, "evaluations") == initial, "repeat recalculated nodes");
  var fine = session.Refine(1e-11, CancellationToken.None);
  int refined = Field(session, "evaluations");
  Check(refined > initial && (refined - initial) % 4 == 0, $"unexpected new-node count {initial} -> {refined}");
  Check(fine.Error <= first.Error, "refined error increased");
  var fresh = new ReferenceIntegrationSession(p, analysis);
  fresh.Refine(1e-11, CancellationToken.None);
  Check(Field(fresh, "evaluations") == refined, "incremental refinement did not reuse the same tree");
  Console.WriteLine($"  evaluations: seed={initial}, refined={refined}, fresh={Field(fresh, "evaluations")}");
}
static void ActualLimit() {
  var p = P("exp(x)", 0, 1);
  var s = new ReferenceIntegrationSession(p, p.Analyze(CancellationToken.None));
  var initial = s.Refine(1e-5, CancellationToken.None);
  Check(initial.TargetReached && initial.Error > 0, "invalid initial estimate");
  var flags = System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance;
  var roots = (System.Collections.IEnumerable)typeof(ReferenceIntegrationSession).GetField("roots", flags)!.GetValue(s)!;
  int maxDepth = (int)typeof(ReferenceIntegrationSession).GetField("MaxDepth", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Static)!.GetRawConstantValue()!;
  // Artificially mark all leaves as depth-limited; this does not simulate natural refinement.
  int leaves = 0;
  foreach (object root in roots) leaves += ForceLeafDepth(root, maxDepth);
  Check(leaves > 1, "expected multiple leaves in the global queue");
  int evaluations = Field(s, "evaluations"), panels = Field(s, "panelCount");
  var r = s.Refine(0, CancellationToken.None);
  Check(!r.TargetReached && r.Reliability == ReferenceReliability.CannotDetermine,
      $"exhausted depth-limited queue falsely confirmed: {r}");
  Check(Field(s, "evaluations") == evaluations && Field(s, "panelCount") == panels,
      "depth-limited leaves were split");
}
static int ForceLeafDepth(object panel, int depth) {
  var type = panel.GetType();
  var left = type.GetProperty("Left")!.GetValue(panel);
  if (left is not null) return ForceLeafDepth(left, depth) + ForceLeafDepth(type.GetProperty("Right")!.GetValue(panel)!, depth);
  type.GetField("<Depth>k__BackingField", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance)!.SetValue(panel, depth);
  return 1;
}
static void Roundoff() {
  var problem = P("1", 0, 1);
  var session = new ReferenceIntegrationSession(problem, problem.Analyze(CancellationToken.None));
  double floor = 8 * (Math.BitIncrement(1d) - 1);
  var loose = session.Refine(1e-10, CancellationToken.None);
  Oracle(loose, 1, 1e-14);
  Check(loose.Error >= floor * .99, $"roundoff missing: {loose.Error:R}, expected about {floor:R}");
  var tight = session.Refine(floor / 2, CancellationToken.None);
  Check(!tight.TargetReached, $"target below roundoff falsely reached: error={tight.Error:R}");
  Check(tight.Reliability != ReferenceReliability.Exact, "numerical session falsely exact");
  if (double.IsFinite(tight.Error)) Check(tight.Error >= floor * .99, "roundoff floor disappeared on refinement");
}
static void Discontinuities() {
  var singular = Get(Provider(P("1/x", -1, 1)), 1e-8);
  Check(!singular.TargetReached && singular.Reliability == ReferenceReliability.CannotDetermine, $"pole confirmed: {singular}");
  var endpoint = Get(Provider(P("ln(x)", 0, 1)), 1e-8);
  Check(!endpoint.TargetReached && endpoint.Reliability == ReferenceReliability.CannotDetermine, $"endpoint singularity confirmed: {endpoint}");
  var cusp = Get(Provider(P("abs(x-0.3)", 0, 1)), 1e-8);
  Oracle(cusp, .29, 2e-7);
}
static void NarrowPeak() {
  const double center = .3141592653589793, width = .0001;
  var r = Get(Provider(P("1/(1+((x-0.3141592653589793)/0.0001)^2)", 0, 1)), 1e-9);
  double expected = width * (Math.Atan((1 - center) / width) + Math.Atan(center / width));
  Oracle(r, expected, 2e-8);
  if (r.TargetReached) Check(Math.Abs(r.Value - expected) <= Math.Max(r.Error * 10, 1e-11), $"false confidence: actual={Math.Abs(r.Value - expected):R}, estimated={r.Error:R}, status={r.Reliability}");
}

static void ForcedLimits() {
  foreach (var (counter, limit) in new[] { ("evaluations", "MaxEvaluations"), ("panelCount", "MaxPanels") }) {
    var problem = P("exp(x)", 0, 1);
    var session = new ReferenceIntegrationSession(problem, problem.Analyze(CancellationToken.None));
    var initial = session.Refine(1e-5, CancellationToken.None);
    Check(initial.TargetReached && initial.Error > 0, $"{counter}: invalid initial estimate");
    var flags = System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance;
    int maximum = (int)typeof(ReferenceIntegrationSession).GetField(limit,
        System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Static)!.GetRawConstantValue()!;
    // Force the counter to its limit after seeding; this exercises the guard, not natural exhaustion.
    typeof(ReferenceIntegrationSession).GetField(counter, flags)!.SetValue(session, maximum);
    var result = session.Refine(0, CancellationToken.None);
    Check(!result.TargetReached && result.Reliability == ReferenceReliability.CannotDetermine,
        $"{counter}: exhausted limit falsely confirmed: {result}");
    Check(Field(session, counter) <= maximum, $"{counter}: exceeded limit");
    var repeated = session.Refine(0, CancellationToken.None);
    Check(!repeated.TargetReached && repeated.Reliability == ReferenceReliability.CannotDetermine,
        $"{counter}: failure was not retained");
  }
}
static void Overflow() {
  // Bypass input parsing to exercise the numerical session's own width guard.
  var wide = P("1", -double.MaxValue, double.MaxValue);
  var safe = P("1", 0, 1);
  var session = new ReferenceIntegrationSession(wide, safe.Analyze(CancellationToken.None));
  var result = session.Refine(1e-6, CancellationToken.None);
  Check(!result.TargetReached && result.Reliability == ReferenceReliability.CannotDetermine,
      $"overflowing interval falsely confirmed: {result}");
  var large = P("1e308", 0, 10);
  var largeSession = new ReferenceIntegrationSession(large, large.Analyze(CancellationToken.None));
  result = largeSession.Refine(1e-6, CancellationToken.None);
  Check(!result.TargetReached && result.Reliability == ReferenceReliability.CannotDetermine,
      $"overflowing integral falsely confirmed: {result}");
}
static void SharedReference() {
  var problem = P("exp(x)", 0, 1);
  var provider = new ReferenceIntegralProvider(problem, problem.Analyze(CancellationToken.None));
  var snapshot = provider.Get(1e-5, CancellationToken.None);
  int version = provider.Version;
  Check(snapshot.TargetReached && snapshot.Reliability != ReferenceReliability.Unavailable, "missing reference");
  var repeated = provider.Get(1e-5, CancellationToken.None);
  Check(provider.Version == version && repeated.Equals(snapshot), "same target recomputed reference");
  var refined = provider.Get(1e-11, CancellationToken.None);
  Check(provider.Version > version, "tighter target did not refine reference");
  Oracle(refined, Math.E - 1, 1e-10);
  Check(refined.Error <= snapshot.Error, "refinement increased error");
}
static void EndpointSingularities() {
  foreach (var (formula, expected) in new[] {
      ("x^(1/4)", 4d / 5), ("(1-x)^(1/3)", 3d / 4) }) {
    var result = Get(Provider(P(formula, 0, 1)), 1e-8);
    Oracle(result, expected, 2e-7);
    Check(result.TargetReached, $"{formula}: target not reached: {result}");
  }
  foreach (var (formula, expected) in new[] {
      ("ln(x)", -1d), ("1/sqrt(x)", 2d), ("1/sqrt(1-x)", 2d) }) {
    var result = Get(Provider(P(formula, 0, 1)), 1e-8);
    if (result.TargetReached) Oracle(result, expected, 2e-7);
    else Check(result.Reliability == ReferenceReliability.CannotDetermine,
        $"{formula}: unconfirmed singularity has misleading status {result.Reliability}");
  }
}

static void GlobalError() {
  var problem = P("sqrt(x)", 0, 1);
  var session = new ReferenceIntegrationSession(problem, problem.Analyze(CancellationToken.None));
  var initial = session.Refine(1, CancellationToken.None);
  var flags = System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance;
  var roots = ((System.Collections.IEnumerable)typeof(ReferenceIntegrationSession).GetField("roots", flags)!.GetValue(session)!).Cast<object>().ToArray();
  double sum = roots.Sum(PanelError);
  Check(Math.Abs(initial.Error - sum) <= sum * 1e-14, "initial global error does not sum panel contributions");
  var worst = roots.MaxBy(p => (double)p.GetType().GetProperty("Error")!.GetValue(p)!)!;
  double target = initial.Error * .99;
  var refined = session.Refine(target, CancellationToken.None);
  Check(refined.TargetReached, "global target not reached");
  Check(worst.GetType().GetProperty("Left")!.GetValue(worst) is not null, "largest error panel not refined");
  sum = roots.Sum(PanelError);
  Check(Math.Abs(refined.Error - sum) <= sum * 1e-13, $"leaf error sum differs: {refined.Error:R} vs {sum:R}");
  Check(refined.Error <= target, "summed error exceeds target");
}

static double PanelError(object panel) {
  var type = panel.GetType();
  var left = type.GetProperty("Left")!.GetValue(panel);
  if (left is not null) return PanelError(left) + PanelError(type.GetProperty("Right")!.GetValue(panel)!);
  return (double)type.GetProperty("Error")!.GetValue(panel)! + (double)type.GetProperty("Roundoff")!.GetValue(panel)!;
}
