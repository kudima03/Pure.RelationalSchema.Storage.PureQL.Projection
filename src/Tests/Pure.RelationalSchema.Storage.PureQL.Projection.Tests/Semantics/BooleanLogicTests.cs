using Pure.RelationalSchema.ColumnType;
using Pure.RelationalSchema.Storage.Abstractions;
using Pure.RelationalSchema.Storage.PureQL.Projection.Tests.Data;
using PureQL.CSharp.Model;
using PureQL.CSharp.Model.Fields;
using PureQL.CSharp.Model.Literals;
using PureQL.CSharp.Model.Parameters;
using PureQL.CSharp.Model.ProjectionExpressions;
using PureQL.CSharp.Model.RowExpressions;
using IParameter = Pure.RelationalSchema.Storage.PureQL.Projection.Parameters.Abstractions.Parameter.IParameter;

namespace Pure.RelationalSchema.Storage.PureQL.Projection.Tests.Semantics;

// and, or and not take non-null conditions ("Null semantics", Conditions): a
// nullable boolean is a condition only through equal(x, true) or
// coalesce(x, false). The conditions here are comparisons, which are never
// null, over a nullable integer n and a nullable boolean b.
public sealed class BooleanLogicTests
{
    private const string T = "t.flags";

    // Rows by id: n = 2, 0, null, 2, null, 0 and b = true, false, true, null,
    // null, true. So n > 1 is T F F T F F, and b = true is T F T F F T.
    private static readonly IStoredSchemaDataSet Flags = new InlineTable(
        "t",
        "flags",
        ("id", new LongColumnType()),
        ("n", new LongColumnType()),
        ("b", new BoolColumnType())
    ).With(
        ["1", "2", "true"],
        ["2", "0", "false"],
        ["3", "", "true"],
        ["4", "2", ""],
        ["5", "", ""],
        ["6", "0", "true"]
    );

    // Comparisons are false for a null operand, so n > 1 holds for ids 1 and 4.
    [Fact]
    public void AndOfTwoComparisonsHoldsWhereBothHold()
    {
        Assert.Equal(
            ["True", "False", "False", "False", "False", "False"],
            Project(new AndProjection([GreaterThanOne(), BIsTrue()]))
        );
    }

    [Fact]
    public void OrOfTwoComparisonsHoldsWhereEitherHolds()
    {
        Assert.Equal(
            ["True", "False", "True", "True", "False", "True"],
            Project(new OrProjection([GreaterThanOne(), BIsTrue()]))
        );
    }

    // not of a comparison that is false because of a null operand is true.
    [Fact]
    public void NotOfAComparisonWithANullOperandIsTrue()
    {
        Assert.Equal(
            ["False", "True", "True", "False", "True", "True"],
            Project(new NotProjection(GreaterThanOne()))
        );
    }

    // equal(null, true) is false, so its negation is true for a null boolean.
    [Fact]
    public void NotOfEqualToTrueIsTrueForANullBoolean()
    {
        Assert.Equal(
            ["False", "True", "False", "True", "True", "False"],
            Project(new NotProjection(BIsTrue()))
        );
    }

    // notEqual(null, true) is true as well: a null is not equal to a value.
    [Fact]
    public void NotEqualToTrueIsTrueForANullBoolean()
    {
        Assert.Equal(
            ["False", "True", "False", "True", "True", "False"],
            Project(
                new NotEqualBooleanProjection(
                    new FieldBooleanNullable(T, "b"),
                    new LiteralBoolean(true)
                )
            )
        );
    }

    // null == null is true, also for booleans.
    [Fact]
    public void NullBooleanEqualsANullBooleanLiteral()
    {
        Assert.Equal(
            ["False", "False", "False", "True", "True", "False"],
            Project(
                new EqualBooleanProjection(
                    new FieldBooleanNullable(T, "b"),
                    new LiteralBooleanNullable()
                )
            )
        );
    }

    // coalesce(b, false) makes a nullable boolean a condition.
    [Fact]
    public void CoalesceToFalseMakesANullableBooleanACondition()
    {
        Assert.Equal(
            ["True", "False", "True", "False", "False", "True"],
            Project(
                new AndProjection(
                    [
                        new CoalesceBooleanProjection(
                            [new FieldBooleanNullable(T, "b"), new LiteralBoolean(false)]
                        ),
                        new NotProjection(
                            new EqualDecimalProjection(
                                new FieldIntegerNullable(T, "n"),
                                new LiteralInteger(5)
                            )
                        ),
                    ]
                )
            )
        );
    }

    [Fact]
    public void CoalesceToTrueKeepsTheRowsWithoutAValue()
    {
        Assert.Equal(
            ["True", "False", "True", "True", "True", "True"],
            Project(
                new OrProjection(
                    [
                        new CoalesceBooleanProjection(
                            [new FieldBooleanNullable(T, "b"), new LiteralBoolean(true)]
                        ),
                        new LiteralBoolean(false),
                    ]
                )
            )
        );
    }

    // Nested: or(and(n > 1, b = true), not(b = true)).
    [Fact]
    public void AndOrAndNotNestTogether()
    {
        Assert.Equal(
            ["True", "True", "False", "True", "True", "False"],
            Project(
                new OrProjection(
                    [
                        new AndProjection([GreaterThanOne(), BIsTrue()]),
                        new NotProjection(BIsTrue()),
                    ]
                )
            )
        );
    }

