using Pure.RelationalSchema.ColumnType;
using Pure.RelationalSchema.Storage.Abstractions;
using Pure.RelationalSchema.Storage.PureQL.Projection.Tests.Data;
using PureQL.CSharp.Model;
using PureQL.CSharp.Model.Fields;
using PureQL.CSharp.Model.GroupExpressions;
using PureQL.CSharp.Model.Keys;
using PureQL.CSharp.Model.Literals;
using PureQL.CSharp.Model.ProjectionExpressions;
using PureQL.CSharp.Model.RowExpressions;

namespace Pure.RelationalSchema.Storage.PureQL.Projection.Tests.Semantics;

// A subquery that pages, deduplicates, numbers or aggregates its rows, read
// by a query that filters, groups, numbers or pages them again. By the
// specification's Evaluation, subqueries behave as if each ran once, before
// the main query: the clauses of the query that reads one apply to the rows
// the subquery returns, never to the rows it read, and an operation raises
// an error only if it is evaluated.
public sealed class SubqueryEdgeTests
{
    // user a: 1 (30), 2 (10), 4 (40); b: 3 (20), 5 (50); c: 6 (60);
    // d: 7 (15). By total, descending: 6, 5, 4, 1, 3, 7, 2.
    private static readonly IStoredSchemaDataSet Orders = new InlineTable(
        "t",
        "orders",
        ("id", new LongColumnType()),
        ("user", new StringColumnType()),
        ("total", new LongColumnType())
    ).With(
        ["1", "a", "30"],
        ["2", "a", "10"],
        ["3", "b", "20"],
        ["4", "a", "40"],
        ["5", "b", "50"],
        ["6", "c", "60"],
        ["7", "d", "15"]
    );

    // 10 divided by the n of part 2 is a division by zero.
    private static readonly IStoredSchemaDataSet Parts = new InlineTable(
        "t",
        "parts",
        ("id", new LongColumnType()),
        ("n", new LongColumnType()),
        ("k", new LongColumnType())
    ).With(["1", "5", "1"], ["2", "0", "1"], ["3", "2", "2"], ["4", "4", "2"]);

    private static readonly IStoredSchemaDataSet[] Tables = [Orders, Parts];

    private static readonly FieldInteger Id = new("t.orders", "id");

    private static readonly FieldString User = new("t.orders", "user");

    private static readonly FieldInteger Total = new("t.orders", "total");

    // Window functions are computed over the rows left by the where of
    // their own query. The where of the query that reads the subquery keeps
    // the orders of a, and leaves their positions among all orders (4, 7
    // and 3), the total of a and the number of all orders as they were.
    [Fact]
    public void WhereOverASubqueryWithWindowsDoesNotChangeTheirValues()
    {
        AssertRows(
            new MainPlainQueryWithoutPagination(
                subqueries:
                [
                    new SubqueryQuery(
                        "numbered",
                        new PlainQueryWithoutPaginationWithoutOrderBy(
                            from: new FromEntity("t.orders"),
                            select:
                            [
                                new SelectItemProjection("id", Id),
                                new SelectItemProjection("user", User),
                                new SelectItemProjection(
                                    "position",
                                    new RowNumberProjection(
                                        new OrderedWindow([
                                            new OrderItemRow(Total, SortDirection.Desc),
                                        ])
                                    )
                                ),
                                new SelectItemProjection(
                                    "of_user",
                                    new SumIntegerProjection(
                                        Total,
                                        over: new WindowWithoutFrameWithoutRange([User])
                                    )
                                ),
                                new SelectItemProjection("all", new CountProjection()),
                            ]
                        )
                    ),
                ],
                from: new FromSubquery("numbered", "n"),
                where: new EqualStringRow(
                    new FieldString("n", "user"),
                    new LiteralString("a")
                ),
                select:
                [
                    new SelectItemProjection("id", new FieldInteger("n", "id")),
                    new SelectItemProjection(
                        "position",
                        new FieldInteger("n", "position")
                    ),
                    new SelectItemProjection(
                        "of_user",
                        new FieldInteger("n", "of_user")
                    ),
                    new SelectItemProjection("all", new FieldInteger("n", "all")),
                    new SelectItemProjection("kept", new CountProjection()),
                ],
                orderBy: [new OrderItemProjectionColumn("id")]
            ),
            "1|4|80|7|3",
            "2|7|80|7|3",
            "4|3|80|7|3"
        );
    }

