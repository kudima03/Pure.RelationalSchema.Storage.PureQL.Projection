using Pure.RelationalSchema.Abstractions.ColumnType;
using Pure.RelationalSchema.Abstractions.Table;
using Pure.RelationalSchema.Storage.PureQL.Projection.Tests.Data;
using PureQL.CSharp.Model;
using PureQL.CSharp.Model.Literals;

namespace Pure.RelationalSchema.Storage.PureQL.Projection.Tests.Api;

// A projection, a filtered schema dataset and the result schema of a
// projection have no equality: Equals and GetHashCode throw
// NotSupportedException, for the same instance too, as the Pure primitives
// they hold do.
public sealed class EqualityTests
{
    [Fact]
    public void ProjectionThrowsOnEquals()
    {
        PureQLProjection projection = Projection();

        _ = Assert.Throws<NotSupportedException>(() => projection.Equals(projection));
    }

    [Fact]
    public void ProjectionThrowsOnEqualsWithAnotherType()
    {
        _ = Assert.Throws<NotSupportedException>(() => Projection().Equals(new object()));
    }

    [Fact]
    public void ProjectionThrowsOnGetHashCode()
    {
        _ = Assert.Throws<NotSupportedException>(() => Projection().GetHashCode());
    }

    [Fact]
    public void FilteredSchemaDataSetThrowsOnEquals()
    {
        PureQLFilteredSchemaDataSet filtered = Filtered();

        _ = Assert.Throws<NotSupportedException>(() => filtered.Equals(filtered));
    }

    [Fact]
    public void FilteredSchemaDataSetThrowsOnEqualsWithAnotherType()
    {
        _ = Assert.Throws<NotSupportedException>(() => Filtered().Equals(new object()));
    }

    [Fact]
    public void FilteredSchemaDataSetThrowsOnGetHashCode()
    {
        _ = Assert.Throws<NotSupportedException>(() => Filtered().GetHashCode());
    }

    [Fact]
    public void ResultSchemaThrowsOnEquals()
    {
        ITable schema = Projection().TableSchema;

        _ = Assert.Throws<NotSupportedException>(() => schema.Equals(schema));
    }

    [Fact]
    public void ResultSchemaThrowsOnEqualsWithAnotherType()
    {
        _ = Assert.Throws<NotSupportedException>(() =>
            Projection().TableSchema.Equals(new object())
        );
    }

    [Fact]
    public void ResultSchemaThrowsOnGetHashCode()
    {
        _ = Assert.Throws<NotSupportedException>(() =>
            Projection().TableSchema.GetHashCode()
        );
    }

    [Fact]
    public void DecimalColumnTypeThrowsOnEquals()
    {
        IColumnType type = DecimalColumnType();

        _ = Assert.Throws<NotSupportedException>(() => type.Equals(type));
    }

    [Fact]
    public void DecimalColumnTypeThrowsOnEqualsWithAnotherType()
    {
        _ = Assert.Throws<NotSupportedException>(() =>
            DecimalColumnType().Equals(new object())
        );
    }

    [Fact]
    public void DecimalColumnTypeThrowsOnGetHashCode()
    {
        _ = Assert.Throws<NotSupportedException>(() => DecimalColumnType().GetHashCode());
    }

    private static PureQLProjection Projection()
    {
        return new PureQLProjection(
            [Staff.Schema()],
            new MainPlainQueryWithoutPagination(
                from: new FromEntity("t.orders"),
                select:
                [
                    new SelectItemProjection("half", new LiteralDecimal(0.5m)),
                ]
            )
        );
    }

    private static PureQLFilteredSchemaDataSet Filtered()
    {
        return Staff.Filtered(Staff.Schema(), ("orders", Staff.BigOrders));
    }

    // The type of a decimal result column.
    private static IColumnType DecimalColumnType()
    {
        return Projection().TableSchema.Columns.Single().Type;
    }
}
