namespace IntegralLab;

internal enum ReferenceFailureKind { None, ResourceLimit, NumericalOrFunction }

internal enum ReferenceReliability {
  Unavailable,
  NumericalEstimate,
  Suspect,
  CannotDetermine,
  Exact
}

/// <summary>Independent numerical estimate on an adaptive, nonuniform grid.</summary>
internal readonly record struct ReferenceIntegral {
  public double Value { get; }
  public double Error { get; }
  public double Target { get; }
  public bool TargetReached { get; }
  public ReferenceReliability Reliability { get; }
  internal ReferenceFailureKind FailureKind { get; init; }
  private ReferenceIntegrationSession? Session { get; }
  internal bool CanRefine => Session is not null;

  internal ReferenceIntegral(double value, double error, double target, bool targetReached,
      ReferenceReliability reliability, ReferenceIntegrationSession? session) {
    Value = value;
    Error = error;
    Target = target;
    TargetReached = targetReached;
    Reliability = reliability;
    Session = session;
  }

  public static ReferenceIntegral Calculate(Problem problem, FunctionAnalysis analysis, CancellationToken cancellation) =>
      new ReferenceIntegrationSession(problem, analysis).Refine(problem.Epsilon / 16, cancellation);

  public ReferenceIntegral Refine(double target, CancellationToken cancellation) {
    if (Session is null) {
      throw new InvalidOperationException("Контрольный интеграл не инициализирован.");
    }
    return Session.Refine(target, cancellation);
  }
}

internal sealed class ReferenceIntegrationSession {
  private const int SeedPanels = 32;
  private readonly Problem problem;
  private readonly FunctionAnalysis analysis;
  private readonly Func<double, double> function;
  private readonly CalculationLimits limits;
  private readonly List<Panel> roots = new();
  private int evaluations;
  private int panelCount;
  private bool initialized;
  private bool failed;

  public ReferenceIntegrationSession(Problem problem, FunctionAnalysis analysis,
      Func<double, double>? function = null, CalculationLimits? limits = null) {
    this.problem = problem;
    this.analysis = analysis;
    this.function = function ?? problem.ValueAt;
    this.limits = limits ?? CalculationLimits.Default;
  }

  public ReferenceIntegral Refine(double target, CancellationToken cancellation) {
    if (!double.IsFinite(target) || target < 0) {
      throw new ArgumentOutOfRangeException(nameof(target));
    }
    cancellation.ThrowIfCancellationRequested();
    if (problem.Left == problem.Right) {
      return new(0, 0, target, true, ReferenceReliability.Exact, this);
    }
    if (failed || analysis.HasErrors) {
      return Failure(target);
    }
    try {
      return RefineCore(target, cancellation);
    } catch (ReferenceFailureException error) {
      failed = true;
      return Failure(target) with { FailureKind = error.Kind };
    } catch (InputException) {
      failed = true;
      return Failure(target);
    }
  }

  private ReferenceIntegral Failure(double target) =>
      new ReferenceIntegral(double.NaN, double.NaN, target, false, ReferenceReliability.CannotDetermine, this) {
        FailureKind = ReferenceFailureKind.NumericalOrFunction
      };

