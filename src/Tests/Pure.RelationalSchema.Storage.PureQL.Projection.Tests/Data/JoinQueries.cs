using Pure.RelationalSchema.Abstractions.ColumnType;
using Pure.RelationalSchema.Storage.Abstractions;
using PureQL.CSharp.Model;
using PureQL.CSharp.Model.Fields;
using PureQL.CSharp.Model.Literals;
using PureQL.CSharp.Model.ProjectionExpressions;
using PureQL.CSharp.Model.RowExpressions;

namespace Pure.RelationalSchema.Storage.PureQL.Projection.Tests.Data;

// What the join and where tests share: tables of schema "s" from cell texts
// (null is NULL), the nodes they build most, and the result rows as sorted
// "|"-joined texts, since rows without orderBy come in no specified order.
internal static class JoinQueries
{
    public static IStoredSchemaDataSet Tbl(
        string name,
        string?[][] rows,
        params (string Name, IColumnType Type)[] columns
    )
    {
        return new InlineTable("s", name, columns).With([
            .. rows.Select(row =>
                row.Select(cell => cell ?? string.Empty).ToArray()
            ),
        ]);
    }

    public static PureQLProjection Query(
        IEnumerable<IStoredSchemaDataSet> data,
        From from,
        IEnumerable<Join> joins,
        IEnumerable<SelectItemProjection> select,
        BooleanRow? where = null,
        IEnumerable<Subquery>? subqueries = null
    )
    {
        return new PureQLProjection(
            data,
            new MainPlainQueryWithoutPagination(
                from: from,
                select: select,
                subqueries: subqueries,
                joins: joins,
                where: where
            )
        );
    }

    public static List<string> Rows(IEnumerable<IRow> rows, params string[] columns)
    {
        return
        [
            .. rows.Select(row =>
                    string.Join(
                        "|",
                        columns.Select(column => ResultColumn.Texts([row], column)[0])
                    )
                )
                .Order(StringComparer.Ordinal),
        ];
    }

    public static JoinEntity Join(JoinKind kind, string table, string alias, BooleanRow on)
    {
        return new JoinEntity(kind, "s." + table, on, alias);
    }

    public static FieldIntegerNullable Integer(string source, string field)
    {
        return new FieldIntegerNullable(source, field);
    }

    public static FieldStringNullable Text(string source, string field)
    {
        return new FieldStringNullable(source, field);
    }

    public static SelectItemProjection Item(string alias, ExprProjection expression)
    {
        return new SelectItemProjection(alias, expression);
    }

    public static BooleanRow Equal(DecimalNullableRow left, DecimalNullableRow right)
    {
        return new EqualDecimalRow(left, right);
    }

    public static BooleanRow IsNull(DecimalNullableRow operand)
    {
        return new EqualDecimalRow(operand, new LiteralIntegerNullable());
    }

    public static BooleanRow NotNull(DecimalNullableRow operand)
    {
        return new NotEqualDecimalRow(operand, new LiteralIntegerNullable());
    }

    public static BooleanRow And(params BooleanRow[] conditions)
    {
        return new AndRow(conditions);
    }

    public static BooleanRow Or(params BooleanRow[] conditions)
    {
        return new OrRow(conditions);
    }
}
