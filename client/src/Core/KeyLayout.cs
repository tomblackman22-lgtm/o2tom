namespace O2Tom.Core;

/// <summary>
/// The keys a player is actually given at each width (3-7), as labels — so anything that names a
/// column names a key that exists in that layout. These are not a prefix of the 7-key row: each
/// width keeps the hands where that width wants them, and the table mirrors Main.LayoutFor
/// (the Godot layer owns the real Key codes; Core only needs the names).
/// </summary>
public static class KeyLayout
{
    private static readonly string[] Keys7 = { "S", "D", "F", "Space", "J", "K", "L" };
    private static readonly string[] Keys6 = { "S", "D", "F", "J", "K", "L" };
    private static readonly string[] Keys5 = { "S", "D", "Space", "J", "K" };
    private static readonly string[] Keys4 = { "D", "F", "J", "K" };
    private static readonly string[] Keys3 = { "J", "K", "L" };

    /// <summary>Labels for a width, lane 0 first. Mia's 3-key row sits on the numpad (4 5 6)
    /// rather than J K L, but it is the same three lanes left to right.</summary>
    public static string[] LabelsFor(int keys) => keys switch
    {
        7 => Keys7,
        6 => Keys6,
        5 => Keys5,
        4 => Keys4,
        3 => Keys3,
        _ => Keys7,
    };

    /// <summary>Label for one lane, or "" when that lane is not part of the width.</summary>
    public static string LabelFor(int keys, int lane)
    {
        string[] row = LabelsFor(keys);
        return lane >= 0 && lane < row.Length ? row[lane] : "";
    }
}
