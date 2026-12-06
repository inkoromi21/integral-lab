namespace IntegralLab;

internal static class PartitionSearch {
  internal static int? PredictCandidate(Method method, int panels, AccuracyResult accuracy,
      double epsilon, int maxPanels = 65_536) {
    int order = method switch {
      Method.LeftRectangle or Method.RightRectangle => 1,
      Method.Midpoint or Method.Trapezoid => 2,
      Method.Simpson => 4,
      _ => throw new InputException("Неизвестный метод интегрирования.")
    };
    int stride = method == Method.Simpson ? 2 : 1;
    if (panels < stride || panels % stride != 0 || maxPanels < stride
        || !double.IsFinite(epsilon) || epsilon <= 0 || !accuracy.IsCurrent
        || accuracy.Decision != AccuracyDecision.NotAchieved
        || accuracy.Reliability is not (AccuracyReliability.ConfirmedBounds or AccuracyReliability.NumericalEstimate))
      return null;

    double? error = accuracy.ControlMethod is AccuracyControlMethod.ReferenceIntegral or AccuracyControlMethod.AnalyticIntegral
        ? accuracy.AbsoluteErrorEstimate : null;
    if (error is null && accuracy.Runge is { Consistency: RungeConsistency.Consistent,
        ObservedOrderStatus: ObservedOrderStatus.Compatible } runge
        && accuracy.ReferenceComparison is { Decision: not AccuracyDecision.CannotDetermine })
      error = runge.Maximum;
    if (error is not double estimate || !double.IsFinite(estimate) || estimate <= 0)
      return null;

    int budget = maxPanels - maxPanels % stride;
    // При модели E(n) ≈ C/n^p отсюда следует n_new ≈ n (E/ε)^(1/p).
    // Это только кандидат: достижение точности подтверждается отдельным контролёром.
    double logPrediction = Math.Log(panels) + (Math.Log(estimate) - Math.Log(epsilon)) / order;
    if (!double.IsFinite(logPrediction)) return null;
    if (logPrediction >= Math.Log(budget)) return budget;
    double ratio = estimate / epsilon;
    double predicted = double.IsFinite(ratio) && ratio > 0
        ? panels * Math.Pow(ratio, 1d / order) : Math.Exp(logPrediction);
    if (!double.IsFinite(predicted)) return budget;
    if (predicted >= budget) return budget;
    return Math.Max(stride, (int)(Math.Ceiling(predicted / stride) * stride));
  }

  public static MethodResult Search(Problem problem, Method method,
      FunctionAnalysis analysis, CancellationToken cancellation, double? referenceTarget = null,
      CalculationLimits? calculationLimits = null) {
    double target = referenceTarget ?? problem.Epsilon / 16;
    var context = new CalculationContext(problem, analysis, target, cancellation, calculationLimits);
    context.BeginMethod(cancellation);
    try {
      return Search(context, method, cancellation);
    } finally {
      context.EndMethod();
    }
  }

  internal static MethodResult Revalidate(CalculationContext context, MethodResult result,
      CancellationToken cancellation) {
    ArgumentNullException.ThrowIfNull(context);
    var history = result.History.ToArray();
    int stride = result.Method == Method.Simpson ? 2 : 1;
    for (int i = 0; i < history.Length; i++) {
      cancellation.ThrowIfCancellationRequested();
      AccuracyResult? previous = history[i].Accuracy;
      if (previous is null || previous.IsCurrent || previous.ReferenceProvider is null)
        continue;
      context.Budget.ControllerCall();
      AccuracyResult current = AccuracyController.EvaluateWithProvider(context.Function,
          context.Problem.A, context.Problem.B, context.Analysis, result.Method,
          history[i].Panels, context.Problem.Epsilon, context.ReferenceProvider,
          context.ReferenceTarget, context.Cache, cancellation,
          checked((context.Limits.MaxPanels - context.Limits.MaxPanels % stride) * 2));
      history[i] = history[i] with { Accuracy = current,
          Reliability = current.Decision == AccuracyDecision.Achieved
              ? Reliability.Accepted : Reliability.NotConfirmed };
    }
    int best = -1;
    for (int i = 0; i < history.Length; i++) {
      if (history[i].Accepted && (best < 0 || history[i].Panels < history[best].Panels)) best = i;
    }
    bool currentAll = history.All(trial => trial.Accuracy?.IsCurrent != false);
    bool changed = history.Where((trial, index) => !ReferenceEquals(trial, result.History[index])).Any();
    if (!changed && currentAll) return result;
    return result with {
      History = history,
      BestIndex = best,
      MinimumConfirmed = result.MinimumConfirmed && currentAll,
      Message = currentAll ? result.Message : "Актуальность результата не подтверждена."
    };
  }

