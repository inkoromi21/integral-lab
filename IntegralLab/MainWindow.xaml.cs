using System.ComponentModel;
using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;

namespace IntegralLab;

public partial class MainWindow : Window {
  private static readonly CultureInfo Russian = CultureInfo.GetCultureInfo("ru-RU");

  private static readonly (string Formula, int Left, int Right)[] Examples = [
    ("x^2+2*x-6", -2, 3), ("sin(x)+0.5", -1, 4), ("exp(-x^2)", -2, 2),
    ("sqrt(x)+x/3", 0, 4), ("1/(1+x^2)", -3, 2), ("cos(3*x)-x/2", -2, 3), ("x^3-x", -2, 1)
  ];

  private readonly (Method Method, CheckBox Control)[] choices;
  private readonly (Method Method, RadioButton Control)[] plotChoices;
  private MethodResult[] results = [];
  private CancellationTokenSource? running;
  private bool ready;
  private bool closed;
  private int inputVersion;

  public MainWindow() {
    InitializeComponent();
    choices = [(Method.LeftRectangle, leftRectangleBox), (Method.RightRectangle, rightRectangleBox),
        (Method.Midpoint, midpointBox), (Method.Trapezoid, trapezoidBox), (Method.Simpson, simpsonBox)];
    plotChoices = [(Method.LeftRectangle, leftMethod), (Method.RightRectangle, rightMethod),
        (Method.Midpoint, midpointMethod), (Method.Trapezoid, trapezoidMethod), (Method.Simpson, simpsonMethod)];
    ready = true;
    ResetResults();
    statusText.Text = "Введите данные и запустите расчёт.";
  }

  private void OnInputChanged(object sender, RoutedEventArgs e) {
    if (ready) {
      inputVersion++;
      running?.Cancel();
      ResetResults();
      statusText.Text = "Данные изменены. Запустите расчёт.";
    }
  }

  private void OnCalculationModeChanged(object sender, RoutedEventArgs e) {
    if (!ready) return;
    bool manual = panelsMode.IsChecked == true;
    accuracyInput.Visibility = manual ? Visibility.Collapsed : Visibility.Visible;
    panelsInput.Visibility = manual ? Visibility.Visible : Visibility.Collapsed;
    inputVersion++;
    running?.Cancel();
    ResetResults();
    statusText.Text = "Режим расчёта изменён. Запустите расчёт.";
  }

  private async void OnSolveClick(object sender, RoutedEventArgs e) => await Calculate();

  private void OnCancelClick(object sender, RoutedEventArgs e) => running?.Cancel();

  private void OnClearClick(object sender, RoutedEventArgs e) {
    aText.Clear();
    bText.Clear();
    formulaText.Clear();
    digitsText.Clear();
    panelsText.Clear();
    aText.Focus();
  }

  private void OnGenerateClick(object sender, RoutedEventArgs e) {
    var example = Examples[Random.Shared.Next(Examples.Length)];
    double offset = Random.Shared.Next(1, 9) / 10d;
    formulaText.Text = $"({example.Formula})+{Format(offset)}";
    aText.Text = Format(example.Left);
    bText.Text = Format(example.Right);
    digitsText.Text = Random.Shared.Next(3, 7).ToString(CultureInfo.InvariantCulture);
  }

  private async void OnWindowKeyDown(object sender, KeyEventArgs e) {
    if (e.Key == Key.F5 && running is null) {
      e.Handled = true;
      await Calculate();
    } else if (e.Key == Key.Escape && running is not null) {
      e.Handled = true;
      running.Cancel();
    }
  }

  private void OnWindowClosing(object? sender, CancelEventArgs e) {
    closed = true;
    running?.Cancel();
  }