    // and and or take any number of conditions, at least two.
    [Fact]
    public void AndOfFourConditionsNeedsEveryOne()
    {
        Assert.Equal(
            ["True", "False", "False", "False", "False", "False"],
            Project(
                new AndProjection(
                    [
                        GreaterThanOne(),
                        BIsTrue(),
                        new LiteralBoolean(true),
                        new NotProjection(
                            new EqualDecimalProjection(
                                new FieldInteger(T, "id"),
                                new LiteralInteger(4)
                            )
                        ),
                    ]
                )
            )
        );
    }

    [Fact]
    public void OrOfFourConditionsNeedsOne()
    {
        Assert.Equal(
            ["False", "False", "False", "False", "True", "False"],
            Project(
                new OrProjection(
                    [
                        new LiteralBoolean(false),
                        new EqualDecimalProjection(
                            new FieldInteger(T, "id"),
                            new LiteralInteger(5)
                        ),
                        new LiteralBoolean(false),
                        new LiteralBoolean(false),
                    ]
                )
            )
        );
    }

    // A null boolean parameter equals a null b (null == null), a true one the
    // true b and a false one the false b.
    [Theory]
    [InlineData("", "False,False,False,True,True,False")]
    [InlineData("true", "True,False,True,False,False,True")]
    [InlineData("false", "False,True,False,False,False,False")]
    public void BooleanParameterIsComparedLikeAField(string value, string expected)
    {
        PureQLProjection projection = new(
            [Flags],
            new MainPlainQueryWithoutPagination(
                from: new FromEntity(T),
                select:
                [
                    new SelectItemProjection(
                        "v",
                        new EqualBooleanProjection(
                            new FieldBooleanNullable(T, "b"),
                            new ParamBooleanNullable("p")
                        )
                    ),
                ]
            ),
            new Dictionary<string, IParameter>
            {
                ["p"] = new TextParameter(
                    new TextParameterType("boolean", value.Length == 0),
                    value
                ),
            }
        );

        Assert.Equal(expected, string.Join(",", ResultColumn.Texts(projection, "v")));
    }

    // where keeps the rows whose condition is true: not(b = false) keeps the
    // rows where b is true or null, b = false only the one false row.
    [Fact]
    public void WhereKeepsRowsWithANullBooleanOnlyThroughANegation()
    {
        Assert.Equal(["2"], Ids(RowCondition(false)));
        Assert.Equal(["1", "3", "4", "5", "6"], Ids(RowCondition(true)));
    }

    // join.on and where use the same conditions: the inner join keeps the
    // pairs for which the or of two comparisons is true.
    [Fact]
    public void JoinOnTakesAnOrOfComparisons()
    {
        PureQLProjection projection = new(
            [Flags],
            new MainPlainQueryWithoutPagination(
                from: new FromEntity(T, "a"),
                joins:
                [
                    new JoinEntity(
                        JoinKind.Inner,
                        T,
                        new OrRow(
                            [
                                new EqualDecimalRow(
                                    new FieldInteger("a", "id"),
                                    new FieldInteger("b", "id")
                                ),
                                new AndRow(
                                    [
                                        new GreaterThanDecimalRow(
                                            new FieldIntegerNullable("a", "n"),
                                            new LiteralInteger(1)
                                        ),
                                        new EqualDecimalRow(
                                            new FieldInteger("b", "id"),
                                            new LiteralInteger(6)
                                        ),
                                    ]
                                ),
                            ]
                        ),
                        "b"
                    ),
                ],
                select:
                [
                    new SelectItemProjection("a", new FieldInteger("a", "id")),
                    new SelectItemProjection("b", new FieldInteger("b", "id")),
                ]
            )
        );

        Assert.Equal(
            ["1-1", "1-6", "2-2", "3-3", "4-4", "4-6", "5-5", "6-6"],
            projection
                .ToList()
                .Select(row => $"{Cell(row, "a")}-{Cell(row, "b")}")
                .Order(StringComparer.Ordinal)
        );
    }

    private static BooleanProjection GreaterThanOne()
    {
        return new GreaterThanDecimalProjection(
            new FieldIntegerNullable(T, "n"),
            new LiteralInteger(1)
        );
    }

    private static BooleanProjection BIsTrue()
    {
        return new EqualBooleanProjection(
            new FieldBooleanNullable(T, "b"),
            new LiteralBoolean(true)
        );
    }

    private static BooleanRow RowCondition(bool negated)
    {
        EqualBooleanRow isFalse = new(
            new FieldBooleanNullable(T, "b"),
            new LiteralBoolean(false)
        );
        return negated ? new NotRow(isFalse) : isFalse;
    }

    private static IReadOnlyList<string> Ids(BooleanRow where)
    {
        PureQLProjection projection = new(
            [Flags],
            new MainPlainQueryWithoutPagination(
                from: new FromEntity(T),
                where: where,
                select: [new SelectItemProjection("id", new FieldInteger(T, "id"))]
            )
        );

        return ResultColumn.Texts(projection, "id");
    }

    private static IReadOnlyList<string> Project(ExprProjection expression)
    {
        PureQLProjection projection = new(
            [Flags],
            new MainPlainQueryWithoutPagination(
                from: new FromEntity(T),
                select: [new SelectItemProjection("v", expression)]
            )
        );

        return ResultColumn.Texts(projection, "v");
    }

    private static string Cell(IRow row, string column)
    {
        return row
            .Cells.Single(cell => cell.Key.Name.TextValue == column)
            .Value.Value.TextValue;
    }
}
