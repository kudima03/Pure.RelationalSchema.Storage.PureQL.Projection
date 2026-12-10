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

// having is a non-null boolean in group context, evaluated after groupBy and
// before select: it may read keys and aggregates the select does not, a null
// operand makes a comparison false (and not of that true), over: all sees
// every row left by where.
// Groups by g: a = {v 1, 2}, b = {v null, null}, c = {v 5}, null = {v 7, null}.
public sealed class HavingTests
{
    private static readonly IStoredSchemaDataSet Items = new InlineTable(
        "t",
        "items",
        ("g", new StringColumnType()),
        ("v", new LongColumnType())
    ).With(
        ["a", "1"],
        ["a", "2"],
        ["b", ""],
        ["b", ""],
        ["c", "5"],
        ["", "7"],
        ["", ""]
    );

    // Selects the group's key and its count, in key order, and applies having.
    private static PureQLProjection Having(
        BooleanGroup having,
        BooleanRow? where = null
    )
    {
        return new PureQLProjection(
            [Items],
            new MainGroupedQueryWithoutPagination(
                from: new FromEntity("t.items"),
                where: where,
                groupBy: [new GroupKey("g", new FieldStringNullable("t.items", "g"))],
                having: having,
                select:
                [
                    new SelectItemGroup("g", new KeyStringNullable("g")),
                    new SelectItemGroup("n", new CountGroup()),
                ],
                orderBy: [new OrderItemGroupExpression(new KeyStringNullable("g"))]
            )
        );
    }

    private static MaxIntegerNullableGroup MaxV()
    {
        return new MaxIntegerNullableGroup(new FieldIntegerNullable("t.items", "v"));
    }

    // having over an aggregate the select does not read.
    [Fact]
    public void HavingMayReadAnAggregateThatIsNotSelected()
    {
        PureQLProjection projection = Having(
            new GreaterThanDecimalGroup(
                new SumIntegerGroup(new FieldIntegerNullable("t.items", "v")),
                new LiteralInteger(3)
            )
        );

        Assert.Equal(["", "c"], ResultColumn.Texts(projection, "g"));
        Assert.Equal(["2", "1"], ResultColumn.Texts(projection, "n"));
    }

    // A group whose max is null (all values null): the comparison is false.
    [Fact]
    public void HavingComparisonWithANullAggregateDropsTheGroup()
    {
        PureQLProjection projection = Having(
            new GreaterThanDecimalGroup(MaxV(), new LiteralInteger(0))
        );

        Assert.Equal(["", "a", "c"], ResultColumn.Texts(projection, "g"));
    }

    // not of a comparison made false by a null is true: the null-max group
    // stays and the groups that satisfied the comparison go.
    [Fact]
    public void NotOfAComparisonWithNullIsTrueSoTheGroupStays()
    {
        PureQLProjection projection = Having(
            new NotGroup(new GreaterThanDecimalGroup(MaxV(), new LiteralInteger(0)))
        );

        Assert.Equal(["b"], ResultColumn.Texts(projection, "g"));
    }

    // Two nulls are equal, and an inclusive comparison of two nulls is true:
    // the group of all-null values is kept by greaterThanOrEqual(max, null).
    [Fact]
    public void InclusiveComparisonOfTwoNullsKeepsTheAllNullGroup()
    {
        PureQLProjection projection = Having(
            new GreaterThanOrEqualDecimalGroup(MaxV(), new LiteralIntegerNullable())
        );

        Assert.Equal(["b"], ResultColumn.Texts(projection, "g"));
    }

    // having over group keys alone; the null key is its own group.
    [Fact]
    public void HavingOverTheKeyAloneKeepsTheNullGroupWhenAskedFor()
    {
        PureQLProjection projection = Having(
            new EqualStringGroup(new KeyStringNullable("g"), new LiteralStringNullable())
        );

        Assert.Equal([""], ResultColumn.Texts(projection, "g"));
        Assert.Equal(["2"], ResultColumn.Texts(projection, "n"));
    }

