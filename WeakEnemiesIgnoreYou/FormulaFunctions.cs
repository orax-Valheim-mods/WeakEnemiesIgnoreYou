using System;

namespace WeakEnemiesIgnoreYou;

/// <summary>
/// Math functions accepted by score formulas. Each function has a fixed
/// argument count and is evaluated in double precision with System.Math.
/// Function names are case-sensitive.
/// </summary>
internal static class FormulaFunctions
{
    internal sealed class Definition
    {
        private readonly Func<double[], double> _evaluate;

        public Definition(string name, int argumentCount, Func<double[], double> evaluate)
        {
            Name = name;
            ArgumentCount = argumentCount;
            _evaluate = evaluate;
        }

        public string Name { get; }

        public int ArgumentCount { get; }

        public double Evaluate(double[] arguments)
        {
            return _evaluate(arguments);
        }
    }

    private static readonly Definition[] Definitions =
    {
        new Definition("Abs", 1, arguments => Math.Abs(arguments[0])),
        new Definition("Acos", 1, arguments => Math.Acos(arguments[0])),
        new Definition("Asin", 1, arguments => Math.Asin(arguments[0])),
        new Definition("Atan", 1, arguments => Math.Atan(arguments[0])),
        new Definition("Atan2", 2, arguments => Math.Atan2(arguments[0], arguments[1])),
        new Definition("Ceiling", 1, arguments => Math.Ceiling(arguments[0])),
        new Definition("Cos", 1, arguments => Math.Cos(arguments[0])),
        new Definition("Exp", 1, arguments => Math.Exp(arguments[0])),
        new Definition("Floor", 1, arguments => Math.Floor(arguments[0])),
        new Definition(
            "IEEERemainder",
            2,
            arguments => Math.IEEERemainder(arguments[0], arguments[1])
        ),
        new Definition("Ln", 1, arguments => Math.Log(arguments[0])),
        new Definition("Log", 2, arguments => Math.Log(arguments[0], arguments[1])),
        new Definition("Log10", 1, arguments => Math.Log10(arguments[0])),
        new Definition("Max", 2, arguments => Math.Max(arguments[0], arguments[1])),
        new Definition("Min", 2, arguments => Math.Min(arguments[0], arguments[1])),
        new Definition("Pow", 2, arguments => Math.Pow(arguments[0], arguments[1])),
        new Definition(
            "Round",
            2,
            arguments =>
                Math.Round(arguments[0], Convert.ToInt32(arguments[1]), MidpointRounding.ToEven)
        ),
        new Definition("Sign", 1, arguments => Math.Sign(arguments[0])),
        new Definition("Sin", 1, arguments => Math.Sin(arguments[0])),
        new Definition("Sqrt", 1, arguments => Math.Sqrt(arguments[0])),
        new Definition("Tan", 1, arguments => Math.Tan(arguments[0])),
        new Definition("Truncate", 1, arguments => Math.Truncate(arguments[0])),
    };

    public static bool TryGet(string name, out Definition definition)
    {
        foreach (Definition candidate in Definitions)
        {
            if (string.Equals(candidate.Name, name, StringComparison.Ordinal))
            {
                definition = candidate;
                return true;
            }
        }
        definition = null;
        return false;
    }
}
