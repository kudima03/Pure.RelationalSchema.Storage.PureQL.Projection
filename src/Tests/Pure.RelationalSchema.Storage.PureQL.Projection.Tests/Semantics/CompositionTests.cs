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

// Constructs stacked on each other, by the specification's Subqueries (a
// subquery is a query whose result is read by name), Set operations (a
// combined query stands wherever a query does), Evaluation (clauses in
// order; window functions see the rows left by where and joins) and Window
// evaluation (a window is computed over the rows of its own query).
public sealed class CompositionTests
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

    // The windows of a query read the rows it has left: the sums of the
    // orders of each user are 80, 70, 60 and 15, and the query that reads
    // them numbers them by total, largest first, and sums them in the order
    // of the users.
    [Fact]
    public void WindowsOverAGroupedSubqueryRunOverItsGroups()
    {
        AssertRows(
            new MainPlainQueryWithoutPagination(
                subqueries: [PerUser()],
                from: new FromSubquery("per_user"),
                select:
                [
                    new SelectItemProjection("user", new FieldString("per_user", "user")),
                    new SelectItemProjection("sum", new FieldInteger("per_user", "sum")),
                    new SelectItemProjection(
                        "rank",
                        new RowNumberProjection(
                            new OrderedWindow([
                                new OrderItemRow(
                                    new FieldInteger("per_user", "sum"),
                                    SortDirection.Desc
                                ),
                            ])
                        )
                    ),
                    new SelectItemProjection(
                        "running",
                        new SumIntegerProjection(
                            new FieldInteger("per_user", "sum"),
                            over: new WindowWithFrame(
                                [new OrderItemRow(new FieldString("per_user", "user"))],
                                new Frame(preceding: new All())
                            )
                        )
                    ),
                ],
                orderBy: [new OrderItemProjectionColumn("user")]
            ),
            "a|80|1|80",
            "b|70|2|150",
            "c|60|3|210",
            "d|15|4|225"
        );
    }

    // The window numbers the orders by total, largest first: 6, 5, 4, 1, 3,
    // 7, 2. A group over that subquery sees the numbers as plain columns.
    [Fact]
    public void AGroupOverAWindowedSubqueryAggregatesTheValuesOfTheWindow()
    {
        AssertRows(
            new MainGroupedQueryWithoutPagination(
                subqueries: [Ranked()],
                from: new FromSubquery("ranked"),
                groupBy:
                [
                    new GroupKey("user", new FieldString("ranked", "user")),
                ],
                select:
                [
                    new SelectItemGroup("user", new KeyString("user")),
                    new SelectItemGroup(
                        "sum",
                        new SumIntegerGroup(new FieldInteger("ranked", "rank"))
                    ),
                    new SelectItemGroup(
                        "best",
                        new MinIntegerGroup(new FieldInteger("ranked", "rank"))
                    ),
                ],
                orderBy: [new OrderItemGroupColumn("user")]
            ),
            "a|14|3",
            "b|7|2",
            "c|1|1",
            "d|6|6"
        );
    }

    // where of the reading query is evaluated after the window of the
    // subquery is computed: the subquery's rank is not renumbered by the
    // rows the where drops.
    [Fact]
    public void WhereOverAWindowedSubqueryKeepsTheValuesOfItsWindow()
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
                    new SelectItemProjection("rank", new FieldInteger("ranked", "rank")),
                ],
                orderBy: [new OrderItemProjectionColumn("id")]
            ),
            "1|4",
            "2|7",
            "4|3"
        );
    }

    // A window of the reading query is computed over the rows its own where
    // leaves, the subquery's window over all of them: of the orders of a
    // the reading query's own numbering is 1, 2, 3 by id while the
    // subquery's rank stays 4, 7, 3.
    [Fact]
    public void AWindowOverAWindowedSubqueryNumbersOnlyTheRowsOfItsOwnWhere()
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
                    new SelectItemProjection("rank", new FieldInteger("ranked", "rank")),
                    new SelectItemProjection(
                        "own",
                        new RowNumberProjection(
                            new OrderedWindow([
                                new OrderItemRow(new FieldInteger("ranked", "id")),
                            ])
                        )
                    ),
                ],
                orderBy: [new OrderItemProjectionColumn("id")]
            ),
            "1|4|1",
            "2|7|2",
            "4|3|3"
        );
    }

    // unionAll of the page of the two largest orders (6, 5) and the page of
    // the two smallest (2, 7); the reading query pages the union, sorted by
    // id: 2, 5, 6, 7 cut to its second and third row.
    [Fact]
    public void PaginationOverASetOperationOfPagedInputsCutsTheirRows()
    {
        AssertRows(
            new MainPlainQueryWithPagination(
                subqueries:
                [
                    new SubqueryQuery(
                        "ends",
                        new CombinedQueryUnionAll([
                            Page(SortDirection.Desc),
                            Page(SortDirection.Asc),
                        ])
                    ),
                ],
                from: new FromSubquery("ends"),
                select: [new SelectItemProjection("id", new FieldInteger("ends", "id"))],
                orderBy: [new OrderItemProjectionColumn("id")],
                pagination: new Pagination(1L, 2L)
            ),
            "5",
            "6"
        );
    }

    // The inputs of a union are a grouped query and a plain query with a
    // window: both give (user, total of the user), (a, 80), (b, 70),
    // (c, 60) and (d, 15), the plain one once per order.
    [Theory]
    [InlineData("unionAll", 11)]
    [InlineData("union", 4)]
    [InlineData("intersect", 4)]
    [InlineData("except", 0)]
    public void InputsMayBeGroupedAndWindowedQueries(string operation, int count)
    {
        PureQLProjection projection = new(
            Tables,
            MainOf(operation, GroupedSums(), WindowedSums())
        );

        Assert.Equal(count, projection.Count());
    }

    // Same rows as above, the distinct ones read in order.
    [Fact]
    public void UnionOfAGroupedAndAWindowedInputHoldsEachPairOnce()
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
                    new SelectItemProjection("sum", new FieldInteger("sums", "sum")),
                ],
                orderBy: [new OrderItemProjectionColumn("user")]
            ),
            "a|80",
            "b|70",
            "c|60",
            "d|15"
        );
    }

    // A union of the users of the orders of 50 or more (b, c) and the users
    // of the orders of 10 or less (a) is the list of in: orders 1 to 6.
    // With not, the orders of the user left out, 7.
    [Theory]
    [InlineData(false, "1", "2", "3", "4", "5", "6")]
    [InlineData(true, "7")]
    public void ASetOperationIsTheListOfIn(bool negated, params string[] expected)
    {
        BooleanRow member = new InStringRow(
            User,
            new ListSubqueryColumnString("who", "user")
        );

        AssertRows(
            new MainPlainQueryWithoutPagination(
                subqueries:
                [
                    new SubqueryQuery(
                        "who",
                        new CombinedQueryUnion([UsersWhere(50, true), UsersWhere(10, false)])
                    ),
                ],
                from: new FromEntity("t.orders"),
                where: negated ? new NotRow(member) : member,
                select: [new SelectItemProjection("id", Id)],
                orderBy: [new OrderItemProjectionColumn("id")]
            ),
            expected
        );
    }

    // Users with an order of 40 or more: a, b, c. Users with an order of 20
    // or less: a, b, d. unionAll and union list every user; intersect lists
    // a and b; except lists c.
    [Theory]
    [InlineData("unionAll", "1", "2", "3", "4", "5", "6", "7")]
    [InlineData("union", "1", "2", "3", "4", "5", "6", "7")]
    [InlineData("intersect", "1", "2", "3", "4", "5")]
    [InlineData("except", "6")]
    public void EverySetOperationCanBeTheListOfIn(
        string operation,
        params string[] expected
    )
    {
        AssertRows(
            new MainPlainQueryWithoutPagination(
                subqueries:
                [
                    new SubqueryQuery(
                        "who",
                        operation switch
                        {
                            "unionAll" => new CombinedQueryUnionAll([
                                UsersWhere(40, true),
                                UsersWhere(20, false),
                            ]),
                            "union" => new CombinedQueryUnion([
                                UsersWhere(40, true),
                                UsersWhere(20, false),
                            ]),
                            "intersect" => new CombinedQueryIntersect([
                                UsersWhere(40, true),
                                UsersWhere(20, false),
                            ]),
                            _ => new CombinedQueryExcept([
                                UsersWhere(40, true),
                                UsersWhere(20, false),
                            ]),
                        }
                    ),
                ],
                from: new FromEntity("t.orders"),
                where: new InStringRow(User, new ListSubqueryColumnString("who", "user")),
                select: [new SelectItemProjection("id", Id)],
                orderBy: [new OrderItemProjectionColumn("id")]
            ),
            expected
        );
    }

    // unionAll of the users of the orders of 50 or more (5 b, 6 c) and of
    // 40 or more (4 a, 5 b, 6 c): a group over it counts a once, b and c
    // twice, the duplicates of unionAll kept.
    [Fact]
    public void AGroupOverAUnionAllCountsTheDuplicatesOfItsInputs()
    {
        AssertRows(
            new MainGroupedQueryWithoutPagination(
                subqueries:
                [
                    new SubqueryQuery(
                        "who",
                        new CombinedQueryUnionAll([UsersWhere(50, true), UsersWhere(40, true)])
                    ),
                ],
                from: new FromSubquery("who"),
                groupBy: [new GroupKey("user", new FieldString("who", "user"))],
                select:
                [
                    new SelectItemGroup("user", new KeyString("user")),
                    new SelectItemGroup("n", new CountGroup()),
                ],
                orderBy: [new OrderItemGroupColumn("user")]
            ),
            "a|1",
            "b|2",
            "c|2"
        );
    }

    // A set operation joined to a stored table: the users of the orders of
    // 10 or less (a) and of 50 or more (b, c) joined to the orders by user
    // leave the orders 1 to 6; with a left join the order 7 of d stays with
    // a null.
    [Theory]
    [InlineData(JoinKind.Inner, "1|a", "2|a", "3|b", "4|a", "5|b", "6|c")]
    [InlineData(JoinKind.Left, "1|a", "2|a", "3|b", "4|a", "5|b", "6|c", "7|")]
    public void ASetOperationIsAJoinedSource(JoinKind kind, params string[] expected)
    {
        AssertRows(
            new MainPlainQueryWithoutPagination(
                subqueries:
                [
                    new SubqueryQuery(
                        "who",
                        new CombinedQueryUnion([UsersWhere(50, true), UsersWhere(10, false)])
                    ),
                ],
                from: new FromEntity("t.orders"),
                joins:
                [
                    new JoinSubquery(
                        kind,
                        "who",
                        new EqualStringRow(User, new FieldString("who", "user"))
                    ),
                ],
                select:
                [
                    new SelectItemProjection("id", Id),
                    new SelectItemProjection(
                        "who",
                        kind == JoinKind.Inner
                            ? new FieldString("who", "user")
                            : new FieldStringNullable("who", "user")
                    ),
                ],
                orderBy: [new OrderItemProjectionColumn("id")]
            ),
            expected
        );
    }

    // Inline rows joined to a grouped subquery on user, full: a and c meet
    // a group, z has none, b and d are groups of no inline row. null sorts
    // first.
    [Fact]
    public void InlineRowsAndAGroupedSubqueryAreFullJoined()
    {
        AssertRows(
            new MainPlainQueryWithoutPagination(
                subqueries:
                [
                    PerUser(),
                    new SubqueryRows(
                        "named",
                        [
                            [
                                new RowItem("user", new LiteralString("a")),
                                new RowItem("name", new LiteralString("Ann")),
                            ],
                            [
                                new RowItem("user", new LiteralString("c")),
                                new RowItem("name", new LiteralString("Cy")),
                            ],
                            [
                                new RowItem("user", new LiteralString("z")),
                                new RowItem("name", new LiteralString("Zed")),
                            ],
                        ]
                    ),
                ],
                from: new FromSubquery("named"),
                joins:
                [
                    new JoinSubquery(
                        JoinKind.Full,
                        "per_user",
                        new EqualStringRow(
                            new FieldString("named", "user"),
                            new FieldString("per_user", "user")
                        )
                    ),
                ],
                select:
                [
                    new SelectItemProjection(
                        "name",
                        new FieldStringNullable("named", "name")
                    ),
                    new SelectItemProjection(
                        "user",
                        new FieldStringNullable("per_user", "user")
                    ),
                    new SelectItemProjection(
                        "sum",
                        new FieldIntegerNullable("per_user", "sum")
                    ),
                ],
                orderBy:
                [
                    new OrderItemProjectionExpression(
                        new FieldStringNullable("per_user", "user")
                    ),
                ]
            ),
            "Zed||",
            "Ann|a|80",
            "|b|70",
            "Cy|c|60",
            "|d|15"
        );
    }

    // Inline rows as the list of in: the orders of the users a and d, and,
    // since the inline list holds no b, with not the orders of b and c.
    [Theory]
    [InlineData(false, "1", "2", "4", "7")]
    [InlineData(true, "3", "5", "6")]
    public void InlineRowsAreTheListOfInOverStoredRows(
        bool negated,
        params string[] expected
    )
    {
        BooleanRow member = new InStringRow(
            User,
            new ListSubqueryColumnString("wanted", "user")
        );

        AssertRows(
            new MainPlainQueryWithoutPagination(
                subqueries:
                [
                    new SubqueryRows(
                        "wanted",
                        [
                            [new RowItem("user", new LiteralString("a"))],
                            [new RowItem("user", new LiteralString("d"))],
                            [new RowItem("user", new LiteralString("q"))],
                        ]
                    ),
                ],
                from: new FromEntity("t.orders"),
                where: negated ? new NotRow(member) : member,
                select: [new SelectItemProjection("id", Id)],
                orderBy: [new OrderItemProjectionColumn("id")]
            ),
            expected
        );
    }

    // A recursion counts 1 to 5. The orders whose id it holds are 1 to 5;
    // its sum, a total query reading it, is 15.
    [Fact]
    public void ARecursiveSubqueryIsTheListOfInAndTheSourceOfATotal()
    {
        AssertRows(
            new MainPlainQueryWithoutPagination(
                subqueries: [Counter(5)],
                from: new FromEntity("t.orders"),
                where: new InDecimalRow(Id, new ListSubqueryColumnInteger("count", "n")),
                select: [new SelectItemProjection("id", Id)],
                orderBy: [new OrderItemProjectionColumn("id")]
            ),
            "1",
            "2",
            "3",
            "4",
            "5"
        );
        AssertRows(
            new MainTotalQuery(
                subqueries: [Counter(5)],
                from: new FromSubquery("count"),
                aggregate:
                [
                    new SelectItemTotal(
                        "sum",
                        new SumIntegerTotal(new FieldInteger("count", "n"))
                    ),
                ]
            ),
            "15"
        );
    }

    // The counter 1 to 6 numbered by a window of the query that reads it,
    // largest first, and set against inline rows: except 2 and 4 leaves
    // 1, 3, 5, 6.
    [Fact]
    public void ARecursiveSubqueryIsAnInputOfASetOperationAndHasWindows()
    {
        AssertRows(
            new MainCombinedQueryExcept(
                except:
                [
                    new PlainQueryWithoutPaginationWithoutOrderBy(
                        from: new FromSubquery("count"),
                        select:
                        [
                            new SelectItemProjection("n", new FieldInteger("count", "n")),
                        ]
                    ),
                    new PlainQueryWithoutPaginationWithoutOrderBy(
                        from: new FromSubquery("skipped"),
                        select:
                        [
                            new SelectItemProjection(
                                "n",
                                new FieldInteger("skipped", "n")
                            ),
                        ]
                    ),
                ],
                subqueries:
                [
                    Counter(6),
                    new SubqueryRows(
                        "skipped",
                        [
                            [new RowItem("n", new LiteralInteger(2))],
                            [new RowItem("n", new LiteralInteger(4))],
                        ]
                    ),
                ]
            ),
            "1",
            "3",
            "5",
            "6"
        );
        AssertRows(
            new MainPlainQueryWithoutPagination(
                subqueries: [Counter(6)],
                from: new FromSubquery("count"),
                select:
                [
                    new SelectItemProjection("n", new FieldInteger("count", "n")),
                    new SelectItemProjection(
                        "back",
                        new RowNumberProjection(
                            new OrderedWindow([
                                new OrderItemRow(
                                    new FieldInteger("count", "n"),
                                    SortDirection.Desc
                                ),
                            ])
                        )
                    ),
                ],
                orderBy: [new OrderItemProjectionColumn("n")]
            ),
            "1|6",
            "2|5",
            "3|4",
            "4|3",
            "5|2",
            "6|1"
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

    // The id of the two orders largest (descending) or smallest by total.
    private static Query Page(SortDirection direction)
    {
        return new PlainQueryWithPagination(
            from: new FromEntity("t.orders"),
            pagination: new Pagination(take: 2L),
            select: [new SelectItemProjection("id", Id)],
            orderBy: [new OrderItemProjectionExpression(Total, direction)]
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

    // count: n = 1 and, while n is below the last, n + 1.
    private static Subquery Counter(long last)
    {
        return new SubqueryRecursive(
            "count",
            new Recursion(
                seed: new PlainQueryWithoutPaginationWithoutOrderBy(
                    from: new FromEntity("t.orders"),
                    where: new EqualDecimalRow(Id, new LiteralInteger(1)),
                    select:
                    [
                        new SelectItemProjection("n", new LiteralInteger(1)),
                    ]
                ),
                next: new PlainNextQuery(
                    from: new FromSubquery("count"),
                    where: new LessThanDecimalRow(
                        new FieldInteger("count", "n"),
                        new LiteralInteger(last)
                    ),
                    select:
                    [
                        new SelectItemRow(
                            "n",
                            new AddIntegerRow([
                                new FieldInteger("count", "n"),
                                new LiteralInteger(1),
                            ])
                        ),
                    ]
                ),
                maxDepth: 20L
            )
        );
    }

    private static PureQLQuery MainOf(string operation, params Query[] inputs)
    {
        return operation switch
        {
            "unionAll" => new MainCombinedQueryUnionAll(inputs),
            "union" => new MainCombinedQueryUnion(inputs),
            "intersect" => new MainCombinedQueryIntersect(inputs),
            _ => new MainCombinedQueryExcept(inputs),
        };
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
