using System;
using System.Collections.Generic;
using System.Text;

namespace WeakEnemiesIgnoreYou;

/// <summary>
/// Front-end for the configurable score formula. Player formulas support
/// {armor}, {weapon}, {health}, {stamina} and {eitr}; enemy formulas support
/// {armor}, {weapon}, {level} and {health}. The formula is normalized and
/// parsed once when the configuration is loaded, then evaluated from the
/// immutable expression tree with clamped double parameters.
/// </summary>
internal static class FormulaRules
{
    public const string DefaultFormula = "{armor} + {weapon} + {health} + {stamina} + {eitr}";

    public const string DefaultEnemyFormula = "({armor} + {health}) * 7";

    public const int MaxFormulaLength = 512;

    internal const float SampleArmor = 3.5f;
    internal const float SampleWeapon = 5f;
    internal const int SampleLevel = 2;
    internal const float SampleHealth = 100f;
    internal const float SampleStamina = 50f;
    internal const float SampleEitr = 25f;

    /// <summary>
    /// Formula role. Selects the error label, the empty-formula error, the
    /// placeholder list and the allowed placeholders.
    /// </summary>
    internal enum FormulaKind
    {
        Player,
        Enemy,
    }

    private sealed class Role
    {
        private readonly string[] _allowedParameters;

        public Role(
            string label,
            string defaultText,
            string emptyError,
            string placeholderList,
            string[] allowedParameters
        )
        {
            Label = label;
            DefaultText = defaultText;
            EmptyError = emptyError;
            PlaceholderList = placeholderList;
            _allowedParameters = allowedParameters;
        }

        public string Label { get; }
        public string DefaultText { get; }
        public string EmptyError { get; }
        public string PlaceholderList { get; }

        public bool IsAllowed(string name)
        {
            return Array.IndexOf(_allowedParameters, name) >= 0;
        }
    }

    private static readonly Role PlayerRole = new Role(
        "ScoreFormula",
        DefaultFormula,
        "Formula is empty.",
        "{armor}, {weapon}, {health}, {stamina} or {eitr}",
        new[] { "armor", "weapon", "health", "stamina", "eitr" }
    );

    private static readonly Role EnemyRole = new Role(
        "EnemyScoreFormula",
        DefaultEnemyFormula,
        "Formula cannot be empty for enemies.",
        "{armor}, {weapon}, {level} or {health}",
        new[] { "armor", "weapon", "level", "health" }
    );

    // Placeholder names in the order of the parameter array passed to
    // FormulaExpression.Evaluate.
    private static readonly string[] ParameterNames =
    {
        "armor",
        "weapon",
        "level",
        "health",
        "stamina",
        "eitr",
    };

    /// <summary>
    /// Compiled score formula. Inputs are clamped to non-negative armor,
    /// weapon damage, health, stamina and Eitr and a level of at least 1.
    /// A non-numeric or non-finite result returns NaN so the caller can fall
    /// back to the role's default formula. Negative results are clamped to 0.
    /// The parsed expression tree is immutable, so evaluations need no lock.
    /// </summary>
    public sealed class Formula
    {
        internal const int NoFastPath = 0;
        internal const int DefaultPlayerFastPath = 1;
        internal const int DefaultEnemyFastPath = 2;

        private readonly FormulaExpression _expression;
        private readonly int _fastPath;

        internal Formula(FormulaExpression expression, int fastPath)
        {
            _expression = expression;
            _fastPath = fastPath;
        }

        internal bool UsesFastPath => _fastPath != NoFastPath;

        internal string LastError { get; private set; }

        public float Evaluate(
            float armor,
            float weaponDamage,
            int level,
            float health,
            float stamina,
            float eitr
        )
        {
            return EvaluateNumber(armor, weaponDamage, level, health, stamina, eitr, out _);
        }

