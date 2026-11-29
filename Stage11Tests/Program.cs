using IntegralLab;
using System.Diagnostics;

int groups = 0, checks = 0, failed = 0;
void Check(bool condition, string message) { checks++; if (!condition) throw new Exception(message); }
void Test(string name, Action action) { groups++; try { action(); Console.WriteLine($"PASS {name}"); } catch (Exception e) { failed++; Console.WriteLine($"FAIL {name}: {e}"); } }
Problem P(string f, double a, double b, double epsilon) => new(FunctionAnalyzer.Compile(f), a, b, epsilon);

Test("five methods: direct formulas, convergence and orientation", () => {
  foreach (Method m in Enum.GetValues<Method>()) {
    int n = 8; double exact = .2;
    double Q(int k, double a, double b) => MathematicalIntegrator.Integrate(x => x*x*x*x, a, b, k, m).Value;
    double e1 = Math.Abs(Q(n,0,1)-exact), e2 = Math.Abs(Q(2*n,0,1)-exact);
    int order = m is Method.LeftRectangle or Method.RightRectangle ? 1 : m == Method.Simpson ? 4 : 2;
    Check(Math.Abs(e1/e2-Math.Pow(2,order)) < (order == 1 ? .3 : .12), $"{m} ratio {e1/e2}");
    Check(Math.Abs(Q(n,1,0)+Q(n,0,1)) < (m is Method.LeftRectangle or Method.RightRectangle ? .13 : 1e-14), $"{m} reverse");
    Check(MathematicalIntegrator.Integrate(x => -2, -1, 2, n, m).Value == -6, $"{m} constant");
    Check(MathematicalIntegrator.Integrate(x => x, 1, 1, n, m).Value == 0, $"{m} zero span");
  }
});
Test("parse, precedence, functions and invalid input", () => {
  foreach (var (s, x, expected) in new[] { ("2+3*4",0d,14d), ("(2+3)*4",0d,20d), ("sin(x)+cos(x)",0d,1d), ("ln(exp(x))+sqrt(4)",1d,3d), ("x^3",2d,8d) })
    Check(Math.Abs(FunctionAnalyzer.Compile(s).evaluate(x)-expected)<1e-12,s);
  foreach (string s in new[] { "(", "x+", "unknown(x)" }) { bool rejected=false; try { FunctionAnalyzer.Compile(s); } catch (InputException) { rejected=true; } Check(rejected,$"accepted {s}"); }
  var comma = Problem.Parse("x", "-1,5", "2.5", "0,01"); Check(comma.A == -1.5 && comma.B == 2.5 && comma.Epsilon == .01,"decimal parsing");
  bool wide=false; try { Problem.Parse("1","-1e308","1e308",".1"); } catch (InputException) { wide=true; } Check(wide,"overflow width");
  using var c = new CancellationTokenSource(); c.Cancel(); bool cancelled=false; try { P("x",0,1,.1).Analyze(c.Token); } catch (OperationCanceledException) { cancelled=true; } Check(cancelled,"analysis cancellation");
});
Test("35 reference cases and shared CalculationRun", () => {
  var cases = new[] { ("x",-2d,3d,3,2.5), ("x^2",0d,2d,1,8d/3), ("x^2-1",-2d,2d,2,4d/3), ("x-2",0d,4d,0,0d), ("-2",-1d,2d,3,-6d), ("x^4",0d,1d,4,.2), ("sin(x)",0d,6d,3,1-Math.Cos(6)) };
  int selected=0, accurate=0, stale=0; var sw=Stopwatch.StartNew(); long before=GC.GetTotalMemory(true);
  foreach(var (formula,a,b,k,exact) in cases) {
    double eps=.5*Math.Pow(10,-k); var p=P(formula,a,b,eps); var analysis=p.Analyze(default); var ctx=new CalculationContext(p,analysis,eps/16,default);
    var results=new CalculationRun(ctx).Calculate(Enum.GetValues<Method>(),default).Methods;
    Check(results.Length == 5,formula+" methods");
    foreach(var r in results) {
      var t=r.Selected; if(t is not null) { selected++; if(Math.Abs(t.Value-exact)<=eps) accurate++; }
      Console.WriteLine($"CASE {formula} {r.Method} n={t?.Panels} value={t?.Value:R} error={(t is null ? double.NaN : Math.Abs(t.Value-exact)):R} epsilon={eps:R} status={r.Status} reliability={r.AccuracyReliability} current={t?.Accuracy?.IsCurrent}");
      if (t is null) Console.WriteLine("  HISTORY " + string.Join(", ", r.History.Select(x => $"{x.Panels}:{x.Accuracy?.Decision}/v{x.Accuracy?.ReferenceVersion}/current={x.Accuracy?.IsCurrent}")));
      if (t is not null) Check(Math.Abs(t.Value-exact)<=eps, $"{formula} {r.Method}: false numerical success");
      if (r.History.Any(x => x.Accuracy?.IsCurrent == false)) stale++;
    }
  }
  Console.WriteLine($"SUMMARY selected={selected} accurate={accurate}/35 stale_methods={stale} elapsed_ms={sw.ElapsedMilliseconds} managed_delta_bytes={GC.GetTotalMemory(false)-before} peak_working_set_bytes={Process.GetCurrentProcess().PeakWorkingSet64}");
  Check(selected == 35 && stale == 0, $"incomplete results: selected={selected}, stale={stale}");
});
Test("shared run in reversed method order", () => {
  foreach (var formula in new[] { "x^4", "sin(x)" }) {
    var p=P(formula,0,1,5e-5); double exact=formula == "x^4" ? .2 : 1-Math.Cos(1);
    foreach (var methods in new[] { Enum.GetValues<Method>(), Enum.GetValues<Method>().Reverse().ToArray() }) {
      var ctx=new CalculationContext(p,p.Analyze(default),p.Epsilon/16,default);
      foreach(var r in new CalculationRun(ctx).Calculate(methods,default).Methods) {
        Check(r.Selected is not null && Math.Abs(r.Selected.Value-exact)<=p.Epsilon,$"{formula} {r.Method} in order {methods[0]}");
        Check(r.History.All(t=>t.Accuracy?.IsCurrent != false),$"stale {formula} {r.Method}");
      }
    }
  }
});
Test("nonmonotonic n=2 diagnosis", () => {
  var p=P("x^4-1.95*x^2",0,1,.00045); var r=PartitionSearch.Search(p,Method.Trapezoid,p.Analyze(default),default);
  foreach(var t in r.History) Console.WriteLine($"DIAG n={t.Panels} value={t.Value:R} decision={t.Accuracy?.Decision} runge={t.Accuracy?.Runge?.Consistency}/{t.Accuracy?.Runge?.ObservedOrderStatus} compare={t.Accuracy?.ReferenceComparison?.Decision} reason={t.Accuracy?.Reason}");
  var two=r.History.Single(x=>x.Panels==2); Check(Math.Abs(two.Value+.45)<1e-14,"oracle n=2"); Check(two.Accuracy!.Decision==AccuracyDecision.CannotDetermine,"expected uncertainty"); Check(!r.MinimumConfirmed,"false minimum");
});
Console.WriteLine($"RESULT groups={groups} passed={groups-failed} failed={failed} checks_executed={checks} skips=0");
return failed == 0 ? 0 : 1;