    // pagination skips skip rows, then returns at most take rows, first in
    // the subquery, by total descending, then in the query that reads it,
    // by id: a page of a page.
    [Theory]
    [InlineData(null, 5L, 1L, 2L, "3", "4")]
    [InlineData(2L, 3L, null, 2L, "1", "3")]
    [InlineData(5L, null, 1L, null, "7")]
    [InlineData(1L, 2L, 2L, null)]
    public void PageOfAPagedSubqueryIsCutFromItsPage(
        long? skip,
        long? take,
        long? thenSkip,
        long? thenTake,
        params string[] expected
    )
    {
        AssertRows(
            new MainPlainQueryWithPagination(
                subqueries: [Top(skip, take)],
                from: new FromSubquery("top"),
                pagination: Page(thenSkip, thenTake),
                select: [new SelectItemProjection("id", new FieldInteger("top", "id"))],
                orderBy: [new OrderItemProjectionColumn("id")]
            ),
            expected
        );
    }

    // top holds 6 (c), 5 (b), 4 (a) and 1 (a). where keeps the rows of top
    // that are not of c, and the two smallest of those are 1 and 4: the
    // order 3, which top does not hold, is no row of the query.
    [Fact]
    public void WhereAndPageOverAPagedSubqueryApplyToItsPage()
    {
        AssertRows(
            new MainPlainQueryWithPagination(
                subqueries: [Top(null, 4L)],
                from: new FromSubquery("top"),
                where: new NotEqualStringRow(
                    new FieldString("top", "user"),
                    new LiteralString("c")
                ),
                pagination: new Pagination(take: 2L),
                select:
                [
                    new SelectItemProjection("id", new FieldInteger("top", "id")),
                    new SelectItemProjection("rows", new CountProjection()),
                ],
                orderBy:
                [
                    new OrderItemProjectionExpression(new FieldInteger("top", "total")),
                ]
            ),
            "1|3",
            "4|3"
        );
    }

    // latest keeps the last order of each user: 4 (40), 5 (50), 6 (60) and
    // 7 (15). The groups of the query that reads it hold those four rows.
    [Fact]
    public void GroupsOverASubqueryWithDistinctByHoldTheRowsItKeeps()
    {
        AssertRows(
            new MainGroupedQueryWithoutPagination(
                subqueries:
                [
                    new SubqueryQuery(
                        "latest",
                        new PlainQueryWithoutPaginationWithOrderBy(
                            from: new FromEntity("t.orders"),
                            distinctBy: ["user"],
                            select:
                            [
                                new SelectItemProjection("user", User),
                                new SelectItemProjection("total", Total),
                            ],
                            orderBy: [new OrderItemProjectionExpression(Id, Desc)]
                        )
                    ),
                ],
                from: new FromSubquery("latest"),
                groupBy:
                [
                    new GroupKey(
                        "large",
                        new GreaterThanOrEqualDecimalRow(
                            new FieldInteger("latest", "total"),
                            new LiteralInteger(40)
                        )
                    ),
                ],
                select:
                [
                    new SelectItemGroup("large", new KeyBoolean("large")),
                    new SelectItemGroup("users", new CountGroup()),
                    new SelectItemGroup(
                        "sum",
                        new SumIntegerGroup(new FieldInteger("latest", "total"))
                    ),
                    new SelectItemGroup(
                        "all",
                        new CountGroup(over: AggregateOver.All)
                    ),
                ],
                orderBy: [new OrderItemGroupColumn("large")]
            ),
            "False|1|15|4",
            "True|3|150|4"
        );
    }

    // A subquery's result is unordered, and first and last sort the rows
    // they see by their own orderBy. top holds 6 (c, 60), 5 (b, 50),
    // 4 (a, 40), 1 (a, 30) and 3 (b, 20).
    [Fact]
    public void FirstAndLastOverAPagedSubquerySortItsRowsByTheirOwnOrder()
    {
        OrderItemRow[] byTotal = [new OrderItemRow(new FieldInteger("top", "total"))];

        AssertRows(
            new MainGroupedQueryWithoutPagination(
                subqueries: [Top(null, 5L)],
                from: new FromSubquery("top"),
                groupBy: [new GroupKey("user", new FieldString("top", "user"))],
                select:
                [
                    new SelectItemGroup("user", new KeyString("user")),
                    new SelectItemGroup(
                        "smallest",
                        new FirstIntegerGroup(new FieldInteger("top", "id"), byTotal)
                    ),
                    new SelectItemGroup(
                        "largest",
                        new LastIntegerGroup(new FieldInteger("top", "id"), byTotal)
                    ),
                    new SelectItemGroup("orders", new CountGroup()),
                ],
                orderBy: [new OrderItemGroupColumn("user")]
            ),
            "a|1|4|2",
            "b|3|5|2",
            "c|6|6|1"
        );
    }

