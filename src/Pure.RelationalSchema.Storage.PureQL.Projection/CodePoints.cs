namespace Pure.RelationalSchema.Storage.PureQL.Projection;

// String order by code point, the specification's order and SQL's "C"
// collation. The tree orders strings ordinally (string.CompareOrdinal and
// StringComparer.Ordinal), which in UTF-16 differs from code point order only
// between surrogates (U+D800-U+DFFF) and U+E000-U+FFFF: the code points
// surrogates encode sort above every BMP character. Running the tree in
// memory compares by code point instead.
internal sealed class CodePoints : IComparer<string>
{
    private CodePoints() { }

    public static CodePoints Comparer { get; } = new();

    public static int Compare(string? left, string? right)
    {
        if (left is null || right is null)
        {
            return left is null ? (right is null ? 0 : -1) : 1;
        }

        int length = Math.Min(left.Length, right.Length);

        for (int i = 0; i < length; i++)
        {
            if (left[i] != right[i])
            {
                return Weight(left, i).CompareTo(Weight(right, i));
            }
        }

        return left.Length.CompareTo(right.Length);
    }

    int IComparer<string>.Compare(string? x, string? y)
    {
        return Compare(x, y);
    }

    // A unit's place in code point order: the code point it is, or, in a
    // pair of surrogates, its place above U+FFFF. Two strings differ first
    // where their prefixes are equal, so the unit before it is the same in
    // both, and a pair is ordered by its high surrogate, then by its low one.
    // A surrogate that is not in a pair is a code point of its own (#310).
    private static int Weight(string text, int index)
    {
        return Paired(text, index) ? text[index] + 0x10000 : text[index];
    }

    private static bool Paired(string text, int index)
    {
        return char.IsHighSurrogate(text[index])
            ? index + 1 < text.Length && char.IsLowSurrogate(text[index + 1])
            : char.IsLowSurrogate(text[index])
                && index > 0
                && char.IsHighSurrogate(text[index - 1]);
    }
}
