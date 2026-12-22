namespace WeakEnemiesIgnoreYou;

/// <summary>
/// Pure formatting rules for the ArmorBiome decision diagnostic line and the
/// equipped armor piece detail lines.
/// </summary>
internal static class ArmorBiomeDiagnosticRules
{
    public const string Prefix = "WeakEnemiesIgnoreYou armor: ";

    public struct ArmorIngredientEntry
    {
        public string Ingredient;
        public string Biome;
    }

    public struct ArmorPieceEntry
    {
        public string Piece;
        public string Biome;
        public ArmorIngredientEntry[] Ingredients;
    }

    public static string Format(in DiagnosticRules.Context context)
    {
        string enemyBiome = DiagnosticRules.FormatEnemyBiome(context.EnemyBiome);
        string playerBiome = DiagnosticRules.FormatPlayerBiome(context.PlayerBiome);
        string decision = DiagnosticRules.FormatDecision(context.Decision);
        string reason = DiagnosticRules.FormatReason(context.Reason);
        return $"{DiagnosticRules.Prefix}{context.PlayerName} armor biome={playerBiome} rank={context.PlayerRank}"
            + $" vs {context.EnemyName} origin={enemyBiome} rank={context.EnemyRank}"
            + $" margin={context.Margin} method=ArmorBiome decision={decision} reason={reason}.";
    }

    /// <summary>
    /// Formats one equipped armor piece with its retained biome and the list
    /// of recipe ingredients with the biome retained for each ingredient.
    /// </summary>
    public static string FormatArmorPiece(string playerName, in ArmorPieceEntry piece)
    {
        return $"{Prefix}{FormatName(playerName)} piece={FormatName(piece.Piece)}"
            + $" biome={FormatName(piece.Biome)} ingredients=[{FormatArmorIngredients(piece.Ingredients)}].";
    }

    /// <summary>
    /// Formats the final retained armor biome, its rank in BiomeOrder and the
    /// list of equipped armor pieces with their retained biomes.
    /// </summary>
    public static string FormatArmorSummary(
        string playerName,
        string armorBiome,
        int rank,
        ArmorPieceEntry[] pieces
    )
    {
        return $"{Prefix}{FormatName(playerName)} armor biome={FormatName(armorBiome)}"
            + $" rank={rank} pieces=[{FormatArmorPieces(pieces)}].";
    }

    private static string FormatArmorIngredients(ArmorIngredientEntry[] ingredients)
    {
        if (ingredients == null || ingredients.Length == 0)
            return "";
        string result = "";
        for (int i = 0; i < ingredients.Length; i++)
        {
            if (i > 0)
                result += ", ";
            result += $"{FormatName(ingredients[i].Ingredient)}={FormatName(ingredients[i].Biome)}";
        }
        return result;
    }

    private static string FormatArmorPieces(ArmorPieceEntry[] pieces)
    {
        if (pieces == null || pieces.Length == 0)
            return "";
        string result = "";
        for (int i = 0; i < pieces.Length; i++)
        {
            if (i > 0)
                result += ", ";
            result += $"{FormatName(pieces[i].Piece)}={FormatName(pieces[i].Biome)}";
        }
        return result;
    }

    private static string FormatName(string value)
    {
        return string.IsNullOrWhiteSpace(value) ? "none" : value;
    }
}
