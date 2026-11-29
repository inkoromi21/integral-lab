using IntegralLab;

var tests = new (string Name, Action Run)[] {
  ("polynomial bounds and reverse orientation", Polynomial),
  ("exact method includes roundoff", ExactMethod),
  ("coincident bounds and cancellation", Coincident),
  ("invalid arguments", Invalid),
  ("Runge orders and independent oracle", Runge),
  ("roundoff-limited Runge", RungeRoundoff),
  ("no reference cannot confirm numerical result", NoReference),
  ("reference bounds and reversed orientation", ReferenceBounds),
  ("suspect and missing references", SuspectReference),
  ("grid limit leaves original calculation available", GridLimit),
  ("established monotonic and curvature brackets", Brackets),
  ("unconfirmed or invalid shape properties do not grant bounds", ShapeCertainty),
  ("conflicting numerical reference is refined", ConflictRefinement),
  ("conflicting non-refinable reference remains uncertain", ConflictNoRefinement),
  ("low observed order and inconsistent refinements", ObservedOrder),
  ("coincident grid values do not imply accuracy", AliasedGrids),
  ("provider snapshots and decision versions", ProviderTests.Run),
  ("lazy provider and complete result", LazyProvider),
  ("Simpson identity enclosure and reuse", SimpsonIdentity),
  ("unsupported expressions do not grant bounds", UnsupportedBounds)
};
int failures = 0;
foreach (var (name, run) in tests) {
  try { run(); Console.WriteLine($"PASS {name}"); }
  catch (Exception e) { failures++; Console.Error.WriteLine($"FAIL {name}: {e}"); }
}
Console.WriteLine($"{tests.Length - failures}/{tests.Length} passed");
return failures == 0 ? 0 : 1;

static void Check(bool condition, string message) { if (!condition) throw new Exception(message); }
static void Throws<T>(Action action) where T : Exception {
  try { action(); } catch (T) { return; }
  throw new Exception($"Expected {typeof(T).Name}");
}
static Problem P(string expression, double a = 0, double b = 1) =>
    new(FunctionAnalyzer.Compile(expression), a, b, 1e-6);
static AccuracyResult Eval(Problem p, Method method, int n, double epsilon, ReferenceIntegral? reference = null,
    int maxGridPanels = 131072, CancellationToken cancellation = default) =>
    AccuracyController.Evaluate(p.ValueAt, p.A, p.B, p.Analyze(CancellationToken.None), method, n,
        epsilon, reference, cancellation: cancellation, maxGridPanels: maxGridPanels);
static ReferenceIntegral Ref(double value, double error, ReferenceReliability reliability, bool reached = true) =>
    new(value, error, error, reached, reliability, null);

