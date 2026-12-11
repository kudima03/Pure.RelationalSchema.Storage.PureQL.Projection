using Pure.RelationalSchema.Storage.PureQL.Projection.Tests.Data;
using PureQL.CSharp.Model;
using PureQL.CSharp.Model.Fields;
using PureQL.CSharp.Model.Literals;
using PureQL.CSharp.Model.ProjectionExpressions;
using PureQL.CSharp.Model.RowExpressions;

namespace Pure.RelationalSchema.Storage.PureQL.Projection.Tests.Samples;

// Window functions over rows stored in PostgreSQL: ranking with ties,
// partitions with a null key, previous and next over a missing row or a null
// value, frames and ranges, an aggregate with its own order inside a window,
// and the order of the window against where, orderBy, distinctBy and
// pagination. The rows are those of v.totals: the totals 10, 20, 20, 30, 40
// of the specification's example in the partition 1 (ids 1 to 5), and the
// partition of a null key (ids 6 and 7, totals 5 and null). Each query is
// run over the tables held in memory and over the same tables stored in
// PostgreSQL; the provider refuses it with NotSupportedException, because
// PureQLWindows.Over, a query operator of this library, computes a window,
// and it then runs in memory over the stored rows. Both runs must give the rows the specification defines. Rows are written as
// their cells' texts joined with '|' (a null is empty), by id. Needs Docker.
[Collection(TranslatedCoverage.Name)]
public sealed class TranslatedWindowTests(TranslatedCoverageFixtures fixtures)
{
    private const string Totals = "v.totals";

    private readonly TranslatedCoverageFixtures _fixtures = fixtures;

    // The ranking functions of the specification's example over the
    // partition 1 ordered by total: rank 1, 2, 2, 4, 5, denseRank 1, 2, 2, 3,
    // 4, percentRank 0, 0.25, 0.25, 0.75, 1, cumulativeDistribution 0.2, 0.6,
    // 0.6, 0.8, 1 and ntile of 2 buckets 1, 1, 1, 2, 2.
    [Fact]
    public void RankingOfPeersLeavesAGapAndSharesAPosition()
    {
        Rows(
            Windowed(
                new EqualDecimalRow(Group, new LiteralInteger(1)),
                Select("rank", new RankProjection(ByTotal)),
                Select("dense", new DenseRankProjection(ByTotal)),
                Select("percent", new PercentRankProjection(ByTotal)),
                Select("cume", new CumulativeDistributionProjection(ByTotal)),
                Select("ntile", new NtileProjection(new LiteralInteger(2), ByTotal))
            ),
            "1|1|1|0|0.2|1",
            "2|2|2|0.25|0.6|1",
            "3|2|2|0.25|0.6|1",
            "4|4|3|0.75|0.8|2",
            "5|5|4|1|1|2"
        );
    }

    // The five rows in 3 buckets fill them 2, 2 and 1; with more buckets than
    // rows the rows are numbered from 1 to n.
    [Fact]
    public void NtileFillsTheFirstBucketsWithTheExtraRows()
    {
        Rows(
            Windowed(
                new EqualDecimalRow(Group, new LiteralInteger(1)),
                Select("three", new NtileProjection(new LiteralInteger(3), ByTotalThenId)),
                Select("ten", new NtileProjection(new LiteralInteger(10), ByTotalThenId))
            ),
            "1|1|1",
            "2|1|2",
            "3|2|3",
            "4|2|4",
            "5|3|5"
        );
    }

    // A partition is the rows of equal keys, null keys equal to each other:
    // the rows 6 and 7 form one, ordered by total with null first, so the row
    // 7 is its first; the partition 1 is ranked apart from it, the order
    // being total and id, so no row has a peer. percentRank is 0 and 1 in the
    // partition of two rows.
    [Fact]
    public void ANullPartitionKeyFormsOnePartition()
    {
        Rows(
            Windowed(
                null,
                Select("rn", new RowNumberProjection(ByGroup)),
                Select("rank", new RankProjection(ByGroup)),
                Select("percent", new PercentRankProjection(ByGroup))
            ),
            "1|1|1|0",
            "2|2|2|0.25",
            "3|3|3|0.5",
            "4|4|4|0.75",
            "5|5|5|1",
            "6|2|2|1",
            "7|1|1|0"
        );
    }

