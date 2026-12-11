using Pure.RelationalSchema.ColumnType;
using Pure.RelationalSchema.Storage.Abstractions;
using Pure.RelationalSchema.Storage.PureQL.Projection.Tests.Data;
using PureQL.CSharp.Model;
using PureQL.CSharp.Model.Fields;
using PureQL.CSharp.Model.GroupExpressions;
using PureQL.CSharp.Model.Keys;
using PureQL.CSharp.Model.Literals;
using PureQL.CSharp.Model.Parameters;
using PureQL.CSharp.Model.ProjectionExpressions;
using PureQL.CSharp.Model.RowExpressions;
using IParameter = Pure.RelationalSchema.Storage.PureQL.Projection.Parameters.Abstractions.Parameter.IParameter;

namespace Pure.RelationalSchema.Storage.PureQL.Projection.Tests.Semantics;

// pagination: skip rows are passed over, then at most take are returned; each
// is its own default when absent (skip nothing, take everything). A page is
// taken after orderBy and distinctBy, also in a subquery or an input of a set
// operation, and a bound parameter chooses it at execution time (skip may be
// bound to 0). Rows of a page are never counted twice or lost at the limits
// of the integer range.
public sealed class PaginationTests
{
    private const long Max = long.MaxValue;

    private static readonly IStoredSchemaDataSet Rows = new InlineTable(
        "t",
        "p",
        ("id", new LongColumnType()),
        ("g", new StringColumnType())
    ).With(["1", "x"], ["2", "y"], ["3", "x"], ["4", "y"], ["5", "x"], ["6", "y"]);

    private static readonly FieldInteger Id = new("t.p", "id");

    private static Pagination Page(long? skip, long? take)
    {
        return skip is not null && take is not null
            ? new Pagination(skip: skip.Value, take: take.Value)
            : skip is not null
            ? new Pagination(skip: skip.Value)
            : new Pagination(take: take.GetValueOrDefault());
    }

    private static PureQLProjection Paged(
        Pagination pagination,
        SortDirection direction = SortDirection.Asc
    )
    {
        return new PureQLProjection(
            [Rows],
            new MainPlainQueryWithPagination(
                from: new FromEntity("t.p"),
                select: [new SelectItemProjection("id", Id)],
                orderBy: [new OrderItemProjectionExpression(Id, direction)],
                pagination: pagination
            )
        );
    }

    private static string[] Ids(string ids)
    {
        return ids.Length == 0 ? [] : ids.Split(',');
    }

    // The smallest and the largest values of each: take 1 gives one row, a
    // skip of the row count or beyond gives none, a take beyond the end gives
    // the rest, and the integer maximum neither overflows skip + take nor
    // takes the whole table away.
    [Theory]
    [InlineData(null, 1L, "1")]
    [InlineData(1L, null, "2,3,4,5,6")]
    [InlineData(1L, 1L, "2")]
    [InlineData(5L, null, "6")]
    [InlineData(6L, null, "")]
    [InlineData(7L, null, "")]
    [InlineData(null, 6L, "1,2,3,4,5,6")]
    [InlineData(null, 7L, "1,2,3,4,5,6")]
    [InlineData(null, Max, "1,2,3,4,5,6")]
    [InlineData(Max, null, "")]
    [InlineData(5L, Max, "6")]
    [InlineData(1L, Max, "2,3,4,5,6")]
    [InlineData(Max, Max, "")]
    [InlineData(2L, 2L, "3,4")]
    [InlineData(4L, 5L, "5,6")]
    [InlineData(6L, 1L, "")]
    public void SkipAndTakeEdgesGiveTheRowsAfterSkipUpToTake(
        long? skip,
        long? take,
        string ids
    )
    {
        PureQLProjection projection = Paged(Page(skip, take));

        Assert.Equal(Ids(ids), ResultColumn.Texts(projection, "id"));
    }

