using Pure.RelationalSchema.ColumnType;
using Pure.RelationalSchema.Storage.Abstractions;
using Pure.RelationalSchema.Storage.PureQL.Projection.Tests.Data;
using PureQL.CSharp.Model;
using PureQL.CSharp.Model.Fields;
using PureQL.CSharp.Model.GroupExpressions;
using PureQL.CSharp.Model.Keys;
using PureQL.CSharp.Model.Lists;
using PureQL.CSharp.Model.Literals;
using PureQL.CSharp.Model.ProjectionExpressions;
using PureQL.CSharp.Model.RowExpressions;
using PureQL.CSharp.Model.TotalExpressions;

namespace Pure.RelationalSchema.Storage.PureQL.Projection.Tests.Semantics;

// Deeper stacks of constructs: a set operation over set operations,
// recursions seeded from and joined to other subqueries and feeding windows,
// and filtered tables read inside all of them (a table's row filter applies
// to every read of it, before the subquery's own page or window).
public sealed class CompositionEdgeTests
{
    // user a: 1 (30), 2 (10), 4 (40); b: 3 (20), 5 (50); c: 6 (60);
    // d: 7 (15).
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

    private static readonly IStoredSchemaDataSet[] Tables = [Orders];

    private static readonly FieldInteger Id = new("t.orders", "id");

    private static readonly FieldString User = new("t.orders", "user");

    private static readonly FieldInteger Total = new("t.orders", "total");

    // sums is a union of a grouped and a windowed input (four distinct rows:
    // a 80, b 70, c 60, d 15); a query over it is one more union with the
    // inline row (e, 5); a total query over that sums 230 over 5 rows.
    [Fact]
    public void ASetOperationReadsASetOperationSubqueryOfGroupedAndWindowedInputs()
    {
        AssertRows(
            new MainTotalQuery(
                subqueries:
                [
                    new SubqueryQuery(
                        "sums",
                        new CombinedQueryUnion([GroupedSums(), WindowedSums()])
                    ),
                    new SubqueryQuery(
                        "more",
                        new CombinedQueryUnion([
                            new PlainQueryWithoutPaginationWithoutOrderBy(
                                from: new FromSubquery("sums"),
                                select:
                                [
                                    new SelectItemProjection(
                                        "user",
                                        new FieldString("sums", "user")
                                    ),
                                    new SelectItemProjection(
                                        "sum",
                                        new FieldInteger("sums", "sum")
                                    ),
                                ]
                            ),
                            new PlainQueryWithoutPaginationWithoutOrderBy(
                                from: new FromEntity("t.orders"),
                                where: new EqualDecimalRow(Id, new LiteralInteger(1)),
                                select:
                                [
                                    new SelectItemProjection(
                                        "user",
                                        new LiteralString("e")
                                    ),
                                    new SelectItemProjection(
                                        "sum",
                                        new LiteralInteger(5)
                                    ),
                                ]
                            ),
                        ])
                    ),
                ],
                from: new FromSubquery("more"),
                aggregate:
                [
                    new SelectItemTotal("rows", new CountTotal()),
                    new SelectItemTotal(
                        "sum",
                        new SumIntegerTotal(new FieldInteger("more", "sum"))
                    ),
                ]
            ),
            "5|230"
        );
    }

    // A window over a union subquery runs over its distinct rows only: the
    // four users, numbered by user.
    [Fact]
    public void AWindowOverAUnionSubqueryNumbersItsDistinctRows()
    {
        AssertRows(
            new MainPlainQueryWithoutPagination(
                subqueries:
                [
                    new SubqueryQuery(
                        "sums",
                        new CombinedQueryUnion([GroupedSums(), WindowedSums()])
                    ),
                ],
                from: new FromSubquery("sums"),
                select:
                [
                    new SelectItemProjection("user", new FieldString("sums", "user")),
                    new SelectItemProjection(
                        "number",
                        new RowNumberProjection(
                            new OrderedWindow([
                                new OrderItemRow(new FieldString("sums", "user")),
                            ])
                        )
                    ),
                ],
                orderBy: [new OrderItemProjectionColumn("user")]
            ),
            "a|1",
            "b|2",
            "c|3",
            "d|4"
        );
    }

    // The aggregate of a plain query runs over the rows its where leaves
    // and is repeated on every row: the ranks of a's orders are 4, 7, 3.
    [Fact]
    public void AnAggregateOverAWindowedSubquerySumsTheRowsOfTheWhere()
    {
        AssertRows(
            new MainPlainQueryWithoutPagination(
                subqueries: [Ranked()],
                from: new FromSubquery("ranked"),
                where: new EqualStringRow(
                    new FieldString("ranked", "user"),
                    new LiteralString("a")
                ),
                select:
                [
                    new SelectItemProjection("id", new FieldInteger("ranked", "id")),
                    new SelectItemProjection(
                        "all",
                        new SumIntegerProjection(new FieldInteger("ranked", "rank"))
                    ),
                ],
                orderBy: [new OrderItemProjectionColumn("id")]
            ),
            "1|14",
            "2|14",
            "4|14"
        );
    }

