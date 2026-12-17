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
using PureQL.CSharp.Model.TotalExpressions;

namespace Pure.RelationalSchema.Storage.PureQL.Projection.Tests.Semantics;

// "Evaluation, Laziness": an operation raises an error only if it is
// evaluated; if evaluates only the branch it takes, coalesce stops at its
// first non-null operand, and stops at the first false and or at the first
// true. greatest, least and nullIfEqual evaluate every operand. The errors
// are those of "Execution errors": division by zero, an as... of text that
// is not a literal, an integer outside 64 bits.
public sealed class LazyEvaluationTests
{
    private const string T = "t.lz";

    private const long Max = long.MaxValue;

    // Rows by id: n (the divisor) is 0, 5, 0; x is 10, 10, 7; s is "abc", "12",
    // "x"; m is 1, 2, null. big is the largest integer in every row.
    private static readonly IStoredSchemaDataSet Data = new InlineTable(
        "t",
        "lz",
        ("id", new LongColumnType()),
        ("n", new DoubleColumnType()),
        ("x", new DoubleColumnType()),
        ("s", new StringColumnType()),
        ("m", new LongColumnType()),
        ("big", new LongColumnType())
    ).With(
        ["1", "0", "10", "abc", "1", Max.ToString()],
        ["2", "5", "10", "12", "2", Max.ToString()],
        ["3", "0", "7", "x", "", Max.ToString()]
    );

    // Row context, where: the or stops at its first true condition, so the
    // division by zero of rows 1 and 3 is not computed; row 2 divides 10 by 5.
    [Fact]
    public void OrDoesNotEvaluateAConditionAfterATrueOne()
    {
        Assert.Equal(["1", "2", "3"], Ids(new OrRow([NIsZero(), QuotientAboveOne()])));
    }

    // The and stops at the first false condition.
    [Fact]
    public void AndDoesNotEvaluateAConditionAfterAFalseOne()
    {
        Assert.Equal(
            ["2"],
            Ids(new AndRow([new NotRow(NIsZero()), QuotientAboveOne()]))
        );
    }

    // The conditions are taken in order: a deciding condition that comes after
    // the failing one does not save the row.
    [Fact]
    public void OrEvaluatesAFailingConditionBeforeATrueOne()
    {
        _ = Assert.Throws<DivideByZeroException>(() =>
            Ids(new OrRow([QuotientAboveOne(), NIsZero()]))
        );
    }

    [Fact]
    public void AndEvaluatesAFailingConditionBeforeAFalseOne()
    {
        _ = Assert.Throws<DivideByZeroException>(() =>
            Ids(new AndRow([QuotientAboveOne(), NotEqualRow()]))
        );
    }

    // A condition that fails for no row it is evaluated for does not fail:
    // the unguarded condition of row 2 is evaluated and holds.
    [Fact]
    public void WhereOverAnUnguardedDivisionFailsOnTheRowThatDividesByZero()
    {
        _ = Assert.Throws<DivideByZeroException>(() => Ids(QuotientAboveOne()));
    }

    [Fact]
    public void WhereOverAnUnguardedDivisionHoldsWhereTheFailingRowsAreFiltered()
    {
        Assert.Equal(
            ["2"],
            Ids(
                new AndRow(
                    [
                        new GreaterThanDecimalRow(
                            new FieldInteger(T, "id"),
                            new LiteralInteger(1)
                        ),
                        new LessThanDecimalRow(
                            new FieldInteger(T, "id"),
                            new LiteralInteger(3)
                        ),
                    ]
                )
            )
        );
    }

    // select: if evaluates only the branch it takes.
    [Fact]
    public void IfDoesNotEvaluateTheBranchItDoesNotTake()
    {
        Assert.Equal(
            ["0", "2", "0"],
            Select(
                new IfDecimalProjection(
                    new LiteralDecimal(0),
                    new DivideDecimalProjection(
                        [new FieldDecimal(T, "x"), new FieldDecimal(T, "n")]
                    ),
                    new EqualDecimalProjection(
                        new FieldDecimal(T, "n"),
                        new LiteralInteger(0)
                    )
                )
            )
        );
    }