static void Polynomial() {
  foreach (var (a, b, exact) in new[] { (0d, 1d, 1d / 3), (1d, 0d, -1d / 3) }) {
    var p = P("x^2", a, b);
    var r = Eval(p, Method.Trapezoid, 2, .01);
    double error = Math.Abs(r.Value - exact);
    Check(r.ControlMethod == AccuracyControlMethod.AnalyticIntegral && r.Reliability == AccuracyReliability.ConfirmedBounds, $"{r}");
    Check(r.Decision == AccuracyDecision.NotAchieved && r.ErrorLowerBound <= error && r.ErrorUpperBound >= error, $"{r}, actual={error:R}");
    var loose = Eval(p, Method.Trapezoid, 2, .1);
    Check(loose.Decision == AccuracyDecision.Achieved, $"{loose}");
    var boundary = Eval(p, Method.Trapezoid, 2, error);
    Check(boundary.Decision == AccuracyDecision.CannotDetermine, $"boundary: {boundary}");
  }
}
static void ExactMethod() {
  var r = Eval(P("x^3+2*x+1"), Method.Simpson, 2, 1e-10);
  Check(r.ControlMethod == AccuracyControlMethod.ExactMethod && r.Decision == AccuracyDecision.Achieved, $"{r}");
  Check(r.ErrorUpperBound > 0 && r.ErrorLowerBound >= 0, $"roundoff omitted: {r}");
  var tight = Eval(P("x^3+2*x+1"), Method.Simpson, 2, double.Epsilon);
  Check(tight.Decision != AccuracyDecision.Achieved, $"roundoff falsely confirmed: {tight}");
}
static void Coincident() {
  var p = P("sin(x)", 2, 2);
  var analysis = p.Analyze(CancellationToken.None);
  var r = AccuracyController.Evaluate(_ => throw new Exception("function evaluated"), 2, 2, analysis, Method.Midpoint, 2, 1e-6);
  Check(r.Value == 0 && r.ErrorUpperBound == 0 && r.Decision == AccuracyDecision.Achieved, $"{r}");
  using var c = new CancellationTokenSource(); c.Cancel();
  Throws<OperationCanceledException>(() => AccuracyController.Evaluate(p.ValueAt, 2, 2, analysis, Method.Midpoint, 2, 1e-6, cancellation: c.Token));
}
static void Invalid() {
  var p = P("sin(x)"); var a = p.Analyze(CancellationToken.None);
  foreach (double epsilon in new[] { 0d, -1d, double.NaN, double.PositiveInfinity })
    Throws<InputException>(() => AccuracyController.Evaluate(p.ValueAt, 0, 1, a, Method.Midpoint, 4, epsilon));
  Throws<InputException>(() => AccuracyController.Evaluate(p.ValueAt, 0, 2, a, Method.Midpoint, 4, 1e-3));
  Throws<InputException>(() => AccuracyController.Evaluate(p.ValueAt, 0, 1, a, Method.Simpson, 3, 1e-3));
  Throws<InputException>(() => AccuracyController.Evaluate(_ => double.NaN, 0, 1, a, Method.Midpoint, 4, 1e-3));
}
static void Runge() {
  var p = P("exp(x)");
  foreach (var (method, order) in new[] { (Method.LeftRectangle, 1), (Method.RightRectangle, 1), (Method.Midpoint, 2), (Method.Trapezoid, 2), (Method.Simpson, 4) }) {
    var r = AccuracyController.EstimateRunge(p.ValueAt, 0, 1, method, 16, 1000);
    double actual = Math.Abs(r.Current.Value - (Math.E - 1));
    Check(r.Order == order && r.Consistency == RungeConsistency.Consistent && r.ObservedOrderStatus == ObservedOrderStatus.Compatible, $"{method}: {r}");
    Check(Math.Abs(r.Maximum - actual) < actual * .1, $"{method}: estimated {r.Maximum:R}, actual {actual:R}");
  }
}
static void RungeRoundoff() {
  var r = AccuracyController.EstimateRunge(_ => 1, 0, 1, Method.Trapezoid, 8, 100);
  Check(r.Consistency == RungeConsistency.RoundoffLimited && r.ObservedOrderStatus == ObservedOrderStatus.Unavailable, $"{r}");
}
static void NoReference() {
  var r = Eval(P("sin(x)"), Method.Trapezoid, 8, 1e-8);
  Check(r.Decision == AccuracyDecision.CannotDetermine && r.Runge is not null && r.Reason is not null, $"{r}");
}
static void ReferenceBounds() {
  foreach (var (a, b, exact) in new[] { (0d, 1d, Math.E - 1), (1d, 0d, 1 - Math.E) }) {
    var p = P("exp(x)", a, b);
    var r = Eval(p, Method.Trapezoid, 4, 1e-5, Ref(Math.E - 1, 1e-12, ReferenceReliability.Exact));
    double error = Math.Abs(r.Value - exact);
    Check(r.ControlMethod == AccuracyControlMethod.ReferenceIntegral && r.Decision == AccuracyDecision.NotAchieved, $"{r}");
    Check(r.ErrorLowerBound <= error && r.ErrorUpperBound >= error, $"{r}, actual={error:R}");
    var close = Eval(p, Method.Trapezoid, 4, error, Ref(Math.E - 1, 1e-8, ReferenceReliability.Exact));
    Check(close.Decision == AccuracyDecision.CannotDetermine, $"overlapping bounds: {close}");
  }
}
static void SuspectReference() {
  var p = P("sin(x)");
  foreach (var reference in new[] { Ref(1 - Math.Cos(1), 1e-10, ReferenceReliability.Suspect), Ref(0, 1, ReferenceReliability.CannotDetermine), Ref(0, 1, ReferenceReliability.NumericalEstimate, false) }) {
    var r = Eval(p, Method.Trapezoid, 8, 1e-8, reference);
    Check(r.Decision == AccuracyDecision.CannotDetermine, $"{reference}: {r}");
  }
}
static void GridLimit() {
  var r = Eval(P("sin(x)"), Method.Trapezoid, 8, 1e-8, maxGridPanels: 8);
  Check(r.Decision == AccuracyDecision.CannotDetermine && r.Runge is null && r.Reason is not null && double.IsFinite(r.Value), $"{r}");
}

// Inject mathematically valid properties to exercise each bracket independently of analyzer heuristics.
static FunctionAnalysis Shape(Problem p, ShapeProperty<Monotonicity> monotonicity,
    ShapeProperty<Curvature> curvature) => p.Analyze(CancellationToken.None) with {
      Shape = new(monotonicity, curvature)
    };
