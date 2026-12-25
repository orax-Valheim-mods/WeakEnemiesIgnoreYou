namespace WeakEnemiesIgnoreYou;

/// <summary>
/// Pure fear rule, free of Unity and Valheim types so it can be tested from the
/// command line. The game adapters fill an Input from the live characters.
/// </summary>
internal static class FearRules
{
    public enum Decision
    {
        Vanilla,
        Fear,
        Retaliation,
    }

    public struct Input
    {
        public bool Enabled;
        public bool ExcludeBosses;
        public bool ExcludeDungeons;
        public bool SelfDead;
        public bool SelfTamed;
        public bool TargetIsPlayer;
        public bool TargetDead;
        public bool SelfIsBoss;
        public bool SelfInDungeon;
        public bool HostileToTarget;
        public bool IsRetaliating;
        public bool TargetWearsCrown;
        public bool PlayerStronger;
        public string ScoringFailureReason;
    }

    /// <summary>
    /// True when the enemy fears the player: the mod is enabled, the player
    /// does not wear the Crown of Valheim, the enemy is a living non-tamed
    /// enemy that is not an excluded boss or dungeon enemy, hostile to the
    /// player, and the selected scoring method reports the player stronger.
    /// </summary>
    public static bool ShouldFear(in Input input)
    {
        if (!PassesCheapGates(in input))
            return false;
        return input.PlayerStronger;
    }

    /// <summary>
    /// Returns true when every gate that does not depend on the scoring
    /// comparison lets the fear rule continue. The adapter uses it to skip
    /// the scoring evaluation, the expensive part, when a gate already
    /// decides that the enemy does not fear the player.
    /// </summary>
    public static bool PassesCheapGates(in Input input)
    {
        if (!input.Enabled || input.TargetWearsCrown)
            return false;
        if (input.SelfDead || input.SelfTamed)
            return false;
        if (!input.TargetIsPlayer || input.TargetDead)
            return false;
        if (input.ExcludeBosses && input.SelfIsBoss)
            return false;
        if (input.ExcludeDungeons && input.SelfInDungeon)
            return false;
        if (!input.HostileToTarget)
            return false;
        return true;
    }

    /// <summary>
    /// True when the enemy should ignore the player right now: it fears the
    /// player and is not retaliating against them. The adapter sets
    /// IsRetaliating while the enemy still targets its attacker; retaliation
    /// applies regardless of the level, gear score or armor biome of the enemy.
    /// </summary>
    public static bool IsFeared(in Input input)
    {
        if (!ShouldFear(in input))
            return false;
        if (input.IsRetaliating)
            return false;
        return true;
    }

    /// <summary>
    /// Returns the decision for diagnostics: vanilla aggression when the fear
    /// rule does not apply, fear when the enemy ignores the player, and
    /// retaliation when the enemy would fear the player but targets its
    /// attacker. Does not change the targeting rules.
    /// </summary>
    public static Decision GetDecision(in Input input)
    {
        if (!ShouldFear(in input))
            return Decision.Vanilla;
        return input.IsRetaliating ? Decision.Retaliation : Decision.Fear;
    }

    /// <summary>
    /// Returns the reason for the diagnostic decision, checked in the same
    /// order as ShouldFear. A fear decision reports that the player is
    /// stronger; a retaliation decision reports the active target exception.
    /// </summary>
    public static string GetReason(in Input input)
    {
        if (!input.Enabled)
            return "mod disabled";
        if (input.TargetWearsCrown)
            return "Crown of Valheim equipped";
        if (input.SelfDead)
            return "dead enemy";
        if (input.SelfTamed)
            return "tamed enemy";
        if (!input.TargetIsPlayer)
            return "target is not a player";
        if (input.TargetDead)
            return "dead player";
        if (input.ExcludeBosses && input.SelfIsBoss)
            return "boss excluded";
        if (input.ExcludeDungeons && input.SelfInDungeon)
            return "dungeon excluded";
        if (!input.HostileToTarget)
            return "not hostile to player";
        if (!input.PlayerStronger)
            return string.IsNullOrEmpty(input.ScoringFailureReason)
                ? "player is not stronger"
                : input.ScoringFailureReason;
        return input.IsRetaliating
            ? "targets attacker while player is stronger"
            : "player is stronger";
    }
}