  private async Task Calculate() {
    if (running is not null) {
      return;
    }
    ResetResults();
    Method[] requested = choices.Where(item => item.Control.IsChecked == true)
        .Select(item => item.Method).ToArray();
    Problem input;
    int k = 0;
    int panels = 0;
    bool manual = panelsMode.IsChecked == true;
    try {
      if (requested.Length == 0) {
        throw new InputException("Выберите хотя бы один метод.");
      }
      if (manual) {
        string panelsValue = panelsText.Text.Trim();
        if (panelsValue.Length == 0 || panelsValue.Any(c => c < '0' || c > '9') ||
            !int.TryParse(panelsValue, NumberStyles.None, CultureInfo.InvariantCulture, out panels) ||
            panels <= 0 || panels > CalculationLimits.Default.MaxPanels) {
          throw new InputException($"Введите количество разбиений: целое число от 1 до {CalculationLimits.Default.MaxPanels}.");
        }
      } else {
        string digits = digitsText.Text.Trim();
        if (digits.Length == 0 || digits.Any(c => c < '0' || c > '9') ||
            !int.TryParse(digits, NumberStyles.None, CultureInfo.InvariantCulture, out k) || k > 15) {
          throw new InputException("Введите количество знаков после запятой: целое число от 0 до 15.");
        }
      }
      double epsilon = manual ? 1 : 0.5 * Math.Pow(10, -k);
      input = Problem.Parse(formulaText.Text, aText.Text, bText.Text,
          epsilon.ToString("R", CultureInfo.InvariantCulture));
    } catch (InputException error) {
      statusText.Text = "Ошибка ввода.";
      errorText.Text = error.Message;
      return;
    }

    int version = inputVersion;
    using var cancellation = new CancellationTokenSource();
    // Keep the exact run owner so a cancelled/obsolete task cannot reset a newer run.
    running = cancellation;
    SetBusy(true);
    statusText.Text = manual ? "Вычисляем заданное число разбиений…" : "Подбираем число разбиений…";
    try {
      FunctionAnalysis analysis = await Task.Run(() => input.Analyze(cancellation.Token), cancellation.Token);
      cancellation.Token.ThrowIfCancellationRequested();
      if (analysis.HasErrors) {
        throw new InputException("Функция не определена на рассматриваемом отрезке в одной из проверенных точек "
            + "или её значение невозможно представить численно. "
            + analysis.Findings.First(f => f.Kind == AnalysisKind.InvalidValue).Message,
            InputErrorKind.FunctionEvaluation);
      }
      MethodResult[] completed = await Task.Run(() => {
        var context = new CalculationContext(input, analysis, input.Epsilon / 16, cancellation.Token);
        var run = new CalculationRun(context);
        return (manual ? run.CalculateManual(requested, panels, cancellation.Token) : run.Calculate(requested, cancellation.Token)).Methods;
      }, cancellation.Token);
      cancellation.Token.ThrowIfCancellationRequested();
      if (!closed && version == inputVersion) {
        var blocks = ResultBlocks().Select(item => {
          MethodResult? result = completed.FirstOrDefault(value => value.Method == item.Method);
          return (item.Block, item.MainBlock, item.CommentSection, item.Comment, Result: result,
              Text: result is null ? "" : ResultText(result, manual ? 15 : k),
              CommentText: result is null ? "" : CommentText(result, manual ? null : k));
        }).ToArray();
        string warnings = analysis.Findings.Count > 0 ? "Обнаружены предупреждения об области определения или поведении функции." : "";
        results = completed;
        plotSurface.SetProblem(input);
        emptyPlotText.Visibility = Visibility.Collapsed;
        foreach (var item in blocks) {
          item.Block.Text = item.Text;
          item.MainBlock.Visibility = item.Result is null ? Visibility.Collapsed : Visibility.Visible;
          item.Comment.Text = item.CommentText;
          item.CommentSection.IsExpanded = false;
          item.CommentSection.Visibility = item.Result is null ? Visibility.Collapsed : Visibility.Visible;
        }
        warningText.Text = warnings;
        foreach (var choice in plotChoices) {
          choice.Control.IsEnabled = results.Any(result => result.Method == choice.Method && result.HasCurrentResult);
        }
        MethodResult? displayed = results.FirstOrDefault(result => result.HasCurrentResult);
        if (displayed is not null) {
          plotChoices.First(choice => choice.Method == displayed.Method).Control.IsChecked = true;
          ShowPlotMethod(displayed.Method);
        }
        statusText.Text = "";
      }
    } catch (InputException error) {
      if (!closed && version == inputVersion) {
        ResetResults();
        statusText.Text = error.Kind == InputErrorKind.NumericalLimit
            ? "Расчёт остановлен: достигнут вычислительный предел."
            : "Ошибка математического вычисления.";
        errorText.Text = error.Message;
      }
    } catch (OperationCanceledException) when (cancellation.IsCancellationRequested) {
      if (!closed && version == inputVersion) {
        ResetResults();
        statusText.Text = "Расчёт отменён. Результаты не сохранены.";
      }
    } finally {
      if (ReferenceEquals(running, cancellation)) {
        running = null;
        if (!closed) {
          SetBusy(false);
        }
      }
    }
  }

  private void SetBusy(bool busy) {
    foreach (Control field in new Control[] { formulaText, aText, bText, digitsText, panelsText,
        accuracyMode, panelsMode, generateButton }
        .Concat(choices.Select(item => item.Control))) {
      field.IsEnabled = !busy;
    }
    solveButton.Visibility = clearButton.Visibility = busy ? Visibility.Hidden : Visibility.Visible;
    cancelButton.Visibility = busy ? Visibility.Visible : Visibility.Collapsed;
  }

  private void OnPlotMethodChecked(object sender, RoutedEventArgs e) {
    if (!ready || sender is not RadioButton selectedButton) {
      return;
    }
    Method method = plotChoices.First(choice => choice.Control == selectedButton).Method;
    ShowPlotMethod(method);
  }

