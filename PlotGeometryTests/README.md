# Plot geometry checks

Headless executable checks for the plot viewport and coordinate transform. It links only `IntegralLab/PlotViewport.cs` and `IntegralLab/PlotTransform.cs`, with tiny WPF/Problem stubs, so it runs on macOS without WPF and does not start the application.

Coverage includes screen-coordinate orientation, edge/center mapping, inverse round trips, rectangle mapping, viewport fitting, equal-scale framing, anchored zoom, panning, and rejection of unusable viewports. Mathematical integration stages and `IntegralPlot.cs` are intentionally excluded.

Run from the repository root:

```sh
dotnet run --project PlotGeometryTests/PlotGeometryTests.csproj
```
