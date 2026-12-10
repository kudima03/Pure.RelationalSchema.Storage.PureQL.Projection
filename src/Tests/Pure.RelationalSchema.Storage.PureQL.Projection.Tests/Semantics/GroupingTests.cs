using Pure.RelationalSchema.Abstractions.ColumnType;
using Pure.RelationalSchema.ColumnType;
using Pure.RelationalSchema.Storage.Abstractions;
using Pure.RelationalSchema.Storage.PureQL.Projection.Tests.Data;
using PureQL.CSharp.Model;
using PureQL.CSharp.Model.Fields;
using PureQL.CSharp.Model.GroupExpressions;
using PureQL.CSharp.Model.Keys;
using PureQL.CSharp.Model.Literals;
using PureQL.CSharp.Model.RowExpressions;

namespace Pure.RelationalSchema.Storage.PureQL.Projection.Tests.Semantics;

// groupBy and group keys of the specification: a key of every type, with null
// as one group of its own (null equals null) that sorts first; keys equal by
// value but written differently are one group; a key may be any row
// expression; several keys; a key is referenced by its alias and may be
// selected, computed with and sorted by; one row per group, none over no rows.
public sealed class GroupingTests
{
    private static readonly IStoredSchemaDataSet Sales = new InlineTable(
        "t",
        "sales",
        ("region", new StringColumnType()),
        ("kind", new StringColumnType()),
        ("n", new LongColumnType()),
        ("d", new DoubleColumnType())
    ).With(
        ["north", "a", "1", "1.0"],
        ["north", "b", "2", "1.00"],
        ["south", "a", "3", "2.5"],
        ["", "a", "4", ""],
        ["north", "a", "5", "1"],
        ["", "b", "", ""],
        ["south", "a", "", "2.50"]
    );

    // Every type is a key type; null is one group that sorts first and equal
    // values are one group, however they are written.
    [Theory]
    [InlineData("integer", "2", "10", "2", "10")]
    [InlineData("decimal", "1.5", "10.5", "1.5", "10.5")]
    [InlineData("string", "B", "a", "B", "a")]
    [InlineData("boolean", "false", "true", "False", "True")]
    [InlineData("date", "2023-12-31", "2024-01-01", "2023-12-31", "2024-01-01")]
    [InlineData("time", "09:00:00", "10:30:00", "09:00:00", "10:30:00")]
    [InlineData(
        "uuid",
        "00000000-0000-0000-0000-00000000000a",
        "00000000-0000-0000-0000-000000000010",
        "00000000-0000-0000-0000-00000000000a",
        "00000000-0000-0000-0000-000000000010"
    )]
    [InlineData("datetime", "2024-01-01T09:00:00Z", "2024-01-01T10:00:00Z", null, null)]
    public void AKeyOfEveryTypeGroupsNullsTogetherAndSortsThemFirst(
        string type,
        string low,
        string high,
        string? lowText,
        string? highText
    )
    {
        IColumnType columnType = type switch
        {
            "integer" => new LongColumnType(),
            "decimal" => new DoubleColumnType(),
            "string" => new StringColumnType(),
            "boolean" => new BoolColumnType(),
            "date" => new DateColumnType(),
            "time" => new TimeColumnType(),
            "uuid" => new UuidColumnType(),
            _ => new DateTimeColumnType(),
        };
        IStoredSchemaDataSet table = new InlineTable("t", "k", ("k", columnType)).With(
            [low],
            [high],
            [low],
            [""],
            [low],
            [""]
        );
        ExprRow field = type switch
        {
            "integer" => new FieldIntegerNullable("t.k", "k"),
            "decimal" => new FieldDecimalNullable("t.k", "k"),
            "string" => new FieldStringNullable("t.k", "k"),
            "boolean" => new FieldBooleanNullable("t.k", "k"),
            "date" => new FieldDateNullable("t.k", "k"),
            "time" => new FieldTimeNullable("t.k", "k"),
            "uuid" => new FieldUuidNullable("t.k", "k"),
            _ => new FieldDatetimeNullable("t.k", "k"),
        };
        ExprGroup key = type switch
        {
            "integer" => new KeyIntegerNullable("k"),
            "decimal" => new KeyDecimalNullable("k"),
            "string" => new KeyStringNullable("k"),
            "boolean" => new KeyBooleanNullable("k"),
            "date" => new KeyDateNullable("k"),
            "time" => new KeyTimeNullable("k"),
            "uuid" => new KeyUuidNullable("k"),
            _ => new KeyDatetimeNullable("k"),
        };

        PureQLProjection projection = new(
            [table],
            new MainGroupedQueryWithoutPagination(
                from: new FromEntity("t.k"),
                groupBy: [new GroupKey("k", field)],
                select:
                [
                    new SelectItemGroup("k", key),
                    new SelectItemGroup("n", new CountGroup()),
                ],
                orderBy: [new OrderItemGroupExpression(key)]
            )
        );

        Assert.Equal(["2", "3", "1"], ResultColumn.Texts(projection, "n"));
        IReadOnlyList<string> keys = ResultColumn.Texts(projection, "k");
        Assert.Equal("", keys[0]);
        if (lowText is not null)
        {
            Assert.Equal(lowText, keys[1]);
            Assert.Equal(highText, keys[2]);
        }
    }

