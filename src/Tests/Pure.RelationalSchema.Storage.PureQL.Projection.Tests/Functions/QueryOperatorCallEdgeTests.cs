using System.Linq.Expressions;
using Pure.RelationalSchema.Storage.PureQL.Projection.Tests.Data;

namespace Pure.RelationalSchema.Storage.PureQL.Projection.Tests.Functions;

// The public query operators called as code, over plain sequences (the
// form that computes them). PureQLWindows.Over gives, for every row, the
// result of a function of its window: the partition of the row, ordered, the
// rows equal on the peer key being peers, and the frame saying which rows of
// the ordered partition the window holds (the row itself always among them).
// PureQLRecursion.Recursive gives the rows of the seed, then of every run of
// next over the rows of the level before, up to the first empty level, every
// row of every level, duplicates included; a row at a level beyond maxDepth
// fails the query with InvalidOperationException before any row is returned.
// The documentation of PureQLWindow, PureQLFrame and PureQLRecursion is the
// reference of every expectation.
public sealed class QueryOperatorCallEdgeTests
{
    private static readonly long[] Ties = [20, 10, 30, 20];

    private static List<TResult> Window<TResult>(
        IEnumerable<long> rows,
        PureQLFrame frame,
        Func<PureQLWindow<long>, TResult> result
    )
    {
        return
        [
            .. rows.Over(
                row => 0,
                partition => partition.OrderBy(row => row),
                row => ValueTuple.Create((long?)row),
                frame,
                result
            ),
        ];
    }

    // 10, 20, 20, 30: rank skips after peers, dense rank does not.
    [Fact]
    public void RankSkipsAfterPeersAndDenseRankDoesNot()
    {
        List<(long Row, long Rank, long Dense, long Number)> rows = Window(
            Ties,
            PureQLFrame.Partition,
            window => (window.Row, window.Rank, window.DenseRank, window.RowNumber)
        );

        Assert.Equal(
            [(10L, 1L, 1L, 1L), (20L, 2L, 2L, 2L), (20L, 2L, 2L, 3L), (30L, 4L, 3L, 4L)],
            rows
        );
    }

    // (rank - 1) / (rows - 1) and the share of rows up to the row's peers.
    [Fact]
    public void PercentRankAndCumulativeDistributionOfTies()
    {
        List<(decimal Percent, decimal Cumulative)> rows = Window(
            Ties,
            PureQLFrame.Partition,
            window => (window.PercentRank, window.CumulativeDistribution)
        );

        Assert.Equal(
            [
                (0m, 0.25m),
                (0.3333333333333333333333333333m, 0.75m),
                (0.3333333333333333333333333333m, 0.75m),
                (1m, 1m),
            ],
            rows
        );
    }

    [Fact]
    public void PercentRankOfAPartitionOfOneRowIsZero()
    {
        List<(decimal Percent, decimal Cumulative)> rows = Window(
            [5],
            PureQLFrame.Partition,
            window => (window.PercentRank, window.CumulativeDistribution)
        );

        Assert.Equal([(0m, 1m)], rows);
    }

    // 7 rows in 3 buckets: the first 7 mod 3 = 1 bucket has one more row.
    [Fact]
    public void NtileFillsTheBucketsInOrderTheFirstOnesLarger()
    {
        List<long> buckets = Window(
            [1, 2, 3, 4, 5, 6, 7],
            PureQLFrame.Partition,
            window => window.Ntile(3)
        );

        Assert.Equal([1L, 1L, 1L, 2L, 2L, 3L, 3L], buckets);
    }

    [Fact]
    public void NtileWithMoreBucketsThanRowsNumbersTheRows()
    {
        List<long> buckets = Window([1, 2, 3], PureQLFrame.Partition, w => w.Ntile(10));

        Assert.Equal([1L, 2L, 3L], buckets);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(-1)]
    public void NtileOfLessThanOneBucketFails(long buckets)
    {
        _ = Assert.Throws<ArgumentOutOfRangeException>(() =>
            Window([1, 2], PureQLFrame.Partition, window => window.Ntile(buckets))
        );
    }