  private ReferenceIntegral RefineCore(double target, CancellationToken cancellation) {
    if (!initialized) {
      Initialize(cancellation);
    }

    var queue = new PriorityQueue<Panel, double>();
    foreach (Panel root in roots) {
      EnqueueLeaves(root, queue);
    }

    double value = 0;
    double compensation = 0;
    double error = 0;
    double errorCompensation = 0;
    bool suspicious = analysis.Findings.Count > 0;
    foreach (Panel root in roots) {
      Accumulate(root, ref value, ref compensation, ref error, ref errorCompensation, ref suspicious);
    }
    if (!double.IsFinite(value) || !double.IsFinite(error)) {
      throw PrecisionError();
    }

    int splitsSinceRecount = 0;
    while (true) {
      cancellation.ThrowIfCancellationRequested();
      if (error <= target || splitsSinceRecount >= 1024 || queue.Count == 0) {
        value = 0;
        compensation = 0;
        error = 0;
        errorCompensation = 0;
        suspicious = analysis.Findings.Count > 0;
        foreach (Panel root in roots) {
          cancellation.ThrowIfCancellationRequested();
          Accumulate(root, ref value, ref compensation, ref error, ref errorCompensation, ref suspicious);
        }
        if (!double.IsFinite(value) || !double.IsFinite(error)) {
          throw PrecisionError();
        }
        splitsSinceRecount = 0;
        if (error <= target) {
          break;
        }
        if (queue.Count == 0) {
          throw PrecisionError();
        }
      }
      Panel panel = queue.Dequeue();
      if (!CanSplit(panel)) {
        continue;
      }
      Split(panel);
      queue.Enqueue(panel.Left!, -panel.Left!.Error);
      queue.Enqueue(panel.Right!, -panel.Right!.Error);
      AddCompensated(-panel.Error, ref error, ref errorCompensation);
      AddCompensated(-panel.Roundoff, ref error, ref errorCompensation);
      AddCompensated(panel.Left.Error, ref error, ref errorCompensation);
      AddCompensated(panel.Left.Roundoff, ref error, ref errorCompensation);
      AddCompensated(panel.Right.Error, ref error, ref errorCompensation);
      AddCompensated(panel.Right.Roundoff, ref error, ref errorCompensation);
      if (!double.IsFinite(error) || !double.IsFinite(errorCompensation)) {
        throw PrecisionError();
      }
      splitsSinceRecount++;
    }
    return new(value, error, target, true,
        suspicious ? ReferenceReliability.Suspect : ReferenceReliability.NumericalEstimate, this);
  }

  private void Initialize(CancellationToken cancellation) {
    double left = problem.Left;
    double right = problem.Right;
    double width = right - left;
    if (!double.IsFinite(width) || width <= 0) {
      throw PrecisionError();
    }
    var panels = new List<Panel>();
    double start = left;
    double fStart = ValueAt(start);
    for (int i = 1; i <= SeedPanels; i++) {
      cancellation.ThrowIfCancellationRequested();
      double end = i == SeedPanels ? right
          : left + width * ((i + 0.2 * Math.Sin(i)) / SeedPanels);
      double middle = start + (end - start) / 2;
      if (!(start < middle && middle < end)) {
        throw PrecisionError();
      }
      double fMiddle = ValueAt(middle);
      double fEnd = ValueAt(end);
      var panel = new Panel(start, end, fStart, fMiddle, fEnd,
          Simpson(start, end, fStart, fMiddle, fEnd), 0);
      if (!Evaluate(panel)) {
        throw PrecisionError();
      }
      panels.Add(panel);
      start = end;
      fStart = fEnd;
    }
    roots.AddRange(panels);
    initialized = true;
  }

  private static void EnqueueLeaves(Panel panel, PriorityQueue<Panel, double> queue) {
    if (panel.Left is null) {
      queue.Enqueue(panel, -panel.Error);
      return;
    }
    EnqueueLeaves(panel.Left, queue);
    EnqueueLeaves(panel.Right!, queue);
  }

  private bool CanSplit(Panel panel) {
    if (panel.Depth >= limits.MaxReferenceDepth) {
      return false;
    }
    double m = panel.A + (panel.B - panel.A) / 2;
    double leftMiddle = panel.A + (m - panel.A) / 2;
    double rightMiddle = m + (panel.B - m) / 2;
    double q1 = panel.A + (leftMiddle - panel.A) / 2;
    double q2 = leftMiddle + (m - leftMiddle) / 2;
    double q3 = m + (rightMiddle - m) / 2;
    double q4 = rightMiddle + (panel.B - rightMiddle) / 2;
    return panel.A < q1 && q1 < leftMiddle && leftMiddle < q2 && q2 < m
        && m < q3 && q3 < rightMiddle && rightMiddle < q4 && q4 < panel.B;
  }

