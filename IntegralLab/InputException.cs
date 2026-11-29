namespace IntegralLab;

/// <summary>Ошибка ввода или расчёта с понятным сообщением для пользователя.</summary>
public enum InputErrorKind {
  General,
  FormulaSyntax,
  FunctionEvaluation,
  NumericalLimit
}

public sealed class InputException(string message, InputErrorKind kind = InputErrorKind.General)
    : Exception(message) {
  public InputErrorKind Kind { get; } = kind;
}
