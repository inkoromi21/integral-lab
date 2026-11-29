# UI contract checks

`UiTests` is an isolated, headless executable that checks the persisted WPF UI contract without starting the application or compiling the WPF project. It parses `IntegralLab/MainWindow.xaml` only.

Checks include required named controls, input invalidation hooks, keyboard/window lifecycle hooks, accessible names and live regions, result/status surfaces, plot selector grouping, and solve/cancel wiring.

Run from the repository root with:

```sh
dotnet run --project UiTests/UiTests.csproj
```

The test intentionally does not inspect numerical algorithms or plot rendering.