    // The windows of a query that reads a paged subquery run over its page:
    // by id, 1 (30), 3 (20), 4 (40), 5 (50) and 6 (60).
    [Fact]
    public void WindowsOverAPagedSubqueryRunOverItsPage()
    {
        OrderItemRow[] byId = [new OrderItemRow(new FieldInteger("top", "id"))];

        AssertRows(
            new MainPlainQueryWithoutPagination(
                subqueries: [Top(null, 5L)],
                from: new FromSubquery("top"),
                select:
                [
                    new SelectItemProjection("id", new FieldInteger("top", "id")),
                    new SelectItemProjection(
                        "number",
                        new RowNumberProjection(new OrderedWindow(byId))
                    ),
                    new SelectItemProjection(
                        "running",
                        new SumIntegerProjection(
                            new FieldInteger("top", "total"),
                            over: new WindowWithFrame(
                                byId,
                                new Frame(preceding: new All())
                            )
                        )
                    ),
                ],
                orderBy: [new OrderItemProjectionColumn("id")]
            ),
            "1|1|30",
            "3|2|50",
            "4|3|90",
            "5|4|140",
            "6|5|200"
        );
    }

    // Aggregates of a plain query run over all rows left by its own where
    // and are repeated on every row: the sum of the subquery is of all
    // seven orders, 225, whatever the query that reads it keeps, and that
    // query's own count is of the three rows its where leaves.
    [Fact]
    public void WhereOverASubqueryDoesNotChangeItsAggregatesOverAllRows()
    {
        AssertRows(
            new MainPlainQueryWithoutPagination(
                subqueries:
                [
                    new SubqueryQuery(
                        "shared",
                        new PlainQueryWithoutPaginationWithoutOrderBy(
                            from: new FromEntity("t.orders"),
                            select:
                            [
                                new SelectItemProjection("id", Id),
                                new SelectItemProjection("total", Total),
                                new SelectItemProjection(
                                    "all",
                                    new SumIntegerProjection(Total)
                                ),
                            ]
                        )
                    ),
                ],
                from: new FromSubquery("shared"),
                where: new GreaterThanOrEqualDecimalRow(
                    new FieldInteger("shared", "total"),
                    new LiteralInteger(40)
                ),
                select:
                [
                    new SelectItemProjection("id", new FieldInteger("shared", "id")),
                    new SelectItemProjection("all", new FieldInteger("shared", "all")),
                    new SelectItemProjection("kept", new CountProjection()),
                ],
                orderBy: [new OrderItemProjectionColumn("id")]
            ),
            "4|225|3",
            "5|225|3",
            "6|225|3"
        );
    }

    // An operation raises an error only if it is evaluated. The page of
    // the subquery leaves out part 2, whose n is 0, so the query that reads
    // the page never divides by it.
    [Theory]
    [InlineData(2L, null, "3|5", "4|2")]
    [InlineData(null, 1L, "1|2")]
    public void RowsThePageOfASubqueryLeavesOutAreNotEvaluatedByItsReader(
        long? skip,
        long? take,
        params string[] expected
    )
    {
        AssertRows(
            new MainPlainQueryWithoutPagination(
                subqueries:
                [
                    new SubqueryQuery(
                        "page",
                        new PlainQueryWithPagination(
                            from: new FromEntity("t.parts"),
                            pagination: Page(skip, take),
                            select: PartColumns(),
                            orderBy: [new OrderItemProjectionColumn("id")]
                        )
                    ),
                ],
                from: new FromSubquery("page"),
                where: new GreaterThanOrEqualDecimalRow(
                    TenBy(new FieldInteger("page", "n")),
                    new LiteralInteger(2)
                ),
                select:
                [
                    new SelectItemProjection("id", new FieldInteger("page", "id")),
                    new SelectItemProjection(
                        "quotient",
                        new IntegerDivideIntegerProjection(
                            new LiteralInteger(10),
                            new FieldInteger("page", "n")
                        )
                    ),
                ],
                orderBy: [new OrderItemProjectionColumn("id")]
            ),
            expected
        );
    }