    // previous gives the default where there is no row before, and a null
    // read from another row as it is: in the partition of null, the row 6 is
    // preceded by the row 7, whose total is null, and the row 7 by nothing.
    [Fact]
    public void PreviousReturnsTheDefaultOnlyForAMissingRow()
    {
        Rows(
            Windowed(
                null,
                Select(
                    "previous",
                    new PreviousIntegerNullableProjection(
                        Total,
                        ByGroup,
                        null,
                        new LiteralInteger(-1)
                    )
                ),
                Select("noDefault", new PreviousIntegerNullableProjection(Total, ByGroup))
            ),
            "1|-1|",
            "2|10|10",
            "3|20|20",
            "4|20|20",
            "5|30|30",
            "6||",
            "7|-1|"
        );
    }

    // next with an offset of 2 reads the total two rows on, and the default
    // where the partition ends.
    [Fact]
    public void NextWithAnOffsetReadsTheRowTwoPositionsOn()
    {
        Rows(
            Windowed(
                null,
                Select(
                    "next",
                    new NextIntegerNullableProjection(
                        Total,
                        ByGroup,
                        new Offset(new LiteralInteger(2)),
                        new LiteralInteger(0)
                    )
                )
            ),
            "1|20",
            "2|30",
            "3|40",
            "4|0",
            "5|0",
            "6|0",
            "7|0"
        );
    }

    // A sum over a frame of one row on each side, in a partition: the null
    // total of the row 7 is skipped, and a frame stops at the ends of its
    // partition.
    [Fact]
    public void ASumOverAFrameStopsAtThePartitionEnds()
    {
        Rows(
            Windowed(
                null,
                Select(
                    "sum",
                    new SumIntegerProjection(
                        Total,
                        null,
                        new WindowWithFrame(
                            [new OrderItemRow(Total), new OrderItemRow(RowId)],
                            new Frame(1L, 1L),
                            [Group]
                        )
                    )
                )
            ),
            "1|30",
            "2|50",
            "3|70",
            "4|90",
            "5|70",
            "6|5",
            "7|5"
        );
    }

    // A side that is absent has no rows, so there is no row before the
    // current one, and following "all" is every row to the end of the
    // partition.
    [Fact]
    public void AFrameFromTheCurrentRowToTheEndOfThePartition()
    {
        Rows(
            Windowed(
                new EqualDecimalRow(Group, new LiteralInteger(1)),
                Select(
                    "sum",
                    new SumIntegerProjection(
                        Total,
                        null,
                        new WindowWithFrame(
                            [new OrderItemRow(Total), new OrderItemRow(RowId)],
                            new Frame(following: new All())
                        )
                    )
                )
            ),
            "1|120",
            "2|110",
            "3|90",
            "4|70",
            "5|40"
        );
    }

    // A predicate filters the rows of the frame and does not move it: the
    // frames of one row on each side hold 2, 3, 3, 3 and 2 rows, of which
    // those with a total of 20 or more are counted.
    [Fact]
    public void ThePredicateOfAWindowAggregateDoesNotMoveTheFrame()
    {
        Rows(
            Windowed(
                new EqualDecimalRow(Group, new LiteralInteger(1)),
                Select(
                    "count",
                    new CountProjection(
                        new GreaterThanOrEqualDecimalRow(Total, new LiteralInteger(20)),
                        new WindowWithFrame(
                            [new OrderItemRow(Total), new OrderItemRow(RowId)],
                            new Frame(1L, 1L)
                        )
                    )
                )
            ),
            "1|1",
            "2|2",
            "3|3",
            "4|3",
            "5|2"
        );
    }

    // first and last sort the rows of the frame by their own order, not by
    // the window's: in the frames of one row on each side, ordered by total,
    // the first row by id descending has the greatest id and the last the
    // least.
    [Fact]
    public void FirstAndLastOfAFrameSortByTheirOwnOrder()
    {
        WindowWithFrame frame = new(
            [new OrderItemRow(Total), new OrderItemRow(RowId)],
            new Frame(1L, 1L)
        );
        OrderItemRow[] byIdDescending = [new OrderItemRow(RowId, SortDirection.Desc)];

        Rows(
            Windowed(
                new EqualDecimalRow(Group, new LiteralInteger(1)),
                Select(
                    "first",
                    new FirstIntegerNullableProjection(Total, byIdDescending, null, frame)
                ),
                Select(
                    "last",
                    new LastIntegerNullableProjection(Total, byIdDescending, null, frame)
                )
            ),
            "1|20|10",
            "2|20|10",
            "3|30|20",
            "4|40|20",
            "5|40|30"
        );
    }

