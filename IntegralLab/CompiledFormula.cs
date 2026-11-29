namespace IntegralLab;

internal sealed record CompiledFormula(string Expression, FormulaNode Root) {
  public double evaluate(double x) => Root.at(x);
  public Interval enclose(double left, double right) => Root.over(new(left, right));
}

internal sealed record FormulaNode(string operation, FormulaNode? left = null,
    FormulaNode? right = null, double number = 0) {
  private double? constant => operation switch {
    "number" => number,
    "pi" => Math.PI,
    "e" => Math.E,
    "neg" when left!.constant.HasValue => -left.constant.Value,
    _ => null
  };

  public double at(double x) {
    double value = calculate(x);
    return double.IsFinite(value) ? value : double.NaN;
  }

  private double calculate(double x) {
    if (operation == "x") {
      return x;
    }
    if (constant is double c) {
      return c;
    }
    double a = left!.at(x);
    if (!double.IsFinite(a)) {
      return double.NaN;
    }
    if (right is not null) {
      double b = right.at(x);
      if (!double.IsFinite(b)) {
        return double.NaN;
      }
      return operation switch {
        "+" => a + b,
        "-" => a - b,
        "*" => a * b,
        "/" => a / b,
        "^" => Math.Pow(a, b),
        _ => double.NaN
      };
    }
    return operation switch {
      "neg" => -a,
      "sign" when !double.IsNaN(a) => Math.Sign(a),
      "atan" => Math.Atan(a),
      "tanh" => Math.Tanh(a),
      "sin" => Math.Sin(a),
      "cos" => Math.Cos(a),
      "tan" => Math.Tan(a),
      "sqrt" => Math.Sqrt(a),
      "ln" => Math.Log(a),
      "log" => Math.Log10(a),
      "exp" => Math.Exp(a),
      "abs" => Math.Abs(a),
      _ => double.NaN
    };
  }

  private static Interval EncloseZeroBasedPower(Interval a, Interval b) {
    var atUpper = (Interval.point(a.upper).logarithm() * b).exponential();
    return atUpper.valid ? new Interval(0, atUpper.upper) : Interval.invalid;
  }

  public bool HasConservativeArithmeticEnclosure => operation switch {
    "x" or "number" or "pi" or "e" => true,
    "neg" => left!.HasConservativeArithmeticEnclosure,
    "+" or "-" or "*" or "/" => left!.HasConservativeArithmeticEnclosure
        && right!.HasConservativeArithmeticEnclosure,
    "^" => left!.HasConservativeArithmeticEnclosure && right!.operation == "number"
        && right.number >= 0 && right.number <= 1024 && right.number == Math.Truncate(right.number),
    _ => false
  };

  public Interval over(Interval x) {
    if (operation == "x") {
      return x;
    }
    if (operation == "number") {
      return Interval.literal(number);
    }
    if (operation == "pi") {
      return Interval.pi;
    }
    if (operation == "e") {
      return new(Math.BitDecrement(Math.E), Math.BitIncrement(Math.E));
    }
    var a = left!.over(x);
    if (operation == "neg") {
      return -a;
    }
    if (right is not null) {
      var b = right.over(x);
      return operation switch {
        "+" => a + b,
        "-" => a - b,
        "*" => a * b,
        "/" => a / b,
        "^" when right.constant is double n && n == Math.Truncate(n) && Math.Abs(n) <= 1024
            => a.power((int)n),
        "^" when a.valid && a.lower == 0 && b.valid && b.lower > 0 =>
            a.upper == 0 ? Interval.point(0) : EncloseZeroBasedPower(a, b),
        "^" => (a.logarithm() * b).exponential(),
        _ => Interval.invalid
      };
    }
    return operation switch {
      "sign" => !a.valid ? Interval.invalid : a.lower > 0 ? Interval.point(1)
          : a.upper < 0 ? Interval.point(-1) : new(Math.Sign(a.lower), Math.Sign(a.upper)),
      "atan" => a.arctangent(),
      "tanh" => a.hyperbolicTangent(),
      "sin" => a.sine(),
      "cos" => a.cosine(),
      "tan" => a.sine() / a.cosine(),
      "sqrt" => a.squareRoot(),
      "ln" => a.logarithm(),
      "log" => a.logarithm() / Interval.ln10,
      "exp" => a.exponential(),
      "abs" => a.absolute(),
      _ => Interval.invalid
    };
  }
}