        /// <summary>
        /// Evaluates the formula and reports whether evaluation succeeded. A
        /// numeric but non-finite result returns NaN with numeric set to true;
        /// an evaluation exception returns NaN with numeric set to false and
        /// stores the exception type and message in LastError.
        /// </summary>
        internal float EvaluateNumber(
            float armor,
            float weaponDamage,
            int level,
            float health,
            float stamina,
            float eitr,
            out bool numeric
        )
        {
            if (_fastPath != NoFastPath)
            {
                // Arithmetic shortcut for the default formulas: same clamping,
                // double precision and non-finite rules as the parsed-expression
                // path, without building the parameter array.
                numeric = true;
                double value;
                if (_fastPath == DefaultEnemyFastPath)
                {
                    value = ((double)Math.Max(0f, armor) + (double)Math.Max(0f, health)) * 7d;
                }
                else
                {
                    value =
                        (double)Math.Max(0f, armor)
                        + (double)Math.Max(0f, weaponDamage)
                        + (double)Math.Max(0f, health)
                        + (double)Math.Max(0f, stamina)
                        + (double)Math.Max(0f, eitr);
                }
                if (double.IsNaN(value) || double.IsInfinity(value))
                    return float.NaN;
                float fastScore = (float)value;
                if (float.IsNaN(fastScore) || float.IsInfinity(fastScore))
                    return float.NaN;
                return Math.Max(0f, fastScore);
            }
            try
            {
                // Order must match ParameterNames.
                double[] parameters =
                {
                    (double)Math.Max(0f, armor),
                    (double)Math.Max(0f, weaponDamage),
                    (double)Math.Max(1, level),
                    (double)Math.Max(0f, health),
                    (double)Math.Max(0f, stamina),
                    (double)Math.Max(0f, eitr),
                };
                double value = _expression.Evaluate(parameters);
                numeric = true;
                if (double.IsNaN(value) || double.IsInfinity(value))
                    return float.NaN;
                float score = (float)value;
                if (float.IsNaN(score) || float.IsInfinity(score))
                    return float.NaN;
                return Math.Max(0f, score);
            }
            catch (Exception exception)
            {
                numeric = false;
                LastError = exception.GetType().Name + ": " + exception.Message;
                return float.NaN;
            }
        }
    }

    /// <summary>
    /// Returns the error label of a role: ScoreFormula for players and
    /// EnemyScoreFormula for enemies.
    /// </summary>
    public static string GetLabel(FormulaKind kind)
    {
        return GetRole(kind).Label;
    }

    /// <summary>
    /// Returns the default formula text of a role.
    /// </summary>
    public static string GetDefaultFormula(FormulaKind kind)
    {
        return GetRole(kind).DefaultText;
    }

    /// <summary>
    /// Compiles a formula for the given role with the built-in parser and
    /// returns an error message when the syntax, placeholders, function names
    /// or result type are invalid. Player formulas reject {level}; enemy
    /// formulas reject {stamina} and {eitr} and cannot be empty.
    /// </summary>
    public static bool Compile(FormulaKind kind, string text, out Formula formula, out string error)
    {
        Role role = GetRole(kind);
        formula = null;
        error = null;
        if (!TryNormalize(text, role, out string normalized, out error))
            return false;
        if (
            !FormulaParser.TryParse(
                normalized,
                ParameterNames,
                out FormulaExpression expression,
                out error
            )
        )
            return false;

        bool isDefaultFormula = string.Equals(
            normalized,
            role.DefaultText,
            StringComparison.Ordinal
        );
        Formula compiled = new Formula(
            expression,
            isDefaultFormula
                ? (
                    kind == FormulaKind.Enemy
                        ? Formula.DefaultEnemyFastPath
                        : Formula.DefaultPlayerFastPath
                )
                : Formula.NoFastPath
        );
        // Non-zero sample values keep divisions by stat placeholders valid at compile time.
        float sample = compiled.EvaluateNumber(
            SampleArmor,
            SampleWeapon,
            SampleLevel,
            SampleHealth,
            SampleStamina,
            SampleEitr,
            out bool numeric
        );
        if (!numeric)
        {
            error = role.Label + " failed to evaluate. Details: " + compiled.LastError;
            return false;
        }
        // A formula without placeholders always returns the same result, so a non-finite one is
        // invalid.
        if (float.IsNaN(sample) && !expression.HasPlaceholders)
        {
            error =
                role.Label + " must return a finite number (check division by zero or overflow).";
            return false;
        }
        formula = compiled;
        return true;
    }

