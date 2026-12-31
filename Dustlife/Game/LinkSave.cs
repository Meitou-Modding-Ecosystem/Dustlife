// Dustlife (A-Life for Kenshi) for Meitou. Author: PZA. Licence: GPLv3 or later.
namespace Dustlife.Game;

/// <summary>
/// The link sections a save keeps after the war: the overruns waiting for TWR's town-fell (<see cref="WastelandLink"/>), the outlaw
/// strike times (<see cref="OutlawLink"/>), and (since 0.8.0) the town impact wear (<see cref="TownImpact"/>) and town overrides
/// (<see cref="TownOverrides"/>). Each is read whole or not at all; older saves that end earlier leave the later sections empty.
/// </summary>
public static class LinkSave
{
    /// <summary>What a read kept; <paramref name="Damage"/> is the log line when a section was damaged, else null.</summary>
    public readonly record struct Result(int Overruns, int OutlawTimes, string? Damage, int TownImpactCount = 0, int TownOverrideCount = 0);

    /// <summary>The save errors the readers throw on a damaged section (EndOfStreamException is an IOException).</summary>
    public static bool IsDamage(Exception e) => e is InvalidDataException or IOException;

    public static Result Read(Stream stream, Core.World w, WastelandLink twr, OutlawLink outlaws) =>
        Read(stream, w, twr, outlaws, null, null);

    public static Result Read(Stream stream, Core.World w, WastelandLink twr, OutlawLink outlaws, TownImpact? impact, TownOverrides? overrides)
    {
        int waiting;
        try
        {
            waiting = twr.Read(stream, w);
        }
        catch (Exception e) when (IsDamage(e))
        {
            twr.Clear();
            outlaws.Clear();
            impact?.Clear();
            overrides?.Clear();
            return new(0, 0, $"the save's waiting overruns could not be read ({e.Message}): none kept, nor the outlaw strike times after them");
        }

        int outlawCount;
        try
        {
            outlawCount = outlaws.Read(stream);
        }
        catch (Exception e) when (IsDamage(e))
        {
            outlaws.Clear();
            impact?.Clear();
            overrides?.Clear();
            return new(waiting, 0, $"the save's outlaw strike times could not be read ({e.Message}): none kept; {waiting} overruns kept");
        }

        int impactCount = 0;
        if (impact != null && stream.Position < stream.Length)
        {
            try
            {
                impactCount = impact.Read(stream);
            }
            catch (Exception e) when (IsDamage(e))
            {
                impact.Clear();
                overrides?.Clear();
                return new(waiting, outlawCount, $"the save's town wear could not be read ({e.Message}): none kept; {waiting} overruns kept");
            }
        }

        int overrideCount = 0;
        if (overrides != null && stream.Position < stream.Length)
        {
            try
            {
                overrideCount = overrides.Read(stream);
            }
            catch (Exception e) when (IsDamage(e))
            {
                overrides.Clear();
                return new(waiting, outlawCount, $"the save's town takeovers could not be read ({e.Message}): none kept; {impactCount} town wear entries kept", impactCount, 0);
            }
        }

        return new(waiting, outlawCount, null, impactCount, overrideCount);
    }
}
