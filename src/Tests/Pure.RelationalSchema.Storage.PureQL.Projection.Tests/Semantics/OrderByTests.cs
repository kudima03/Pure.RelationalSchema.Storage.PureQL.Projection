using Pure.RelationalSchema.ColumnType;
using Pure.RelationalSchema.Storage.Abstractions;
using Pure.RelationalSchema.Storage.PureQL.Projection.Tests.Data;
using PureQL.CSharp.Model;
using PureQL.CSharp.Model.Fields;
using PureQL.CSharp.Model.GroupExpressions;
using PureQL.CSharp.Model.Keys;
using PureQL.CSharp.Model.Literals;
using PureQL.CSharp.Model.ProjectionExpressions;

namespace Pure.RelationalSchema.Storage.PureQL.Projection.Tests.Semantics;

// orderBy of the specification: items apply in order and each breaks the ties
// of the previous one; each type orders by its own order, null first
// ascending and last descending; a key may be an expression, a select alias
// (column), an aggregate or a group key; a repeated or constant key changes
// nothing.
public sealed class OrderByTests
{
    private static readonly IStoredSchemaDataSet Kinds = new InlineTable(
        "t",
        "o",
        ("id", new LongColumnType()),
        ("g", new StringColumnType()),
        ("n", new LongColumnType()),
        ("i", new LongColumnType()),
        ("d", new DoubleColumnType()),
        ("day", new DateColumnType()),
        ("tm", new TimeColumnType()),
        ("at", new DateTimeColumnType())
    ).With(
        [
            "1",
            "x",
            "2",
            "10",
            "1.0",
            "2024-02-29",
            "23:59:59.999999",
            "2024-01-01T03:00:00+03:00",
        ],
        [
            "2",
            "y",
            "",
            "-5",
            "-3",
            "0001-01-01",
            "00:00:00",
            "2023-12-31T23:59:59.999999Z",
        ],
        [
            "3",
            "x",
            "2",
            "2",
            "10",
            "9999-12-31",
            "12:00:00",
            "2024-01-01T00:00:00.5Z",
        ],
        [
            "4",
            "y",
            "1",
            "-9223372036854775808",
            "1.00",
            "2024-01-01",
            "00:00:00.000001",
            "2024-01-01T01:00:00+02:00",
        ]
    );

    private static ExprProjection Field(string column)
    {
        return column switch
        {
            "id" => new FieldInteger("t.o", "id"),
            "g" => new FieldString("t.o", "g"),
            "n" => new FieldIntegerNullable("t.o", "n"),
            "i" => new FieldIntegerNullable("t.o", "i"),
            "d" => new FieldDecimalNullable("t.o", "d"),
            "day" => new FieldDateNullable("t.o", "day"),
            "tm" => new FieldTimeNullable("t.o", "tm"),
            _ => new FieldDatetimeNullable("t.o", "at"),
        };
    }

    private static PureQLProjection Plain(
        IEnumerable<OrderItemProjection> orderBy,
        IEnumerable<SelectItemProjection>? select = null
    )
    {
        return new PureQLProjection(
            [Kinds],
            new MainPlainQueryWithoutPagination(
                from: new FromEntity("t.o"),
                select: select ?? [new SelectItemProjection("id", Field("id"))],
                orderBy: orderBy
            )
        );
    }

    private static OrderItemProjection By(string column, SortDirection direction)
    {
        return new OrderItemProjectionExpression(Field(column), direction);
    }

    // Each type orders by its own order, never by its text: integers
    // numerically, decimals by value (1.0 = 1.00, the id breaks that tie),
    // dates and times chronologically, datetimes by instant whatever offset
    // they were written with (id 4 is 23:00 UTC, the day before id 1's
    // 00:00 UTC).
    [Theory]
    [InlineData("i", "4,2,3,1")]
    [InlineData("d", "2,1,4,3")]
    [InlineData("day", "2,4,1,3")]
    [InlineData("tm", "2,4,3,1")]
    [InlineData("at", "4,2,1,3")]
    public void EveryTypeSortsByItsOwnOrderAscending(string column, string ids)
    {
        PureQLProjection projection = Plain(
            [By(column, SortDirection.Asc), By("id", SortDirection.Asc)]
        );

        Assert.Equal(ids.Split(','), ResultColumn.Texts(projection, "id"));
    }

