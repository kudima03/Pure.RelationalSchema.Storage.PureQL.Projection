using System.Collections;
using System.Linq.Expressions;
using Pure.RelationalSchema.Abstractions.Table;
using Pure.RelationalSchema.Storage.Abstractions;
using Pure.RelationalSchema.Storage.Samples.SchemaDataSets;
using String = Pure.Primitives.String.String;

namespace Pure.RelationalSchema.Storage.PureQL.Projection.Tests.Data;

// A stored table under a name: the rows, the columns, the tree and the
// provider of another one, such as a projection, whose own table has no
// name a query could read it by.
internal sealed class ApiNamedTable(string name, IStoredTableDataSet table)
    : IStoredTableDataSet
{
    private readonly IStoredTableDataSet _table = table;

    public ITable TableSchema { get; } =
        new Table.Table(new String(name), table.TableSchema.Columns, []);

    public Type ElementType => _table.ElementType;

    public Expression Expression => _table.Expression;

    public IQueryProvider Provider => _table.Provider;

    // A schema dataset of the one table.
    public IStoredSchemaDataSet In(string schema)
    {
        return new StoredSchemaDataSet(
            new Schema.Schema(new String(schema), [TableSchema], []),
            [this]
        );
    }

    public IEnumerator<IRow> GetEnumerator()
    {
        return _table.GetEnumerator();
    }

    IEnumerator IEnumerable.GetEnumerator()
    {
        return GetEnumerator();
    }

    public IAsyncEnumerator<IRow> GetAsyncEnumerator(
        CancellationToken cancellationToken = default
    )
    {
        return _table.GetAsyncEnumerator(cancellationToken);
    }
}
