using System.Globalization;
using Pure.RelationalSchema.ColumnType;
using Pure.RelationalSchema.Storage.Abstractions;
using Pure.RelationalSchema.Storage.PureQL.Projection.Tests.Data;
using PureQL.CSharp.Model;
using PureQL.CSharp.Model.Fields;
using PureQL.CSharp.Model.Literals;
using PureQL.CSharp.Model.ProjectionExpressions;
using PureQL.CSharp.Model.RowExpressions;

namespace Pure.RelationalSchema.Storage.PureQL.Projection.Tests.Semantics;

// "Evaluation, Laziness" for the keys of a window function: coalesce stops
// at its first non-null operand, and at the first false condition, or at the
// first true, and if evaluates only the branch it takes, in a column of the
// select and in a sort key of the query alike. A window function no row
// reaches is not evaluated, its partition and sort keys included; once one
// row reaches it, the keys of every row are evaluated, to know its partition
// and its place in it.
public sealed class WindowKeyEvaluationTests
{
    private const string T = "t.wk";

    // Rows by id 1 and 2; big is the largest integer, so big * id overflows
    // in row 2 only; n is null in row 1 and 7 in row 2.
    private static readonly IStoredSchemaDataSet Data = new InlineTable(
        "t",
        "wk",
        ("id", new LongColumnType()),
        ("big", new LongColumnType()),
        ("n", new LongColumnType())
    ).With(["1", Max(), ""], ["2", Max(), "7"]);

    [Fact]
    public void WindowAfterAFalseConditionOfAndIsNotEvaluated()
    {
        Assert.Equal(
            ["False", "False"],
            Selected(
                new AndProjection([
                    new EqualDecimalProjection(Id(), new LiteralInteger(99)),
                    Positive(),
                ])
            )
        );
    }

    [Fact]
    public void WindowAfterATrueConditionOfOrIsNotEvaluated()
    {
        Assert.Equal(
            ["True", "True"],
            Selected(
                new OrProjection([
                    new GreaterThanDecimalProjection(Id(), new LiteralInteger(0)),
                    Positive(),
                ])
            )
        );
    }

    [Fact]
    public void WindowAfterANonNullOperandOfCoalesceIsNotEvaluated()
    {
        Assert.Equal(
            ["1", "2"],
            Selected(new CoalesceIntegerProjection([Id(), RowNumber()]))
        );
    }

    // The sort key of the query is if(equal(id, 99), <window>, id).
    [Fact]
    public void WindowInAnUntakenBranchOfASortKeyIsNotEvaluated()
    {
        Assert.Equal(
            ["1", "2"],
            ResultColumn.Texts(
                Projection(
                    Id(),
                    new IfIntegerProjection(
                        RowNumber(),
                        Id(),
                        new EqualDecimalProjection(Id(), new LiteralInteger(99))
                    )
                ),
                "v"
            )
        );
    }

    // Only row 1 reaches the window, whose keys are those of every row: the
    // key of row 2 overflows.
    [Fact]
    public void WindowOneRowReachesEvaluatesTheKeysOfEveryRow()
    {
        _ = Assert.Throws<OverflowException>(() =>
            Selected(
                new IfIntegerProjection(
                    RowNumber(),
                    new LiteralInteger(0),
                    new EqualDecimalProjection(Id(), new LiteralInteger(1))
                )
            )
        );
    }

    // coalesce(n, <window>) reaches the window in row 1 only, whose n is
    // null, and the window is over both rows, partitioned by nothing.
    [Fact]
    public void WindowReachedByOneRowIsOverEveryRow()
    {
        Assert.Equal(
            ["2", "7"],
            Selected(
                new CoalesceIntegerProjection([
                    new FieldIntegerNullable(T, "n"),
                    new CountProjection(over: new WindowWithoutFrameWithoutRange([])),
                ])
            )
        );
    }

    private static string Max()
    {
        return long.MaxValue.ToString(CultureInfo.InvariantCulture);
    }

    private static FieldInteger Id()
    {
        return new FieldInteger(T, "id");
    }

    // rowNumber() over { partitionBy: [big * id], orderBy: [id] }.
    private static RowNumberProjection RowNumber()
    {
        return new RowNumberProjection(
            new OrderedWindow(
                [new OrderItemRow(new FieldInteger(T, "id"))],
                [
                    new MultiplyIntegerRow([
                        new FieldInteger(T, "big"),
                        new FieldInteger(T, "id"),
                    ]),
                ]
            )
        );
    }

    private static GreaterThanDecimalProjection Positive()
    {
        return new GreaterThanDecimalProjection(RowNumber(), new LiteralInteger(0));
    }

    private static IReadOnlyList<string> Selected(ExprProjection expression)
    {
        return ResultColumn.Texts(Projection(expression, Id()), "v");
    }

    // select v = expression, ordered by a key.
    private static PureQLProjection Projection(
        ExprProjection expression,
        ExprProjection key
    )
    {
        return new PureQLProjection(
            [Data],
            new MainPlainQueryWithoutPagination(
                from: new FromEntity(T),
                select: [new SelectItemProjection("v", expression)],
                orderBy: [new OrderItemProjectionExpression(key)]
            )
        );
    }
}
