using System;

namespace WeakEnemiesIgnoreYou;

/// <summary>
/// Immutable syntax tree produced by FormulaParser. Evaluate runs in double
/// precision on the parameter array passed by the caller. An expression never
/// changes after parsing, so one instance can be evaluated from any thread
/// without a lock. The tree does not clamp inputs or results and leaves
/// fallback handling to FormulaRules.
/// </summary>
internal abstract class FormulaExpression
{
    /// <summary>
    /// Returns true when the expression reads at least one placeholder.
    /// </summary>
    public abstract bool HasPlaceholders { get; }

    /// <summary>
    /// Evaluates the expression. parameters holds the placeholder values in
    /// the order passed to FormulaParser.TryParse.
    /// </summary>
    public abstract double Evaluate(double[] parameters);

    internal sealed class Constant : FormulaExpression
    {
        private readonly double _value;

        public Constant(double value)
        {
            _value = value;
        }

        public override bool HasPlaceholders => false;

        public override double Evaluate(double[] parameters)
        {
            return _value;
        }
    }

    internal sealed class Placeholder : FormulaExpression
    {
        private readonly int _index;

        public Placeholder(int index)
        {
            _index = index;
        }

        public override bool HasPlaceholders => true;

        public override double Evaluate(double[] parameters)
        {
            return parameters[_index];
        }
    }

    internal sealed class Negate : FormulaExpression
    {
        private readonly FormulaExpression _operand;

        public Negate(FormulaExpression operand)
        {
            _operand = operand;
        }

        public override bool HasPlaceholders => _operand.HasPlaceholders;

        public override double Evaluate(double[] parameters)
        {
            return -_operand.Evaluate(parameters);
        }
    }

    internal enum BinaryOperator
    {
        Add,
        Subtract,
        Multiply,
        Divide,
        Modulo,
    }

    internal sealed class Binary : FormulaExpression
    {
        private readonly BinaryOperator _operator;
        private readonly FormulaExpression _left;
        private readonly FormulaExpression _right;

        public Binary(
            BinaryOperator binaryOperator,
            FormulaExpression left,
            FormulaExpression right
        )
        {
            _operator = binaryOperator;
            _left = left;
            _right = right;
        }

        public override bool HasPlaceholders => _left.HasPlaceholders || _right.HasPlaceholders;

        public override double Evaluate(double[] parameters)
        {
            double left = _left.Evaluate(parameters);
            double right = _right.Evaluate(parameters);
            switch (_operator)
            {
                case BinaryOperator.Add:
                    return left + right;
                case BinaryOperator.Subtract:
                    return left - right;
                case BinaryOperator.Multiply:
                    return left * right;
                case BinaryOperator.Divide:
                    return left / right;
                default:
                    return left % right;
            }
        }
    }

    internal sealed class FunctionCall : FormulaExpression
    {
        private readonly FormulaFunctions.Definition _function;
        private readonly FormulaExpression[] _arguments;

        public FunctionCall(FormulaFunctions.Definition function, FormulaExpression[] arguments)
        {
            _function = function;
            _arguments = arguments;
        }

        public override bool HasPlaceholders
        {
            get
            {
                foreach (FormulaExpression argument in _arguments)
                {
                    if (argument.HasPlaceholders)
                        return true;
                }
                return false;
            }
        }

        public override double Evaluate(double[] parameters)
        {
            double[] values = new double[_arguments.Length];
            for (int index = 0; index < _arguments.Length; index++)
                values[index] = _arguments[index].Evaluate(parameters);
            return _function.Evaluate(values);
        }
    }
}
