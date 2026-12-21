using Pure.RelationalSchema.Abstractions.Table;
using Pure.RelationalSchema.Storage.Abstractions;
using Pure.RelationalSchema.Storage.PureQL.Projection.Tests.Data;
using PureQL.CSharp.Model;
using PureQL.CSharp.Model.Literals;
using String = Pure.Primitives.String.String;

namespace Pure.RelationalSchema.Storage.PureQL.Projection.Tests.Api;

// PureQLFilteredSchemaDataSet as an IStoredSchemaDataSet: the origin's
// schema, a dictionary of the origin's tables (matched by the table's hash)
// each under its conditions, the tables of no condition being the origin's
// own, the tables given several conditions holding the rows all of them are
// true for. Wrapped in another filtered dataset, both conditions apply.
public sealed class FilteredSchemaApiTests
{
    [Fact]
    public void SchemaIsTheSchemaOfTheOrigin()
    {
        IStoredSchemaDataSet origin = Staff.Schema();

        Assert.Same(origin.Schema, Staff.Filtered(origin, ("people", Staff.RedTeam)).Schema);
    }

    [Fact]
    public void CountKeysAndValuesAreThoseOfTheOriginsTables()
    {
        IStoredSchemaDataSet origin = Staff.Schema();
        PureQLFilteredSchemaDataSet filtered = Staff.Filtered(
            origin,
            ("orders", Staff.BigOrders)
        );

        Assert.Equal(origin.Count, filtered.Count);
        Assert.Equal(
            origin.Keys.Select(table => table.Name.TextValue).Order(),
            filtered.Keys.Select(table => table.Name.TextValue).Order()
        );
        Assert.Equal(origin.Count, filtered.Values.Count());
    }

    [Fact]
    public void EveryKeyIsPairedWithTheValueOfThatTable()
    {
        IStoredSchemaDataSet origin = Staff.Schema();
        PureQLFilteredSchemaDataSet filtered = Staff.Filtered(
            origin,
            ("orders", Staff.BigOrders)
        );

        foreach (KeyValuePair<ITable, IStoredTableDataSet> pair in filtered)
        {
            Assert.Equal(pair.Key.Name.TextValue, pair.Value.TableSchema.Name.TextValue);
            Assert.Same(pair.Value, filtered[pair.Key]);
        }
    }

    [Fact]
    public void UnknownTableIsNotInTheDatasetAndReadsAsAbsent()
    {
        PureQLFilteredSchemaDataSet filtered = Staff.Filtered(Staff.Schema());
        ITable unknown = new Table.Table(new String("nobody"), [], []);

        Assert.False(filtered.ContainsKey(unknown));
        Assert.False(filtered.TryGetValue(unknown, out IStoredTableDataSet? value));
        Assert.Null(value);
    }

    // The indexer is that of Pure.Collections.Generic's dictionary.
    [Fact]
    public void UnknownTableReadByTheIndexerIsAKeyNotFoundException()
    {
        PureQLFilteredSchemaDataSet filtered = Staff.Filtered(Staff.Schema());
        ITable unknown = new Table.Table(new String("nobody"), [], []);

        _ = Assert.Throws<KeyNotFoundException>(() => filtered[unknown]);
    }

    // "matched by TableHash": an equal table of another dataset is found.
    [Fact]
    public void TableOfAnEqualSchemaIsFoundByItsHash()
    {
        PureQLFilteredSchemaDataSet filtered = Staff.Filtered(
            Staff.Schema(),
            ("people", Staff.RedTeam)
        );
        ITable peopleOfAnother = Staff.Table(Staff.Schema(), "people");

        Assert.True(filtered.ContainsKey(peopleOfAnother));
        Assert.Equal(
            ["1|Ann|red|True", "4|Dee|red|False"],
            Staff.Lines(filtered[peopleOfAnother])
        );
    }

    [Fact]
    public void TableOfNoConditionHoldsAllRowsOfTheOriginInOrder()
    {
        IStoredSchemaDataSet origin = Staff.Schema();
        PureQLFilteredSchemaDataSet filtered = Staff.Filtered(
            origin,
            ("people", Staff.RedTeam)
        );
        ITable orders = Staff.Table(origin, "orders");

        Assert.Equal(Staff.Lines(origin[orders]), Staff.Lines(filtered[orders]));
        Assert.Equal(6, Staff.Lines(filtered[orders]).Count);
    }