    // A null key compared with a value is false: not-equal drops the null
    // group only when written so; notEqual(key, "a") with a null key is true.
    [Fact]
    public void NotEqualOfANullKeyAndAValueIsTrue()
    {
        PureQLProjection projection = Having(
            new NotEqualStringGroup(new KeyStringNullable("g"), new LiteralString("a"))
        );

        Assert.Equal(["", "b", "c"], ResultColumn.Texts(projection, "g"));
    }

    // having mixes a key and an aggregate with and / or.
    [Fact]
    public void HavingCombinesKeysAndAggregatesWithAndOr()
    {
        PureQLProjection projection = Having(
            new OrGroup(
                [
                    new AndGroup(
                        [
                            new EqualStringGroup(
                                new KeyStringNullable("g"),
                                new LiteralString("a")
                            ),
                            new GreaterThanDecimalGroup(new CountGroup(), new LiteralInteger(1)),
                        ]
                    ),
                    new EqualStringGroup(
                        new KeyStringNullable("g"),
                        new LiteralString("c")
                    ),
                ]
            )
        );

        Assert.Equal(["a", "c"], ResultColumn.Texts(projection, "g"));
    }

    // over: all inside having is the count of every row left by where, not of
    // the group: with where leaving 5 rows, a group of 2 is kept by n < 5.
    [Fact]
    public void HavingOverAllSeesEveryRowLeftByWhere()
    {
        PureQLProjection projection = Having(
            new EqualDecimalGroup(
                new CountGroup(over: AggregateOver.All),
                new LiteralInteger(5)
            ),
            where: new NotEqualDecimalRow(
                new FieldIntegerNullable("t.items", "v"),
                new LiteralIntegerNullable()
            )
        );

        // where leaves 1, 2, 5, 7: four rows, so no group has count(all) = 5.
        Assert.Empty(projection.ToList());
    }

    [Fact]
    public void HavingOverAllCountsTheRowsLeftByWhereAndGroupsKeepTheirOwn()
    {
        PureQLProjection projection = Having(
            new EqualDecimalGroup(
                new CountGroup(over: AggregateOver.All),
                new LiteralInteger(4)
            ),
            where: new NotEqualDecimalRow(
                new FieldIntegerNullable("t.items", "v"),
                new LiteralIntegerNullable()
            )
        );

        Assert.Equal(["", "a", "c"], ResultColumn.Texts(projection, "g"));
        Assert.Equal(["1", "2", "1"], ResultColumn.Texts(projection, "n"));
    }

    // A group removed by having is removed whole: an aggregate over all rows
    // in select still sees the removed group's rows.
    [Fact]
    public void AGroupRemovedByHavingStillCountsInOverAll()
    {
        PureQLProjection projection = new(
            [Items],
            new MainGroupedQueryWithoutPagination(
                from: new FromEntity("t.items"),
                groupBy: [new GroupKey("g", new FieldStringNullable("t.items", "g"))],
                having: new EqualStringGroup(
                    new KeyStringNullable("g"),
                    new LiteralString("c")
                ),
                select:
                [
                    new SelectItemGroup(
                        "all",
                        new CountGroup(over: AggregateOver.All)
                    ),
                ]
            )
        );

        Assert.Equal(["7"], ResultColumn.Texts(projection, "all"));
    }

    // Every group failing having gives no row at all.
    [Fact]
    public void HavingThatNoGroupSatisfiesGivesNoRows()
    {
        PureQLProjection projection = Having(new LiteralBoolean(false));

        Assert.Empty(projection.ToList());
    }

    // An aggregate with a predicate in having: groups with no row passing
    // the predicate have count 0.
    [Fact]
    public void HavingOverAnAggregateWithAPredicateCountsOnlyMatchingRows()
    {
        PureQLProjection projection = Having(
            new EqualDecimalGroup(
                new CountGroup(
                    new GreaterThanDecimalRow(
                        new FieldIntegerNullable("t.items", "v"),
                        new LiteralInteger(1)
                    )
                ),
                new LiteralInteger(0)
            )
        );

        Assert.Equal(["b"], ResultColumn.Texts(projection, "g"));
    }
}