    [Fact]
    public void HasAndAtReadTheRowsAtAnOffsetWithinThePartition()
    {
        List<(bool Before, bool After, bool Self, long Prev)> rows = Window(
            [10, 20, 30],
            PureQLFrame.Partition,
            window =>
                (
                    window.Has(-1),
                    window.Has(1),
                    window.Has(0),
                    window.Has(-1) ? window.At(-1) : -1
                )
        );

        Assert.Equal(
            [(false, true, true, -1L), (true, true, true, 10L), (true, false, true, 20L)],
            rows
        );
    }

    [Fact]
    public void HasReachesExactlyTheEndsOfThePartition()
    {
        List<(bool Last, bool Beyond)> rows = Window(
            [10, 20, 30],
            PureQLFrame.Partition,
            window => (window.Has(2 - (window.RowNumber - 1)), window.Has(3 - (window.RowNumber - 1)))
        );

        Assert.All(rows, row => Assert.Equal((true, false), row));
    }

    // Rows(preceding, following): the row, `preceding` before, `following` after.
    [Theory]
    [InlineData(1, 1, new long[] { 30, 60, 90, 70 })]
    [InlineData(0, 0, new long[] { 10, 20, 30, 40 })]
    [InlineData(2, 0, new long[] { 10, 30, 60, 90 })]
    [InlineData(0, 1, new long[] { 30, 50, 70, 40 })]
    [InlineData(50, 50, new long[] { 100, 100, 100, 100 })]
    public void RowsFrameHoldsTheRowsWithinTheCounts(
        long preceding,
        long following,
        long[] sums
    )
    {
        List<long> actual = Window(
            [10, 20, 30, 40],
            PureQLFrame.Rows(preceding, following),
            window => window.Rows.Sum()
        );

        Assert.Equal(sums, actual);
    }

    [Fact]
    public void RowsFrameOfNullBoundsIsEveryRowOnThatSide()
    {
        Assert.Equal(
            [10L, 30L, 60L, 100L],
            Window([10, 20, 30, 40], PureQLFrame.Rows(null, 0), w => w.Rows.Sum())
        );
        Assert.Equal(
            [100L, 90L, 70L, 40L],
            Window([10, 20, 30, 40], PureQLFrame.Rows(0, null), w => w.Rows.Sum())
        );
    }

    [Fact]
    public void PartitionFrameHoldsEveryRowOfThePartition()
    {
        List<int> counts = Window([3, 1, 2], PureQLFrame.Partition, w => w.Rows.Count());

        Assert.Equal([3, 3, 3], counts);
    }

    [Fact]
    public void FramesAreDescribedByTheirProperties()
    {
        PureQLFrame rows = PureQLFrame.Rows(2, null);
        PureQLFrame range = PureQLFrame.Range(true, 1.5m, PureQLRangeUnit.Number, 0, PureQLRangeUnit.Days);

        Assert.True(rows.IsRows);
        Assert.False(rows.IsRange);
        Assert.Equal(2m, rows.Preceding);
        Assert.Null(rows.Following);
        Assert.True(range.IsRange);
        Assert.True(range.Descending);
        Assert.Equal(1.5m, range.Preceding);
        Assert.Equal(PureQLRangeUnit.Days, range.FollowingUnit);
        Assert.False(PureQLFrame.Partition.IsRows);
        Assert.False(PureQLFrame.Partition.IsRange);
    }

    // "A count or a distance below 0 is an ArgumentOutOfRangeException."
    [Fact]
    public void NegativeFrameCountsAndDistancesAreRefused()
    {
        _ = Assert.Throws<ArgumentOutOfRangeException>(() => PureQLFrame.Rows(-1, 0));
        _ = Assert.Throws<ArgumentOutOfRangeException>(() => PureQLFrame.Rows(0, -1));
        _ = Assert.Throws<ArgumentOutOfRangeException>(() =>
            PureQLFrame.Range(false, -0.5m, PureQLRangeUnit.Number, 0, PureQLRangeUnit.Number)
        );
        _ = Assert.Throws<ArgumentOutOfRangeException>(() =>
            PureQLFrame.Range(false, 0, PureQLRangeUnit.Number, -1, PureQLRangeUnit.Number)
        );
    }

