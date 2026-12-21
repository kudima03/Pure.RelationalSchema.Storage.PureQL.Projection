using System.Numerics;

namespace Pure.RelationalSchema.Storage.PureQL.Projection;

// What a window function reads for one row of a plain query: the row, the
// rows of its frame in the window's order, its position in its ordered
// partition and the other rows of the partition by their distance from it.
// Rows equal on every sort key of the window are peers.
public sealed class PureQLWindow<TRow>
{
    private readonly TRow[] _partition;

    private readonly int[] _peerStart;

    private readonly int[] _peerEnd;

    private readonly int[] _dense;

    private readonly int _index;

    private readonly int _first;

    private readonly int _last;

    private readonly Dictionary<object, FrameSums> _sums;

    internal PureQLWindow(
        TRow[] partition,
        Dictionary<object, FrameSums> sums,
        int[] peerStart,
        int[] peerEnd,
        int[] dense,
        int index,
        int first,
        int last
    )
    {
        _partition = partition;
        _sums = sums;
        _peerStart = peerStart;
        _peerEnd = peerEnd;
        _dense = dense;
        _index = index;
        _first = first;
        _last = last;
    }

    // The current row.
    public TRow Row => _partition[_index];

    // The rows of the frame, the current row among them, in order.
    public IEnumerable<TRow> Rows =>
        new ArraySegment<TRow>(_partition, _first, _last - _first + 1);

    // The position of the row in its ordered partition, from 1.
    public long RowNumber => _index + 1L;

    // 1 plus the number of rows before the row that are not its peers.
    public long Rank => _peerStart[_index] + 1L;

    // 1 plus the number of groups of peers before the row's own.
    public long DenseRank => _dense[_index] + 1L;

    // (rank - 1) / (rows - 1), 0 in a partition of one row.
    public decimal PercentRank =>
        _partition.Length == 1
            ? 0m
            : Exact.Rounded(_peerStart[_index], _partition.Length - 1);

    // The rows before the row or its peers, itself included, over the rows.
    public decimal CumulativeDistribution =>
        Exact.Rounded(_peerEnd[_index], _partition.Length);

    // The bucket of the row, from 1, when the rows fill `buckets` buckets in
    // order, each of rows / buckets rows and the first rows mod buckets of
    // them of one more.
    public long Ntile(long buckets)
    {
        if (buckets < 1)
        {
            throw new ArgumentOutOfRangeException(
                nameof(buckets),
                buckets,
                "The number of buckets is 1 or more."
            );
        }

        long size = _partition.Length / buckets;
        long larger = _partition.Length % buckets;
        long inLarger = larger * (size + 1);

        return _index < inLarger
            ? (_index / (size + 1)) + 1
            : larger + ((_index - inLarger) / size) + 1;
    }

    // Whether the partition has a row `offset` positions after the current
    // one, before it for a negative offset.
    public bool Has(long offset)
    {
        return offset >= -_index && offset < _partition.Length - _index;
    }

    // That row.
    public TRow At(long offset)
    {
        return _partition[_index + offset];
    }

    // The sums, the mean and a count over the frame that a run in memory
    // reads instead of folding the frame's rows for every row (LocalProvider):
    // a frame is a run of the ordered partition, so its sum is read from the
    // sums of runs of the partition (FrameSums), which are exact integers (a
    // decimal scaled to 28 decimal places) kept once per partition and
    // aggregate. slot names the aggregate; predicate, when there is one,
    // keeps the rows it is true for; null values are skipped. The selector
    // and the predicate are evaluated for a row only once a frame holds it.
    internal long? Sum(object slot, Func<TRow, long?> selector, Func<TRow, bool>? predicate)
    {
        return (long)Sums(slot, row => selector(row), predicate).Over(_first, _last).Sum;
    }

    internal decimal? Sum(
        object slot,
        Func<TRow, decimal?> selector,
        Func<TRow, bool>? predicate
    )
    {
        return Exact.Rounded(
            Sums(slot, row => Scaled(selector(row)), predicate).Over(_first, _last).Sum,
            Exact.PowerOfTen(Exact.Digits)
        );
    }

    internal decimal? Average(
        object slot,
        Func<TRow, decimal?> selector,
        Func<TRow, bool>? predicate
    )
    {
        (BigInteger sum, int count) = Sums(slot, row => Scaled(selector(row)), predicate)
            .Over(_first, _last);

        return count == 0
            ? null
            : Exact.Rounded(sum, Exact.PowerOfTen(Exact.Digits) * count);
    }

    internal long Count(object slot, Func<TRow, bool> predicate)
    {
        return Sums(slot, row => BigInteger.Zero, predicate).Over(_first, _last).Count;
    }

    // The number of rows of the frame.
    internal long Count()
    {
        return _last - _first + 1L;
    }

    private static BigInteger? Scaled(decimal? value)
    {
        if (value is not decimal number)
        {
            return null;
        }

        (BigInteger mantissa, int scale) = Exact.Parts(number);
        return mantissa * Exact.PowerOfTen(Exact.Digits - scale);
    }

    // The sums of the non-null values of the rows the predicate keeps, over
    // the ordered partition, for the aggregate the slot names.
    private FrameSums Sums(
        object slot,
        Func<TRow, BigInteger?> value,
        Func<TRow, bool>? predicate
    )
    {
        if (!_sums.TryGetValue(slot, out FrameSums? sums))
        {
            sums = new FrameSums(
                _partition.Length,
                i =>
                    predicate is null || predicate(_partition[i])
                        ? value(_partition[i])
                        : null
            );
            _sums[slot] = sums;
        }

        return sums;
    }
}
