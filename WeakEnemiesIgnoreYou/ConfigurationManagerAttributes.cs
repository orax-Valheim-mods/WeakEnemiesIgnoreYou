namespace WeakEnemiesIgnoreYou;

/// <summary>
/// Display attributes read by BepInEx ConfigurationManager from config entry
/// tags. Keep the class name and field names unchanged so configuration
/// managers can recognize them without an assembly reference.
/// </summary>
internal sealed class ConfigurationManagerAttributes
{
    /// <summary>
    /// When true, ConfigurationManager shows the value without allowing edits.
    /// </summary>
    public bool? ReadOnly;
}