    // The branch taken is evaluated: the else branch of rows 1 and 3 fails.
    [Fact]
    public void IfEvaluatesTheBranchItTakes()
    {
        _ = Assert.Throws<DivideByZeroException>(() =>
            Select(
                new IfDecimalProjection(
                    new LiteralDecimal(0),
                    new DivideDecimalProjection(
                        [new FieldDecimal(T, "x"), new FieldDecimal(T, "n")]
                    ),
                    new GreaterThanDecimalProjection(
                        new FieldDecimal(T, "n"),
                        new LiteralInteger(0)
                    )
                )
            )
        );
    }

    // An integer overflow in a branch that is not taken is not raised.
    [Fact]
    public void AnOverflowInAnUntakenBranchIsNotRaised()
    {
        Assert.Equal(["-1", "-1", "-1"], Select(Overflowing(true)));
    }

    [Fact]
    public void AnOverflowInTheBranchTakenIsRaised()
    {
        _ = Assert.Throws<OverflowException>(() => Select(Overflowing(false)));
    }

    // A failing as... conversion in the branch that is not taken: the text of
    // row 1 is "abc", and only row 2 (n > 0) reads it.
    [Fact]
    public void AFailingConversionInAnUntakenBranchIsNotRaised()
    {
        Assert.Equal(
            ["-1", "12", "-1"],
            Select(
                new IfIntegerProjection(
                    new AsIntegerIntegerProjection(new FieldString(T, "s")),
                    new LiteralInteger(-1),
                    new GreaterThanDecimalProjection(
                        new FieldDecimal(T, "n"),
                        new LiteralInteger(0)
                    )
                )
            )
        );
    }

    [Fact]
    public void AFailingConversionInTheBranchTakenIsRaised()
    {
        _ = Assert.ThrowsAny<Exception>(() =>
            Select(new AsIntegerIntegerProjection(new FieldString(T, "s")))
        );
    }

    // coalesce stops at its first non-null operand: rows 1 and 2 have an m,
    // so the division by zero after it is not computed there.
    [Fact]
    public void CoalesceDoesNotEvaluateOperandsAfterANonNullOne()
    {
        Assert.Equal(
            ["1", "2"],
            Select(
                new CoalesceDecimalProjection(
                    [
                        new FieldIntegerNullable(T, "m"),
                        new DivideDecimalProjection(
                            [new FieldDecimal(T, "x"), new LiteralInteger(0)]
                        ),
                    ]
                ),
                2
            )
        );
    }

    // Row 3 has no m, so coalesce reaches the division by zero and fails.
    [Fact]
    public void CoalesceEvaluatesTheOperandsUpToTheFirstNonNullOne()
    {
        _ = Assert.Throws<DivideByZeroException>(() =>
            Select(
                new CoalesceDecimalProjection(
                    [
                        new FieldIntegerNullable(T, "m"),
                        new DivideDecimalProjection(
                            [new FieldDecimal(T, "x"), new LiteralInteger(0)]
                        ),
                    ]
                )
            )
        );
    }

    // greatest and least evaluate every operand, so a failing one is raised
    // however the others compare.
    [Fact]
    public void GreatestEvaluatesEveryOperand()
    {
        _ = Assert.Throws<DivideByZeroException>(() =>
            Select(
                new GreatestDecimalProjection(
                    [
                        new LiteralDecimal(1000),
                        new DivideDecimalProjection(
                            [new FieldDecimal(T, "x"), new FieldDecimal(T, "n")]
                        ),
                    ]
                )
            )
        );
    }

    // nullIfEqual evaluates both operands even when the left one is null.
    [Fact]
    public void NullIfEqualEvaluatesTheRightOperandOfANullLeft()
    {
        _ = Assert.Throws<DivideByZeroException>(() =>
            Select(
                new NullIfEqualDecimalNullableProjection(
                    new LiteralDecimalNullable(),
                    new DivideDecimalProjection(
                        [new FieldDecimal(T, "x"), new FieldDecimal(T, "n")]
                    )
                )
            )
        );
    }