    // Range: the rows whose key lies within the distances of the row's key,
    // both bounds included.
    [Fact]
    public void RangeFrameIncludesBothBoundsOfTheDistance()
    {
        List<int> counts = Window(
            [1, 2, 4, 8],
            PureQLFrame.Range(false, 2, PureQLRangeUnit.Number, 0, PureQLRangeUnit.Number),
            w => w.Rows.Count()
        );

        Assert.Equal([1, 2, 2, 1], counts);
    }

    [Fact]
    public void RangeFrameOfDistanceZeroHoldsTheRowsSharingTheKey()
    {
        List<int> counts = Window(
            [1, 1, 5],
            PureQLFrame.Range(false, 0, PureQLRangeUnit.Number, 0, PureQLRangeUnit.Number),
            w => w.Rows.Count()
        );

        Assert.Equal([2, 2, 1], counts);
    }

    [Fact]
    public void RangeFrameOfADecimalDistanceOverIntegerKeys()
    {
        List<int> counts = Window(
            [1, 2, 3],
            PureQLFrame.Range(false, 1.5m, PureQLRangeUnit.Number, 1.5m, PureQLRangeUnit.Number),
            w => w.Rows.Count()
        );

        Assert.Equal([2, 3, 2], counts);
    }

    [Fact]
    public void RangeFrameOfNullPrecedingReachesTheStartOfThePartition()
    {
        List<int> counts = Window(
            [1, 2, 4, 8],
            PureQLFrame.Range(false, null, PureQLRangeUnit.Number, 0, PureQLRangeUnit.Number),
            w => w.Rows.Count()
        );

        Assert.Equal([1, 2, 3, 4], counts);
    }

    // With a descending key, preceding reaches towards greater values; the
    // window orders by the key descending.
    [Fact]
    public void DescendingRangeFrameReachesGreaterValuesBefore()
    {
        List<(long Row, int Count)> rows =
        [
            .. new long[] { 1, 2, 4, 8 }.Over(
                row => 0,
                partition => partition.OrderByDescending(row => row),
                row => ValueTuple.Create((long?)row),
                PureQLFrame.Range(
                    true,
                    2,
                    PureQLRangeUnit.Number,
                    0,
                    PureQLRangeUnit.Number
                ),
                window => (window.Row, window.Rows.Count())
            ),
        ];

        Assert.Equal([(8L, 1), (4L, 1), (2L, 2), (1L, 2)], rows);
    }

    [Fact]
    public void RowsOfDifferentPartitionsNeverShareAWindow()
    {
        List<(long Row, long Number, long Total)> rows =
        [
            .. new long[] { 5, 4, 3, 2, 1 }.Over(
                row => row % 2,
                partition => partition.OrderBy(row => row),
                row => row,
                PureQLFrame.Partition,
                window => (window.Row, window.RowNumber, window.Rows.Sum())
            ),
        ];

        Assert.Equal(
            [(1L, 1L, 9L), (2L, 1L, 6L), (3L, 2L, 9L), (4L, 2L, 6L), (5L, 3L, 9L)],
            rows.OrderBy(row => row.Row)
        );
    }

    [Fact]
    public void NoRowsHaveNoWindows()
    {
        Assert.Empty(Window([], PureQLFrame.Partition, window => window.RowNumber));
    }

    [Fact]
    public void WindowOfAQueryableOfLinqToObjectsHonoursAFrame()
    {
        IQueryable<long> sums = new long[] { 10, 20, 30 }
            .AsQueryable()
            .Over(
                row => 0,
                partition => partition.OrderBy(row => row),
                row => row,
                PureQLFrame.Rows(1, 0),
                window => window.Rows.Sum()
            );

        Assert.Equal([10L, 30L, 50L], sums.AsEnumerable());
    }