  private void Split(Panel panel) {
    if (panel.Depth >= limits.MaxReferenceDepth || panelCount > limits.MaxReferencePanels - 2 || evaluations > limits.MaxReferenceEvaluations - 8) {
      throw new ReferenceFailureException(ReferenceFailureKind.ResourceLimit);
    }
    double m = panel.A + (panel.B - panel.A) / 2;
    var left = new Panel(panel.A, m, panel.Fa, panel.F1, panel.Fm, panel.First, panel.Depth + 1);
    var right = new Panel(m, panel.B, panel.Fm, panel.F3, panel.Fb, panel.Second, panel.Depth + 1);
    if (!Evaluate(left, panel.Eighth1, panel.Eighth3)
        || !Evaluate(right, panel.Eighth5, panel.Eighth7)) {
      throw PrecisionError();
    }
    panel.Left = left;
    panel.Right = right;
  }

  private bool Evaluate(Panel panel, double? cachedF1 = null, double? cachedF3 = null) {
    double m = panel.A + (panel.B - panel.A) / 2;
    double q1 = panel.A + (m - panel.A) / 2;
    double q3 = m + (panel.B - m) / 2;
    if (!(panel.A < q1 && q1 < m && m < q3 && q3 < panel.B)) {
      return false;
    }
    panel.F1 = cachedF1 ?? ValueAt(q1);
    panel.F3 = cachedF3 ?? ValueAt(q3);
    panel.First = Simpson(panel.A, m, panel.Fa, panel.F1, panel.Fm);
    panel.Second = Simpson(m, panel.B, panel.Fm, panel.F3, panel.Fb);
    double leftEighth = panel.A + (q1 - panel.A) / 2;
    double leftThreeEighths = q1 + (m - q1) / 2;
    double rightFiveEighths = m + (q3 - m) / 2;
    double rightSevenEighths = q3 + (panel.B - q3) / 2;
    if (!(panel.A < leftEighth && leftEighth < q1 && q1 < leftThreeEighths
        && leftThreeEighths < m && m < rightFiveEighths && rightFiveEighths < q3
        && q3 < rightSevenEighths && rightSevenEighths < panel.B)) return false;
    double f1 = ValueAt(leftEighth), f3 = ValueAt(leftThreeEighths);
    double f5 = ValueAt(rightFiveEighths), f7 = ValueAt(rightSevenEighths);
    (panel.Eighth1, panel.Eighth3, panel.Eighth5, panel.Eighth7) = (f1, f3, f5, f7);
    double leftFine = Simpson(panel.A, q1, panel.Fa, f1, panel.F1)
        + Simpson(q1, m, panel.F1, f3, panel.Fm);
    double rightFine = Simpson(m, q3, panel.Fm, f5, panel.F3)
        + Simpson(q3, panel.B, panel.F3, f7, panel.Fb);
    double firstDelta = panel.First + panel.Second - panel.Whole;
    double leftDelta = leftFine - panel.First, rightDelta = rightFine - panel.Second;
    double lastDelta = leftDelta + rightDelta;
    double scale = Math.Max(Math.Abs(panel.Whole), Math.Abs(leftFine) + Math.Abs(rightFine));
    double noise = scale * (64 * (Math.BitIncrement(1d) - 1));
    double changes = Math.Abs(leftDelta) + Math.Abs(rightDelta);
    double slopeLeft = (panel.Fm - panel.Fa) / (m - panel.A);
    double slopeRight = (panel.Fb - panel.Fm) / (panel.B - m);
    double slopeScale = Math.Max(Math.Abs(slopeLeft), Math.Abs(slopeRight));
    bool locallyLinear = slopeScale > 0 && double.IsFinite(slopeLeft) && double.IsFinite(slopeRight)
        && Math.Abs(slopeLeft - slopeRight) <= slopeScale * 64 * (Math.BitIncrement(1d) - 1);
    bool roundoff = Math.Abs(firstDelta) <= noise && changes <= noise;
    bool roundoffLinear = roundoff && locallyLinear;
    bool stable = Math.Abs(firstDelta) > noise && changes > noise
        && Math.Sign(firstDelta) == Math.Sign(lastDelta)
        && changes <= Math.Abs(firstDelta) * .5;
    panel.Value = leftFine + rightFine;
    panel.Error = stable ? changes : roundoffLinear ? 0 : Math.Max(changes, Math.Abs(firstDelta));
    panel.Roundoff = noise;
    panel.Suspicious = !stable && !roundoffLinear;
    if (!double.IsFinite(panel.Whole) || !double.IsFinite(panel.First) || !double.IsFinite(panel.Second)
        || !double.IsFinite(panel.Value) || !double.IsFinite(panel.Error) || !double.IsFinite(panel.Roundoff)) {
      throw PrecisionError();
    }
    panelCount++;
    return true;
  }

