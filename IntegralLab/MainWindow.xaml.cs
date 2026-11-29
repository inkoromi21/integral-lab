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
  private MethodResult[] results = [];
  private CancellationTokenSource? running;
  private int stepIndex = -1;
  private bool ready;
  private bool closed;

  public MainWindow() {
    InitializeComponent();
    choices = [(Method.Midpoint, midpointBox), (Method.Trapezoid, trapezoidBox), (Method.Simpson, simpsonBox)];
    ready = true;
    ResetResults();
  }

  private void OnInputChanged(object sender, RoutedEventArgs e) {
    if (ready) {
      ResetResults();
    }
  }

  private async void OnSolveClick(object sender, RoutedEventArgs e) => await Calculate();

  private void OnCancelClick(object sender, RoutedEventArgs e) => running?.Cancel();

  private void OnClearClick(object sender, RoutedEventArgs e) {
    aText.Clear();
    bText.Clear();
    formulaText.Clear();
    epsilonText.Clear();
    aText.Focus();
  }

  private void OnGenerateClick(object sender, RoutedEventArgs e) {
    var example = Examples[Random.Shared.Next(Examples.Length)];
    double offset = Random.Shared.Next(1, 9) / 10d;
    formulaText.Text = $"({example.Formula})+{Format(offset)}";
    aText.Text = Format(example.Left);
    bText.Text = Format(example.Right);
    epsilonText.Text = Format(Math.Pow(10, -Random.Shared.Next(3, 7)));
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
    try {
      if (requested.Length == 0) {
        throw new InputException("Выберите хотя бы один метод.");
      }
      input = Problem.Parse(formulaText.Text, aText.Text, bText.Text, epsilonText.Text);
    } catch (InputException error) {
      errorText.Text = error.Message;
      return;
    }

    using var cancellation = new CancellationTokenSource();
    running = cancellation;
    SetBusy(true);
    statusText.Text = "Подбираем число разбиений…";
    try {
      MethodResult[] completed = await Task.Run(() => {
        input.ValidateDomain(cancellation.Token);
        var reference = AccuracyController.CalculateReference(input, cancellation.Token);
        return requested.Select(method => PartitionSearch.Search(input, method, reference, cancellation.Token)).ToArray();
      }, cancellation.Token);
      cancellation.Token.ThrowIfCancellationRequested();
      if (!closed) {
        results = completed;
        plotSurface.SetProblem(input);
        emptyPlotText.Visibility = Visibility.Collapsed;
        resultText.Text = string.Join("\n\n", results.Select(ResultText));
        plotMethod.ItemsSource = results.Select(result => Integration.Name(result.Method)).ToArray();
        plotMethod.Visibility = results.Length > 1 ? Visibility.Visible : Visibility.Collapsed;
        plotMethod.SelectedIndex = Math.Max(0, Array.FindIndex(results, result => result.BestIndex >= 0));
      }
    } catch (InputException error) {
      if (!closed) {
        statusText.Text = "";
        errorText.Text = error.Message;
      }
    } catch (OperationCanceledException) when (cancellation.IsCancellationRequested) {
      if (!closed) {
        ResetResults();
        statusText.Text = "Расчёт отменён.";
      }
    } finally {
      running = null;
      if (!closed) {
        SetBusy(false);
      }
    }
  }

  private void SetBusy(bool busy) {
    foreach (Control field in new Control[] { formulaText, aText, bText, epsilonText, generateButton }
        .Concat(choices.Select(item => item.Control))) {
      field.IsEnabled = !busy;
    }
    solveButton.Visibility = clearButton.Visibility = busy ? Visibility.Hidden : Visibility.Visible;
    cancelButton.Visibility = busy ? Visibility.Visible : Visibility.Collapsed;
  }

  private void ResetResults() {
    results = [];
    resultText.Text = statusText.Text = errorText.Text = "";
    plotMethod.ItemsSource = null;
    plotMethod.Visibility = Visibility.Collapsed;
    plotSurface.SetProblem(null);
    emptyPlotText.Visibility = Visibility.Visible;
    ShowStep(-1);
  }

  private MethodResult? CurrentResult => plotMethod.SelectedIndex is int index &&
      index >= 0 && index < results.Length ? results[index] : null;

  private void OnMethodChanged(object sender, SelectionChangedEventArgs e) {
    if (!ready) {
      return;
    }
    MethodResult? result = CurrentResult;
    ShowStep(result is null ? -1 : result.BestIndex >= 0 ? result.BestIndex : result.History.Count - 1);
  }

  private void OnPreviousClick(object sender, RoutedEventArgs e) => ShowStep(stepIndex - 1);

  private void OnNextClick(object sender, RoutedEventArgs e) => ShowStep(stepIndex + 1);

  private void OnLastClick(object sender, RoutedEventArgs e) {
    if (CurrentResult is { BestIndex: >= 0 } result) {
      ShowStep(result.BestIndex);
    }
  }

  private void OnStepMenuClick(object sender, RoutedEventArgs e) {
    if (CurrentResult is not { History.Count: > 0 } result) {
      return;
    }

    var menu = new ContextMenu { PlacementTarget = stepButton };
    for (int index = 0; index < result.History.Count; index++) {
      int selected = index;
      var item = new MenuItem { Header = $"Шаг {index + 1} · n = {result.History[index].Panels:N0}" };
      item.Click += (_, _) => ShowStep(selected);
      menu.Items.Add(item);
    }
    menu.IsOpen = true;
  }

  private void ShowStep(int index) {
    MethodResult? result = CurrentResult;
    bool valid = result is not null && index >= 0 && index < result.History.Count;
    stepIndex = valid ? index : -1;
    previousButton.IsEnabled = valid && index > 0;
    nextButton.IsEnabled = valid && index < result!.History.Count - 1;
    lastButton.IsEnabled = valid && result!.BestIndex >= 0 && index != result.BestIndex;
    stepButton.IsEnabled = valid;
    if (!valid) {
      stepButton.Content = "Шаг —";
      stepButton.ToolTip = null;
      statusText.Text = "";
      plotSurface.ShowPartition(Method.Midpoint, 0);
      return;
    }

    Trial trial = result!.History[index];
    plotSurface.ShowPartition(result.Method, trial.Panels);
    stepButton.Content = $"Шаг {index + 1}/{result.History.Count}";
    string suffix = index == result.BestIndex ? "Выбранное разбиение"
        : trial.Accepted ? "Точность достигнута" : "Точность не достигнута";
    statusText.Text = $"n = {trial.Panels:N0} · I ≈ {Format(trial.Value)}"
        + $"\nОценка ошибки {Format(trial.Error)}\n{suffix}";
    stepButton.ToolTip = statusText.Text;
  }

  private static string ResultText(MethodResult result) {
    string name = Integration.Name(result.Method);
    if (result.BestIndex < 0) {
      return $"{name}\n{result.Message}";
    }
    Trial final = result.History[result.BestIndex];
    return $"{name}\nI ≈ {Format(final.Value)}    n = {final.Panels:N0}";
  }

  private static string Format(double value) => value.ToString("G15", Russian);
}