    // Descending is the reverse order of the type; ties still break by the
    // next key (ascending id here: 1 before 4 for the equal decimals).
    [Theory]
    [InlineData("i", "1,3,2,4")]
    [InlineData("d", "3,1,4,2")]
    [InlineData("day", "3,1,4,2")]
    [InlineData("tm", "1,3,4,2")]
    [InlineData("at", "3,1,2,4")]
    public void EveryTypeSortsDescendingInTheReverseOrder(string column, string ids)
    {
        PureQLProjection projection = Plain(
            [By(column, SortDirection.Desc), By("id", SortDirection.Asc)]
        );

        Assert.Equal(ids.Split(','), ResultColumn.Texts(projection, "id"));
    }

    // Null sorts first ascending and last descending; the two rows of n = 2
    // are tied and fall back to the next key.
    [Fact]
    public void NullIsFirstAscendingAndLastDescending()
    {
        PureQLProjection ascending = Plain(
            [By("n", SortDirection.Asc), By("id", SortDirection.Desc)]
        );
        PureQLProjection descending = Plain(
            [By("n", SortDirection.Desc), By("id", SortDirection.Desc)]
        );

        Assert.Equal(["2", "4", "3", "1"], ResultColumn.Texts(ascending, "id"));
        Assert.Equal(["3", "1", "4", "2"], ResultColumn.Texts(descending, "id"));
    }

    // Items apply in order and each breaks the ties of the previous one, with
    // its own direction.
    [Fact]
    public void SeveralKeysWithMixedDirectionsBreakTiesInOrder()
    {
        PureQLProjection projection = Plain(
            [
                By("g", SortDirection.Desc),
                By("n", SortDirection.Asc),
                By("id", SortDirection.Desc),
            ]
        );

        // g desc: y (2: n null, 4: n 1), then x (1, 3 both n 2: id desc).
        Assert.Equal(["2", "4", "3", "1"], ResultColumn.Texts(projection, "id"));
    }

    // A key repeated later breaks no tie: the first one decides.
    [Fact]
    public void ARepeatedKeyBreaksNoTieAndALaterKeyStillDoes()
    {
        PureQLProjection projection = Plain(
            [
                By("n", SortDirection.Asc),
                By("n", SortDirection.Desc),
                By("id", SortDirection.Desc),
            ]
        );

        Assert.Equal(["2", "4", "3", "1"], ResultColumn.Texts(projection, "id"));
    }

    // A key that is the same for every row changes nothing; the keys after it
    // still apply.
    [Fact]
    public void AConstantKeyChangesNothing()
    {
        PureQLProjection projection = Plain(
            [
                new OrderItemProjectionExpression(new LiteralInteger(7), SortDirection.Desc),
                By("id", SortDirection.Desc),
                new OrderItemProjectionExpression(new LiteralInteger(1)),
            ]
        );

        Assert.Equal(["4", "3", "2", "1"], ResultColumn.Texts(projection, "id"));
    }

    // A key that is only a constant leaves the rows in a tie: all that can be
    // said is that every row is returned once.
    [Fact]
    public void OnlyConstantKeysStillReturnEveryRowOnce()
    {
        PureQLProjection projection = Plain([
            new OrderItemProjectionExpression(new LiteralInteger(1)),
        ]);

        Assert.Equal(["1", "2", "3", "4"], ResultColumn.Texts(projection, "id").Order());
    }

    // The order key need not be a selected column.
    [Fact]
    public void AnOrderKeyThatIsNotSelectedStillSorts()
    {
        PureQLProjection projection = Plain(
            [By("i", SortDirection.Desc)],
            [new SelectItemProjection("g", Field("g"))]
        );

        Assert.Equal(["x", "x", "y", "y"], ResultColumn.Texts(projection, "g"));
    }

    // A sort key can name a select alias, with its own direction: the value
    // of the column is the key, here a column that shadows no field.
    [Fact]
    public void ASortKeyMayNameASelectAliasWithADirection()
    {
        PureQLProjection projection = Plain(
            [
                new OrderItemProjectionColumn("big", SortDirection.Desc),
                new OrderItemProjectionColumn("id"),
            ],
            [
                new SelectItemProjection("id", Field("id")),
                new SelectItemProjection("big", new MaxIntegerProjection(new FieldInteger("t.o", "id"))),
            ]
        );

        // big is 4 on every row, so the second key decides.
        Assert.Equal(["1", "2", "3", "4"], ResultColumn.Texts(projection, "id"));
    }