  private static void Accumulate(Panel panel, ref double value, ref double compensation, ref double error,
      ref double errorCompensation, ref bool suspicious) {
    if (panel.Left is not null) {
      Accumulate(panel.Left, ref value, ref compensation, ref error, ref errorCompensation, ref suspicious);
      Accumulate(panel.Right!, ref value, ref compensation, ref error, ref errorCompensation, ref suspicious);
      return;
    }
    AddCompensated(panel.Value, ref value, ref compensation);
    AddCompensated(panel.Error, ref error, ref errorCompensation);
    AddCompensated(panel.Roundoff, ref error, ref errorCompensation);
    suspicious |= panel.Suspicious;
  }

  private static void AddCompensated(double value, ref double sum, ref double compensation) {
    double term = value - compensation;
    double next = sum + term;
    compensation = (next - sum) - term;
    sum = next;
  }

  private double ValueAt(double x) {
    if (evaluations >= limits.MaxReferenceEvaluations) {
      throw new ReferenceFailureException(ReferenceFailureKind.ResourceLimit);
    }
    evaluations++;
    double value = function(x);
    if (!double.IsFinite(value)) {
      throw PrecisionError();
    }
    return value;
  }

  private static double Simpson(double a, double b, double fa, double fm, double fb) {
    // Локальная оценка по параболе: (b-a)/6 * (fa + 4 fm + fb).
    // Раздельная запись коэффициентов сохраняет устойчивое масштабирование шага.
    double step = b - a;
    return fa * (step / 6) + fm * (step * (2d / 3)) + fb * (step / 6);
  }

  private static ReferenceFailureException PrecisionError() => new(ReferenceFailureKind.NumericalOrFunction);

  private sealed class ReferenceFailureException(ReferenceFailureKind kind) : Exception {
    public ReferenceFailureKind Kind { get; } = kind;
  }

  private sealed class Panel(double a, double b, double fa, double fm, double fb, double whole, int depth) {
    public double A { get; } = a;
    public double B { get; } = b;
    public double Fa { get; } = fa;
    public double Fm { get; } = fm;
    public double Fb { get; } = fb;
    public double Whole { get; } = whole;
    public int Depth { get; } = depth;
    public double F1 { get; set; }
    public double F3 { get; set; }
    public double Eighth1 { get; set; }
    public double Eighth3 { get; set; }
    public double Eighth5 { get; set; }
    public double Eighth7 { get; set; }
    public double First { get; set; }
    public double Second { get; set; }
    public double Value { get; set; }
    public double Error { get; set; }
    public double Roundoff { get; set; }
    public bool Suspicious { get; set; }
    public Panel? Left { get; set; }
    public Panel? Right { get; set; }
  }
}