    // Also when left is computed: nullIfEqual(m, 1) is null in row 1, where
    // the right operand divides by zero.
    [Fact]
    public void NullIfEqualEvaluatesTheRightOperandOfAComputedNullLeft()
    {
        _ = Assert.Throws<DivideByZeroException>(() =>
            Select(
                new NullIfEqualIntegerNullableProjection(
                    new NullIfEqualIntegerNullableProjection(
                        new FieldIntegerNullable(T, "m"),
                        new LiteralInteger(1)
                    ),
                    new DivideDecimalProjection(
                        [new FieldDecimal(T, "x"), new FieldDecimal(T, "n")]
                    )
                ),
                lastId: 1
            )
        );
    }

    // The guard of the specification: divide by nullIfEqual(divisor, 0), and
    // coalesce the null that results.
    [Fact]
    public void ADivisionGuardedByNullIfEqualGivesNull()
    {
        Assert.Equal(
            ["-1", "2", "-1"],
            Select(
                new CoalesceDecimalProjection(
                    [
                        new DivideDecimalNullableProjection(
                            [
                                new FieldDecimal(T, "x"),
                                new NullIfEqualDecimalNullableProjection(
                                    new FieldDecimal(T, "n"),
                                    new LiteralInteger(0)
                                ),
                            ]
                        ),
                        new LiteralDecimal(-1),
                    ]
                )
            )
        );
    }

    // Projection context of a join: the or of join.on stops at its first
    // true condition, the first one being true for every pair.
    [Fact]
    public void JoinOnOrDoesNotEvaluateAConditionAfterATrueOne()
    {
        Assert.Equal(9, Join(new OrRow([ATrue(), ADivision()])).Count);
    }

    [Fact]
    public void JoinOnEvaluatesAFailingConditionOfTheRowsItReads()
    {
        _ = Assert.Throws<DivideByZeroException>(() => Join(ADivision()));
    }

    // Group context: having is evaluated per group; the group with the key 0
    // is decided by its first condition, so it does not divide by its key.
    [Fact]
    public void HavingOrDoesNotEvaluateAConditionAfterATrueOne()
    {
        Assert.Equal(["0", "5"], Grouped(Having(true), new KeyDecimal("k")));
    }

    [Fact]
    public void HavingEvaluatesAFailingConditionOfAGroup()
    {
        _ = Assert.Throws<DivideByZeroException>(() =>
            Grouped(Having(false), new KeyDecimal("k"))
        );
    }

    // The select of a grouped query: if over the key does not divide by 0.
    [Fact]
    public void GroupedSelectIfDoesNotEvaluateTheBranchNotTaken()
    {
        Assert.Equal(
            ["-1", "2"],
            Grouped(
                null,
                new IfDecimalGroup(
                    new LiteralDecimal(-1),
                    Quotient(),
                    new EqualDecimalGroup(new KeyDecimal("k"), new LiteralInteger(0))
                )
            )
        );
    }

    [Fact]
    public void GroupedSelectDividesByAKeyThatIsZero()
    {
        _ = Assert.Throws<DivideByZeroException>(() => Grouped(null, Quotient()));
    }

    // Total context: the sum of n over the rows 1 and 3 is 0, and the if on
    // it does not divide by it.
    [Fact]
    public void TotalIfDoesNotEvaluateTheBranchNotTaken()
    {
        Assert.Equal("0", Total(true));
    }

    [Fact]
    public void TotalDividesBySumThatIsZero()
    {
        _ = Assert.Throws<DivideByZeroException>(() => Total(false));
    }

    private static BooleanRow NIsZero()
    {
        return new EqualDecimalRow(new FieldDecimal(T, "n"), new LiteralInteger(0));
    }

    private static BooleanRow NotEqualRow()
    {
        return new NotEqualDecimalRow(new FieldDecimal(T, "n"), new LiteralInteger(5));
    }

    private static BooleanRow QuotientAboveOne()
    {
        return new GreaterThanDecimalRow(
            new DivideDecimalRow([new FieldDecimal(T, "x"), new FieldDecimal(T, "n")]),
            new LiteralInteger(1)
        );
    }