    // A running sum over a recursion: 1, 3, 6, 10, 15, 21.
    [Fact]
    public void AWindowOverARecursiveSubqueryRunsOverAllItsLevels()
    {
        AssertRows(
            new MainPlainQueryWithoutPagination(
                subqueries: [Walk("walk", Seed(1), Inc(1), 6)],
                from: new FromSubquery("walk"),
                select:
                [
                    new SelectItemProjection("n", new FieldInteger("walk", "n")),
                    new SelectItemProjection(
                        "running",
                        new SumIntegerProjection(
                            new FieldInteger("walk", "n"),
                            over: new WindowWithFrame(
                                [new OrderItemRow(new FieldInteger("walk", "n"))],
                                new Frame(preceding: new All())
                            )
                        )
                    ),
                ],
                orderBy: [new OrderItemProjectionColumn("n")]
            ),
            "1|1",
            "2|3",
            "3|6",
            "4|10",
            "5|15",
            "6|21"
        );
    }

    // The seed reads inline rows (3 and 10): each walks on by 1 while below
    // 5, so 3, 4, 5 and the 10 alone, 10 already being above 5.
    [Fact]
    public void ARecursionIsSeededFromInlineRows()
    {
        AssertRows(
            new MainPlainQueryWithoutPagination(
                subqueries:
                [
                    new SubqueryRows(
                        "start",
                        [
                            [new RowItem("n", new LiteralInteger(3))],
                            [new RowItem("n", new LiteralInteger(10))],
                        ]
                    ),
                    new SubqueryRecursive(
                        "walk",
                        new Recursion(
                            seed: new PlainQueryWithoutPaginationWithoutOrderBy(
                                from: new FromSubquery("start"),
                                select:
                                [
                                    new SelectItemProjection(
                                        "n",
                                        new FieldInteger("start", "n")
                                    ),
                                ]
                            ),
                            next: Inc("walk", 1, 5),
                            maxDepth: 10L
                        )
                    ),
                ],
                from: new FromSubquery("walk"),
                select: [new SelectItemProjection("n", new FieldInteger("walk", "n"))],
                orderBy: [new OrderItemProjectionColumn("n")]
            ),
            "3",
            "4",
            "5",
            "10"
        );
    }

    // next joins inline rows holding the step, 2: 1, 3, 5, 7 (5 is below 6,
    // so it still steps).
    [Fact]
    public void TheNextOfARecursionJoinsInlineRows()
    {
        AssertRows(
            new MainPlainQueryWithoutPagination(
                subqueries:
                [
                    new SubqueryRows(
                        "step",
                        [[new RowItem("by", new LiteralInteger(2))]]
                    ),
                    new SubqueryRecursive(
                        "walk",
                        new Recursion(
                            seed: Seed(1),
                            next: new PlainNextQuery(
                                from: new FromSubquery("walk"),
                                joins:
                                [
                                    new JoinSubquery(
                                        JoinKind.Inner,
                                        "step",
                                        new LessThanDecimalRow(
                                            new FieldInteger("walk", "n"),
                                            new LiteralInteger(6)
                                        )
                                    ),
                                ],
                                select:
                                [
                                    new SelectItemRow(
                                        "n",
                                        new AddIntegerRow([
                                            new FieldInteger("walk", "n"),
                                            new FieldInteger("step", "by"),
                                        ])
                                    ),
                                ]
                            ),
                            maxDepth: 10L
                        )
                    ),
                ],
                from: new FromSubquery("walk"),
                select: [new SelectItemProjection("n", new FieldInteger("walk", "n"))],
                orderBy: [new OrderItemProjectionColumn("n")]
            ),
            "1",
            "3",
            "5",
            "7"
        );
    }

    // A recursion joined to a stored table: the orders with an id the walk
    // reaches (1 to 4), with their totals.
    [Fact]
    public void ARecursiveSubqueryIsJoinedToAStoredTable()
    {
        AssertRows(
            new MainPlainQueryWithoutPagination(
                subqueries: [Walk("walk", Seed(1), Inc(1), 4)],
                from: new FromSubquery("walk"),
                joins:
                [
                    new JoinEntity(
                        JoinKind.Inner,
                        "t.orders",
                        new EqualDecimalRow(new FieldInteger("walk", "n"), Id)
                    ),
                ],
                select:
                [
                    new SelectItemProjection("n", new FieldInteger("walk", "n")),
                    new SelectItemProjection("total", Total),
                ],
                orderBy: [new OrderItemProjectionColumn("n")]
            ),
            "1|30",
            "2|10",
            "3|20",
            "4|40"
        );
    }