    // Recursion: every level, in the order of the levels, duplicates kept.
    [Fact]
    public void RecursiveGivesEveryLevelUpToTheFirstEmptyOne()
    {
        IEnumerable<long> rows = new long[] { 1 }.Recursive(
            level => level.Where(row => row < 16).Select(row => row * 2),
            10
        );

        Assert.Equal([1L, 2L, 4L, 8L, 16L], rows);
    }

    [Fact]
    public void RecursiveKeepsTheDuplicatesOfEveryLevel()
    {
        IEnumerable<long> rows = new long[] { 10 }.Recursive(
            level => level.Where(row => row < 12).SelectMany(row => new[] { row + 1, row + 2 }),
            10
        );

        Assert.Equal([10L, 11L, 12L, 12L, 13L], rows);
    }

    [Fact]
    public void RecursiveOfASeedWithDuplicatesKeepsThem()
    {
        Assert.Equal(
            [1L, 1L],
            new long[] { 1, 1 }.Recursive(level => level.Where(row => false), 3)
        );
    }

    [Fact]
    public void RecursiveOfAnEmptySeedIsEmpty()
    {
        long calls = 0;

        IEnumerable<long> rows = Array.Empty<long>().Recursive(
            level =>
            {
                calls++;
                return level;
            },
            3
        );

        Assert.Empty(rows);
        Assert.Equal(0, calls);
    }

    // A row at level 3 is beyond maxDepth 2 but not beyond 3.
    [Theory]
    [InlineData(3, true)]
    [InlineData(4, true)]
    [InlineData(2, false)]
    [InlineData(1, false)]
    public void RecursiveFailsOnlyForARowBeyondMaxDepth(long maxDepth, bool succeeds)
    {
        IEnumerable<long> run()
        {
            return new long[] { 0 }.Recursive(level => level.Where(row => row < 3).Select(row => row + 1), maxDepth);
        }

        if (succeeds)
        {
            Assert.Equal([0L, 1L, 2L, 3L], run());
        }
        else
        {
            _ = Assert.Throws<InvalidOperationException>((Func<IEnumerable<long>>)run);
        }
    }

    [Fact]
    public void RecursiveWithNoRowDeeperThanMaxDepthOneReturnsTheSeed()
    {
        Assert.Equal(
            [7L],
            new long[] { 7 }.Recursive(level => level.Where(row => false), 1)
        );
    }

    [Theory]
    [InlineData(0)]
    [InlineData(-5)]
    public void RecursiveOfAMaxDepthBelowOneIsRefused(long maxDepth)
    {
        _ = Assert.Throws<ArgumentOutOfRangeException>(() =>
            new long[] { 1 }.Recursive(level => level, maxDepth)
        );
    }

    // A recursion that never reaches an empty level fails; no row is
    // returned before the failure.
    [Fact]
    public void RecursiveThatNeverEndsFailsWithoutReturningRows()
    {
        _ = Assert.Throws<InvalidOperationException>(() =>
            new long[] { 1 }
                .Recursive(level => level.Select(row => (row % 2) + 1), 5)
                .First()
        );
    }

    [Fact]
    public void RecursiveOverAQueryableOfLinqToObjectsCountsEveryLevelRow()
    {
        IQueryable<long> levels = new long[] { 1 }
            .AsQueryable()
            .Recursive(level => level.Where(row => row < 3).Select(row => row + 1), 5);

        Assert.Equal(3, levels.Count());
    }

    [Fact]
    public void RecursiveWithAQueryableNextGivesTheRowsOfTheSequenceForm()
    {
        IEnumerable<long> next(IQueryable<long> level)
        {
            return level.Where(row => row < 3).Select(row => row + 1);
        }

        Assert.Equal([1L, 2L, 3L], new long[] { 1 }.Recursive(next, 5));
    }

    [Fact]
    public void WindowOverAForeignQueryWithAFrameIsRefused()
    {
        IQueryable<long> rows = new RecordingProvider().CreateQuery<long>(
            Expression.Constant(new long[] { 1 }.AsQueryable())
        );

        _ = Assert.Throws<NotSupportedException>(() =>
            rows.Over(
                row => 0,
                partition => partition,
                row => row,
                PureQLFrame.Rows(1, 1),
                window => window.Rows.Count()
            )
        );
    }
}