    // if(condition, -1, big + 1): the condition is true for no row when
    // untaken is false, and for every row when it is true.
    private static ExprProjection Overflowing(bool untaken)
    {
        return new IfIntegerProjection(
            new LiteralInteger(-1),
            new AddIntegerProjection([new FieldInteger(T, "big"), new LiteralInteger(1)]),
            new GreaterThanDecimalProjection(
                new FieldInteger(T, "id"),
                new LiteralInteger(untaken ? 0 : 100)
            )
        );
    }

    private static BooleanRow ATrue()
    {
        return new EqualDecimalRow(new FieldInteger("a", "id"), new FieldInteger("a", "id"));
    }

    private static BooleanRow ADivision()
    {
        return new GreaterThanDecimalRow(
            new DivideDecimalRow([new FieldDecimal("a", "x"), new FieldDecimal("a", "n")]),
            new LiteralInteger(1)
        );
    }

    private static DivideDecimalGroup Quotient()
    {
        return new DivideDecimalGroup(
            [new SumDecimalGroup(new FieldDecimal(T, "x")), new KeyDecimal("k")]
        );
    }

    private static BooleanGroup Having(bool guarded)
    {
        BooleanGroup keyIsZero = new EqualDecimalGroup(
            new KeyDecimal("k"),
            new LiteralInteger(0)
        );
        BooleanGroup quotientAboveOne = new GreaterThanDecimalGroup(
            Quotient(),
            new LiteralInteger(1)
        );
        return new OrGroup(guarded ? [keyIsZero, quotientAboveOne] : [quotientAboveOne, keyIsZero]);
    }

    private static IReadOnlyList<string> Grouped(BooleanGroup? having, ExprGroup item)
    {
        PureQLProjection projection = new(
            [Data],
            new MainGroupedQueryWithoutPagination(
                from: new FromEntity(T),
                groupBy: [new GroupKey("k", new FieldDecimal(T, "n"))],
                having: having,
                select: [new SelectItemGroup("v", item)]
            )
        );

        return [.. ResultColumn.Texts(projection, "v").Order(StringComparer.Ordinal)];
    }

    private static string Total(bool guarded)
    {
        SumDecimalTotal sumX = new SumDecimalTotal(new FieldDecimal(T, "x"));
        SumDecimalTotal sumN = new SumDecimalTotal(new FieldDecimal(T, "n"));
        DivideDecimalTotal quotient = new DivideDecimalTotal([sumX, sumN]);
        PureQLProjection projection = new(
            [Data],
            new MainTotalQuery(
                from: new FromEntity(T),
                where: NIsZero(),
                aggregate:
                [
                    new SelectItemTotal(
                        "v",
                        guarded
                            ? new IfDecimalTotal(
                                new LiteralDecimal(0),
                                quotient,
                                new EqualDecimalTotal(sumN, new LiteralInteger(0))
                            )
                            : quotient
                    ),
                ]
            )
        );

        return Assert.Single(ResultColumn.Texts(projection, "v"));
    }

    private static IReadOnlyList<IRow> Join(BooleanRow on)
    {
        return new PureQLProjection(
            [Data],
            new MainPlainQueryWithoutPagination(
                from: new FromEntity(T, "a"),
                joins: [new JoinEntity(JoinKind.Inner, T, on, "b")],
                select: [new SelectItemProjection("a", new FieldInteger("a", "id"))]
            )
        ).ToList();
    }

    private static IReadOnlyList<string> Ids(BooleanRow where)
    {
        PureQLProjection projection = new(
            [Data],
            new MainPlainQueryWithoutPagination(
                from: new FromEntity(T),
                where: where,
                select: [new SelectItemProjection("id", new FieldInteger(T, "id"))]
            )
        );

        return ResultColumn.Texts(projection, "id");
    }

    private static IReadOnlyList<string> Select(
        ExprProjection expression,
        int? lastId = null
    )
    {
        BooleanRow? where = null;
        if (lastId is not null)
        {
            where = new LessThanOrEqualDecimalRow(
                new FieldInteger(T, "id"),
                new LiteralInteger(lastId.Value)
            );
        }

        PureQLProjection projection = new(
            [Data],
            new MainPlainQueryWithoutPagination(
                from: new FromEntity(T),
                where: where,
                select: [new SelectItemProjection("v", expression)]
            )
        );

        return ResultColumn.Texts(projection, "v");
    }
}
