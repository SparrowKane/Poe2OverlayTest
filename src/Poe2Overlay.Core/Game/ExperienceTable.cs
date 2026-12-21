namespace Poe2Overlay.Core.Game;

/// <summary>
/// Total experience needed to reach each character level (1-100). Path of Exile 2 uses the same table as Path of
/// Exile 1; these values are the ones read from the 1.0.0 game files (exiledb.com) and match the in-game bar.
/// The game stores total experience, so the progress inside a level is (xp - TotalFor(level)) / (TotalFor(level + 1) - TotalFor(level)).
/// </summary>
public static class ExperienceTable
{
    public const int MaxLevel = 100;

    // Index 0 is level 1.
    private static readonly ulong[] Totals =
    {
        0UL, 525UL, 1760UL, 3781UL, 7184UL,
        12186UL, 19324UL, 29377UL, 43181UL, 61693UL,
        85990UL, 117506UL, 157384UL, 207736UL, 269997UL,
        346462UL, 439268UL, 551295UL, 685171UL, 843709UL,
        1030734UL, 1249629UL, 1504995UL, 1800847UL, 2142652UL,
        2535122UL, 2984677UL, 3496798UL, 4080655UL, 4742836UL,
        5490247UL, 6334393UL, 7283446UL, 8348398UL, 9541110UL,
        10874351UL, 12361842UL, 14018289UL, 15859432UL, 17905634UL,
        20171471UL, 22679999UL, 25456123UL, 28517857UL, 31897771UL,
        35621447UL, 39721017UL, 44225461UL, 49176560UL, 54607467UL,
        60565335UL, 67094245UL, 74247659UL, 82075627UL, 90631041UL,
        99984974UL, 110197515UL, 121340161UL, 133497202UL, 146749362UL,
        161191120UL, 176922628UL, 194049893UL, 212684946UL, 232956711UL,
        255001620UL, 278952403UL, 304972236UL, 333233648UL, 363906163UL,
        397194041UL, 433312945UL, 472476370UL, 514937180UL, 560961898UL,
        610815862UL, 664824416UL, 723298169UL, 786612664UL, 855129128UL,
        929261318UL, 1009443795UL, 1096169525UL, 1189918242UL, 1291270350UL,
        1400795257UL, 1519130326UL, 1646943474UL, 1784977296UL, 1934009687UL,
        2094900291UL, 2268549086UL, 2455921256UL, 2658074992UL, 2876116901UL,
        3111280300UL, 3364828162UL, 3638186694UL, 3932818530UL, 4250334444UL,
    };

    /// <summary>Total experience needed to reach <paramref name="level"/> (clamped to 1-100).</summary>
    public static ulong TotalFor(int level) => Totals[Math.Clamp(level, 1, MaxLevel) - 1];

    /// <summary>The level a character with this much total experience has.</summary>
    public static int LevelFor(ulong experience)
    {
        var level = 1;
        while (level < MaxLevel && experience >= Totals[level]) level++;
        return level;
    }

    /// <summary>
    /// Progress through the current level. Needed is the total for the next level (what the in-game tooltip shows);
    /// Fraction is 0-1 and stays 1 at the maximum level.
    /// </summary>
    public static (int Level, ulong Current, ulong Needed, float Fraction) Progress(ulong experience)
    {
        var level = LevelFor(experience);
        if (level >= MaxLevel) return (level, experience, TotalFor(MaxLevel), 1f);
        var floor = TotalFor(level);
        var ceiling = TotalFor(level + 1);
        var fraction = (experience - floor) / (float)(ceiling - floor);
        return (level, experience, ceiling, Math.Clamp(fraction, 0f, 1f));
    }
}