static AccuracyResult WithAnalysis(Problem p, FunctionAnalysis analysis, double epsilon,
    ReferenceIntegral? reference = null) => AccuracyController.Evaluate(p.ValueAt, p.A, p.B,
        analysis, Method.Trapezoid, 8, epsilon, reference);
static void Brackets() {
  foreach (var (expression, exact) in new[] { ("1/(1+x)", Math.Log(2)), ("-1/(1+x)", -Math.Log(2)) }) {
    foreach (bool reverse in new[] { false, true }) {
      var p = P(expression, reverse ? 1 : 0, reverse ? 0 : 1);
      bool positive = expression == "1/(1+x)";
      var mono = new ShapeProperty<Monotonicity>(positive ? Monotonicity.Decreasing : Monotonicity.Increasing, AnalysisCertainty.Established);
      var curve = new ShapeProperty<Curvature>(positive ? Curvature.Convex : Curvature.Concave, AnalysisCertainty.Established);
      foreach (bool useMono in new[] { true, false }) {
        var shape = Shape(p, useMono ? mono : FunctionShape.Unknown.Monotonicity,
            useMono ? FunctionShape.Unknown.Curvature : curve);
        var r = WithAnalysis(p, shape, .3);
        double actual = Math.Abs(r.Value - (reverse ? -exact : exact));
        var expectedMethod = useMono ? AccuracyControlMethod.MonotonicBracket : AccuracyControlMethod.CurvatureBracket;
        Check(r.ControlMethod == expectedMethod && r.Reliability == AccuracyReliability.ConfirmedBounds
            && r.Decision == AccuracyDecision.Achieved && r.ErrorLowerBound <= actual && r.ErrorUpperBound >= actual,
            $"{expression}, reverse={reverse}, mono={useMono}: {r}, actual={actual:R}");
        var wide = WithAnalysis(p, shape, 1e-12);
        Check(wide.Decision == AccuracyDecision.CannotDetermine && wide.ErrorUpperBound > 1e-12,
            $"wide bracket must not prove failure: {wide}");
      }
    }
  }
}
static void ShapeCertainty() {
  var p = P("exp(x)");
  foreach (var certainty in new AnalysisCertainty?[] { null, AnalysisCertainty.Suspected }) {
    var a = Shape(p, new(Monotonicity.Increasing, certainty), new(Curvature.Convex, certainty));
    var r = WithAnalysis(p, a, .3);
    Check(r.Decision == AccuracyDecision.CannotDetermine && !r.UsedMethods.Contains(AccuracyControlMethod.MonotonicBracket)
        && !r.UsedMethods.Contains(AccuracyControlMethod.CurvatureBracket), $"certainty={certainty}: {r}");
  }
  var changing = Shape(p, new(Monotonicity.NonMonotonic, AnalysisCertainty.Established),
      new(Curvature.Changing, AnalysisCertainty.Established));
  var result = WithAnalysis(p, changing, .3);
  Check(result.Decision == AccuracyDecision.CannotDetermine && result.ErrorUpperBound is null, $"{result}");
}
static void ConflictNoRefinement() {
  var p = P("exp(x)"); var analysis = Shape(p, FunctionShape.Unknown.Monotonicity, FunctionShape.Unknown.Curvature);
  var sum = MathematicalIntegrator.Integrate(p.ValueAt, 0, 1, 8, Method.Trapezoid);
  var fake = Ref(sum.Value, 1e-10, ReferenceReliability.NumericalEstimate);
  var r = WithAnalysis(p, analysis, 1e-5, fake);
  Check(r.Runge?.Consistency == RungeConsistency.Consistent && r.Runge.Maximum > 1e-5
      && r.ReferenceComparison?.Decision == AccuracyDecision.Achieved
      && r.Decision == AccuracyDecision.CannotDetermine && r.Reason is not null, $"{r}");
}
static void ConflictRefinement() {
  var p = P("exp(x)"); var analysis = Shape(p, FunctionShape.Unknown.Monotonicity, FunctionShape.Unknown.Curvature);
  var session = new ReferenceIntegrationSession(p, analysis);
  var seed = session.Refine(1e-5, CancellationToken.None);
  Check(seed.TargetReached && seed.CanRefine, $"invalid seed: {seed}");
  var sum = MathematicalIntegrator.Integrate(p.ValueAt, 0, 1, 8, Method.Trapezoid);
  // Deliberately inconsistent snapshot exercises the conflict path; the attached session computes the real function.
  var fake = new ReferenceIntegral(sum.Value, 1e-6, 1e-5, true, ReferenceReliability.NumericalEstimate, session);
  var r = WithAnalysis(p, analysis, 1e-5, fake);
  Check(r.Runge is not null && r.ReferenceComparison is not null
      && r.ReferenceComparison.Decision == AccuracyDecision.NotAchieved
      && r.Decision == AccuracyDecision.NotAchieved, $"refinement did not resolve conflict: {r}");
}
static void ObservedOrder() {
  var low = AccuracyController.EstimateRunge(x => Math.Pow(x, .25), 0, 1, Method.Trapezoid, 32, 1000);
  Check(low.ObservedOrderStatus == ObservedOrderStatus.BelowExpected && low.ObservedOrder is > 1 and < 1.5, $"{low}");
  var inconsistent = AccuracyController.EstimateRunge(x => Math.Cos(32 * Math.PI * x) - Math.Cos(22 * Math.PI * x),
      0, 1, Method.Trapezoid, 8, 1000);
  Check(inconsistent.Consistency == RungeConsistency.Inconsistent
      && inconsistent.ObservedOrderStatus == ObservedOrderStatus.Unavailable, $"{inconsistent}");
}
static void LazyProvider() {
  var p = P("x^2"); var analysis = p.Analyze(CancellationToken.None);
  var provider = new ReferenceIntegralProvider(p, analysis);
  var r = AccuracyController.EvaluateWithProvider(p.ValueAt, 0, 1, analysis, Method.Simpson, 2, 1e-5, provider, 1e-8);
  Check(provider.Version == 0 && r.ReferenceVersion is null && r.IsCurrent && r.Reason is not null
      && r.UsedMethods.Contains(AccuracyControlMethod.ExactMethod), $"{r}");
  provider.Get(1e-8, CancellationToken.None);
  Check(r.IsCurrent && r.Decision == AccuracyDecision.Achieved, "analytic result must not depend on snapshot");
  var other = P("x^3");
  Throws<InputException>(() => AccuracyController.EvaluateWithProvider(other.ValueAt, 0, 1,
      other.Analyze(CancellationToken.None), Method.Simpson, 2, 1e-5, provider, 1e-8));
}
static void SimpsonIdentity() {
  foreach (bool reverse in new[] { false, true }) {
    var p = P("1/(1+x)", reverse ? 1 : 0, reverse ? 0 : 1);
    var analysis = Shape(p, FunctionShape.Unknown.Monotonicity,
        new(Curvature.Convex, AnalysisCertainty.Established));
    var cache = new IntegrationCache(p.ValueAt, p.A, p.B);
    var r = AccuracyController.Evaluate(p.ValueAt, p.A, p.B, analysis, Method.Simpson, 16, .1, cache: cache);
    Check(r.ControlMethod == AccuracyControlMethod.CurvatureBracket && r.SimpsonQuadratureEnclosure is not null
        && r.Reason is not null, $"{r}");
    var s = r.SimpsonQuadratureEnclosure!.Value;
    double exactSimpson = (reverse ? -1 : 1) * (1 + .5 +
        Enumerable.Range(1, 15).Sum(i => (i % 2 == 0 ? 2d : 4d) / (1 + i / 16d))) / 48d;
    Check(s.lower <= exactSimpson && exactSimpson <= s.upper, $"{s} vs {exactSimpson:R}");
    Check(cache.TryGetEnclosures(p.Formula, 8, out _), "quadrature enclosures not cached");
    var again = AccuracyController.Evaluate(p.ValueAt, p.A, p.B, analysis, Method.Simpson, 16, .1, cache: cache);
    Check(again.SimpsonQuadratureEnclosure == r.SimpsonQuadratureEnclosure, "cached result differs");
  }
}
static void UnsupportedBounds() {
  var p = P("exp(x)");
  var shape = Shape(p, new(Monotonicity.Increasing, AnalysisCertainty.Established),
      new(Curvature.Convex, AnalysisCertainty.Established));
  var r = WithAnalysis(p, shape, 1);
  Check(r.Decision == AccuracyDecision.CannotDetermine && r.Reliability != AccuracyReliability.ConfirmedBounds
      && r.Reason is not null, $"unsupported enclosure: {r}");
}
static void AliasedGrids() {
  // n=8, m=11, 2n=16 all sample cos(2π·176x) at integer periods.
  var p = P("cos(352*pi*x)");
  var analysis = Shape(p, FunctionShape.Unknown.Monotonicity, FunctionShape.Unknown.Curvature);
  var r = WithAnalysis(p, analysis, .01);
  Check(r.Runge is not null && r.Runge.Consistency == RungeConsistency.RoundoffLimited, $"{r}");
  Check(Math.Abs(r.Value) > .9 && r.Decision == AccuracyDecision.CannotDetermine,
      $"coincident samples hid true error near 1: {r}");
}