    // The page is taken after the order, here descending.
    [Fact]
    public void ThePageFollowsTheDescendingOrder()
    {
        PureQLProjection projection = Paged(Page(1, 2), SortDirection.Desc);

        Assert.Equal(["5", "4"], ResultColumn.Texts(projection, "id"));
    }

    // skip and take are numbers or non-null integer parameters, chosen when
    // the query runs; a skip parameter may be 0.
    [Theory]
    [InlineData("0", "2", "1,2")]
    [InlineData("0", "9223372036854775807", "1,2,3,4,5,6")]
    [InlineData("4", "9223372036854775807", "5,6")]
    [InlineData("9223372036854775807", "1", "")]
    [InlineData("3", "1", "4")]
    public void SkipAndTakeCanBeBoundParameters(string skip, string take, string ids)
    {
        PureQLProjection projection = new(
            [Rows],
            new MainPlainQueryWithPagination(
                from: new FromEntity("t.p"),
                select: [new SelectItemProjection("id", Id)],
                orderBy: [new OrderItemProjectionExpression(Id)],
                pagination: new Pagination(new ParamInteger("s"), new ParamInteger("k"))
            ),
            new Dictionary<string, IParameter>
            {
                ["s"] = new TextParameter("integer", skip),
                ["k"] = new TextParameter("integer", take),
            }
        );

        Assert.Equal(Ids(ids), ResultColumn.Texts(projection, "id"));
    }

    // One parameter and one number in the same pagination.
    [Fact]
    public void ASkipParameterWithANumberTake()
    {
        PureQLProjection projection = new(
            [Rows],
            new MainPlainQueryWithPagination(
                from: new FromEntity("t.p"),
                select: [new SelectItemProjection("id", Id)],
                orderBy: [new OrderItemProjectionExpression(Id)],
                pagination: new Pagination(skip: new ParamInteger("s"), take: 2L)
            ),
            new Dictionary<string, IParameter>
            {
                ["s"] = new TextParameter("integer", "2"),
            }
        );

        Assert.Equal(["3", "4"], ResultColumn.Texts(projection, "id"));
    }

    // Aggregates over all rows are computed before pagination: every row of
    // the page shows the count of all six rows.
    [Fact]
    public void AggregatesOverAllRowsAreComputedBeforeThePageIsTaken()
    {
        PureQLProjection projection = new(
            [Rows],
            new MainPlainQueryWithPagination(
                from: new FromEntity("t.p"),
                select:
                [
                    new SelectItemProjection("id", Id),
                    new SelectItemProjection("n", new CountProjection()),
                ],
                orderBy: [new OrderItemProjectionExpression(Id, SortDirection.Desc)],
                pagination: new Pagination(take: 2L)
            )
        );

        Assert.Equal(["6", "5"], ResultColumn.Texts(projection, "id"));
        Assert.Equal(["6", "6"], ResultColumn.Texts(projection, "n"));
    }

    // A grouped query pages its group rows: groups x, y ordered by key.
    [Fact]
    public void AGroupedQueryPagesItsGroups()
    {
        PureQLProjection projection = new(
            [Rows],
            new MainGroupedQueryWithPagination(
                from: new FromEntity("t.p"),
                groupBy: [new GroupKey("g", new FieldString("t.p", "g"))],
                select:
                [
                    new SelectItemGroup("g", new KeyString("g")),
                    new SelectItemGroup("n", new CountGroup()),
                ],
                orderBy: [new OrderItemGroupExpression(new KeyString("g"))],
                pagination: new Pagination(skip: 1L)
            )
        );

        Assert.Equal(["y"], ResultColumn.Texts(projection, "g"));
        Assert.Equal(["3"], ResultColumn.Texts(projection, "n"));
    }

