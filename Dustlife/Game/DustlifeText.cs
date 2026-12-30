// Dustlife (A-Life for Kenshi) for Meitou: the war's news in the game's language. Author: PZA. Licence: GPLv3 or later.
using GutenStructure.Localisation;

namespace Dustlife.Game;

/// <summary>
/// The core's sentences (<see cref="Core.Text.English"/>) in the game's language, from the mod's catalogues (<c>Dustlife/Locale</c>,
/// GutenStructure docs/translations.md). The core stays free of the game; the running world gets this table.
/// </summary>
static class DustlifeText
{
    /// <summary>
    /// The core's table for the game's language: each English sentence's translation, the English where a catalogue has none.
    /// </summary>
    public static Core.Text War() => new(Core.Text.English.ToDictionary(kv => kv.Key, kv => ModText.Get(kv.Value), StringComparer.Ordinal));

    /// <summary>
    /// "1 day" or "N days" (at least one), in the game's language.
    /// </summary>
    public static string Days(double days)
    {
        int n = Math.Max(1, (int)Math.Round(days));
        return n == 1 ? ModText.Get("1 day") : ModText.Format("{1} days", n);
    }

    /// <summary>
    /// "N hours" (at least one), in the game's language.
    /// </summary>
    public static string Hours(double hours)
    {
        int n = Math.Max(1, (int)Math.Round(hours));
        return n == 1 ? ModText.Get("1 hour") : ModText.Format("{1} hours", n);
    }
}
