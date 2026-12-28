using System;
using System.Collections.Generic;
using System.Globalization;

namespace WeakEnemiesIgnoreYou;

/// <summary>
/// Recursive-descent parser for the score formula language. It turns
/// normalized formula text into an immutable FormulaExpression tree. The
/// parser knows decimal numbers, + - * / %, unary -, parentheses,
/// {placeholder} names bound to parameter indexes and calls to the functions
/// registered in FormulaFunctions. Roles, allowed placeholders per role,
/// default formulas and fallback rules stay in FormulaRules.
/// </summary>
internal sealed class FormulaParser
{
    private readonly string _text;
    private readonly string[] _parameterNames;
    private int _position;

    private FormulaParser(string text, string[] parameterNames)
    {
        _text = text;
        _parameterNames = parameterNames;
    }

    /// <summary>
    /// Parses text into an expression tree. parameterNames gives the name of
    /// each entry of the array passed to FormulaExpression.Evaluate. Returns
    /// false and sets error when the text is not a valid formula.
    /// </summary>
    public static bool TryParse(
        string text,
        string[] parameterNames,
        out FormulaExpression expression,
        out string error
    )
    {
        expression = null;
        error = null;
        if (string.IsNullOrEmpty(text))
        {
            error = "Formula is empty.";
            return false;
        }
        if (parameterNames == null)
        {
            error = "Missing placeholder names.";
            return false;
        }
        try
        {
            FormulaParser parser = new FormulaParser(text, parameterNames);
            expression = parser.ParseAdditive();
            parser.SkipWhitespace();
            if (!parser.IsAtEnd)
                throw parser.UnexpectedCharacter();
            return true;
        }
        catch (FormulaSyntaxException exception)
        {
            expression = null;
            error = exception.Message;
            return false;
        }
    }

    private bool IsAtEnd => _position >= _text.Length;

    private char Current => _text[_position];

    private FormulaExpression ParseAdditive()
    {
        FormulaExpression left = ParseMultiplicative();
        while (true)
        {
            if (TryConsume('+'))
            {
                left = new FormulaExpression.Binary(
                    FormulaExpression.BinaryOperator.Add,
                    left,
                    ParseMultiplicative()
                );
            }
            else if (TryConsume('-'))
            {
                left = new FormulaExpression.Binary(
                    FormulaExpression.BinaryOperator.Subtract,
                    left,
                    ParseMultiplicative()
                );
            }
            else
            {
                return left;
            }
        }
    }

    private FormulaExpression ParseMultiplicative()
    {
        FormulaExpression left = ParseUnary();
        while (true)
        {
            if (TryConsume('*'))
            {
                left = new FormulaExpression.Binary(
                    FormulaExpression.BinaryOperator.Multiply,
                    left,
                    ParseUnary()
                );
            }
            else if (TryConsume('/'))
            {
                left = new FormulaExpression.Binary(
                    FormulaExpression.BinaryOperator.Divide,
                    left,
                    ParseUnary()
                );
            }
            else if (TryConsume('%'))
            {
                left = new FormulaExpression.Binary(
                    FormulaExpression.BinaryOperator.Modulo,
                    left,
                    ParseUnary()
                );
            }
            else
            {
                return left;
            }
        }
    }

    private FormulaExpression ParseUnary()
    {
        if (TryConsume('-'))
            return new FormulaExpression.Negate(ParseUnary());
        return ParsePrimary();
    }

    private FormulaExpression ParsePrimary()
    {
        SkipWhitespace();
        if (IsAtEnd)
            throw new FormulaSyntaxException("Unexpected end of formula.");
        char character = Current;
        if (character == '(')
            return ParseParentheses();
        if (character == '{')
            return ParsePlaceholder();
        if (IsDigit(character) || character == '.')
            return ParseNumber();
        if (IsIdentifierStart(character))
            return ParseFunctionCall();
        throw UnexpectedCharacter();
    }

    private FormulaExpression ParseParentheses()
    {
        _position++;
        FormulaExpression inner = ParseAdditive();
        if (!TryConsume(')'))
        {
            if (IsAtEnd)
                throw new FormulaSyntaxException("Missing closing parenthesis.");
            throw UnexpectedCharacter();
        }
        return inner;
    }