    [Fact]
    public void ConditionTrueForEveryRowKeepsTheRowsInTheOriginsOrder()
    {
        IStoredSchemaDataSet origin = Staff.Schema();
        PureQLFilteredSchemaDataSet filtered = Staff.Filtered(
            origin,
            ("people", new LiteralBoolean(true))
        );
        ITable people = Staff.Table(origin, "people");

        Assert.Equal(Staff.Lines(origin[people]), Staff.Lines(filtered[people]));
    }

    [Fact]
    public void ConditionFalseForEveryRowLeavesATableWithItsColumnsAndNoRows()
    {
        IStoredSchemaDataSet origin = Staff.Schema();
        PureQLFilteredSchemaDataSet filtered = Staff.Filtered(
            origin,
            ("people", new LiteralBoolean(false))
        );
        ITable people = Staff.Table(origin, "people");

        Assert.Empty(Staff.Lines(filtered[people]));
        Assert.Equal(
            origin[people].TableSchema.Columns.Select(c => c.Name.TextValue),
            filtered[people].TableSchema.Columns.Select(c => c.Name.TextValue)
        );
    }

    [Fact]
    public void TableCanBeReadAgainAndGivesTheSameRows()
    {
        IStoredSchemaDataSet origin = Staff.Schema();
        IStoredTableDataSet table = Staff.Filtered(origin, ("people", Staff.RedTeam))[
            Staff.Table(origin, "people")
        ];

        Assert.Equal(Staff.Lines(table), Staff.Lines(table));
        Assert.Equal(2, table.Count());
    }

    [Fact]
    public void FilteredDatasetWrappedInAnotherOneKeepsTheRowsBothConditionsKeep()
    {
        IStoredSchemaDataSet origin = Staff.Schema();
        PureQLFilteredSchemaDataSet inner = Staff.Filtered(
            origin,
            ("people", Staff.RedTeam)
        );
        PureQLFilteredSchemaDataSet outer = Staff.Filtered(
            inner,
            ("people", Staff.FlagOf("people"))
        );
        ITable people = Staff.Table(origin, "people");

        Assert.Equal(["1|Ann|red|True"], Staff.Lines(outer[people]));
        Assert.Equal(["1|Ann|red|True", "4|Dee|red|False"], Staff.Lines(inner[people]));
        Assert.Equal(4, Staff.Lines(origin[people]).Count);
    }

    [Fact]
    public void WrappingDoesNotChangeTheTablesTheOuterGivesNoConditionFor()
    {
        IStoredSchemaDataSet origin = Staff.Schema();
        PureQLFilteredSchemaDataSet inner = Staff.Filtered(
            origin,
            ("orders", Staff.BigOrders)
        );
        PureQLFilteredSchemaDataSet outer = Staff.Filtered(
            inner,
            ("people", Staff.RedTeam)
        );

        Assert.Equal(
            Staff.Lines(inner[Staff.Table(origin, "orders")]),
            Staff.Lines(outer[Staff.Table(origin, "orders")])
        );
        Assert.Equal(3, outer[Staff.Table(origin, "orders")].Count());
    }

    [Fact]
    public void TwoConditionsOfOneTableAreAnd()
    {
        IStoredSchemaDataSet origin = Staff.Schema();
        ITable people = Staff.Table(origin, "people");
        PureQLFilteredSchemaDataSet filtered = new(
            origin,
            [
                KeyValuePair.Create(people, Staff.RedTeam),
                KeyValuePair.Create(people, Staff.Not(Staff.FlagOf("people"))),
            ]
        );

        Assert.Equal(["4|Dee|red|False"], Staff.Lines(filtered[people]));
    }

    [Fact]
    public void ProjectionReadsTheFilteredDatasetBesideAnUnfilteredOneOfTheSameSchemaName()
    {
        IStoredSchemaDataSet origin = Staff.Schema(Staff.People());
        IStoredSchemaDataSet orders = Staff.Schema(Staff.Orders());
        PureQLProjection projection = new(
            [Staff.Filtered(origin, ("people", Staff.RedTeam)), orders],
            Staff.PeopleWithOrders(JoinKind.Inner)
        );

        Assert.Equal(["Ann", "Ann", "Dee"], ResultColumn.Texts(projection, "name"));
    }
}