    // The union of the walks 1 to 3 and 2 to 5 holds 1 to 5 once, the
    // unionAll the shared 2 and 3 twice.
    [Theory]
    [InlineData("union", "1", "2", "3", "4", "5")]
    [InlineData("unionAll", "1", "2", "2", "3", "3", "4", "5")]
    public void RecursiveSubqueriesAreTheInputsOfASetOperation(
        string operation,
        params string[] expected
    )
    {
        Query first = ReadWalk("one");
        Query second = ReadWalk("two");

        AssertRows(
            new MainPlainQueryWithoutPagination(
                subqueries:
                [
                    Walk("one", Seed(1), Inc(1), 3),
                    Walk("two", Seed(2), Inc(1), 5),
                    new SubqueryQuery(
                        "both",
                        operation == "union"
                            ? new CombinedQueryUnion([first, second])
                            : new CombinedQueryUnionAll([first, second])
                    ),
                ],
                from: new FromSubquery("both"),
                select: [new SelectItemProjection("n", new FieldInteger("both", "n"))],
                orderBy: [new OrderItemProjectionColumn("n")]
            ),
            expected
        );
    }

    // The orders of 20 or more are kept before the subquery pages: the two
    // smallest of them are 3 (20) and 1 (30), where of all the orders they
    // would be 2 (10) and 7 (15).
    [Fact]
    public void ARowFilterDropsRowsBeforeASubqueryPagesThem()
    {
        AssertRows(
            Filtered(),
            new MainPlainQueryWithoutPagination(
                subqueries:
                [
                    new SubqueryQuery(
                        "least",
                        new PlainQueryWithPagination(
                            from: new FromEntity("t.orders"),
                            pagination: new Pagination(take: 2L),
                            select: [new SelectItemProjection("id", Id)],
                            orderBy: [new OrderItemProjectionExpression(Total)]
                        )
                    ),
                ],
                from: new FromSubquery("least"),
                select: [new SelectItemProjection("id", new FieldInteger("least", "id"))],
                orderBy: [new OrderItemProjectionColumn("id")]
            ),
            "1",
            "3"
        );
    }

    // With the same row filter the ranks of a window of a subquery number
    // only the kept orders 6, 5, 4, 1, 3: the orders of a are 4 (rank 3)
    // and 1 (rank 4).
    [Fact]
    public void AWindowOfASubqueryNumbersOnlyTheRowsOfTheRowFilter()
    {
        AssertRows(
            Filtered(),
            new MainPlainQueryWithoutPagination(
                subqueries: [Ranked()],
                from: new FromSubquery("ranked"),
                where: new EqualStringRow(
                    new FieldString("ranked", "user"),
                    new LiteralString("a")
                ),
                select:
                [
                    new SelectItemProjection("id", new FieldInteger("ranked", "id")),
                    new SelectItemProjection("rank", new FieldInteger("ranked", "rank")),
                ],
                orderBy: [new OrderItemProjectionColumn("id")]
            ),
            "1|4",
            "4|3"
        );
    }

    // Under the row filter, the users with an order of 50 or more are b, c
    // and those with an order of 20 or less are b only (a's 10 and d's 15
    // are dropped): the except is c, so the orders of c.
    [Fact]
    public void ARowFilterAppliesToTheInputsOfASetOperationThatIsTheListOfIn()
    {
        AssertRows(
            Filtered(),
            new MainPlainQueryWithoutPagination(
                subqueries:
                [
                    new SubqueryQuery(
                        "who",
                        new CombinedQueryExcept([
                            UsersWhere(50, true),
                            UsersWhere(20, false),
                        ])
                    ),
                ],
                from: new FromEntity("t.orders"),
                where: new InStringRow(User, new ListSubqueryColumnString("who", "user")),
                select: [new SelectItemProjection("id", Id)],
                orderBy: [new OrderItemProjectionColumn("id")]
            ),
            "6"
        );
    }

    // The users of the kept orders: a 30 + 40, b 20 + 50, c 60.
    [Fact]
    public void AGroupedSubqueryOverAFilteredTableSumsOnlyTheKeptRows()
    {
        AssertRows(
            Filtered(),
            new MainPlainQueryWithoutPagination(
                subqueries: [PerUser()],
                from: new FromSubquery("per_user"),
                select:
                [
                    new SelectItemProjection("user", new FieldString("per_user", "user")),
                    new SelectItemProjection("sum", new FieldInteger("per_user", "sum")),
                ],
                orderBy: [new OrderItemProjectionColumn("user")]
            ),
            "a|70",
            "b|70",
            "c|60"
        );
    }

