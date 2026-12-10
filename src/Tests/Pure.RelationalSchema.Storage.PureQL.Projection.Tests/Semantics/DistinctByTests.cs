using Pure.RelationalSchema.ColumnType;
using Pure.RelationalSchema.Storage.Abstractions;
using Pure.RelationalSchema.Storage.PureQL.Projection.Tests.Data;
using PureQL.CSharp.Model;
using PureQL.CSharp.Model.Fields;
using PureQL.CSharp.Model.GroupExpressions;
using PureQL.CSharp.Model.Keys;
using PureQL.CSharp.Model.ProjectionExpressions;

namespace Pure.RelationalSchema.Storage.PureQL.Projection.Tests.Semantics;

// distinctBy lists select aliases; of the rows equal on them (compared with
// equal: null equals null, 1.0 equals 1.00) it keeps the first in orderBy
// order. Listing every alias removes duplicate rows. It runs before
// pagination, and in a grouped query it works on the group rows.
public sealed class DistinctByTests
{
    private static readonly IStoredSchemaDataSet Rows = new InlineTable(
        "t",
        "r",
        ("id", new LongColumnType()),
        ("u", new StringColumnType()),
        ("c", new StringColumnType()),
        ("n", new LongColumnType()),
        ("d", new DoubleColumnType())
    ).With(
        ["1", "a", "x", "1", "1.0"],
        ["2", "a", "y", "1", "1.00"],
        ["3", "b", "x", "2", "2"],
        ["4", "", "x", "", ""],
        ["5", "", "y", "", ""],
        ["6", "b", "y", "2", "2.0"]
    );

    private static ExprProjection Field(string column)
    {
        return column switch
        {
            "id" => new FieldInteger("t.r", "id"),
            "u" => new FieldStringNullable("t.r", "u"),
            "c" => new FieldString("t.r", "c"),
            "n" => new FieldIntegerNullable("t.r", "n"),
            _ => new FieldDecimalNullable("t.r", "d"),
        };
    }

    private static PureQLProjection Distinct(
        string[] columns,
        string[] distinctBy,
        OrderItemProjection[] orderBy,
        Pagination? pagination = null
    )
    {
        IEnumerable<SelectItemProjection> select =
        [
            .. columns.Select(column => new SelectItemProjection(column, Field(column))),
        ];

        return new PureQLProjection(
            [Rows],
            pagination is null
                ? new MainPlainQueryWithoutPagination(
                    from: new FromEntity("t.r"),
                    select: select,
                    distinctBy: distinctBy,
                    orderBy: orderBy
                )
                : new MainPlainQueryWithPagination(
                    from: new FromEntity("t.r"),
                    select: select,
                    distinctBy: distinctBy,
                    orderBy: orderBy,
                    pagination: pagination
                )
        );
    }

    private static Pagination Page(long? skip, long? take)
    {
        if (skip is not null && take is not null)
        {
            return new Pagination(skip: skip.Value, take: take.Value);
        }

        return skip is not null
            ? new Pagination(skip: skip.Value)
            : new Pagination(take: take.GetValueOrDefault());
    }

    private static OrderItemProjection By(string column, SortDirection direction)
    {
        return new OrderItemProjectionExpression(Field(column), direction);
    }

    // The first row in orderBy order is kept, here the highest id; the null
    // values of u are one set.
    [Fact]
    public void DescendingOrderKeepsTheLastRowOfEachSetAndNullsAreOneSet()
    {
        PureQLProjection projection = Distinct(
            ["id", "u"],
            ["u"],
            [By("id", SortDirection.Desc)]
        );

        Assert.Equal(["6", "5", "2"], ResultColumn.Texts(projection, "id"));
        Assert.Equal(["b", "", "a"], ResultColumn.Texts(projection, "u"));
    }

    // Several columns: rows are equal when all the listed columns are equal.
    [Fact]
    public void SeveralColumnsAreEqualOnlyWhenEveryOneIs()
    {
        PureQLProjection projection = Distinct(
            ["id", "u", "n"],
            ["u", "n"],
            [By("id", SortDirection.Asc)]
        );

        Assert.Equal(["1", "3", "4"], ResultColumn.Texts(projection, "id"));
    }

    // Columns not listed do not matter: id 1 and 2 differ in c, equal in u.
    [Fact]
    public void ColumnsNotListedDoNotSeparateRows()
    {
        PureQLProjection projection = Distinct(
            ["id", "c"],
            ["c"],
            [By("id", SortDirection.Asc)]
        );

        Assert.Equal(["1", "2"], ResultColumn.Texts(projection, "id"));
    }

    // Equal is by value: 1.0 and 1.00 are one value, 2 and 2.0 too, and two
    // nulls are equal.
    [Fact]
    public void DecimalsEqualByValueAreOneSet()
    {
        PureQLProjection projection = Distinct(
            ["id", "d"],
            ["d"],
            [By("id", SortDirection.Asc)]
        );

        Assert.Equal(["1", "3", "4"], ResultColumn.Texts(projection, "id"));
    }

    // The kept row is the first in the order of orderBy, whichever key that
    // is: n descending, then id ascending as the tie-break.
    [Fact]
    public void TheKeptRowFollowsAnOrderByOnAnotherColumn()
    {
        PureQLProjection projection = Distinct(
            ["id", "u"],
            ["u"],
            [By("n", SortDirection.Desc), By("id", SortDirection.Asc)]
        );

        Assert.Equal(["3", "1", "4"], ResultColumn.Texts(projection, "id"));
    }