    // The where of the subquery drops part 2, so neither the where nor the
    // select of the query that reads it divides by its n.
    [Fact]
    public void RowsTheWhereOfASubqueryDropsAreNotEvaluatedByItsReader()
    {
        AssertRows(
            new MainPlainQueryWithoutPagination(
                subqueries:
                [
                    new SubqueryQuery(
                        "whole",
                        new PlainQueryWithoutPaginationWithoutOrderBy(
                            from: new FromEntity("t.parts"),
                            where: new NotEqualDecimalRow(
                                new FieldInteger("t.parts", "n"),
                                new LiteralInteger(0)
                            ),
                            select: PartColumns()
                        )
                    ),
                ],
                from: new FromSubquery("whole"),
                where: new LessThanDecimalRow(
                    TenBy(new FieldInteger("whole", "n")),
                    new LiteralInteger(5)
                ),
                select:
                [
                    new SelectItemProjection("id", new FieldInteger("whole", "id")),
                    new SelectItemProjection(
                        "quotient",
                        new IntegerDivideIntegerProjection(
                            new LiteralInteger(10),
                            new FieldInteger("whole", "n")
                        )
                    ),
                ],
                orderBy: [new OrderItemProjectionColumn("id")]
            ),
            "1|2",
            "4|2"
        );
    }

    // distinctBy keeps, of the parts of each k, the one of the largest n:
    // (1, 5) and (2, 4). Part 2 is dropped, and the query that reads the
    // subquery never divides by its n.
    [Fact]
    public void RowsTheDistinctByOfASubqueryDropsAreNotEvaluatedByItsReader()
    {
        AssertRows(
            new MainPlainQueryWithoutPagination(
                subqueries:
                [
                    new SubqueryQuery(
                        "largest",
                        new PlainQueryWithoutPaginationWithOrderBy(
                            from: new FromEntity("t.parts"),
                            distinctBy: ["k"],
                            select: PartColumns(),
                            orderBy: [new OrderItemProjectionColumn("n", Desc)]
                        )
                    ),
                ],
                from: new FromSubquery("largest"),
                where: new GreaterThanOrEqualDecimalRow(
                    TenBy(new FieldInteger("largest", "n")),
                    new LiteralInteger(2)
                ),
                select:
                [
                    new SelectItemProjection("k", new FieldInteger("largest", "k")),
                    new SelectItemProjection(
                        "quotient",
                        new IntegerDivideIntegerProjection(
                            new LiteralInteger(10),
                            new FieldInteger("largest", "n")
                        )
                    ),
                ],
                orderBy: [new OrderItemProjectionColumn("k")]
            ),
            "1|2",
            "2|2"
        );
    }

    // where is evaluated per row after the joins. Part 2 is in no row of
    // the join, as the subquery does not hold it, so where never divides
    // by its n.
    [Fact(
        Skip = "Specification: where is evaluated per row after the joins, and an "
            + "operation raises an error only if it is evaluated, so the part the "
            + "join drops is never divided by. The library evaluates a where "
            + "condition over one source before the join: DivideByZeroException."
    )]
    public void WhereIsNotEvaluatedForARowTheJoinWithASubqueryDrops()
    {
        AssertRows(
            new MainPlainQueryWithoutPagination(
                subqueries:
                [
                    new SubqueryQuery(
                        "others",
                        new PlainQueryWithoutPaginationWithoutOrderBy(
                            from: new FromEntity("t.parts"),
                            where: new NotEqualDecimalRow(
                                new FieldInteger("t.parts", "id"),
                                new LiteralInteger(2)
                            ),
                            select:
                            [
                                new SelectItemProjection(
                                    "id",
                                    new FieldInteger("t.parts", "id")
                                ),
                            ]
                        )
                    ),
                ],
                from: new FromEntity("t.parts", "p"),
                joins:
                [
                    new JoinSubquery(
                        JoinKind.Inner,
                        "others",
                        new EqualDecimalRow(
                            new FieldInteger("others", "id"),
                            new FieldInteger("p", "id")
                        )
                    ),
                ],
                where: new GreaterThanDecimalRow(
                    TenBy(new FieldInteger("p", "n")),
                    new LiteralInteger(2)
                ),
                select: [new SelectItemProjection("id", new FieldInteger("p", "id"))],
                orderBy: [new OrderItemProjectionColumn("id")]
            ),
            "3"
        );
    }