  private void ShowPlotMethod(Method method) {
    Trial? selected = results.FirstOrDefault(item => item.Method == method)?.Selected;
    plotSurface.ShowPartition(method, selected?.Panels ?? 0);
  }

  private void ResetResults() {
    results = [];
    foreach (var choice in plotChoices) {
      choice.Control.IsChecked = false;
      choice.Control.IsEnabled = false;
    }
    foreach (var item in ResultBlocks()) {
      item.Block.Text = "";
      item.MainBlock.Visibility = Visibility.Collapsed;
      item.Comment.Text = "";
      item.CommentSection.IsExpanded = false;
      item.CommentSection.Visibility = Visibility.Collapsed;
    }
    statusText.Text = errorText.Text = warningText.Text = "";
    plotSurface.SetProblem(null);
    plotSurface.ShowPartition(Method.Midpoint, 0);
    emptyPlotText.Visibility = Visibility.Visible;
  }

  private (Method Method, TextBlock Block, Border MainBlock, Expander CommentSection, TextBlock Comment)[] ResultBlocks() => [
    (Method.LeftRectangle, leftResult, leftResultBlock, leftCommentSection, leftComment),
    (Method.RightRectangle, rightResult, rightResultBlock, rightCommentSection, rightComment),
    (Method.Midpoint, midpointResult, midpointResultBlock, midpointCommentSection, midpointComment),
    (Method.Trapezoid, trapezoidResult, trapezoidResultBlock, trapezoidCommentSection, trapezoidComment),
    (Method.Simpson, simpsonResult, simpsonResultBlock, simpsonCommentSection, simpsonComment)
  ];

  private static string ResultText(MethodResult result, int digits) {
    if (result.Selected is not Trial final) {
      return "Результат не получен.";
    }
    int displayDigits = DisplayDigits(final, digits);
    return $"Интеграл = {FormatValue(final.Value, displayDigits)}"
        + $"\nКоличество разбиений = {final.Panels.ToString("N0", Russian)}";
  }

  private static int DisplayDigits(Trial trial, int requested) {
    double epsilon = 0.5 * Math.Pow(10, -requested);
    double remaining = trial.Accuracy is { IsCurrent: true, ErrorUpperBound: double upper }
        ? epsilon - Math.Max(0, upper)
        : double.IsFinite(trial.Error) ? epsilon - Math.Max(0, trial.Error) : double.NaN;
    if (!(remaining >= 0)) return requested;
    for (int digits = requested; digits <= 17; digits++) {
      double rounded = Math.Round(trial.Value, digits, MidpointRounding.ToEven);
      if (Math.Abs(rounded - trial.Value) <= remaining) return digits;
    }
    return 17;
  }

  private static string FormatValue(double value, int digits) {
    double rounded = Math.Round(value, digits, MidpointRounding.ToEven);
    if (rounded == 0) rounded = 0;
    return rounded.ToString($"F{digits}", Russian);
  }

  private static bool AddedDisplayDigits(Trial trial, int requested) => DisplayDigits(trial, requested) > requested;

  private static string CommentText(MethodResult result, int? requestedDigits) {
    var messages = new List<string>();
    if (requestedDigits is null) {
      messages.Add("Количество разбиений задано пользователем.");
      if (result.Selected is null && !string.IsNullOrWhiteSpace(result.Message)) messages.Add(result.Message);
      return string.Join("\n", messages.Distinct());
    }
    if (result.Selected is null) {
      messages.Add("Точность не подтверждена; минимум не установлен.");
      if (!string.IsNullOrWhiteSpace(result.Message)) messages.Add(result.Message);
    } else {
      messages.Add(result.AccuracyReliability switch {
        AccuracyReliability.ConfirmedBounds => "Точность интеграла подтверждена.",
        AccuracyReliability.NumericalEstimate => "Точность численно подтверждена.",
        _ => "Точность не подтверждена."
      });
      messages.Add(result.MinimumConfirmed ? "Минимум разбиений подтверждён." : "Минимум разбиений не доказан.");
    }
    if (result.Selected is Trial final && AddedDisplayDigits(final, requestedDigits.Value)) {
      messages.Add("Добавлены знаки для сохранения точности.");
    }
    if (result.Status is PartitionSearchStatus.NumericalLimit or PartitionSearchStatus.BudgetExhausted) {
      messages.Add("Достигнут вычислительный предел.");
    } else if (result.Selected is null && string.IsNullOrWhiteSpace(result.Message)) {
      messages.Add("Поиск не смог подтвердить достижение точности.");
    } else if (result.Selected is not null) {
      messages.Add("Вычислительный предел не достигнут.");
    }
    return string.Join("\n", messages.Distinct());
  }

  private static string Format(double value) => value.ToString("G15", Russian);
}