    // Listing every alias removes duplicate rows, as DISTINCT does; no order
    // is needed because equal rows are interchangeable.
    [Fact]
    public void ListingEveryColumnRemovesDuplicateRows()
    {
        PureQLProjection projection = new(
            [Rows],
            new MainPlainQueryWithoutPagination(
                from: new FromEntity("t.r"),
                select:
                [
                    new SelectItemProjection("u", Field("u")),
                    new SelectItemProjection("n", Field("n")),
                ],
                distinctBy: ["u", "n"]
            )
        );

        List<IRow> rows = projection.ToList();

        Assert.Equal(3, rows.Count);
        Assert.Equal(
            ["", "a", "b"],
            ResultColumn.Texts(rows, "u").Order(StringComparer.Ordinal)
        );
    }

    // Without distinctBy duplicate rows are kept.
    [Fact]
    public void WithoutDistinctByDuplicateRowsAreKept()
    {
        PureQLProjection projection = new(
            [Rows],
            new MainPlainQueryWithoutPagination(
                from: new FromEntity("t.r"),
                select: [new SelectItemProjection("n", Field("n"))]
            )
        );

        Assert.Equal(6, projection.Count());
    }

    // distinctBy runs before pagination: the pages are pages of the three
    // kept rows 1, 3, 4, not of the six.
    [Theory]
    [InlineData(null, 2L, "1,3")]
    [InlineData(2L, null, "4")]
    [InlineData(1L, 1L, "3")]
    [InlineData(3L, 5L, "")]
    public void PaginationPagesTheRowsDistinctByKept(long? skip, long? take, string ids)
    {
        PureQLProjection projection = Distinct(
            ["id", "u"],
            ["u"],
            [By("id", SortDirection.Asc)],
            Page(skip, take)
        );

        Assert.Equal(
            ids.Length == 0 ? [] : ids.Split(','),
            ResultColumn.Texts(projection, "id")
        );
    }

    // In a grouped query distinctBy acts on the group rows: of the groups
    // (u, c), those equal on u keep the first in order (c, then u).
    [Fact]
    public void DistinctByOnOneKeyOfAGroupedQueryKeepsTheFirstGroupInOrder()
    {
        PureQLProjection projection = new(
            [Rows],
            new MainGroupedQueryWithoutPagination(
                from: new FromEntity("t.r"),
                groupBy:
                [
                    new GroupKey("u", new FieldStringNullable("t.r", "u")),
                    new GroupKey("c", new FieldString("t.r", "c")),
                ],
                select:
                [
                    new SelectItemGroup("u", new KeyStringNullable("u")),
                    new SelectItemGroup("c", new KeyString("c")),
                ],
                distinctBy: ["u"],
                orderBy:
                [
                    new OrderItemGroupExpression(new KeyString("c")),
                    new OrderItemGroupExpression(new KeyStringNullable("u")),
                ]
            )
        );

        Assert.Equal(["", "a", "b"], ResultColumn.Texts(projection, "u"));
        Assert.Equal(["x", "x", "x"], ResultColumn.Texts(projection, "c"));
    }

    // distinctBy over every group key of a grouped query keeps every group.
    [Fact]
    public void DistinctByOverAllGroupKeysKeepsEveryGroup()
    {
        PureQLProjection projection = new(
            [Rows],
            new MainGroupedQueryWithoutPagination(
                from: new FromEntity("t.r"),
                groupBy:
                [
                    new GroupKey("u", new FieldStringNullable("t.r", "u")),
                    new GroupKey("c", new FieldString("t.r", "c")),
                ],
                select:
                [
                    new SelectItemGroup("u", new KeyStringNullable("u")),
                    new SelectItemGroup("c", new KeyString("c")),
                    new SelectItemGroup("n", new CountGroup()),
                ],
                distinctBy: ["u", "c"],
                orderBy:
                [
                    new OrderItemGroupExpression(new KeyStringNullable("u")),
                    new OrderItemGroupExpression(new KeyString("c")),
                ]
            )
        );

        Assert.Equal(["", "", "a", "a", "b", "b"], ResultColumn.Texts(projection, "u"));
        Assert.Equal(["x", "y", "x", "y", "x", "y"], ResultColumn.Texts(projection, "c"));
        Assert.Equal(["1", "1", "1", "1", "1", "1"], ResultColumn.Texts(projection, "n"));
    }

    // distinctBy may name an aggregate column: groups x and y both have three
    // rows, so only one of them is kept.
    [Fact]
    public void DistinctByOnAnAggregateColumnMergesGroupsWithEqualValues()
    {
        PureQLProjection projection = new(
            [Rows],
            new MainGroupedQueryWithoutPagination(
                from: new FromEntity("t.r"),
                groupBy: [new GroupKey("c", new FieldString("t.r", "c"))],
                select: [new SelectItemGroup("n", new CountGroup())],
                distinctBy: ["n"]
            )
        );

        Assert.Equal(["3"], ResultColumn.Texts(projection, "n"));
    }

    // distinctBy over the one column that is a group key, with the key also
    // being what the groups differ by, removes nothing.
    [Fact]
    public void DistinctByOverTheOnlyGroupKeyKeepsEveryGroup()
    {
        PureQLProjection projection = new(
            [Rows],
            new MainGroupedQueryWithoutPagination(
                from: new FromEntity("t.r"),
                groupBy: [new GroupKey("u", new FieldStringNullable("t.r", "u"))],
                select:
                [
                    new SelectItemGroup("u", new KeyStringNullable("u")),
                    new SelectItemGroup("n", new CountGroup()),
                ],
                distinctBy: ["u"],
                orderBy: [new OrderItemGroupExpression(new KeyStringNullable("u"))]
            )
        );

        Assert.Equal(["", "a", "b"], ResultColumn.Texts(projection, "u"));
        Assert.Equal(["2", "2", "2"], ResultColumn.Texts(projection, "n"));
    }
}
