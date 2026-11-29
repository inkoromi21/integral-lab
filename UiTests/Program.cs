using System.Xml.Linq;

string? projectRoot = FindRoot(Environment.CurrentDirectory)
    ?? FindRoot(AppContext.BaseDirectory)
    ?? throw new DirectoryNotFoundException("Could not locate the repository root containing IntegralLab/MainWindow.xaml.");
string xamlPath = Path.Combine(projectRoot, "IntegralLab", "MainWindow.xaml");

static string? FindRoot(string start) {
  DirectoryInfo? directory = new DirectoryInfo(start);
  while (directory is not null) {
    if (File.Exists(Path.Combine(directory.FullName, "IntegralLab", "MainWindow.xaml"))) {
      return directory.FullName;
    }
    directory = directory.Parent;
  }
  return null;
}
int checks = 0;
void Check(bool condition, string message) {
  checks++;
  if (!condition) throw new Exception(message);
}

XDocument document = XDocument.Load(xamlPath, LoadOptions.PreserveWhitespace);
XNamespace wpf = "http://schemas.microsoft.com/winfx/2006/xaml/presentation";
XNamespace xaml = "http://schemas.microsoft.com/winfx/2006/xaml";

IEnumerable<XElement> controls = document.Descendants()
    .Where(element => element.Name.Namespace == wpf);

Check(document.Root?.Name.LocalName == "Window", "MainWindow.xaml must have a Window root.");
Check(document.Root?.Attribute(xaml + "Class")?.Value == "IntegralLab.MainWindow",
    "The XAML class must remain IntegralLab.MainWindow.");
Check(document.Root?.Attribute("PreviewKeyDown")?.Value == "OnWindowKeyDown",
    "The window must keep keyboard handling attached.");
Check(document.Root?.Attribute("Closing")?.Value == "OnWindowClosing",
    "The window must keep closing handling attached.");

string[] requiredNames = [
    "formulaText", "aText", "bText", "digitsText", "solveButton", "clearButton", "cancelButton",
    "generateButton", "leftRectangleBox", "rightRectangleBox", "midpointBox", "trapezoidBox", "simpsonBox",
    "statusText", "warningText", "errorText", "emptyPlotText", "leftResult", "rightResult",
    "midpointResult", "trapezoidResult", "simpsonResult",
    "leftCommentSection", "rightCommentSection", "midpointCommentSection", "trapezoidCommentSection", "simpsonCommentSection"
];
foreach (string name in requiredNames) {
  Check(controls.Any(element => element.Attribute(xaml + "Name")?.Value == name),
      $"Required named UI control is missing: {name}.");
}

var inputBoxes = new[] { "formulaText", "aText", "bText", "digitsText" };
foreach (string name in inputBoxes) {
  XElement element = controls.Single(control => control.Attribute(xaml + "Name")?.Value == name);
  Check(element.Name.LocalName == "TextBox", $"{name} must be a TextBox.");
  Check(element.Attribute("TextChanged")?.Value == "OnInputChanged",
      $"{name} must invalidate stale results when edited.");
}

foreach (string name in new[] { "aText", "bText", "digitsText" }) {
  XElement element = controls.Single(control => control.Attribute(xaml + "Name")?.Value == name);
  Check(!string.IsNullOrWhiteSpace(element.Attribute("AutomationProperties.Name")?.Value),
      $"Accessible automation name is missing: {name}.");
}

foreach (string name in new[] { "statusText", "warningText", "errorText" }) {
  XElement element = controls.Single(control => control.Attribute(xaml + "Name")?.Value == name);
  Check(element.Attribute("AutomationProperties.LiveSetting") is not null,
      $"Live-region setting is missing: {name}.");
}

foreach (string name in new[] { "leftMethod", "rightMethod", "midpointMethod", "trapezoidMethod", "simpsonMethod" }) {
  XElement element = controls.Single(control => control.Attribute(xaml + "Name")?.Value == name);
  Check(element.Attribute("GroupName")?.Value == "PlotMethod",
      $"Plot selector {name} must belong to PlotMethod group.");
  Check(element.Attribute("Checked")?.Value == "OnPlotMethodChecked",
      $"Plot selector {name} must refresh the displayed partition.");
}

foreach (string name in new[] { "leftMethod", "rightMethod", "midpointMethod", "trapezoidMethod", "simpsonMethod" }) {
  XElement element = controls.Single(control => control.Attribute(xaml + "Name")?.Value == name);
  Check(element.Name.LocalName == "RadioButton", $"Plot selector {name} must be a RadioButton.");
}

Check(!controls.Any(element => element.Name.LocalName == "ComboBox"), "The UI must not contain a method ComboBox.");
Check(!controls.Any(element => element.Attribute(xaml + "Name")?.Value is "stepButton" or "previousButton" or "nextButton" or "lastButton"),
    "Step navigation controls must remain removed.");

foreach (string name in new[] { "leftCommentSection", "rightCommentSection", "midpointCommentSection", "trapezoidCommentSection", "simpsonCommentSection" }) {
  XElement element = controls.Single(control => control.Attribute(xaml + "Name")?.Value == name);
  Check(element.Name.LocalName == "Expander", $"{name} must be an independent expander.");
  Check(element.Attribute("IsExpanded")?.Value != "True", $"{name} must start collapsed.");
}
Check(!controls.Any(control => control.Attribute(xaml + "Name")?.Value is "commentsPanel" or "commentsButton"),
    "The separate comments panel and its button must be absent.");
XElement sidebar = controls.Single(control => control.Attribute(xaml + "Name")?.Value == "sidebarView");
foreach (string name in new[] { "leftResultBlock", "rightResultBlock", "midpointResultBlock", "trapezoidResultBlock", "simpsonResultBlock" }) {
  XElement block = controls.Single(control => control.Attribute(xaml + "Name")?.Value == name);
  Check(block.Ancestors().Contains(sidebar), $"{name} must be in the sidebar.");
  Check(block.Attribute("Visibility")?.Value == "Collapsed", $"{name} must start hidden.");
  XElement expander = block.Descendants(wpf + "Expander").Single();
  Check(expander.Attribute("Header")?.Value == "Комментарий", $"{name} must contain its own comment.");
  Check(expander.Attribute("IsExpanded")?.Value != "True", $"{name} comment must start collapsed.");
}

XElement cancel = controls.Single(control => control.Attribute(xaml + "Name")?.Value == "cancelButton");
Check(cancel.Attribute("Visibility")?.Value == "Collapsed", "Cancel must start hidden.");
Check(cancel.Attribute("Click")?.Value == "OnCancelClick", "Cancel must be wired to cancellation.");

XElement solve = controls.Single(control => control.Attribute(xaml + "Name")?.Value == "solveButton");
Check(solve.Attribute("IsDefault")?.Value == "True", "Solve must be the default button.");

Console.WriteLine($"UI contract checks: {checks} passed.");