    // A decimal key is compared by value: 1, 1.0 and 1.00 are one group.
    [Fact]
    public void DecimalKeysEqualByValueButWrittenDifferentlyAreOneGroup()
    {
        PureQLProjection projection = new(
            [Sales],
            new MainGroupedQueryWithoutPagination(
                from: new FromEntity("t.sales"),
                where: new NotEqualDecimalRow(
                    new FieldDecimalNullable("t.sales", "d"),
                    new LiteralDecimalNullable()
                ),
                groupBy: [new GroupKey("d", new FieldDecimalNullable("t.sales", "d"))],
                select:
                [
                    new SelectItemGroup("d", new KeyDecimalNullable("d")),
                    new SelectItemGroup("n", new CountGroup()),
                ],
                orderBy: [new OrderItemGroupExpression(new KeyDecimalNullable("d"))]
            )
        );

        Assert.Equal(["3", "2"], ResultColumn.Texts(projection, "n"));
        Assert.Equal(["1", "2.5"], ResultColumn.Texts(projection, "d"));
    }

    // A key is any row expression; here an if bucket over an integer, with
    // a null operand falling into the else branch.
    [Fact]
    public void AKeyMayBeAComputedExpression()
    {
        PureQLProjection projection = new(
            [Sales],
            new MainGroupedQueryWithoutPagination(
                from: new FromEntity("t.sales"),
                groupBy:
                [
                    new GroupKey(
                        "big",
                        new GreaterThanOrEqualDecimalRow(
                            new FieldIntegerNullable("t.sales", "n"),
                            new LiteralInteger(3)
                        )
                    ),
                ],
                select:
                [
                    new SelectItemGroup("big", new KeyBoolean("big")),
                    new SelectItemGroup("n", new CountGroup()),
                ],
                orderBy: [new OrderItemGroupExpression(new KeyBoolean("big"))]
            )
        );

        // n >= 3: 1,2 false; 3,4,5 true; two nulls are false (one null makes
        // an ordering comparison false).
        Assert.Equal(["4", "3"], ResultColumn.Texts(projection, "n"));
        Assert.Equal(["False", "True"], ResultColumn.Texts(projection, "big"));
    }

    // Several keys: a group is a distinct combination, null included.
    [Fact]
    public void SeveralKeysFormOneGroupPerCombination()
    {
        PureQLProjection projection = new(
            [Sales],
            new MainGroupedQueryWithoutPagination(
                from: new FromEntity("t.sales"),
                groupBy:
                [
                    new GroupKey("r", new FieldStringNullable("t.sales", "region")),
                    new GroupKey("k", new FieldString("t.sales", "kind")),
                ],
                select:
                [
                    new SelectItemGroup("r", new KeyStringNullable("r")),
                    new SelectItemGroup("k", new KeyString("k")),
                    new SelectItemGroup("n", new CountGroup()),
                ],
                orderBy:
                [
                    new OrderItemGroupExpression(new KeyStringNullable("r")),
                    new OrderItemGroupExpression(new KeyString("k"), SortDirection.Desc),
                ]
            )
        );

        Assert.Equal(["", "", "north", "north", "south"], ResultColumn.Texts(projection, "r"));
        Assert.Equal(["b", "a", "b", "a", "a"], ResultColumn.Texts(projection, "k"));
        Assert.Equal(["1", "1", "1", "2", "2"], ResultColumn.Texts(projection, "n"));
    }