    /// <summary>
    /// Evaluates the configured formula and returns the role's default formula
    /// result when the configured formula is missing or returns NaN. Sets
    /// configuredFailed when a non-null configured formula returns NaN. Returns
    /// NaN when the default formula is missing or returns NaN, so the caller can
    /// use its last-resort score.
    /// </summary>
    public static float EvaluateOrFallback(
        Formula configured,
        Formula fallback,
        float armor,
        float weaponDamage,
        int level,
        float health,
        float stamina,
        float eitr,
        out bool configuredFailed
    )
    {
        configuredFailed = false;
        if (configured != null)
        {
            float score = configured.Evaluate(armor, weaponDamage, level, health, stamina, eitr);
            if (!float.IsNaN(score))
                return score;
            configuredFailed = true;
        }
        if (fallback != null)
            return fallback.Evaluate(armor, weaponDamage, level, health, stamina, eitr);
        return float.NaN;
    }

    private static Role GetRole(FormulaKind kind)
    {
        return kind == FormulaKind.Enemy ? EnemyRole : PlayerRole;
    }

    private static string UnknownPlaceholderError(Role role, string name)
    {
        return $"Unknown placeholder '{{{name}}}'. Use {role.PlaceholderList}.";
    }

    private static bool TryNormalize(
        string text,
        Role role,
        out string normalized,
        out string error
    )
    {
        normalized = null;
        error = null;
        if (text == null)
        {
            error = role.EmptyError;
            return false;
        }

        StringBuilder builder = new StringBuilder(text.Length);
        Stack<bool> functionParens = new Stack<bool>();
        for (int index = 0; index < text.Length; index++)
        {
            char character = text[index];
            switch (character)
            {
                case '×':
                    builder.Append('*');
                    break;
                case '÷':
                    builder.Append('/');
                    break;
                case '−':
                case '–':
                    builder.Append('-');
                    break;
                case '\u00A0':
                    builder.Append(' ');
                    break;
                case '{':
                {
                    int close = text.IndexOf('}', index + 1);
                    if (close < 0)
                    {
                        error = "Missing closing brace for placeholder.";
                        return false;
                    }
                    string name = text.Substring(index + 1, close - index - 1)
                        .Trim()
                        .ToLowerInvariant();
                    if (!role.IsAllowed(name))
                    {
                        error = UnknownPlaceholderError(role, name);
                        return false;
                    }
                    builder.Append('{').Append(name).Append('}');
                    index = close;
                    break;
                }
                case '}':
                    error = "Unexpected closing brace.";
                    return false;
                case '(':
                    functionParens.Push(IsFunctionParen(text, index));
                    builder.Append(character);
                    break;
                case ')':
                    if (functionParens.Count > 0)
                        functionParens.Pop();
                    builder.Append(character);
                    break;
                case ',':
                    bool insideFunctionArguments =
                        functionParens.Count > 0 && functionParens.Peek();
                    bool decimalComma =
                        !insideFunctionArguments
                        && index > 0
                        && index + 1 < text.Length
                        && char.IsDigit(text[index - 1])
                        && char.IsDigit(text[index + 1]);
                    builder.Append(decimalComma ? '.' : character);
                    break;
                default:
                    builder.Append(character);
                    break;
            }
        }

        normalized = builder.ToString().Trim();
        if (normalized.Length == 0)
        {
            error = role.EmptyError;
            return false;
        }
        if (normalized.Length > MaxFormulaLength)
        {
            error = $"Formula is too long (maximum {MaxFormulaLength} characters).";
            return false;
        }
        return true;
    }

    private static bool IsFunctionParen(string text, int openIndex)
    {
        for (int index = openIndex - 1; index >= 0; index--)
        {
            char previous = text[index];
            if (char.IsWhiteSpace(previous))
                continue;
            return char.IsLetter(previous) || previous == '_';
        }
        return false;
    }
}