    // A column key sorts by the column's value, which here is the negated id
    // written as its own column name.
    [Fact]
    public void AColumnAliasDifferentFromTheFieldSortsByTheAliasValue()
    {
        PureQLProjection projection = Plain(
            [new OrderItemProjectionColumn("n", SortDirection.Desc)],
            [
                new SelectItemProjection("n", Field("id")),
                new SelectItemProjection("id", Field("n")),
            ]
        );

        // The alias n holds the id: descending ids 4, 3, 2, 1, whose field n
        // (shown as column id) is 1, 2, null, 2.
        Assert.Equal(["4", "3", "2", "1"], ResultColumn.Texts(projection, "n"));
        Assert.Equal(["1", "2", "", "2"], ResultColumn.Texts(projection, "id"));
    }

    // A grouped query sorts by an aggregate, a group key or a select alias.
    // Groups by g: x = {ids 1, 3}, y = {ids 2, 4}; sum of n: x 4, y 1.
    [Fact]
    public void AGroupedQuerySortsByAnAggregateAndBreaksTiesByKey()
    {
        PureQLProjection projection = new(
            [Kinds],
            new MainGroupedQueryWithoutPagination(
                from: new FromEntity("t.o"),
                groupBy: [new GroupKey("g", new FieldString("t.o", "g"))],
                select:
                [
                    new SelectItemGroup("g", new KeyString("g")),
                    new SelectItemGroup(
                        "s",
                        new SumIntegerGroup(new FieldIntegerNullable("t.o", "n"))
                    ),
                ],
                orderBy:
                [
                    new OrderItemGroupExpression(
                        new SumIntegerGroup(new FieldIntegerNullable("t.o", "n")),
                        SortDirection.Desc
                    ),
                ]
            )
        );
        PureQLProjection byColumn = new(
            [Kinds],
            new MainGroupedQueryWithoutPagination(
                from: new FromEntity("t.o"),
                groupBy: [new GroupKey("g", new FieldString("t.o", "g"))],
                select:
                [
                    new SelectItemGroup("g", new KeyString("g")),
                    new SelectItemGroup("c", new CountGroup()),
                ],
                orderBy:
                [
                    new OrderItemGroupColumn("c"),
                    new OrderItemGroupExpression(new KeyString("g"), SortDirection.Desc),
                ]
            )
        );

        Assert.Equal(["x", "y"], ResultColumn.Texts(projection, "g"));
        Assert.Equal(["4", "1"], ResultColumn.Texts(projection, "s"));
        Assert.Equal(["y", "x"], ResultColumn.Texts(byColumn, "g"));
    }

    // A grouped query whose only sort key is a constant or the same in every
    // group still gives one row per group.
    [Fact]
    public void AGroupedQuerySortedByAnAggregateOverAllRowsKeepsEveryGroup()
    {
        PureQLProjection projection = new(
            [Kinds],
            new MainGroupedQueryWithoutPagination(
                from: new FromEntity("t.o"),
                groupBy: [new GroupKey("g", new FieldString("t.o", "g"))],
                select: [new SelectItemGroup("g", new KeyString("g"))],
                orderBy:
                [
                    new OrderItemGroupExpression(
                        new CountGroup(over: AggregateOver.All),
                        SortDirection.Desc
                    ),
                    new OrderItemGroupExpression(new KeyString("g"), SortDirection.Desc),
                ]
            )
        );

        Assert.Equal(["y", "x"], ResultColumn.Texts(projection, "g"));
    }

    // An aggregate over all rows is the same on every row of a plain query
    // and so breaks no tie: the next key decides.
    [Fact]
    public void AnAggregateOverAllRowsAsAKeyBreaksNoTieInAPlainQuery()
    {
        PureQLProjection projection = Plain(
            [
                new OrderItemProjectionExpression(
                    new MaxIntegerProjection(new FieldInteger("t.o", "id")),
                    SortDirection.Desc
                ),
                By("id", SortDirection.Desc),
            ]
        );

        Assert.Equal(["4", "3", "2", "1"], ResultColumn.Texts(projection, "id"));
    }
}