    // Subqueries behave as if each ran once, before the main query, and an
    // error fails the whole query: the select of the subquery divides by
    // the n of every part, also of the one the where of the main query
    // would drop, and of a column the main query does not read.
    [Theory(
        Skip = "Specification: subqueries behave as if each ran once, before the "
            + "main query, and an error fails the whole query. The library inlines "
            + "the subquery and never evaluates its column for a row its reader "
            + "drops, or a column its reader does not read: rows, no exception."
    )]
    [InlineData(true)]
    [InlineData(false)]
    public void AnErrorInARowOfASubqueryFailsTheQueryThatReadsIt(bool readsQuotient)
    {
        PureQLProjection projection = new(
            Tables,
            new MainPlainQueryWithoutPagination(
                subqueries:
                [
                    new SubqueryQuery(
                        "divided",
                        new PlainQueryWithoutPaginationWithoutOrderBy(
                            from: new FromEntity("t.parts"),
                            select:
                            [
                                new SelectItemProjection(
                                    "id",
                                    new FieldInteger("t.parts", "id")
                                ),
                                new SelectItemProjection(
                                    "quotient",
                                    new IntegerDivideIntegerProjection(
                                        new LiteralInteger(10),
                                        new FieldInteger("t.parts", "n")
                                    )
                                ),
                            ]
                        )
                    ),
                ],
                from: new FromSubquery("divided"),
                where: new NotEqualDecimalRow(
                    new FieldInteger("divided", "id"),
                    new LiteralInteger(2)
                ),
                select:
                [
                    new SelectItemProjection(
                        "value",
                        new FieldInteger("divided", readsQuotient ? "quotient" : "id")
                    ),
                ]
            )
        );

        _ = Assert.Throws<DivideByZeroException>(() => projection.ToList());
    }

    private static SortDirection Desc => SortDirection.Desc;

    // The orders by total, descending, cut to a page: id, user and total.
    private static Subquery Top(long? skip, long? take)
    {
        return new SubqueryQuery(
            "top",
            new PlainQueryWithPagination(
                from: new FromEntity("t.orders"),
                pagination: Page(skip, take),
                select:
                [
                    new SelectItemProjection("id", Id),
                    new SelectItemProjection("user", User),
                    new SelectItemProjection("total", Total),
                ],
                orderBy: [new OrderItemProjectionColumn("total", Desc)]
            )
        );
    }

    private static Pagination Page(long? skip, long? take)
    {
        return skip is long skipped
            ? take is long taken
                ? new Pagination(skipped, taken)
                : new Pagination(skip: skipped)
            : new Pagination(take: take.GetValueOrDefault());
    }

    // id, n and k of a part.
    private static SelectItemProjection[] PartColumns()
    {
        return
        [
            new SelectItemProjection("id", new FieldInteger("t.parts", "id")),
            new SelectItemProjection("n", new FieldInteger("t.parts", "n")),
            new SelectItemProjection("k", new FieldInteger("t.parts", "k")),
        ];
    }

    // integerDivide(10, n): an error where n is 0.
    private static IntegerDivideIntegerRow TenBy(FieldInteger n)
    {
        return new IntegerDivideIntegerRow(new LiteralInteger(10), n);
    }

    private static void AssertRows(PureQLQuery query, params string[] expected)
    {
        Assert.Equal(expected.AsEnumerable(), Rows(new PureQLProjection(Tables, query)));
    }

    // The cell texts of every row, in the order of the result's columns.
    private static IEnumerable<string> Rows(PureQLProjection projection)
    {
        IReadOnlyList<string> columns =
        [
            .. projection.TableSchema.Columns.Select(column => column.Name.TextValue),
        ];

        return
        [
            .. projection
                .AsEnumerable()
                .Select(row =>
                    string.Join(
                        "|",
                        columns.Select(column =>
                            row.Cells.Single(cell =>
                                cell.Key.Name.TextValue == column
                            ).Value.Value.TextValue
                        )
                    )
                ),
        ];
    }
}