  public static MethodResult Search(CalculationContext context, Method method,
      CancellationToken cancellation) {
    ArgumentNullException.ThrowIfNull(context);
    Problem problem = context.Problem;
    FunctionAnalysis analysis = context.Analysis;
    if (analysis.HasErrors || !ReferenceEquals(analysis.Formula, problem.Formula)
        || analysis.Left != problem.Left || analysis.Right != problem.Right)
      throw new InputException("Результат анализа не соответствует задаче или содержит ошибку.");
    int stride = method switch {
      Method.Simpson => 2,
      Method.LeftRectangle or Method.RightRectangle or Method.Midpoint or Method.Trapezoid => 1,
      _ => throw new InputException("Неизвестный метод интегрирования.")
    };
    CalculationLimits limits = context.Limits;
    int maxPanels = limits.MaxPanels - limits.MaxPanels % stride;
    CalculationBudget budget = context.Budget;
    Func<double, double> function = context.Function;
    IntegrationCache cache = context.Cache;
    ReferenceIntegralProvider provider = context.ReferenceProvider;
    var history = new List<Trial>();

    AccuracyResult Evaluate(int panels) {
      budget.ControllerCall();
      int maxGridPanels = checked(maxPanels * 2);
      return AccuracyController.EvaluateWithProvider(function, problem.A, problem.B, analysis,
          method, panels, problem.Epsilon, provider, context.ReferenceTarget, cache, cancellation, maxGridPanels);
    }

    Trial MakeTrial(int panels, AccuracyResult result) {
      double refinement = result.Runge?.Maximum ?? double.NaN;
      double estimate = result.AbsoluteErrorEstimate ?? double.NaN;
      return new Trial(panels, result.Value, new(refinement, estimate, 0),
          result.Decision == AccuracyDecision.Achieved ? Reliability.Accepted : Reliability.NotConfirmed) {
        Accuracy = result
      };
    }

    void Check(int panels) {
      cancellation.ThrowIfCancellationRequested();
      int existing = history.FindIndex(trial => trial.Panels == panels);
      if (existing >= 0 && history[existing].Accuracy!.IsCurrent) return;
      if (existing >= 0) history[existing] = MakeTrial(panels, Evaluate(panels));
      else history.Add(MakeTrial(panels, Evaluate(panels)));
      // Revisit stale candidates until a complete pass uses one provider version.
      while (history.Any(trial => !trial.Accuracy!.IsCurrent)) {
        for (int i = 0; i < history.Count; i++) {
          if (!history[i].Accuracy!.IsCurrent)
            history[i] = MakeTrial(history[i].Panels, Evaluate(history[i].Panels));
        }
      }
    }

    MethodResult? FindInitialMinimum() {
      int achieved = history.FindIndex(trial => trial.Accuracy!.Decision == AccuracyDecision.Achieved);
      if (achieved < 0) return null;
      for (int i = 0; i < achieved; i++) {
        if (history[i].Accuracy!.Decision != AccuracyDecision.NotAchieved) return null;
      }
      return new(method, history, achieved, null) { Status = PartitionSearchStatus.InitialCandidatesComplete };
    }

    MethodResult? FindRange(int? prediction) {
      int high = -1;
      for (int i = 0; i < history.Count; i++) {
        if (history[i].Accuracy!.Decision == AccuracyDecision.Achieved
            && (high < 0 || history[i].Panels < history[high].Panels)) high = i;
      }
      if (high < 0) return null;
      int low = -1;
      for (int i = 0; i < history.Count; i++) {
        if (history[i].Panels < history[high].Panels
            && history[i].Accuracy!.Decision == AccuracyDecision.NotAchieved
            && (low < 0 || history[i].Panels > history[low].Panels)) low = i;
      }
      return new(method, history, -1, low >= 0
          ? "Найден диапазон проверенных разбиений; минимальное n ещё не определено."
          : "Точность достигнута, но проверенная нижняя граница не определена.") {
        Status = low >= 0 ? PartitionSearchStatus.RangeFound : PartitionSearchStatus.NoLowerBound,
        LowIndex = low >= 0 ? low : null, HighIndex = high, PredictedCandidate = prediction
      };
    }

    MethodResult RefineRange(MethodResult range) {
      if (range.LowIndex is not int low || range.HighIndex is not int high)
        return range with { Status = PartitionSearchStatus.Incomplete };
      while (true) {
        cancellation.ThrowIfCancellationRequested();
        if (history[low].Accuracy!.Decision != AccuracyDecision.NotAchieved
            || history[high].Accuracy!.Decision != AccuracyDecision.Achieved) {
          MethodResult? refreshed = FindRange(range.PredictedCandidate);
          if (refreshed?.LowIndex is not int newLow || refreshed.HighIndex is not int newHigh)
            return new(method, history, -1, "Поиск не завершён: проверенные границы устарели или не определены.") {
              Status = PartitionSearchStatus.Incomplete, PredictedCandidate = range.PredictedCandidate,
              LowIndex = refreshed?.LowIndex, HighIndex = refreshed?.HighIndex
            };
          low = newLow;
          high = newHigh;
        }
        int lower = history[low].Panels, upper = history[high].Panels;
        if (upper - lower <= stride)
          return new(method, history, -1, $"Дихотомия завершена: подходящий кандидат n = {upper}; глобальный минимум не доказан.") {
            Status = PartitionSearchStatus.DichotomyComplete, LowIndex = low, HighIndex = high,
            PredictedCandidate = range.PredictedCandidate
          };

        int middle = lower + ((upper - lower) / stride / 2) * stride;
        Check(middle);
        int index = history.FindIndex(trial => trial.Panels == middle);
        AccuracyDecision decision = history[index].Accuracy!.Decision;
        if (decision == AccuracyDecision.CannotDetermine) {
          if (middle - stride > lower) Check(middle - stride);
          if (middle + stride < upper) Check(middle + stride);
          MethodResult? narrowed = FindRange(range.PredictedCandidate);
          if (narrowed?.LowIndex is int narrowedLow && narrowed.HighIndex is int narrowedHigh
              && history[narrowedHigh].Panels - history[narrowedLow].Panels < upper - lower) {
            low = narrowedLow;
            high = narrowedHigh;
            continue;
          }
          AccuracyResult uncertain = history[index].Accuracy!;
          if (uncertain.Runge?.Consistency == RungeConsistency.RoundoffLimited
              && uncertain.ErrorUpperBound is double upperError && upperError > problem.Epsilon)
            return new(method, history, -1, "Точность не подтверждена на уровне округления double; поиск не завершён.") {
              Status = PartitionSearchStatus.NumericalLimit, HighIndex = FindRange(range.PredictedCandidate)?.HighIndex,
              PredictedCandidate = range.PredictedCandidate
            };
          MethodResult? refreshed = FindRange(range.PredictedCandidate);
          return new(method, history, -1, "Поиск не завершён: точность промежуточного кандидата не определена; глобальный минимум не доказан.") {
            Status = PartitionSearchStatus.Incomplete, LowIndex = refreshed?.LowIndex,
            HighIndex = refreshed?.HighIndex, PredictedCandidate = range.PredictedCandidate
          };
        }
        if (decision == AccuracyDecision.Achieved) high = index;
        else low = index;
      }
    }

    MethodResult CheckNeighbors(MethodResult result) {
      int anchor = result.BestIndex >= 0 ? result.BestIndex : result.HighIndex ?? -1;
      if (anchor < 0 || history[anchor].Accuracy!.Decision != AccuracyDecision.Achieved) return result;
      int panels = history[anchor].Panels;
      for (int offset = -stride; offset <= stride; offset += stride) {
        int neighbor = panels + offset;
        if (neighbor >= stride && neighbor <= maxPanels) Check(neighbor);
      }

      int best = -1;
      bool nonMonotonic = false;
      bool foundAchieved = false;
      double? smallestUpper = null;
      foreach (int index in Enumerable.Range(0, history.Count).OrderBy(i => history[i].Panels)) {
        AccuracyResult accuracy = history[index].Accuracy!;
        if (!accuracy.IsCurrent) continue;
        if (accuracy.Decision == AccuracyDecision.Achieved) {
          if (best < 0) best = index;
          foundAchieved = true;
        } else if (accuracy.Decision == AccuracyDecision.NotAchieved && foundAchieved) {
          nonMonotonic = true;
        }
        if (accuracy.Reliability == AccuracyReliability.ConfirmedBounds
            && accuracy.ErrorLowerBound is double lower && double.IsFinite(lower)
            && smallestUpper is double prior && lower > prior) nonMonotonic = true;
        if (accuracy.Reliability == AccuracyReliability.ConfirmedBounds
            && accuracy.ErrorUpperBound is double upper && double.IsFinite(upper))
          smallestUpper = smallestUpper is double previous ? Math.Min(previous, upper) : upper;
      }
      if (best < 0)
        return result with { BestIndex = -1, HighIndex = null, Status = PartitionSearchStatus.Incomplete,
          Message = "Поиск не завершён: подходящие результаты устарели после проверки соседей.",
          NonMonotonicityDetected = nonMonotonic };

      bool initialMinimum = result.Status == PartitionSearchStatus.InitialCandidatesComplete
          && history.Count(trial => trial.Panels < history[best].Panels
              && trial.Accuracy!.Decision == AccuracyDecision.NotAchieved) == history[best].Panels / stride - 1;
      bool neighborsKnown = true;
      for (int offset = -stride; offset <= stride; offset += stride) {
        int neighbor = panels + offset;
        if (neighbor < stride || neighbor > maxPanels) continue;
        int index = history.FindIndex(trial => trial.Panels == neighbor);
        if (index < 0 || history[index].Accuracy!.Decision == AccuracyDecision.CannotDetermine)
          neighborsKnown = false;
      }
      int low = -1;
      for (int i = 0; i < history.Count; i++) {
        if (history[i].Panels < history[best].Panels
            && history[i].Accuracy!.Decision == AccuracyDecision.NotAchieved
            && (low < 0 || history[i].Panels > history[low].Panels)) low = i;
      }
      return result with {
        BestIndex = initialMinimum && neighborsKnown ? best : -1,
        HighIndex = best,
        LowIndex = low >= 0 ? low : null,
        Status = result.Status == PartitionSearchStatus.NumericalLimit ? result.Status
            : !neighborsKnown
                || (result.Status == PartitionSearchStatus.DichotomyComplete
                    && (low < 0 || history[best].Panels - history[low].Panels != stride))
                ? PartitionSearchStatus.Incomplete : result.Status,
        NonMonotonicityDetected = nonMonotonic,
        Message = initialMinimum && neighborsKnown ? null
            : $"Наименьший подходящий из проверенных кандидатов: n = {history[best].Panels}."
              + (!neighborsKnown || result.Status is PartitionSearchStatus.Incomplete or PartitionSearchStatus.NumericalLimit ? " Поиск не завершён." : "")
              + (nonMonotonic ? " Обнаружена немонотонность." : "")
      };
    }

    MethodResult Limited(string reason, PartitionSearchStatus status) {
      int best = -1;
      for (int i = 0; i < history.Count; i++) {
        if (history[i].Accuracy!.Decision == AccuracyDecision.Achieved
            && (best < 0 || history[i].Panels < history[best].Panels)) best = i;
      }
      string message = best >= 0
          ? $"{reason} Поиск не завершён; наименьший подтверждённый кандидат: n = {history[best].Panels}. Глобальный минимум не доказан."
          : $"{reason} Не удалось подтвердить достижение требуемой точности.";
      return new(method, history, -1, message) {
        Status = status, HighIndex = best >= 0 ? best : null
      };
    }

    MethodResult Finish(MethodResult result) {
      int best = -1;
      foreach (int i in Enumerable.Range(0, history.Count)) {
        if (history[i].Accuracy!.Decision == AccuracyDecision.Achieved
            && (best < 0 || history[i].Panels < history[best].Panels)) best = i;
      }
      bool minimum = best >= 0 && history[best].Accuracy!.Reliability == AccuracyReliability.ConfirmedBounds;
      int expected = best < 0 ? 0 : history[best].Panels / stride - 1;
      if (minimum) {
        int excluded = history.Count(trial => trial.Panels < history[best].Panels
            && trial.Accuracy!.Decision == AccuracyDecision.NotAchieved
            && trial.Accuracy.Reliability == AccuracyReliability.ConfirmedBounds);
        minimum = excluded == expected
            || PolynomialCases.ProvesMinimum(problem, analysis, method, history[best].Panels);
      }
      var warnings = analysis.Findings.Select(finding => finding.Message).ToList();
      if (!string.IsNullOrWhiteSpace(result.Message)) warnings.Add(result.Message);
      if (best >= 0 && !string.IsNullOrWhiteSpace(history[best].Accuracy!.Reason))
        warnings.Add(history[best].Accuracy!.Reason!);
      if (history.Any(trial => !trial.Accuracy!.IsCurrent))
        warnings.Add("Некоторые результаты устарели; актуальность ранее подходивших кандидатов не установлена.");
      if (result.NonMonotonicityDetected) warnings.Add("Обнаружена немонотонность погрешности или решений контролёра.");
      if (best >= 0 && !minimum) warnings.Add("Глобальная минимальность не подтверждена.");
      if (best >= 0 && history[best].Accuracy!.Reliability == AccuracyReliability.NumericalEstimate)
        warnings.Add("Численная оценка не является строгой гарантией точности.");
      return result with { BestIndex = best, HighIndex = best >= 0 ? best : null,
          MinimumConfirmed = minimum, Warnings = warnings.ToArray(),
          FunctionEvaluations = budget.FunctionEvaluations, ControllerCalls = budget.ControllerCalls };
    }

    try {
    if (maxPanels < stride || maxPanels > int.MaxValue / 2)
      return Finish(Limited("Недопустимый бюджет разбиений или переполнение размера сетки.", PartitionSearchStatus.BudgetExhausted));
    for (int candidate = 1; candidate <= 3 && candidate * stride <= maxPanels; candidate++) {
      Check(checked(candidate * stride));
      MethodResult? minimum = FindInitialMinimum();
      if (minimum is not null) return Finish(CheckNeighbors(minimum));
      MethodResult? initialRange = FindRange(null);
      if (initialRange is not null) return Finish(CheckNeighbors(RefineRange(initialRange)));
    }

    if (method is Method.LeftRectangle or Method.RightRectangle) {
      Trial seed = history[^1];
      if (seed.Accuracy is { IsCurrent: true, Runge: { } runge }) {
        double fa = cache.FunctionValues.ValueAt(0, 1, problem.A);
        double fb = cache.FunctionValues.ValueAt(1, 1, problem.B);
        double aCoefficient = (problem.B - problem.A) / 2 * (fb - fa)
            * (method == Method.LeftRectangle ? -1 : 1);
        double correction = aCoefficient / seed.Panels;
        double trapezoidDifference = runge.Current.Value - runge.Doubled.Value - correction / 2;
        double bCoefficient = (4d / 3 * trapezoidDifference) * seed.Panels * seed.Panels;
        if (double.IsFinite(aCoefficient) && double.IsFinite(bCoefficient)
            && aCoefficient != 0 && bCoefficient != 0
            && Math.Sign(aCoefficient) != Math.Sign(bCoefficient)) {
          double center = -bCoefficient / aCoefficient;
          if (double.IsFinite(center) && center >= stride && center <= maxPanels) {
            Check((int)Math.Round(center));
            MethodResult? compensationRange = FindRange(null);
            if (compensationRange?.LowIndex is not null)
              return Finish(CheckNeighbors(RefineRange(compensationRange)));
          }
        }
      }
    }

    int? prediction = null;
    for (int i = history.Count - 1; i >= 0 && prediction is null; i--) {
      prediction = PredictCandidate(method, history[i].Panels, history[i].Accuracy!, problem.Epsilon, maxPanels);
    }
    if (prediction is int predicted) {
      Check(predicted);
      MethodResult? range = FindRange(prediction);
      if (range is not null) return Finish(CheckNeighbors(RefineRange(range)));
    }

    int current = history.Max(trial => trial.Panels);
    while (current < maxPanels) {
      current = (int)Math.Min((long)current * 2, maxPanels);
      Check(current);
      MethodResult? range = FindRange(prediction);
      if (range is not null) return Finish(CheckNeighbors(RefineRange(range)));
    }
    int lastLow = -1;
    for (int i = 0; i < history.Count; i++) {
      if (history[i].Accuracy!.Decision == AccuracyDecision.NotAchieved
          && (lastLow < 0 || history[i].Panels > history[lastLow].Panels)) lastLow = i;
    }
    return Finish(new(method, history, -1, $"Достигнут предел {maxPanels} разбиений: подходящая верхняя граница не найдена.") {
      Status = PartitionSearchStatus.BudgetExhausted, PredictedCandidate = prediction,
      LowIndex = lastLow >= 0 ? lastLow : null
    });
    } catch (CalculationLimitException error) {
      return Finish(Limited(error.Message, PartitionSearchStatus.BudgetExhausted));
    } catch (OverflowException) {
      return Finish(Limited("Целочисленное переполнение при выборе сетки.", PartitionSearchStatus.NumericalLimit));
    } catch (InputException error) when (error.Kind == InputErrorKind.NumericalLimit) {
      return Finish(Limited(error.Message, PartitionSearchStatus.NumericalLimit));
    }
  }
}