    // A range takes the rows whose key lies within the distances of the
    // current key, peers included: 10 before gives {10}, {10, 20, 20},
    // {10, 20, 20}, {20, 20, 30} and {30, 40}; a null key has the rows of a
    // null key as its window, so the row 7 sums nothing, and the row 6 does
    // not see it.
    [Fact]
    public void ARangeTakesTheRowsWithinTheDistanceOfTheKey()
    {
        Rows(
            Windowed(
                null,
                Select(
                    "sum",
                    new SumIntegerProjection(
                        Total,
                        null,
                        new WindowWithoutFrameWithRangeInteger(
                            [new OrderItemIntegerRow(Total)],
                            new RangeInteger(new DistanceInteger(10L)),
                            [Group]
                        )
                    )
                )
            ),
            "1|10",
            "2|50",
            "3|50",
            "4|70",
            "5|70",
            "6|5",
            "7|0"
        );
    }

    // A range of one month before: the day is clamped to the end of the month,
    // so the window of 2024-03-31 starts at 2024-02-29 and holds three days.
    // The days are 01-31, 02-01, 02-29, 03-01 and 03-31, which hold 1, 2, 3,
    // 3 and 3 days.
    [Fact]
    public void ARangeOfMonthsClampsTheDayToTheEndOfTheMonth()
    {
        Rows(
            Windowed(
                new EqualDecimalRow(Group, new LiteralInteger(1)),
                Select(
                    "count",
                    new CountProjection(
                        null,
                        new WindowWithoutFrameWithRangeDate(
                            [new OrderItemDateRow(Day)],
                            new RangeDate(new DistanceDateMonths(1L))
                        )
                    )
                )
            ),
            "1|1",
            "2|2",
            "3|3",
            "4|3",
            "5|3"
        );
    }

    // Window functions are computed over the rows left by where, before
    // pagination: the rows with a total of 20 or more are the ids 2 to 5, and
    // numbered by descending total, then id (40, 30, 20, 20), the ids 5, 4, 2
    // and 3 are the rows 1 to 4; pagination then returns the ids 3 and 4,
    // numbered 4 and 2, each seeing the 4 rows left by where.
    [Fact]
    public void WindowsAreComputedOverTheRowsLeftByWhereBeforePagination()
    {
        _fixtures.AssertFallsBack(
            new MainPlainQueryWithPagination(
                from: new FromEntity(Totals, "t"),
                where: new GreaterThanOrEqualDecimalRow(Total, new LiteralInteger(20)),
                pagination: new Pagination(new PaginationSkip(1), new PaginationTake(2)),
                select:
                [
                    new SelectItemProjection("id", RowId),
                    new SelectItemProjection(
                        "rn",
                        new RowNumberProjection(
                            new OrderedWindow([
                                new OrderItemRow(Total, SortDirection.Desc),
                                new OrderItemRow(RowId),
                            ])
                        )
                    ),
                    new SelectItemProjection("n", new CountProjection()),
                ],
                orderBy: [new OrderItemProjectionColumn("id")]
            ),
            "3|4|4",
            "4|2|4"
        );
    }

    // ---- helpers ----

    private static FieldInteger RowId => new FieldInteger("t", "id");

    private static FieldIntegerNullable Group => new FieldIntegerNullable("t", "g");

    private static FieldIntegerNullable Total => new FieldIntegerNullable("t", "total");

    private static FieldDateNullable Day => new FieldDateNullable("t", "day");

    private static OrderedWindow ByTotal => new OrderedWindow([new OrderItemRow(Total)]);

    private static OrderedWindow ByTotalThenId => new OrderedWindow([new OrderItemRow(Total), new OrderItemRow(RowId)]);

    // Ordered by total and id, within the partition of g.
    private static OrderedWindow ByGroup => new OrderedWindow(
                [new OrderItemRow(Total), new OrderItemRow(RowId)],
                [Group]
            );

    private static SelectItemProjection Select(string alias, ExprProjection expression)
    {
        return new SelectItemProjection(alias, expression);
    }

    private static MainPlainQueryWithoutPagination Windowed(
        BooleanRow? where,
        params SelectItemProjection[] select
    )
    {
        return new MainPlainQueryWithoutPagination(
            from: new FromEntity(Totals, "t"),
            select: [new SelectItemProjection("id", RowId), .. select],
            where: where,
            orderBy: [new OrderItemProjectionColumn("id")]
        );
    }

    // PureQLWindows.Over is a query operator of this library, which the
    // provider refuses with NotSupportedException: the query then runs in
    // memory over the stored rows.
    private void Rows(PureQLQuery query, params string[] expected)
    {
        _fixtures.AssertFallsBack(query, expected);
    }
}
