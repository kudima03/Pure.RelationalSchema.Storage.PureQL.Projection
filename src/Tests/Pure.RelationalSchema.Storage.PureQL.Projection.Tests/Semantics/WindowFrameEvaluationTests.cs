using Pure.RelationalSchema.ColumnType;
using Pure.RelationalSchema.Storage.Abstractions;
using Pure.RelationalSchema.Storage.PureQL.Projection.Tests.Data;
using PureQL.CSharp.Model;
using PureQL.CSharp.Model.Fields;
using PureQL.CSharp.Model.Literals;
using PureQL.CSharp.Model.ProjectionExpressions;
using PureQL.CSharp.Model.RowExpressions;

namespace Pure.RelationalSchema.Storage.PureQL.Projection.Tests.Semantics;

// "Evaluation, Laziness": an operation raises an error only if it is
// evaluated, and an aggregate over a window is evaluated over the rows of the
// frame. So a sum, a mean or a count over a frame evaluates its selector and
// its predicate only for the rows of the frames that are evaluated: a row no
// such frame holds is never evaluated, and its error does not fail the query
// (#303). A frame that holds it does.
public sealed class WindowFrameEvaluationTests
{
    private const string T = "t.numbers";

    // 10 / x fails in row 1 only.
    private static readonly IStoredSchemaDataSet Numbers = new InlineTable(
        "t",
        "numbers",
        ("id", new LongColumnType()),
        ("x", new LongColumnType())
    ).With(["1", "0"], ["2", "2"], ["3", "5"]);

    // 10 / x fails in row 1 only, and is 10, 5, 2, 1 and 0.5 in the others.
    private static readonly IStoredSchemaDataSet Longer = new InlineTable(
        "t",
        "numbers",
        ("id", new LongColumnType()),
        ("x", new LongColumnType())
    ).With(["1", "0"], ["2", "1"], ["3", "2"], ["4", "5"], ["5", "10"], ["6", "20"]);

    [Fact]
    public void SumOverFramesThatLeaveAFailingRowOutDoesNotEvaluateIt()
    {
        Assert.Equal(
            ["0", "7", "2"],
            Values(
                Numbers,
                new IfDecimalProjection(
                    new LiteralInteger(0),
                    new SumDecimalProjection(Quotient(), over: Following()),
                    FirstRow()
                )
            )
        );
    }

    [Fact]
    public void IntegerSumOverFramesThatLeaveAFailingRowOutDoesNotEvaluateIt()
    {
        Assert.Equal(
            ["0", "7", "2"],
            Values(
                Numbers,
                new IfIntegerProjection(
                    new LiteralInteger(0),
                    new SumIntegerProjection(
                        new IntegerDivideIntegerRow(new LiteralInteger(10), X()),
                        over: Following()
                    ),
                    FirstRow()
                )
            )
        );
    }

    [Fact]
    public void AverageOverFramesThatLeaveAFailingRowOutDoesNotEvaluateIt()
    {
        Assert.Equal(
            ["0", "3.5", "2"],
            Values(
                Numbers,
                new IfDecimalProjection(
                    new LiteralInteger(0),
                    new AverageDecimalProjection(Quotient(), over: Following()),
                    FirstRow()
                )
            )
        );
    }

    // The predicate of count is evaluated only for the rows of the frame.
    [Fact]
    public void CountOverFramesThatLeaveAFailingRowOutDoesNotEvaluateItsPredicate()
    {
        Assert.Equal(
            ["0", "2", "1"],
            Values(
                Numbers,
                new IfIntegerProjection(
                    new LiteralInteger(0),
                    new CountProjection(
                        new GreaterThanDecimalRow(Quotient(), new LiteralInteger(0)),
                        Following()
                    ),
                    FirstRow()
                )
            )
        );
    }

    // Row 3 reaches the window, and its frame, rows 2 and 3, does not hold
    // row 1; row 2 does not reach it, and its frame would.
    [Fact]
    public void SumOverAFrameThatHoldsAFailingRowFails()
    {
        _ = Assert.Throws<DivideByZeroException>(() =>
            Values(
                Numbers,
                new IfDecimalProjection(
                    new LiteralInteger(0),
                    new SumDecimalProjection(Quotient(), over: Preceding()),
                    new EqualDecimalProjection(Id(), new LiteralInteger(3))
                )
            )
        );
    }

    // Frames of one row before and one after overlap; rows 3 to 6 reach
    // them, and none holds row 1.
    [Fact]
    public void SumsOverOverlappingFramesAreThoseOfTheirRows()
    {
        Assert.Equal(
            ["0", "0", "17", "8", "3.5", "1.5"],
            Values(
                Longer,
                new IfDecimalProjection(
                    new LiteralInteger(0),
                    new SumDecimalProjection(
                        Quotient(),
                        over: new WindowWithFrame(
                            [new OrderItemRow(Id())],
                            new Frame(preceding: 1L, following: 1L)
                        )
                    ),
                    new LessThanDecimalProjection(Id(), new LiteralInteger(3))
                )
            )
        );
    }

    private static FieldInteger Id()
    {
        return new FieldInteger(T, "id");
    }

    private static FieldInteger X()
    {
        return new FieldInteger(T, "x");
    }

    // 10 / x.
    private static DivideDecimalRow Quotient()
    {
        return new DivideDecimalRow([new LiteralInteger(10), X()]);
    }

    private static EqualDecimalProjection FirstRow()
    {
        return new EqualDecimalProjection(Id(), new LiteralInteger(1));
    }

    // The row and the one after it.
    private static WindowWithFrame Following()
    {
        return new WindowWithFrame(
            [new OrderItemRow(Id())],
            new Frame(following: 1L)
        );
    }

    // The row and the one before it.
    private static WindowWithFrame Preceding()
    {
        return new WindowWithFrame(
            [new OrderItemRow(Id())],
            new Frame(preceding: 1L)
        );
    }

    private static IReadOnlyList<string> Values(
        IStoredSchemaDataSet numbers,
        ExprProjection value
    )
    {
        return ResultColumn.Texts(
            new PureQLProjection(
                [numbers],
                new MainPlainQueryWithoutPagination(
                    from: new FromEntity(T),
                    select: [new SelectItemProjection("v", value)],
                    orderBy: [new OrderItemProjectionExpression(Id())]
                )
            ),
            "v"
        );
    }
}