    // The orders table without the orders below 20.
    private static IStoredSchemaDataSet Filtered()
    {
        return Staff.Filtered(
            Orders,
            (
                "orders",
                new BooleanRow(
                    new GreaterThanOrEqualDecimalRow(
                        new FieldInteger("t.orders", "total"),
                        new LiteralInteger(20)
                    )
                )
            )
        );
    }

    private static void AssertRows(
        IStoredSchemaDataSet orders,
        PureQLQuery query,
        params string[] expected
    )
    {
        Assert.Equal(
            expected.AsEnumerable(),
            Rows(new PureQLProjection([orders], query))
        );
    }

    // The seed of a walk: the one row n = start.
    private static Query Seed(long start)
    {
        return new PlainQueryWithoutPaginationWithoutOrderBy(
            from: new FromEntity("t.orders"),
            where: new EqualDecimalRow(Id, new LiteralInteger(1)),
            select: [new SelectItemProjection("n", new LiteralInteger(start))]
        );
    }

    // n + step while n is below the last.
    private static NextQuery Inc(long step)
    {
        return Inc("walk", step, long.MaxValue);
    }

    private static NextQuery Inc(string name, long step, long last)
    {
        return new PlainNextQuery(
            from: new FromSubquery(name),
            where: new LessThanDecimalRow(
                new FieldInteger(name, "n"),
                new LiteralInteger(last)
            ),
            select:
            [
                new SelectItemRow(
                    "n",
                    new AddIntegerRow([
                        new FieldInteger(name, "n"),
                        new LiteralInteger(step),
                    ])
                ),
            ]
        );
    }

    // A walk from the seed by n + step up to the last.
    private static Subquery Walk(string name, Query seed, NextQuery next, long last)
    {
        _ = next;

        return new SubqueryRecursive(
            name,
            new Recursion(seed: seed, next: Inc(name, 1, last), maxDepth: 20L)
        );
    }

    private static Query ReadWalk(string name)
    {
        return new PlainQueryWithoutPaginationWithoutOrderBy(
            from: new FromSubquery(name),
            select: [new SelectItemProjection("n", new FieldInteger(name, "n"))]
        );
    }

    // select user, sum of the totals of the user from orders group by user.
    private static Subquery PerUser()
    {
        return new SubqueryQuery(
            "per_user",
            new GroupedQueryWithoutPaginationWithoutOrderBy(
                from: new FromEntity("t.orders"),
                groupBy: [new GroupKey("user", User)],
                select:
                [
                    new SelectItemGroup("user", new KeyString("user")),
                    new SelectItemGroup("sum", new SumIntegerGroup(Total)),
                ]
            )
        );
    }

    // id, user and rank by total, largest first, of all orders.
    private static Subquery Ranked()
    {
        return new SubqueryQuery(
            "ranked",
            new PlainQueryWithoutPaginationWithoutOrderBy(
                from: new FromEntity("t.orders"),
                select:
                [
                    new SelectItemProjection("id", Id),
                    new SelectItemProjection("user", User),
                    new SelectItemProjection(
                        "rank",
                        new RowNumberProjection(
                            new OrderedWindow([
                                new OrderItemRow(Total, SortDirection.Desc),
                            ])
                        )
                    ),
                ]
            )
        );
    }

    // (user, total of the user) per group of orders.
    private static Query GroupedSums()
    {
        return new GroupedQueryWithoutPaginationWithoutOrderBy(
            from: new FromEntity("t.orders"),
            groupBy: [new GroupKey("user", User)],
            select:
            [
                new SelectItemGroup("user", new KeyString("user")),
                new SelectItemGroup("sum", new SumIntegerGroup(Total)),
            ]
        );
    }

    // (user, total of the user) per order, by a window.
    private static Query WindowedSums()
    {
        return new PlainQueryWithoutPaginationWithoutOrderBy(
            from: new FromEntity("t.orders"),
            select:
            [
                new SelectItemProjection("user", User),
                new SelectItemProjection(
                    "sum",
                    new SumIntegerProjection(
                        Total,
                        over: new WindowWithoutFrameWithoutRange([User])
                    )
                ),
            ]
        );
    }

    // The user of each order whose total is at least (or at most) the
    // limit.
    private static Query UsersWhere(long limit, bool atLeast)
    {
        return new PlainQueryWithoutPaginationWithoutOrderBy(
            from: new FromEntity("t.orders"),
            where: atLeast
                ? new GreaterThanOrEqualDecimalRow(Total, new LiteralInteger(limit))
                : new LessThanOrEqualDecimalRow(Total, new LiteralInteger(limit)),
            select: [new SelectItemProjection("user", User)]
        );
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
