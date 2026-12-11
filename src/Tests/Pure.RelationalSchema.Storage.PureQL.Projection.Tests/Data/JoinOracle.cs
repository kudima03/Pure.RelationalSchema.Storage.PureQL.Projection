using System.Globalization;
using PureQL.CSharp.Model;

namespace Pure.RelationalSchema.Storage.PureQL.Projection.Tests.Data;

// The rows of from, joins and where computed as the specification's
// Evaluation defines them, by nested loops: inner keeps the pairs on is true
// for, left also keeps every row so far that matched nothing, right every
// joined row that matched nothing, full both, and where keeps the rows its
// condition is true for. A row is one array of cell texts per source, null
// for a source an outer join left without a row; a null cell is NULL.
internal sealed class JoinOracle
{
    private readonly int _width;

    private readonly IReadOnlyList<string?[]?[]> _rows;

    private JoinOracle(int width, IReadOnlyList<string?[]?[]> rows)
    {
        _width = width;
        _rows = rows;
    }

    public int Count => _rows.Count;

    public static JoinOracle From(string?[][] rows)
    {
        return new JoinOracle(1, [.. rows.Select(row => new string?[]?[] { row })]);
    }

    public JoinOracle Join(
        JoinKind kind,
        string?[][] joined,
        Func<string?[]?[], bool> on
    )
    {
        List<string?[]?[]> rows = [];
        bool[] matched = new bool[joined.Length];

        foreach (string?[]?[] row in _rows)
        {
            bool any = false;

            for (int i = 0; i < joined.Length; i++)
            {
                string?[]?[] pair = [.. row, joined[i]];

                if (on(pair))
                {
                    rows.Add(pair);
                    matched[i] = true;
                    any = true;
                }
            }

            if (!any && kind is JoinKind.Left or JoinKind.Full)
            {
                rows.Add([.. row, null]);
            }
        }

        if (kind is JoinKind.Right or JoinKind.Full)
        {
            for (int i = 0; i < joined.Length; i++)
            {
                if (!matched[i])
                {
                    rows.Add([.. new string?[]?[_width], joined[i]]);
                }
            }
        }

        return new JoinOracle(_width + 1, rows);
    }

    public JoinOracle Where(Func<string?[]?[], bool> condition)
    {
        return new JoinOracle(_width, [.. _rows.Where(condition)]);
    }

    // The rows as "|"-joined texts of the given cells, sorted: the rows of a
    // query without orderBy come in no specified order.
    public List<string> Texts(params (int Source, int Cell)[] cells)
    {
        return
        [
            .. _rows
                .Select(row =>
                    string.Join(
                        "|",
                        cells.Select(cell => Text(row, cell.Source, cell.Cell))
                    )
                )
                .Order(StringComparer.Ordinal),
        ];
    }

    public static string? Text(string?[]?[] row, int source, int cell)
    {
        return row[source]?[cell];
    }

    public static decimal? Number(string?[]?[] row, int source, int cell)
    {
        return Text(row, source, cell) is string text
            ? decimal.Parse(text, CultureInfo.InvariantCulture)
            : null;
    }
}