    // Keys are not added to the result and may be left out of select; the
    // group still counts as one row.
    [Fact]
    public void KeysNotSelectedAreNotInTheResultButStillFormGroups()
    {
        PureQLProjection projection = new(
            [Sales],
            new MainGroupedQueryWithoutPagination(
                from: new FromEntity("t.sales"),
                groupBy: [new GroupKey("r", new FieldStringNullable("t.sales", "region"))],
                select: [new SelectItemGroup("n", new CountGroup())],
                orderBy: [new OrderItemGroupExpression(new KeyStringNullable("r"))]
            )
        );

        List<IRow> rows = [.. projection];

        Assert.Equal(3, rows.Count);
        Assert.All(rows, row => Assert.Single(row.Cells));
        Assert.Equal(["2", "3", "2"], ResultColumn.Texts(rows, "n"));
    }

    // A key behaves like an ordinary value: it can be computed with.
    [Fact]
    public void AKeyCanBeUsedInArithmeticWithAnAggregate()
    {
        PureQLProjection projection = new(
            [Sales],
            new MainGroupedQueryWithoutPagination(
                from: new FromEntity("t.sales"),
                groupBy: [new GroupKey("k", new FieldInteger("t.sales", "n"))],
                where: new NotEqualDecimalRow(
                    new FieldIntegerNullable("t.sales", "n"),
                    new LiteralIntegerNullable()
                ),
                select:
                [
                    new SelectItemGroup(
                        "v",
                        new AddIntegerGroup([new KeyInteger("k"), new CountGroup()])
                    ),
                ],
                orderBy: [new OrderItemGroupExpression(new KeyInteger("k"))]
            )
        );

        Assert.Equal(["2", "3", "4", "5", "6"], ResultColumn.Texts(projection, "v"));
    }

    // Aggregates of a group see only its rows, with where applied first.
    [Fact]
    public void AGroupedQueryAppliesWhereBeforeGrouping()
    {
        PureQLProjection projection = new(
            [Sales],
            new MainGroupedQueryWithoutPagination(
                from: new FromEntity("t.sales"),
                where: new EqualStringRow(
                    new FieldString("t.sales", "kind"),
                    new LiteralString("a")
                ),
                groupBy: [new GroupKey("r", new FieldStringNullable("t.sales", "region"))],
                select:
                [
                    new SelectItemGroup("r", new KeyStringNullable("r")),
                    new SelectItemGroup("n", new CountGroup()),
                    new SelectItemGroup(
                        "total",
                        new SumIntegerGroup(new FieldIntegerNullable("t.sales", "n"))
                    ),
                ],
                orderBy: [new OrderItemGroupExpression(new KeyStringNullable("r"))]
            )
        );

        Assert.Equal(["", "north", "south"], ResultColumn.Texts(projection, "r"));
        Assert.Equal(["1", "2", "2"], ResultColumn.Texts(projection, "n"));
        Assert.Equal(["4", "6", "3"], ResultColumn.Texts(projection, "total"));
    }

    // A grouped query may read a subquery as its source.
    [Fact]
    public void AGroupedQueryOverASubquerySource()
    {
        PureQLProjection projection = new(
            [Sales],
            new MainGroupedQueryWithoutPagination(
                subqueries:
                [
                    new SubqueryQuery(
                        "s",
                        new PlainQueryWithoutPaginationWithoutOrderBy(
                            from: new FromEntity("t.sales"),
                            select:
                            [
                                new SelectItemProjection(
                                    "kind",
                                    new FieldString("t.sales", "kind")
                                ),
                            ]
                        )
                    ),
                ],
                from: new FromSubquery("s"),
                groupBy: [new GroupKey("k", new FieldString("s", "kind"))],
                select:
                [
                    new SelectItemGroup("k", new KeyString("k")),
                    new SelectItemGroup("n", new CountGroup()),
                ],
                orderBy: [new OrderItemGroupExpression(new KeyString("k"))]
            )
        );

        Assert.Equal(["a", "b"], ResultColumn.Texts(projection, "k"));
        Assert.Equal(["5", "2"], ResultColumn.Texts(projection, "n"));
    }
}
