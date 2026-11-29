using IntegralLab;

var tests = new (string Name, Action Run)[] {
  ("rational nodes and limits", Nodes),
  ("non-finite and throwing values", InvalidValues),
  ("integral keys and limits", IntegralLimits),
  ("reuse across grids and methods", Reuse),
  ("isolation and changed inputs", Isolation),
  ("cancellation on cached result", Cancellation)
};
int failures = 0;
foreach (var (name, run) in tests) {
  try { run(); Console.WriteLine($"PASS {name}"); }
  catch (Exception e) { failures++; Console.Error.WriteLine($"FAIL {name}: {e}"); }
}
return failures == 0 ? 0 : 1;

static void Check(bool condition, string message) {
  if (!condition) throw new Exception(message);
}
static void Throws<T>(Action action) where T : Exception {
  try { action(); } catch (T) { return; }
  throw new Exception($"Expected {typeof(T).Name}");
}
static void Nodes() {
  int calls = 0;
  var cache = new FunctionValueCache(x => { calls++; return x * x; }, 0, 1, 2);
  Check(cache.ValueAt(1, 2, .5) == .25, "first value");
  Check(cache.ValueAt(2, 4, .5) == .25 && calls == 1, "equivalent fractions");
  cache.ValueAt(0, 5, 0); cache.ValueAt(0, 1, 0);
  cache.ValueAt(1, 1, 1); cache.ValueAt(1, 1, 1);
  Check(calls == 4, "capacity and endpoint normalization");
  Throws<ArgumentOutOfRangeException>(() => cache.ValueAt(1, 0, 0));
  Throws<ArgumentOutOfRangeException>(() => cache.ValueAt(-1, 2, 0));
  Throws<ArgumentOutOfRangeException>(() => cache.ValueAt(3, 2, 0));
  Throws<ArgumentException>(() => new FunctionValueCache(x => x, 0, 1, -1));
  int zeroCalls = 0;
  var zero = new FunctionValueCache(x => { zeroCalls++; return x; }, 0, 1, 0);
  zero.ValueAt(1, 2, .5); zero.ValueAt(1, 2, .5);
  Check(zeroCalls == 2, "zero capacity");
  int closeCalls = 0;
  var close = new FunctionValueCache(x => { closeCalls++; return x; }, 0, 1, 4);
  close.ValueAt(1, 2, .5);
  close.ValueAt(2, 4, Math.BitIncrement(.5));
  Check(closeCalls == 1, "same rational node with different representations");
  close.ValueAt(500000000000000001, 1000000000000000000, .5);
  Check(closeCalls == 2, "distinct rational nodes with identical double coordinate");
}
static void InvalidValues() {
  int calls = 0;
  var cache = new FunctionValueCache(x => { calls++; return calls == 1 ? double.NaN : 7; }, 0, 1, 1);
  Check(double.IsNaN(cache.ValueAt(1, 2, .5)), "NaN returned");
  Check(cache.ValueAt(1, 2, .5) == 7 && cache.ValueAt(1, 2, .5) == 7 && calls == 2, "NaN not stored");
  int throws = 0;
  var throwing = new FunctionValueCache(x => { if (++throws == 1) throw new InvalidOperationException(); return x; }, 0, 1, 1);
  Throws<InvalidOperationException>(() => throwing.ValueAt(1, 2, .5));
  Check(throwing.ValueAt(1, 2, .5) == .5 && throws == 2, "exception not stored");
}
static void IntegralLimits() {
  Func<double, double> f = x => x;
  var cache = new IntegrationCache(f, 0, 1, 1, 0);
  var first = new IntegrationSum(1, 2);
  cache.Store(Method.Trapezoid, 2, first);
  cache.Store(Method.Trapezoid, 2, new(3, 4));
  cache.Store(Method.Simpson, 2, new(5, 6));
  Check(cache.TryGet(Method.Trapezoid, 2, out var got) && got == first, "first result preserved");
  Check(!cache.TryGet(Method.Simpson, 2, out _) && !cache.TryGet(Method.Trapezoid, 4, out _), "keys and capacity");
  var zero = new IntegrationCache(f, 0, 1, 0, 0);
  zero.Store(Method.Trapezoid, 2, first);
  Check(!zero.TryGet(Method.Trapezoid, 2, out _), "zero integral capacity");
  Throws<ArgumentOutOfRangeException>(() => new IntegrationCache(f, 0, 1, -1));
}
static void Reuse() {
  int calls = 0;
  Func<double, double> f = x => { calls++; return x * x + 1; };
  var cache = new IntegrationCache(f, 0, 1);
  var a = MathematicalIntegrator.Integrate(f, 0, 1, 2, Method.Trapezoid, cache);
  Check(calls == 3, "three initial nodes");
  Check(MathematicalIntegrator.Integrate(f, 0, 1, 2, Method.Trapezoid, cache) == a && calls == 3, "integral hit");
  var b = MathematicalIntegrator.Integrate(f, 0, 1, 4, Method.Trapezoid, cache);
  Check(calls == 5, "two new nodes after refinement");
  var c = MathematicalIntegrator.Integrate(f, 0, 1, 2, Method.Midpoint, cache);
  Check(calls == 5, "midpoints reused as refined nodes");
  var d = MathematicalIntegrator.Integrate(f, 0, 1, 4, Method.Simpson, cache);
  Check(calls == 5, "shared nodes across methods");
  foreach (var (n, method, result) in new[] { (2, Method.Trapezoid, a), (4, Method.Trapezoid, b), (2, Method.Midpoint, c), (4, Method.Simpson, d) }) {
    var expected = MathematicalIntegrator.Integrate(x => x * x + 1, 0, 1, n, method);
    Check(Math.Abs(expected.Value - result.Value) < 1e-14 && Math.Abs(expected.Magnitude - result.Magnitude) < 1e-14, "cached result differs");
  }
}
static void Isolation() {
  int calls = 0;
  Func<double, double> f = x => { calls++; return x; };
  Func<double, double> other = x => 2 * x;
  var cache = new IntegrationCache(f, 0, 1);
  MathematicalIntegrator.Integrate(f, 0, 1, 2, Method.Trapezoid, cache);
  Throws<InputException>(() => MathematicalIntegrator.Integrate(other, 0, 1, 2, Method.Trapezoid, cache));
  Throws<InputException>(() => MathematicalIntegrator.Integrate(f, 0, 2, 2, Method.Trapezoid, cache));
  Throws<InputException>(() => MathematicalIntegrator.Integrate(f, 1, 0, 2, Method.Trapezoid, cache));
  var fresh = new IntegrationCache(f, 0, 1);
  MathematicalIntegrator.Integrate(f, 0, 1, 2, Method.Trapezoid, fresh);
  Check(calls == 6, "new cache resets nodes and results");
  var changed = new IntegrationCache(other, 0, 2);
  var result = MathematicalIntegrator.Integrate(other, 0, 2, 2, Method.Trapezoid, changed);
  Check(result.Value == 4, "changed function and bounds");
}
static void Cancellation() {
  Func<double, double> f = x => x;
  var cache = new IntegrationCache(f, 0, 1);
  MathematicalIntegrator.Integrate(f, 0, 1, 2, Method.Trapezoid, cache);
  using var cts = new CancellationTokenSource(); cts.Cancel();
  Throws<OperationCanceledException>(() => MathematicalIntegrator.Integrate(f, 0, 1, 2, Method.Trapezoid, cache, cts.Token));
}
