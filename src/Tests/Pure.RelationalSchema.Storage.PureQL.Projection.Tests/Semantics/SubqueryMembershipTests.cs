using Pure.RelationalSchema.ColumnType;
using Pure.RelationalSchema.Storage.Abstractions;
using Pure.RelationalSchema.Storage.PureQL.Projection.Tests.Data;
using PureQL.CSharp.Model;
using PureQL.CSharp.Model.Fields;
using PureQL.CSharp.Model.GroupExpressions;
using PureQL.CSharp.Model.Keys;
using PureQL.CSharp.Model.Lists;
using PureQL.CSharp.Model.Literals;
using PureQL.CSharp.Model.RowExpressions;
using PureQL.CSharp.Model.TotalExpressions;

namespace Pure.RelationalSchema.Storage.PureQL.Projection.Tests.Semantics;

// A column of a subquery as the list of in, by the specification's
// Subqueries (in accepts one column of a subquery as its list: a semi-join
// or, with not, an anti-join), Null semantics (a null value is in a list
// exactly when the list contains null, in every clause, join.on included)
// and Evaluation (a subquery's orderBy only decides which rows its
// pagination and distinctBy keep).
public sealed class SubqueryMembershipTests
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

    // n: 1, 1, 2, 3 and null.
    private static readonly IStoredSchemaDataSet Picks = new InlineTable(
        "t",
        "picks",
        ("id", new LongColumnType()),
        ("n", new LongColumnType())
    ).With(["1", "1"], ["2", "1"], ["3", "2"], ["4", "3"], ["5", ""]);

    private static readonly IStoredSchemaDataSet[] Tables = [Orders, Picks];

    private static readonly FieldInteger Id = new("t.orders", "id");

    private static readonly FieldString User = new("t.orders", "user");

    private static readonly FieldInteger Total = new("t.orders", "total");

    private static readonly FieldInteger PickId = new("t.picks", "id");

    private static readonly FieldIntegerNullable N = new("t.picks", "n");

    // With not, in is an anti-join: the orders outside the page of the two
    // largest, 6 and 5.
    [Fact]
    public void NotInOverAPagedSubqueryKeepsTheRowsOutsideItsPage()
    {
        AssertRows(
            OrderIds(
                [Top()],
                new NotRow(
                    new InDecimalRow(Id, new ListSubqueryColumnInteger("top", "id"))
                )
            ),
            "1",
            "2",
            "3",
            "4",
            "7"
        );
    }

    // distinctBy walks the sorted rows before pagination skips and takes.
    // By n and id the picks are null, 1, 1, 2 and 3: the distinct n are
    // null, 1, 2 and 3, of which the page holds 1 and 2; without distinctBy
    // it holds 1 and 1.
    [Theory]
    [InlineData(true, "1", "2")]
    [InlineData(false, "1")]
    public void DistinctByOverTheColumnInReadsStillDecidesThePage(
        bool distinct,
        params string[] expected
    )
    {
        AssertRows(
            OrderIds(
                [
                    new SubqueryQuery(
                        "page",
                        new PlainQueryWithPagination(
                            from: new FromEntity("t.picks"),
                            pagination: new Pagination(1L, 2L),
                            select: [new SelectItemProjection("n", N)],
                            orderBy:
                            [
                                new OrderItemProjectionColumn("n"),
                                new OrderItemProjectionExpression(PickId),
                            ],
                            distinctBy: distinct ? ["n"] : null
                        )
                    ),
                ],
                new InDecimalRow(Id, new ListSubqueryColumnIntegerNullable("page", "n"))
            ),
            expected
        );
    }

    // A null value is in a list exactly when the list contains null. The
    // subquery keeps one row of each n, the null one included unless its
    // where drops it.
    [Theory]
    [InlineData(true, "1", "2", "3", "4", "5")]
    [InlineData(false, "1", "2", "3", "4")]
    public void NullIsInTheColumnOfASubqueryWithDistinctByOnlyIfItKeepsANull(
        bool keepsNull,
        params string[] expected
    )
    {
        AssertRows(
            PickIds(
                [
                    new SubqueryQuery(
                        "distinct",
                        new PlainQueryWithoutPaginationWithOrderBy(
                            from: new FromEntity("t.picks"),
                            where: keepsNull
                                ? (BooleanRow?)null
                                : new BooleanRow(
                                    new NotEqualDecimalRow(
                                        N,
                                        new LiteralIntegerNullable()
                                    )
                                ),
                            distinctBy: ["n"],
                            select: [new SelectItemProjection("n", N)],
                            orderBy: [new OrderItemProjectionExpression(PickId)]
                        )
                    ),
                ],
                new InDecimalRow(
                    N,
                    new ListSubqueryColumnIntegerNullable("distinct", "n")
                )
            ),
            expected
        );
    }

    // null sorts first in ascending order and last in descending order, so
    // the page of the four largest n leaves the null out, and the page of
    // the one smallest holds nothing else.
    [Theory]
    [InlineData(SortDirection.Desc, 4L, "1", "2", "3", "4")]
    [InlineData(SortDirection.Asc, 1L, "5")]
    public void NullIsInTheColumnOfAPagedSubqueryOnlyIfItsPageHoldsIt(
        SortDirection direction,
        long take,
        params string[] expected
    )
    {
        AssertRows(
            PickIds(
                [
                    new SubqueryQuery(
                        "page",
                        new PlainQueryWithPagination(
                            from: new FromEntity("t.picks"),
                            pagination: new Pagination(take: take),
                            select: [new SelectItemProjection("n", N)],
                            orderBy: [new OrderItemProjectionColumn("n", direction)]
                        )
                    ),
                ],
                new InDecimalRow(N, new ListSubqueryColumnIntegerNullable("page", "n"))
            ),
            expected
        );
    }

    // The null semantics of in hold in join.on too. listed holds the n of
    // the first two picks, 1 and 1, or of the last two, 3 and null: the
    // pick without an n then has its order, as null is in that list.
    [Theory]
    [InlineData(false, "1|30", "2|10", "3|", "4|", "5|")]
    [InlineData(true, "1|", "2|", "3|", "4|40", "5|50")]
    public void InOverASubqueryColumnIsAConditionOfOn(bool last, params string[] expected)
    {
        FieldInteger pick = new("p", "id");

        AssertRows(
            new MainPlainQueryWithoutPagination(
                subqueries: [Listed(last ? 4 : 1, last ? 5 : 2)],
                from: new FromEntity("t.picks", "p"),
                joins:
                [
                    new JoinEntity(
                        JoinKind.Left,
                        "t.orders",
                        new AndRow([
                            new EqualDecimalRow(Id, pick),
                            new InDecimalRow(
                                new FieldIntegerNullable("p", "n"),
                                new ListSubqueryColumnIntegerNullable("listed", "n")
                            ),
                        ])
                    ),
                ],
                select:
                [
                    new SelectItemProjection("id", pick),
                    new SelectItemProjection(
                        "total",
                        new FieldIntegerNullable("t.orders", "total")
                    ),
                ],
                orderBy: [new OrderItemProjectionColumn("id")]
            ),
            expected
        );
    }

    // in is a condition of having as of any clause: the users whose number
    // of orders (a 3, b 2, c 1, d 1) is an n of the picks from 3 on, which
    // are 2, 3 and null.
    [Fact]
    public void InOverASubqueryColumnIsAConditionOfHaving()
    {
        AssertRows(
            new MainGroupedQueryWithoutPagination(
                subqueries: [Listed(3, 5)],
                from: new FromEntity("t.orders"),
                groupBy: [new GroupKey("user", User)],
                having: new InDecimalGroup(
                    new CountGroup(),
                    new ListSubqueryColumnIntegerNullable("listed", "n")
                ),
                select: [new SelectItemGroup("user", new KeyString("user"))],
                orderBy: [new OrderItemGroupColumn("user")]
            ),
            "a",
            "b"
        );
    }

    // An aggregate sees only the rows for which its predicate is true. top
    // holds the orders 6 (c) and 5 (b): two orders are in it, the orders of
    // its users are 3, 5 and 6 (130 in all), and five orders are outside.
    [Fact]
    public void InOverAPagedSubqueryIsThePredicateOfAggregates()
    {
        InDecimalRow inTop = new(Id, new ListSubqueryColumnInteger("top", "id"));

        AssertRows(
            new MainTotalQuery(
                subqueries: [Top()],
                from: new FromEntity("t.orders"),
                aggregate:
                [
                    new SelectItemTotal("in_top", new CountTotal(inTop)),
                    new SelectItemTotal(
                        "of_its_users",
                        new SumIntegerTotal(
                            Total,
                            new InStringRow(
                                User,
                                new ListSubqueryColumnString("top", "user")
                            )
                        )
                    ),
                    new SelectItemTotal("outside", new CountTotal(new NotRow(inTop))),
                ]
            ),
            "2|130|5"
        );
    }

    // Two columns of one page are two lists: the orders of the users of
    // top that are not themselves in top.
    [Fact]
    public void TwoColumnsOfOnePagedSubqueryAreTheListsOfTwoIns()
    {
        AssertRows(
            OrderIds(
                [Top()],
                new AndRow([
                    new InStringRow(User, new ListSubqueryColumnString("top", "user")),
                    new NotRow(
                        new InDecimalRow(Id, new ListSubqueryColumnInteger("top", "id"))
                    ),
                ])
            ),
            "3"
        );
    }

    // A subquery reads the subqueries declared before it, also as lists:
    // the users of the two largest orders are c and b, their orders 3, 5
    // and 6, and the picks of those ids 3 and 5.
    [Fact]
    public void SubqueriesFilteredByInOverEarlierSubqueriesChain()
    {
        AssertRows(
            PickIds(
                [
                    Top(),
                    new SubqueryQuery(
                        "users",
                        new PlainQueryWithoutPaginationWithoutOrderBy(
                            from: new FromEntity("t.orders"),
                            where: new InDecimalRow(
                                Id,
                                new ListSubqueryColumnInteger("top", "id")
                            ),
                            select: [new SelectItemProjection("user", User)]
                        )
                    ),
                    new SubqueryQuery(
                        "theirs",
                        new PlainQueryWithoutPaginationWithoutOrderBy(
                            from: new FromEntity("t.orders"),
                            where: new InStringRow(
                                User,
                                new ListSubqueryColumnString("users", "user")
                            ),
                            select: [new SelectItemProjection("id", Id)]
                        )
                    ),
                ],
                new InDecimalRow(PickId, new ListSubqueryColumnInteger("theirs", "id"))
            ),
            "3",
            "5"
        );
    }

    // The two largest orders: 6 (c, 60) and 5 (b, 50).
    private static Subquery Top()
    {
        return new SubqueryQuery(
            "top",
            new PlainQueryWithPagination(
                from: new FromEntity("t.orders"),
                pagination: new Pagination(take: 2L),
                select:
                [
                    new SelectItemProjection("id", Id),
                    new SelectItemProjection("user", User),
                ],
                orderBy: [new OrderItemProjectionExpression(Total, SortDirection.Desc)]
            )
        );
    }

    // The n of the picks whose id is from first to last.
    private static Subquery Listed(long first, long last)
    {
        return new SubqueryQuery(
            "listed",
            new PlainQueryWithoutPaginationWithoutOrderBy(
                from: new FromEntity("t.picks"),
                where: new AndRow([
                    new GreaterThanOrEqualDecimalRow(PickId, new LiteralInteger(first)),
                    new LessThanOrEqualDecimalRow(PickId, new LiteralInteger(last)),
                ]),
                select: [new SelectItemProjection("n", N)]
            )
        );
    }

    // The ids of the orders the condition keeps.
    private static PureQLQuery OrderIds(Subquery[] subqueries, BooleanRow where)
    {
        return new MainPlainQueryWithoutPagination(
            subqueries: subqueries,
            from: new FromEntity("t.orders"),
            where: where,
            select: [new SelectItemProjection("id", Id)],
            orderBy: [new OrderItemProjectionColumn("id")]
        );
    }

    // The ids of the picks the condition keeps.
    private static PureQLQuery PickIds(Subquery[] subqueries, BooleanRow where)
    {
        return new MainPlainQueryWithoutPagination(
            subqueries: subqueries,
            from: new FromEntity("t.picks"),
            where: where,
            select: [new SelectItemProjection("id", PickId)],
            orderBy: [new OrderItemProjectionColumn("id")]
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
