using System;
using System.Linq;
using System.Numerics;
using Dalamud.Game.ClientState.Objects.SubKinds;

namespace Huntsman.Automation;

/// <summary>What to do during a break.</summary>
public enum BreakActivity
{
    WanderCity,
    StandStill,
}

/// <summary>
/// Makes a hunt look less like a bot: uneven reaction times, varied targets and paths, and breaks.
/// Modelled on the humanizer in Auto FATE Grind (pacing, city breaks, re-rolled break counts).
/// </summary>
public sealed class Humanizer(Configuration config)
{
    private readonly Random rng = new();

    /// <summary>The three starting cities: New Gridania, Limsa Lominsa Lower Decks and Ul'dah - Steps of Nald.</summary>
    public static readonly (uint AetheryteId, string Name)[] BreakCities = [(2, "Gridania"), (8, "Limsa Lominsa"), (9, "Ul'dah")];

    public bool Enabled => config.HumanizerEnabled;

    /// <summary>
    /// A reaction delay: mostly short, now and then a longer pause, like a person glancing away.
    /// Zero when pacing is off.
    /// </summary>
    public TimeSpan ReactionDelay()
    {
        if (!Enabled || !config.PacingEnabled)
            return TimeSpan.Zero;
        var min = Math.Min(config.ReactionDelayMin, config.ReactionDelayMax);
        var max = Math.Max(config.ReactionDelayMin, config.ReactionDelayMax);
        var r = rng.NextDouble();
        return TimeSpan.FromSeconds(min + (max - min) * r * r * r);
    }

    /// <summary>Kills until the next break, re-rolled each time.</summary>
    public int RollKillsUntilBreak()
        => rng.Next(Math.Min(config.BreakEveryKillsMin, config.BreakEveryKillsMax), Math.Max(config.BreakEveryKillsMin, config.BreakEveryKillsMax) + 1);

    public TimeSpan RollBreakLength()
    {
        var min = Math.Min(config.BreakMinutesMin, config.BreakMinutesMax);
        var max = Math.Max(config.BreakMinutesMin, config.BreakMinutesMax);
        return TimeSpan.FromMinutes(min + (max - min) * rng.NextDouble());
    }

    public bool BreaksOn => Enabled && config.BreaksEnabled;

    /// <summary>A random enabled break city, or null if none is enabled or unlocked.</summary>
    public (uint AetheryteId, string Name)? PickCity()
    {
        var options = BreakCities.Where(c => config.BreakCities.Contains(c.AetheryteId) && GameActions.IsAetheryteUnlocked(c.AetheryteId)).ToList();
        return options.Count == 0 ? null : options[rng.Next(options.Count)];
    }

    /// <summary>How long to stand at a bell, board or vendor during a break: 8 to 25 seconds.</summary>
    public TimeSpan SpotPause() => TimeSpan.FromSeconds(8 + rng.NextDouble() * 17);

    /// <summary>A random index, favouring the start of a nearest-first list.</summary>
    public int Pick(int count)
    {
        var r = rng.NextDouble();
        return Math.Min(count - 1, (int)(r * r * count));
    }

    /// <summary>Moves a patrol destination a few yalms so repeat trips don't trace the same line.</summary>
    public Vector2 Jitter(Vector2 point)
    {
        if (!Enabled || !config.VaryPaths)
            return point;
        var angle = rng.NextDouble() * Math.PI * 2;
        var distance = rng.NextDouble() * 8;
        return point + new Vector2((float)(Math.Cos(angle) * distance), (float)(Math.Sin(angle) * distance));
    }

    /// <summary>Index into a nearest-first list: usually the nearest, sometimes the second or third.</summary>
    public int PickTarget(int count)
    {
        if (!Enabled || !config.VaryTargets || count <= 1)
            return 0;
        var r = rng.NextDouble();
        return r < 0.6 ? 0 : r < 0.9 ? Math.Min(1, count - 1) : Math.Min(2, count - 1);
    }

    /// <summary>A Game Master nearby (online status 1 to 3 are GM statuses).</summary>
    public static bool GameMasterNearby()
        => Plugin.ObjectTable.OfType<IPlayerCharacter>().Any(p => p.OnlineStatus.RowId is >= 1 and <= 3);
}