    // A paged subquery is a source of the rows its page holds: the two
    // greatest ids are 5 and 6, whose sum is 11.
    [Fact]
    public void ASubqueryWithPaginationFeedsTheOuterQueryOnlyItsPage()
    {
        PureQLProjection projection = new(
            [Rows],
            new MainPlainQueryWithoutPagination(
                subqueries:
                [
                    new SubqueryQuery(
                        "top",
                        new PlainQueryWithPagination(
                            from: new FromEntity("t.p"),
                            select: [new SelectItemProjection("id", Id)],
                            orderBy:
                            [
                                new OrderItemProjectionExpression(Id, SortDirection.Desc),
                            ],
                            pagination: new Pagination(take: 2L)
                        )
                    ),
                ],
                from: new FromSubquery("top"),
                select:
                [
                    new SelectItemProjection(
                        "total",
                        new SumIntegerProjection(new FieldInteger("top", "id"))
                    ),
                ]
            )
        );

        Assert.Equal(["11", "11"], ResultColumn.Texts(projection, "total"));
    }

    // An input of a set operation may have orderBy with pagination: the two
    // lowest ids of each group, then every row of every input.
    [Fact]
    public void InputsOfASetOperationMayBePaged()
    {
        PureQLProjection projection = new(
            [Rows],
            new MainCombinedQueryUnionAll(
                unionAll:
                [
                    new PlainQueryWithPagination(
                        from: new FromEntity("t.p"),
                        where: new EqualStringRow(
                            new FieldString("t.p", "g"),
                            new LiteralString("x")
                        ),
                        select: [new SelectItemProjection("id", Id)],
                        orderBy: [new OrderItemProjectionExpression(Id)],
                        pagination: new Pagination(take: 2L)
                    ),
                    new PlainQueryWithPagination(
                        from: new FromEntity("t.p"),
                        where: new EqualStringRow(
                            new FieldString("t.p", "g"),
                            new LiteralString("y")
                        ),
                        select: [new SelectItemProjection("id", Id)],
                        orderBy: [new OrderItemProjectionExpression(Id, SortDirection.Desc)],
                        pagination: new Pagination(skip: 1L)
                    ),
                ]
            )
        );

        Assert.Equal(
            ["1", "2", "3", "4"],
            ResultColumn.Texts(projection, "id").Order(StringComparer.Ordinal)
        );
    }

    // Paging a combined query is done by declaring it a subquery and reading
    // it with from.
    [Fact]
    public void ACombinedSubqueryIsPagedByTheQueryThatReadsIt()
    {
        PureQLProjection projection = new(
            [Rows],
            new MainPlainQueryWithPagination(
                subqueries:
                [
                    new SubqueryQuery(
                        "both",
                        new CombinedQueryUnionAll(
                            [
                                new PlainQueryWithoutPaginationWithoutOrderBy(
                                    from: new FromEntity("t.p"),
                                    select: [new SelectItemProjection("id", Id)]
                                ),
                                new PlainQueryWithoutPaginationWithoutOrderBy(
                                    from: new FromEntity("t.p"),
                                    select: [new SelectItemProjection("id", Id)]
                                ),
                            ]
                        )
                    ),
                ],
                from: new FromSubquery("both"),
                select: [new SelectItemProjection("id", new FieldInteger("both", "id"))],
                orderBy: [new OrderItemProjectionExpression(new FieldInteger("both", "id"))],
                pagination: new Pagination(skip: 3L, take: 4L)
            )
        );

        // 1,1,2,2,3,3,4,4,5,5,6,6: rows 4 to 7 are 2, 3, 3, 4.
        Assert.Equal(["2", "3", "3", "4"], ResultColumn.Texts(projection, "id"));
    }

    // Rows left after paging still read what where left: where runs first.
    [Fact]
    public void WhereRunsBeforeThePageIsTaken()
    {
        PureQLProjection projection = new(
            [Rows],
            new MainPlainQueryWithPagination(
                from: new FromEntity("t.p"),
                where: new EqualStringRow(
                    new FieldString("t.p", "g"),
                    new LiteralString("y")
                ),
                select: [new SelectItemProjection("id", Id)],
                orderBy: [new OrderItemProjectionExpression(Id)],
                pagination: new Pagination(skip: 1L, take: 1L)
            )
        );

        Assert.Equal(["4"], ResultColumn.Texts(projection, "id"));
    }
}