    private FormulaExpression ParsePlaceholder()
    {
        int start = _position;
        int close = _text.IndexOf('}', start + 1);
        if (close < 0)
            throw new FormulaSyntaxException("Missing closing brace for placeholder.");
        string name = _text.Substring(start + 1, close - start - 1).Trim().ToLowerInvariant();
        if (name.Length == 0)
        {
            throw new FormulaSyntaxException(
                "Placeholder name is empty at position " + (start + 1) + "."
            );
        }
        int index = Array.IndexOf(_parameterNames, name);
        if (index < 0)
            throw new FormulaSyntaxException("Unknown placeholder '{" + name + "}'.");
        _position = close + 1;
        return new FormulaExpression.Placeholder(index);
    }

    private FormulaExpression ParseFunctionCall()
    {
        int start = _position;
        while (!IsAtEnd && IsIdentifierPart(Current))
            _position++;
        string name = _text.Substring(start, _position - start);
        if (!TryConsume('('))
        {
            throw new FormulaSyntaxException(
                "Unknown placeholder '"
                    + name
                    + "'. Placeholders must be written with braces, for example {"
                    + name
                    + "}."
            );
        }
        if (!FormulaFunctions.TryGet(name, out FormulaFunctions.Definition function))
            throw new FormulaSyntaxException("Unknown function '" + name + "'.");

        List<FormulaExpression> arguments = new List<FormulaExpression>();
        if (!TryConsume(')'))
        {
            while (true)
            {
                arguments.Add(ParseAdditive());
                if (TryConsume(','))
                    continue;
                if (TryConsume(')'))
                    break;
                if (IsAtEnd)
                    throw new FormulaSyntaxException("Missing closing parenthesis.");
                throw UnexpectedCharacter();
            }
        }
        if (arguments.Count != function.ArgumentCount)
        {
            throw new FormulaSyntaxException(
                "Function '"
                    + name
                    + "' expects "
                    + function.ArgumentCount
                    + " argument"
                    + (function.ArgumentCount == 1 ? "" : "s")
                    + ", got "
                    + arguments.Count
                    + "."
            );
        }
        return new FormulaExpression.FunctionCall(function, arguments.ToArray());
    }

    private FormulaExpression ParseNumber()
    {
        int start = _position;
        bool hasDigits = false;
        while (!IsAtEnd && IsDigit(Current))
        {
            _position++;
            hasDigits = true;
        }
        if (!IsAtEnd && Current == '.')
        {
            _position++;
            while (!IsAtEnd && IsDigit(Current))
            {
                _position++;
                hasDigits = true;
            }
        }
        if (!hasDigits)
            throw new FormulaSyntaxException("Invalid number at position " + (start + 1) + ".");
        if (!IsAtEnd && (Current == 'e' || Current == 'E'))
        {
            _position++;
            if (!IsAtEnd && (Current == '+' || Current == '-'))
                _position++;
            int exponentStart = _position;
            while (!IsAtEnd && IsDigit(Current))
                _position++;
            if (_position == exponentStart)
                throw new FormulaSyntaxException("Invalid number at position " + (start + 1) + ".");
        }
        string numberText = _text.Substring(start, _position - start);
        if (
            !double.TryParse(
                numberText,
                NumberStyles.Float,
                CultureInfo.InvariantCulture,
                out double value
            )
        )
            throw new FormulaSyntaxException("Invalid number '" + numberText + "'.");
        return new FormulaExpression.Constant(value);
    }

    private void SkipWhitespace()
    {
        while (!IsAtEnd && char.IsWhiteSpace(Current))
            _position++;
    }

    private bool TryConsume(char expected)
    {
        SkipWhitespace();
        if (IsAtEnd || Current != expected)
            return false;
        _position++;
        return true;
    }

    private FormulaSyntaxException UnexpectedCharacter()
    {
        return new FormulaSyntaxException(
            "Unexpected character '" + Current + "' at position " + (_position + 1) + "."
        );
    }

    private static bool IsDigit(char character)
    {
        return character >= '0' && character <= '9';
    }

    private static bool IsIdentifierStart(char character)
    {
        return char.IsLetter(character) || character == '_';
    }

    private static bool IsIdentifierPart(char character)
    {
        return char.IsLetterOrDigit(character) || character == '_';
    }

    private sealed class FormulaSyntaxException : Exception
    {
        public FormulaSyntaxException(string message)
            : base(message) { }
    }
}
