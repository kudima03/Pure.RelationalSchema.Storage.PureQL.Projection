using System.Numerics;

namespace Pure.RelationalSchema.Storage.PureQL.Projection;

// The sum and the count of the values of the rows of an ordered partition
// over any run of its rows, for the sums, means and counts over a frame a run
// in memory reads (PureQLWindow). A segment tree: a node holds the sum and
// the count of a run of rows once a frame has held the whole run, and a leaf
// is a row's value, null when it is not counted, evaluated when a frame
// first holds that row. So only the rows of the frames read are evaluated,
// each once, and a frame costs the logarithm of the rows (#303). A row whose
// value fails is evaluated again by the next frame that holds it.
internal sealed class FrameSums(int rows, Func<int, BigInteger?> value)
{
    private readonly BigInteger[] _sums = new BigInteger[4 * rows];

    private readonly int[] _counts = new int[4 * rows];

    private readonly bool[] _known = new bool[4 * rows];

    // The sum and the count of the rows first to last.
    public (BigInteger Sum, int Count) Over(int first, int last)
    {
        return Over(1, 0, rows - 1, first, last);
    }

    // The same over the part of the run that the node's rows, low to high,
    // hold.
    private (BigInteger Sum, int Count) Over(
        int node,
        int low,
        int high,
        int first,
        int last
    )
    {
        if (last < low || high < first)
        {
            return (BigInteger.Zero, 0);
        }

        bool whole = first <= low && high <= last;

        if (!whole || !_known[node])
        {
            (BigInteger Sum, int Count) total = low == high
                ? Leaf(low)
                : Sum(
                    Over(2 * node, low, (low + high) / 2, first, last),
                    Over((2 * node) + 1, ((low + high) / 2) + 1, high, first, last)
                );

            if (!whole)
            {
                return total;
            }

            (_sums[node], _counts[node]) = total;
            _known[node] = true;
        }

        return (_sums[node], _counts[node]);
    }

    private (BigInteger Sum, int Count) Leaf(int row)
    {
        BigInteger? counted = value(row);

        return (counted ?? BigInteger.Zero, counted is null ? 0 : 1);
    }

    private static (BigInteger Sum, int Count) Sum(
        (BigInteger Sum, int Count) left,
        (BigInteger Sum, int Count) right
    )
    {
        return (left.Sum + right.Sum, left.Count + right.Count);
    }
}
