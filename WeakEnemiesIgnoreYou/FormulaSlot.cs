using System;

namespace WeakEnemiesIgnoreYou;

/// <summary>
/// Pure state of one configured score formula role: last text, compiled
/// configured formula, compiled role default formula and the one-time runtime
/// warning flag. GearScore wraps it with logging. No Unity or Valheim type is
/// referenced here.
/// </summary>
internal sealed class FormulaSlot
{
    private bool _initialized;
    private bool _runtimeWarningLogged;

    public FormulaSlot(FormulaRules.FormulaKind kind)
    {
        Kind = kind;
    }

    public FormulaRules.FormulaKind Kind { get; }
    public string Text { get; private set; }
    public FormulaRules.Formula Default { get; private set; }
    public FormulaRules.Formula Configured { get; private set; }

    /// <summary>
    /// Reloads the slot when its text differs from the last text. Returns true
    /// when the text changed and error receives the compile error, or null when
    /// the formula is valid. Returns false and leaves the slot unchanged when
    /// the text is identical, so the runtime warning flag is kept.
    /// </summary>
    public bool Reload(string text, out string error)
    {
        error = null;
        if (_initialized && string.Equals(text, Text, StringComparison.Ordinal))
            return false;
        _initialized = true;
        Text = text;
        _runtimeWarningLogged = false;
        if (Default == null)
        {
            FormulaRules.Compile(
                Kind,
                FormulaRules.GetDefaultFormula(Kind),
                out FormulaRules.Formula defaultFormula,
                out _
            );
            Default = defaultFormula;
        }
        if (!FormulaRules.Compile(Kind, text, out FormulaRules.Formula formula, out error))
        {
            Configured = null;
            return true;
        }
        Configured = formula;
        return true;
    }

    /// <summary>
    /// Evaluates the configured formula and falls back to the role default
    /// formula. warnFallback is true only for the first non-finite configured
    /// result since the last text change, so the adapter can log one warning.
    /// </summary>
    public float Evaluate(
        float armor,
        float weaponDamage,
        int level,
        float health,
        float stamina,
        float eitr,
        out bool warnFallback
    )
    {
        float score = FormulaRules.EvaluateOrFallback(
            Configured,
            Default,
            armor,
            weaponDamage,
            level,
            health,
            stamina,
            eitr,
            out bool configuredFailed
        );
        warnFallback = false;
        if (!configuredFailed || _runtimeWarningLogged)
            return score;
        _runtimeWarningLogged = true;
        warnFallback = true;
        return score;
    }
}
