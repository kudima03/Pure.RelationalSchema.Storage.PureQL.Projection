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

// Plain subqueries, by the specification's Subqueries (a subquery is read
// through from / join, its columns are fields, a subquery reads the
// subqueries declared before it), from and joins (nullability after an
// outer join), Evaluation (subqueries behave as if each ran once, before the
// main query) and Names and sources (a subquery's columns are its select
// aliases, each with the type its expression declares).
public sealed class SubqueryTests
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

    // c has no region, d no user row, e no order.
    private static readonly IStoredSchemaDataSet Users = new InlineTable(
        "t",
        "users",
        ("name", new StringColumnType()),
        ("region", new StringColumnType())
    ).With(["a", "north"], ["b", "south"], ["c", ""], ["e", "west"]);

    private static readonly IStoredSchemaDataSet[] Tables = [Orders, Users];

    private static readonly FieldInteger Id = new("t.orders", "id");

    private static readonly FieldString User = new("t.orders", "user");

    private static readonly FieldInteger Total = new("t.orders", "total");

    // Evaluation, sources and joins: inner keeps the pairs on is true for,
    // left also every row so far that matched nothing, right every joined
    // row that matched nothing, full both. The users are a, b, c and e, the
    // rows of spent a (80), b (70), c (60) and d (15).
    [Theory]
    [InlineData(JoinKind.Inner, "a|80", "b|70", "c|60")]
    [InlineData(JoinKind.Left, "a|80", "b|70", "c|60", "e|")]
    [InlineData(JoinKind.Right, "|15", "a|80", "b|70", "c|60")]
    [InlineData(JoinKind.Full, "|15", "a|80", "b|70", "c|60", "e|")]
    public void AGroupedSubqueryIsTheJoinedSourceOfEveryJoinKind(
        JoinKind kind,
        params string[] expected
    )
    {
        AssertRows(
            new MainPlainQueryWithoutPagination(
                subqueries: [Spent()],
                from: new FromEntity("t.users", "u"),
                joins:
                [
                    new JoinSubquery(
                        kind,
                        "spent",
                        new EqualStringRow(
                            new FieldString("s", "user"),
                            new FieldString("u", "name")
                        ),
                        "s"
                    ),
                ],
                select:
                [
                    new SelectItemProjection(
                        "name",
                        Text("u", "name", kind is JoinKind.Right or JoinKind.Full)
                    ),
                    new SelectItemProjection(
                        "sum",
                        Number("s", "sum", kind is JoinKind.Left or JoinKind.Full)
                    ),
                ],
                orderBy:
                [
                    new OrderItemProjectionColumn("name"),
                    new OrderItemProjectionColumn("sum"),
                ]
            ),
            expected
        );
    }

    // latest keeps the last order of each user: 4 (a), 5 (b), 6 (c) and
    // 7 (d). It stands in from, and the users are joined to it.
    [Theory]
    [InlineData(JoinKind.Inner, "4|a|north", "5|b|south", "6|c|")]
    [InlineData(JoinKind.Left, "4|a|north", "5|b|south", "6|c|", "7||")]
    [InlineData(JoinKind.Right, "|e|west", "4|a|north", "5|b|south", "6|c|")]
    [InlineData(JoinKind.Full, "|e|west", "4|a|north", "5|b|south", "6|c|", "7||")]
    public void ASubqueryWithDistinctByInFromIsJoinedByEveryJoinKind(
        JoinKind kind,
        params string[] expected
    )
    {
        AssertRows(
            new MainPlainQueryWithoutPagination(
                subqueries: [Latest()],
                from: new FromSubquery("latest", "l"),
                joins:
                [
                    new JoinEntity(
                        kind,
                        "t.users",
                        new EqualStringRow(
                            new FieldString("u", "name"),
                            new FieldString("l", "user")
                        ),
                        "u"
                    ),
                ],
                select:
                [
                    new SelectItemProjection(
                        "id",
                        Number("l", "id", kind is JoinKind.Right or JoinKind.Full)
                    ),
                    new SelectItemProjection(
                        "name",
                        Text("u", "name", kind is JoinKind.Left or JoinKind.Full)
                    ),
                    new SelectItemProjection(
                        "region",
                        new FieldStringNullable("u", "region")
                    ),
                ],
                orderBy:
                [
                    new OrderItemProjectionColumn("id"),
                    new OrderItemProjectionColumn("name"),
                ]
            ),
            expected
        );
    }

    // Subqueries behave as if each ran once: both reads of top see the same
    // page, the orders 6 (60), 5 (50) and 4 (40), and on pairs each with
    // the larger ones.
    [Fact]
    public void APagedSubqueryJoinedWithItselfHasTheSamePageOnBothSides()
    {
        AssertRows(
            new MainPlainQueryWithoutPagination(
                subqueries: [Top(3L)],
                from: new FromSubquery("top", "x"),
                joins:
                [
                    new JoinSubquery(
                        JoinKind.Inner,
                        "top",
                        new LessThanDecimalRow(
                            new FieldInteger("x", "total"),
                            new FieldInteger("y", "total")
                        ),
                        "y"
                    ),
                ],
                select:
                [
                    new SelectItemProjection("x", new FieldInteger("x", "id")),
                    new SelectItemProjection("y", new FieldInteger("y", "id")),
                ],
                orderBy:
                [
                    new OrderItemProjectionColumn("x"),
                    new OrderItemProjectionColumn("y"),
                ]
            ),
            "4|5",
            "4|6",
            "5|6"
        );
    }

    // A subquery reads the subqueries declared before it. paid: the orders
    // from 20 (1, 3, 4, 5, 6); per_user: a (2 orders, 70), b (2, 70),
    // c (1, 60); regular: the users of two orders; located: their regions.
    [Fact]
    public void AChainOfFourSubqueriesEachReadsTheOneBefore()
    {
        AssertRows(
            new MainPlainQueryWithoutPagination(
                subqueries:
                [
                    new SubqueryQuery(
                        "paid",
                        new PlainQueryWithoutPaginationWithoutOrderBy(
                            from: new FromEntity("t.orders"),
                            where: new GreaterThanOrEqualDecimalRow(
                                Total,
                                new LiteralInteger(20)
                            ),
                            select:
                            [
                                new SelectItemProjection("user", User),
                                new SelectItemProjection("total", Total),
                            ]
                        )
                    ),
                    new SubqueryQuery(
                        "per_user",
                        new GroupedQueryWithoutPaginationWithoutOrderBy(
                            from: new FromSubquery("paid"),
                            groupBy:
                            [
                                new GroupKey("user", new FieldString("paid", "user")),
                            ],
                            select:
                            [
                                new SelectItemGroup("user", new KeyString("user")),
                                new SelectItemGroup("orders", new CountGroup()),
                                new SelectItemGroup(
                                    "sum",
                                    new SumIntegerGroup(new FieldInteger("paid", "total"))
                                ),
                            ]
                        )
                    ),
                    new SubqueryQuery(
                        "regular",
                        new PlainQueryWithoutPaginationWithoutOrderBy(
                            from: new FromSubquery("per_user", "p"),
                            where: new GreaterThanOrEqualDecimalRow(
                                new FieldInteger("p", "orders"),
                                new LiteralInteger(2)
                            ),
                            select:
                            [
                                new SelectItemProjection(
                                    "user",
                                    new FieldString("p", "user")
                                ),
                                new SelectItemProjection(
                                    "sum",
                                    new FieldInteger("p", "sum")
                                ),
                            ]
                        )
                    ),
                    new SubqueryQuery(
                        "located",
                        new PlainQueryWithoutPaginationWithoutOrderBy(
                            from: new FromSubquery("regular"),
                            joins:
                            [
                                new JoinEntity(
                                    JoinKind.Inner,
                                    "t.users",
                                    new EqualStringRow(
                                        new FieldString("t.users", "name"),
                                        new FieldString("regular", "user")
                                    )
                                ),
                            ],
                            select:
                            [
                                new SelectItemProjection(
                                    "user",
                                    new FieldString("regular", "user")
                                ),
                                new SelectItemProjection(
                                    "region",
                                    new FieldStringNullable("t.users", "region")
                                ),
                                new SelectItemProjection(
                                    "sum",
                                    new FieldInteger("regular", "sum")
                                ),
                            ]
                        )
                    ),
                ],
                from: new FromSubquery("located"),
                select:
                [
                    new SelectItemProjection("user", new FieldString("located", "user")),
                    new SelectItemProjection(
                        "region",
                        new FieldStringNullable("located", "region")
                    ),
                    new SelectItemProjection("sum", new FieldInteger("located", "sum")),
                ],
                orderBy: [new OrderItemProjectionColumn("user")]
            ),
            "a|north|70",
            "b|south|70"
        );
    }

    // recent: the orders from 2; of_a: its orders of a (2 and 4); large: its
    // orders from 40 (4, 5 and 6). The full join of the two keeps the
    // unmatched rows of both, each read from the same rows of recent.
    [Fact]
    public void TwoSubqueriesOverOneEarlierSubqueryAreJoined()
    {
        AssertRows(
            new MainPlainQueryWithoutPagination(
                subqueries:
                [
                    new SubqueryQuery(
                        "recent",
                        new PlainQueryWithoutPaginationWithoutOrderBy(
                            from: new FromEntity("t.orders"),
                            where: new GreaterThanOrEqualDecimalRow(
                                Id,
                                new LiteralInteger(2)
                            ),
                            select:
                            [
                                new SelectItemProjection("id", Id),
                                new SelectItemProjection("user", User),
                                new SelectItemProjection("total", Total),
                            ]
                        )
                    ),
                    new SubqueryQuery(
                        "of_a",
                        new PlainQueryWithoutPaginationWithoutOrderBy(
                            from: new FromSubquery("recent"),
                            where: new EqualStringRow(
                                new FieldString("recent", "user"),
                                new LiteralString("a")
                            ),
                            select:
                            [
                                new SelectItemProjection(
                                    "id",
                                    new FieldInteger("recent", "id")
                                ),
                            ]
                        )
                    ),
                    new SubqueryQuery(
                        "large",
                        new PlainQueryWithoutPaginationWithoutOrderBy(
                            from: new FromSubquery("recent"),
                            where: new GreaterThanOrEqualDecimalRow(
                                new FieldInteger("recent", "total"),
                                new LiteralInteger(40)
                            ),
                            select:
                            [
                                new SelectItemProjection(
                                    "id",
                                    new FieldInteger("recent", "id")
                                ),
                            ]
                        )
                    ),
                ],
                from: new FromSubquery("of_a"),
                joins:
                [
                    new JoinSubquery(
                        JoinKind.Full,
                        "large",
                        new EqualDecimalRow(
                            new FieldInteger("large", "id"),
                            new FieldInteger("of_a", "id")
                        )
                    ),
                ],
                select:
                [
                    new SelectItemProjection(
                        "of_a",
                        new FieldIntegerNullable("of_a", "id")
                    ),
                    new SelectItemProjection(
                        "large",
                        new FieldIntegerNullable("large", "id")
                    ),
                ],
                orderBy:
                [
                    new OrderItemProjectionColumn("of_a"),
                    new OrderItemProjectionColumn("large"),
                ]
            ),
            "|5",
            "|6",
            "2|",
            "4|4"
        );
    }

    // top: the orders 6 (c, 60) and 5 (b, 50). It is a joined source and
    // the list of in at once: the orders of the users of top are 3, 5 and
    // 6, and only 5 and 6 have a row of top.
    [Fact]
    public void ASubqueryIsAJoinedSourceAndTheListOfInInOneQuery()
    {
        AssertRows(
            new MainPlainQueryWithoutPagination(
                subqueries: [Top(2L)],
                from: new FromEntity("t.orders"),
                joins:
                [
                    new JoinSubquery(
                        JoinKind.Left,
                        "top",
                        new EqualDecimalRow(new FieldInteger("top", "id"), Id)
                    ),
                ],
                where: new InStringRow(User, new ListSubqueryColumnString("top", "user")),
                select:
                [
                    new SelectItemProjection("id", Id),
                    new SelectItemProjection(
                        "top",
                        new FieldIntegerNullable("top", "total")
                    ),
                ],
                orderBy: [new OrderItemProjectionColumn("id")]
            ),
            "3|",
            "5|50",
            "6|60"
        );
    }

    // The main query and a later subquery read the same page of top: the
    // other orders are 1, 2, 3, 4 and 7, 115 in all.
    [Fact]
    public void ASubqueryIsReadByALaterSubqueryAndByTheMainQuery()
    {
        AssertRows(
            new MainPlainQueryWithoutPagination(
                subqueries:
                [
                    Top(2L),
                    new SubqueryQuery(
                        "others",
                        new TotalQuery(
                            from: new FromEntity("t.orders"),
                            where: new NotRow(
                                new InDecimalRow(
                                    Id,
                                    new ListSubqueryColumnInteger("top", "id")
                                )
                            ),
                            aggregate:
                            [
                                new SelectItemTotal("orders", new CountTotal()),
                                new SelectItemTotal("sum", new SumIntegerTotal(Total)),
                            ]
                        )
                    ),
                ],
                from: new FromSubquery("top"),
                joins:
                [
                    new JoinSubquery(JoinKind.Inner, "others", new LiteralBoolean(true)),
                ],
                select:
                [
                    new SelectItemProjection("id", new FieldInteger("top", "id")),
                    new SelectItemProjection(
                        "orders",
                        new FieldInteger("others", "orders")
                    ),
                    new SelectItemProjection("sum", new FieldInteger("others", "sum")),
                ],
                orderBy: [new OrderItemProjectionColumn("id")]
            ),
            "5|5|115",
            "6|5|115"
        );
    }

    // A total query as a subquery gives a one-row source, joined on the
    // literal true next to every row. The mean total is 225 / 7, a little
    // above 32, so the orders above it are 4, 5 and 6.
    [Fact]
    public void RowsAreComparedWithTheOneRowOfATotalSubquery()
    {
        AssertRows(
            new MainPlainQueryWithoutPagination(
                subqueries:
                [
                    new SubqueryQuery(
                        "stats",
                        new TotalQuery(
                            from: new FromEntity("t.orders"),
                            aggregate:
                            [
                                new SelectItemTotal(
                                    "mean",
                                    new AverageDecimalNullableTotal(Total)
                                ),
                            ]
                        )
                    ),
                ],
                from: new FromEntity("t.orders"),
                joins:
                [
                    new JoinSubquery(JoinKind.Inner, "stats", new LiteralBoolean(true)),
                ],
                where: new GreaterThanDecimalRow(
                    Total,
                    new FieldDecimalNullable("stats", "mean")
                ),
                select: [new SelectItemProjection("id", Id)],
                orderBy: [new OrderItemProjectionColumn("id")]
            ),
            "4",
            "5",
            "6"
        );
    }

    // A subquery's columns are its select aliases, each with the type its
    // expression declares: a decimal quotient, a boolean comparison, which
    // is a condition on its own, and a string (an integer is a long column
    // of the result, a boolean a bool one).
    [Fact]
    public void ColumnsOfASubqueryHaveTheTypesTheirExpressionsDeclare()
    {
        PureQLProjection projection = new(
            Tables,
            new MainPlainQueryWithoutPagination(
                subqueries:
                [
                    new SubqueryQuery(
                        "shaped",
                        new PlainQueryWithoutPaginationWithoutOrderBy(
                            from: new FromEntity("t.orders"),
                            select:
                            [
                                new SelectItemProjection("id", Id),
                                new SelectItemProjection(
                                    "quarter",
                                    new DivideDecimalProjection([
                                        Total,
                                        new LiteralInteger(4),
                                    ])
                                ),
                                new SelectItemProjection(
                                    "large",
                                    new GreaterThanDecimalProjection(
                                        Total,
                                        new LiteralInteger(20)
                                    )
                                ),
                                new SelectItemProjection(
                                    "tag",
                                    new ConcatStringProjection([
                                        User,
                                        new LiteralString("!"),
                                    ])
                                ),
                            ]
                        )
                    ),
                ],
                from: new FromSubquery("shaped"),
                where: new FieldBoolean("shaped", "large"),
                select:
                [
                    new SelectItemProjection("id", new FieldInteger("shaped", "id")),
                    new SelectItemProjection(
                        "half",
                        new MultiplyDecimalProjection([
                            new FieldDecimal("shaped", "quarter"),
                            new LiteralInteger(2),
                        ])
                    ),
                    new SelectItemProjection("tag", new FieldString("shaped", "tag")),
                    new SelectItemProjection(
                        "large",
                        new FieldBoolean("shaped", "large")
                    ),
                ],
                orderBy: [new OrderItemProjectionColumn("id")]
            )
        );

        Assert.Equal(
            ["1|15|a!|True", "4|20|a!|True", "5|25|b!|True", "6|30|c!|True"],
            Rows(projection)
        );
        Assert.Equal(
            ["id:long", "half:decimal", "tag:string", "large:bool"],
            projection.TableSchema.Columns.Select(column =>
                $"{column.Name.TextValue}:{column.Type.Name.TextValue}"
            )
        );
    }

    // Fields declare their type at the point of use and the declaration
    // matches exactly; referenced subquery columns exist with the declared
    // types (Validation). Group keys are not added to the result: a key the
    // subquery does not select is no column of it.
    [Theory]
    [InlineData("an integer column as a decimal")]
    [InlineData("a nullable column as non-null")]
    [InlineData("a string column as an integer")]
    [InlineData("a column the subquery does not have")]
    [InlineData("a group key the subquery does not select")]
    public void AColumnOfASubqueryIsReadOnlyAsItIsDeclared(string read)
    {
        ExprProjection wrong = read switch
        {
            "an integer column as a decimal" => new FieldDecimal("s", "orders"),
            "a nullable column as non-null" => new FieldInteger("s", "largest"),
            "a string column as an integer" => new FieldInteger("s", "label"),
            "a column the subquery does not have" => new FieldInteger("s", "total"),
            _ => new FieldString("s", "user"),
        };

        _ = Rows(new PureQLProjection(Tables, ReadingSummary(Summary(true))));
        AssertRejected(ReadingSummary(wrong));
    }

    // Nullability after an outer join: a field is nullable if its source is
    // on the optional side of an outer join that precedes that point, and
    // references declare exactly this nullability, no more and no less.
    // spent holds a, b, c and d, top the orders 6 (c) and 5 (b).
    [Theory]
    [InlineData(JoinKind.Inner, "60|6", "70|5")]
    [InlineData(JoinKind.Left, "15|", "60|6", "70|5", "80|")]
    [InlineData(JoinKind.Right, "60|6", "70|5")]
    [InlineData(JoinKind.Full, "15|", "60|6", "70|5", "80|")]
    public void ColumnsOfSubqueriesAreDeclaredNullableExactlyOnTheOptionalSide(
        JoinKind kind,
        params string[] expected
    )
    {
        bool spentOptional = kind is JoinKind.Right or JoinKind.Full;
        bool topOptional = kind is JoinKind.Left or JoinKind.Full;

        AssertRows(SpentWithTop(kind, spentOptional, topOptional), expected);
        AssertRejected(SpentWithTop(kind, !spentOptional, topOptional));
        AssertRejected(SpentWithTop(kind, spentOptional, !topOptional));
    }

    // A join's own on precedes the join itself, so it sees the joined
    // source's real rows: a column of a left-joined subquery is non-null
    // there.
    [Fact]
    public void ColumnOfALeftJoinedSubqueryIsNotNullableInItsOwnOn()
    {
        AssertRejected(
            new MainPlainQueryWithoutPagination(
                subqueries: [Spent()],
                from: new FromEntity("t.users", "u"),
                joins:
                [
                    new JoinSubquery(
                        JoinKind.Left,
                        "spent",
                        new EqualStringRow(
                            new FieldStringNullable("spent", "user"),
                            new FieldString("u", "name")
                        )
                    ),
                ],
                select: [new SelectItemProjection("name", new FieldString("u", "name"))]
            )
        );
    }

    // The on of a later join comes after the join: the user of the
    // left-joined spent is nullable in the on of the next join. e has no
    // row of spent, and its null user equals no user of top.
    [Fact]
    public void ColumnOfALeftJoinedSubqueryIsNullableInTheOnOfTheNextJoin()
    {
        AssertRows(ChainedLeftJoins(new FieldStringNullable("s", "user")), [
            "a|80|",
            "b|70|5",
            "c|60|6",
            "e||",
        ]);
        AssertRejected(ChainedLeftJoins(new FieldString("s", "user")));
    }

    // A source names exactly one of entity or subquery, so a subquery may
    // be named as an entity is: from reads the subquery, the orders from
    // 50, and the join the entity, each under its alias.
    [Fact]
    public void ASubqueryNamedAsAnEntityIsReadAsTheSubquery()
    {
        AssertRows(
            new MainPlainQueryWithoutPagination(
                subqueries:
                [
                    new SubqueryQuery(
                        "t.orders",
                        new PlainQueryWithoutPaginationWithoutOrderBy(
                            from: new FromEntity("t.orders"),
                            where: new GreaterThanOrEqualDecimalRow(
                                Total,
                                new LiteralInteger(50)
                            ),
                            select: [new SelectItemProjection("id", Id)]
                        )
                    ),
                ],
                from: new FromSubquery("t.orders", "s"),
                joins:
                [
                    new JoinEntity(
                        JoinKind.Right,
                        "t.orders",
                        new EqualDecimalRow(
                            new FieldInteger("e", "id"),
                            new FieldInteger("s", "id")
                        ),
                        "e"
                    ),
                ],
                where: new GreaterThanDecimalRow(
                    new FieldInteger("e", "total"),
                    new LiteralInteger(30)
                ),
                select:
                [
                    new SelectItemProjection("entity", new FieldInteger("e", "id")),
                    new SelectItemProjection(
                        "subquery",
                        new FieldIntegerNullable("s", "id")
                    ),
                ],
                orderBy: [new OrderItemProjectionColumn("entity")]
            ),
            "4|",
            "5|5",
            "6|6"
        );
    }

    // Names and sources: the names of the sources of a query are unique,
    // and a source with an alias cannot be referenced by its subquery name.
    [Theory]
    [InlineData("the subquery twice without an alias")]
    [InlineData("an aliased subquery by its name")]
    public void SourceNamesOfSubqueriesAreUniqueAndAliasesReplaceThem(string broken)
    {
        string? alias = broken == "the subquery twice without an alias" ? null : "x";

        AssertRejected(SpentTwice(alias, alias is null ? null : "y", "spent"));
        AssertRows(SpentTwice("x", "y", "x"), "a", "b", "c", "d");
    }

    // The main query may read every subquery; one it does not read changes
    // nothing, but it is still a part of the document that is checked:
    // entities and fields exist.
    [Fact]
    public void ASubqueryNothingReadsChangesNothingButIsStillChecked()
    {
        AssertRows(Ids(Spent(), Top(2L)), "1", "2", "3", "4", "5", "6", "7");
        AssertRejected(
            Ids(
                new SubqueryQuery(
                    "unread",
                    new PlainQueryWithoutPaginationWithoutOrderBy(
                        from: new FromEntity("t.orders"),
                        select:
                        [
                            new SelectItemProjection(
                                "missing",
                                new FieldInteger("t.orders", "missing")
                            ),
                        ]
                    )
                )
            )
        );
    }

    // from t.orders group by user: a (80, 3 orders), b (70, 2), c (60, 1)
    // and d (15, 1).
    private static Subquery Spent()
    {
        return new SubqueryQuery(
            "spent",
            new GroupedQueryWithoutPaginationWithoutOrderBy(
                from: new FromEntity("t.orders"),
                groupBy: [new GroupKey("user", User)],
                select:
                [
                    new SelectItemGroup("user", new KeyString("user")),
                    new SelectItemGroup("sum", new SumIntegerGroup(Total)),
                    new SelectItemGroup("orders", new CountGroup()),
                ]
            )
        );
    }

    // The last order of each user: (a, 4), (b, 5), (c, 6) and (d, 7).
    private static Subquery Latest()
    {
        return new SubqueryQuery(
            "latest",
            new PlainQueryWithoutPaginationWithOrderBy(
                from: new FromEntity("t.orders"),
                distinctBy: ["user"],
                select:
                [
                    new SelectItemProjection("user", User),
                    new SelectItemProjection("id", Id),
                ],
                orderBy: [new OrderItemProjectionColumn("id", SortDirection.Desc)]
            )
        );
    }

    // The orders of the largest totals: 6 (c, 60), 5 (b, 50), 4 (a, 40)...
    private static Subquery Top(long take)
    {
        return new SubqueryQuery(
            "top",
            new PlainQueryWithPagination(
                from: new FromEntity("t.orders"),
                pagination: new Pagination(take: take),
                select:
                [
                    new SelectItemProjection("id", Id),
                    new SelectItemProjection("user", User),
                    new SelectItemProjection("total", Total),
                ],
                orderBy: [new OrderItemProjectionColumn("total", SortDirection.Desc)]
            )
        );
    }

    // A column of the summary as it is declared: the largest total, a
    // nullable integer, or the number of orders, an integer.
    private static ExprProjection Summary(bool nullable)
    {
        return nullable
            ? new FieldIntegerNullable("s", "largest")
            : new FieldInteger("s", "orders");
    }

    // The summary of all orders, grouped by a literal key it does not
    // select, read through the given field.
    private static PureQLQuery ReadingSummary(ExprProjection field)
    {
        return new MainPlainQueryWithoutPagination(
            subqueries:
            [
                new SubqueryQuery(
                    "summary",
                    new GroupedQueryWithoutPaginationWithoutOrderBy(
                        from: new FromEntity("t.orders"),
                        groupBy: [new GroupKey("user", new LiteralString("all"))],
                        select:
                        [
                            new SelectItemGroup("orders", new CountGroup()),
                            new SelectItemGroup(
                                "largest",
                                new MaxIntegerNullableGroup(
                                    new FieldIntegerNullable("t.orders", "total")
                                )
                            ),
                            new SelectItemGroup("label", new LiteralString("orders")),
                        ]
                    )
                ),
            ],
            from: new FromSubquery("summary", "s"),
            select: [new SelectItemProjection("value", field)]
        );
    }

    // from spent <kind> join top on top.user = spent.user
    // select spent.sum, top.id, each declared nullable or not.
    private static PureQLQuery SpentWithTop(
        JoinKind kind,
        bool sumNullable,
        bool idNullable
    )
    {
        return new MainPlainQueryWithoutPagination(
            subqueries: [Spent(), Top(2L)],
            from: new FromSubquery("spent"),
            joins:
            [
                new JoinSubquery(
                    kind,
                    "top",
                    new EqualStringRow(
                        new FieldString("top", "user"),
                        new FieldString("spent", "user")
                    )
                ),
            ],
            select:
            [
                new SelectItemProjection("sum", Number("spent", "sum", sumNullable)),
                new SelectItemProjection("id", Number("top", "id", idNullable)),
            ],
            orderBy: [new OrderItemProjectionColumn("sum")]
        );
    }

    // from t.users u left join spent s on s.user = u.name
    // left join top t on t.user = <the user of s>
    // select u.name, s.sum, t.id
    private static PureQLQuery ChainedLeftJoins(StringNullableRow user)
    {
        return new MainPlainQueryWithoutPagination(
            subqueries: [Spent(), Top(2L)],
            from: new FromEntity("t.users", "u"),
            joins:
            [
                new JoinSubquery(
                    JoinKind.Left,
                    "spent",
                    new EqualStringRow(
                        new FieldString("s", "user"),
                        new FieldString("u", "name")
                    ),
                    "s"
                ),
                new JoinSubquery(
                    JoinKind.Left,
                    "top",
                    new EqualStringRow(new FieldString("t", "user"), user),
                    "t"
                ),
            ],
            select:
            [
                new SelectItemProjection("name", new FieldString("u", "name")),
                new SelectItemProjection("sum", new FieldIntegerNullable("s", "sum")),
                new SelectItemProjection("id", new FieldIntegerNullable("t", "id")),
            ],
            orderBy: [new OrderItemProjectionColumn("name")]
        );
    }

    // from spent [first] join spent [second] on true and the two users are
    // equal, selecting the user of the source of the given name; the
    // sources are named by their aliases, or by the subquery without one.
    private static PureQLQuery SpentTwice(string? first, string? second, string read)
    {
        return new MainPlainQueryWithoutPagination(
            subqueries: [Spent()],
            from: new FromSubquery("spent", first),
            joins:
            [
                new JoinSubquery(
                    JoinKind.Inner,
                    "spent",
                    new EqualStringRow(
                        new FieldString(first ?? "spent", "user"),
                        new FieldString(second ?? "spent", "user")
                    ),
                    second
                ),
            ],
            select: [new SelectItemProjection("user", new FieldString(read, "user"))],
            orderBy: [new OrderItemProjectionColumn("user")]
        );
    }

    // The ids of the orders, next to subqueries the query does not read.
    private static PureQLQuery Ids(params Subquery[] subqueries)
    {
        return new MainPlainQueryWithoutPagination(
            subqueries: subqueries,
            from: new FromEntity("t.orders"),
            select: [new SelectItemProjection("id", Id)],
            orderBy: [new OrderItemProjectionColumn("id")]
        );
    }

    private static ExprProjection Text(string source, string field, bool nullable)
    {
        return nullable
            ? new FieldStringNullable(source, field)
            : new FieldString(source, field);
    }

    private static ExprProjection Number(string source, string field, bool nullable)
    {
        return nullable
            ? new FieldIntegerNullable(source, field)
            : new FieldInteger(source, field);
    }

    private static void AssertRows(PureQLQuery query, params string[] expected)
    {
        Assert.Equal(expected.AsEnumerable(), Rows(new PureQLProjection(Tables, query)));
    }

    private static void AssertRejected(PureQLQuery query)
    {
        _ = Assert.Throws<ArgumentException>(() => new PureQLProjection(Tables, query));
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
