using Pure.RelationalSchema.ColumnType;
using Pure.RelationalSchema.Storage.Abstractions;
using Pure.RelationalSchema.Storage.PureQL.Projection.Tests.Data;
using PureQL.CSharp.Model;
using PureQL.CSharp.Model.Fields;

namespace Pure.RelationalSchema.Storage.PureQL.Projection.Tests.Api;

// PureQLWindows.Over composed over a projection runs in memory over its
// rows. A result that reads the window only where a condition on the row
// holds, (row, condition ? f(window) : default), is a window function the
// rows reach where the condition holds: while none does, nothing of the
// window is evaluated, its keys included. Any other result is computed as
// written, for every row over its window.
public sealed class ComposedWindowTests
{
    // Ids 1, 2, 3, in this order.
    private static readonly PureQLProjection Ids = new(
        [
            new InlineTable("t", "cw", ("id", new LongColumnType())).With(
                ["1"],
                ["2"],
                ["3"]
            ),
        ],
        new MainPlainQueryWithoutPagination(
            from: new FromEntity("t.cw"),
            select: [new SelectItemProjection("id", new FieldInteger("t.cw", "id"))]
        )
    );

    // The partition key cannot be computed for any row, and no row reaches
    // the window function.
    [Fact]
    public void ResultNoRowReachesEvaluatesNoKey()
    {
        Assert.Equal(
            [0L, 0L, 0L],
            [
                .. Ids.Over(
                        row => int.Parse("x", null),
                        partition => partition,
                        row => 0,
                        PureQLFrame.Partition,
                        window => new ValueTuple<IRow, long>(
                            window.Row,
                            window.Row == null ? window.RowNumber : 0L
                        )
                    )
                    .Select(pair => pair.Item2),
            ]
        );
    }

    // The rows in reverse order, so the last id is the first row of the
    // window. Each result below reads the window outside its condition.
    [Fact]
    public void RowReadThroughTheWindowIsComputedForEveryRow()
    {
        Assert.Equal(
            ["1|3", "2|2", "3|1"],
            Numbered(
                Ids.Over(
                        row => 0,
                        partition => partition.Reverse(),
                        row => 0,
                        PureQLFrame.Partition,
                        window => new ValueTuple<(IRow, long), long>(
                            new ValueTuple<IRow, long>(window.Row, window.RowNumber),
                            window.Row == null ? 1L : 0L
                        )
                    )
                    .Select(pair => pair.Item1)
            )
        );
    }

    [Fact]
    public void ValueReadWhereTheConditionFailsIsComputedForEveryRow()
    {
        Assert.Equal(
            ["1|3", "2|2", "3|1"],
            Numbered(
                Ids.Over(
                    row => 0,
                    partition => partition.Reverse(),
                    row => 0,
                    PureQLFrame.Partition,
                    window => new ValueTuple<IRow, long>(
                        window.Row,
                        window.Row == null ? 0L : window.RowNumber
                    )
                )
            )
        );
    }

    [Fact]
    public void ResultOfThreeItemsIsComputedForEveryRow()
    {
        Assert.Equal(
            ["1|3", "2|2", "3|1"],
            Numbered(
                Ids.Over(
                        row => 0,
                        partition => partition.Reverse(),
                        row => 0,
                        PureQLFrame.Partition,
                        window => new ValueTuple<IRow, long, long>(
                            window.Row,
                            window.Row == null ? 0L : window.RowNumber,
                            0L
                        )
                    )
                    .Select(triple => new ValueTuple<IRow, long>(
                        triple.Item1,
                        triple.Item2
                    ))
            )
        );
    }

    [Fact]
    public void ResultThatIsNoPairIsComputedForEveryRow()
    {
        Assert.Equal(
            [1L, 2L, 3L],
            [
                .. Ids.Over(
                    row => 0,
                    partition => partition,
                    row => 0,
                    PureQLFrame.Partition,
                    window => window.RowNumber
                ),
            ]
        );
    }

    // "id|number" of every row, by id.
    private static IReadOnlyList<string> Numbered(
        IQueryable<(IRow Row, long Number)> rows
    )
    {
        return
        [
            .. rows.AsEnumerable()
                .Select(pair =>
                    $"{ResultColumn.Texts([pair.Row], "id")[0]}|{pair.Number}"
                )
                .Order(StringComparer.Ordinal),
        ];
    }
}
