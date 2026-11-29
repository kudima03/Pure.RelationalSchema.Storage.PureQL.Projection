using System.Reflection;
using Pure.RelationalSchema.Abstractions.Column;
using Pure.RelationalSchema.HashCodes;
using Pure.RelationalSchema.Storage.Abstractions;
using String = Pure.Primitives.String.String;

namespace Pure.RelationalSchema.Storage.PureQL.Projection;

// A result row: one cell per result column, holding the invariant text of the
// value the query computed for it. A decimal is a value of the specification
// when the row is built: a provider computes with its store's numbers or with
// System.Decimal, which hold a result of 29 digits where the specification
// rounds it to 28, so such a result is rounded here, once, and one of
// magnitude 10^28 or more fails the query (OverflowException).
internal sealed class ResultRow(IReadOnlyList<IColumn> columns, object?[] values) : IRow
{
    public static ConstructorInfo Constructor { get; } =
        typeof(ResultRow).GetConstructor(
            [typeof(IReadOnlyList<IColumn>), typeof(object[])]
        )!;

    public IReadOnlyDictionary<IColumn, ICell> Cells { get; } =
        Of(
            columns,
            [
                .. values.Select(value =>
                    value is decimal number ? Exact.Rounded(number) : value
                ),
            ]
        );

    private static Collections.Generic.Dictionary<int, IColumn, ICell> Of(
        IReadOnlyList<IColumn> columns,
        object?[] values
    )
    {
        return new Collections.Generic.Dictionary<int, IColumn, ICell>(
            Enumerable.Range(0, columns.Count),
            index => columns[index],
            index => new Cell(new String(CellText.Format(values[index]))),
            column => new ColumnHash(column)
        );
    }
}
