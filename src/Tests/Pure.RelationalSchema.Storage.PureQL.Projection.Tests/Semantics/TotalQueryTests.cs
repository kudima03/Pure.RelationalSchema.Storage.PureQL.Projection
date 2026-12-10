using Pure.RelationalSchema.ColumnType;
using Pure.RelationalSchema.Storage.Abstractions;
using Pure.RelationalSchema.Storage.PureQL.Projection.Tests.Data;
using PureQL.CSharp.Model;
using PureQL.CSharp.Model.Fields;
using PureQL.CSharp.Model.Literals;
using PureQL.CSharp.Model.RowExpressions;
using PureQL.CSharp.Model.TotalExpressions;

namespace Pure.RelationalSchema.Storage.PureQL.Projection.Tests.Semantics;

// A total query (aggregate) returns exactly one row. Its aggregates run over
// every row left by where; over no rows, or only null values, count,
// countDistinct and sum are 0, concatAll is the empty string, any is false,
// all is true and every other aggregate is null. first / last return the value
// of a row even when it is null; equal values (1.0 and 1.00) are one value.
public sealed class TotalQueryTests
{
    private static readonly IStoredSchemaDataSet Mixed = new InlineTable(
        "t",
        "m",
        ("id", new LongColumnType()),
        ("v", new LongColumnType()),
        ("d", new DoubleColumnType()),
        ("s", new StringColumnType())
    ).With(["1", "3", "1.0", "b"], ["2", "", "1.00", "B"], ["3", "5", "2.5", ""], ["4", "3", "", "b"]);

    private static readonly IStoredSchemaDataSet Nulls = new InlineTable(
        "t",
        "m",
        ("id", new LongColumnType()),
        ("v", new LongColumnType()),
        ("d", new DoubleColumnType()),
        ("s", new StringColumnType())
    ).With(["1", "", "", ""], ["2", "", "", ""]);

    private static readonly FieldInteger Id = new("t.m", "id");
    private static readonly FieldIntegerNullable V = new("t.m", "v");
    private static readonly FieldDecimalNullable D = new("t.m", "d");
    private static readonly FieldStringNullable S = new("t.m", "s");

    private static PureQLProjection Total(
        IStoredSchemaDataSet table,
        BooleanRow? where,
        params (string Alias, ExprTotal Expression)[] items
    )
    {
        return new PureQLProjection(
            [table],
            new MainTotalQuery(
                from: new FromEntity("t.m"),
                where: where,
                aggregate:
                [
                    .. items.Select(item => new SelectItemTotal(
                        item.Alias,
                        item.Expression
                    )),
                ]
            )
        );
    }

    private static string One(PureQLProjection projection, string alias)
    {
        return Assert.Single(ResultColumn.Texts(projection, alias));
    }

    private static BooleanRow IdAbove(long value)
    {
        return new GreaterThanDecimalRow(Id, new LiteralInteger(value));
    }

    // countDistinct skips null, compares decimals by value (1.0 = 1.00) and
    // strings by code points, so case matters.
    [Fact]
    public void CountDistinctSkipsNullsAndComparesByValue()
    {
        PureQLProjection projection = Total(
            Mixed,
            null,
            ("v", new CountDistinctTotal(V)),
            ("d", new CountDistinctTotal(D)),
            ("s", new CountDistinctTotal(S)),
            ("rows", new CountTotal())
        );

        Assert.Equal("2", One(projection, "v"));
        Assert.Equal("2", One(projection, "d"));
        Assert.Equal("2", One(projection, "s"));
        Assert.Equal("4", One(projection, "rows"));
    }

    // Over only nulls: sum and countDistinct 0, concatAll empty, the rest null,
    // but count still counts the rows.
    [Fact]
    public void AggregatesOverOnlyNullValuesGiveTheirEmptyValues()
    {
        PureQLProjection projection = Total(
            Nulls,
            null,
            ("rows", new CountTotal()),
            ("distinct", new CountDistinctTotal(V)),
            ("sum", new SumIntegerTotal(V)),
            ("avg", new AverageDecimalNullableTotal(D)),
            ("min", new MinIntegerNullableTotal(V)),
            ("max", new MaxStringNullableTotal(S)),
            ("mode", new ModeIntegerNullableTotal(V)),
            ("median", new MedianDecimalNullableTotal(D)),
            ("variance", new VariancePopulationTotal(D)),
            ("slope", new RegressionSlopeTotal(D, D)),
            (
                "concat",
                new ConcatAllTotal(S, new LiteralString("-"), [new OrderItemRow(Id)])
            )
        );

        Assert.Equal("2", One(projection, "rows"));
        Assert.Equal("0", One(projection, "distinct"));
        Assert.Equal("0", One(projection, "sum"));
        Assert.Equal("", One(projection, "avg"));
        Assert.Equal("", One(projection, "min"));
        Assert.Equal("", One(projection, "max"));
        Assert.Equal("", One(projection, "mode"));
        Assert.Equal("", One(projection, "median"));
        Assert.Equal("", One(projection, "variance"));
        Assert.Equal("", One(projection, "slope"));
        Assert.Equal("", One(projection, "concat"));
    }

    // first / last return the selector's value in the first or last row even
    // when it is null: row 2 (id 2) has a null v.
    [Fact]
    public void FirstAndLastReturnANullValueOfTheirRow()
    {
        PureQLProjection projection = Total(
            Mixed,
            null,
            (
                "first",
                new FirstIntegerNullableTotal(V, [new OrderItemRow(Id)], IdAbove(1))
            ),
            (
                "last",
                new LastIntegerNullableTotal(
                    V,
                    [new OrderItemRow(Id)],
                    new LessThanDecimalRow(Id, new LiteralInteger(3))
                )
            ),
            ("firstOverall", new FirstIntegerNullableTotal(V, [new OrderItemRow(Id)])),
            (
                "lastDesc",
                new LastIntegerNullableTotal(V, [new OrderItemRow(Id, SortDirection.Desc)])
            )
        );

        Assert.Equal("", One(projection, "first"));
        Assert.Equal("", One(projection, "last"));
        Assert.Equal("3", One(projection, "firstOverall"));
        Assert.Equal("3", One(projection, "lastDesc"));
    }

    // mode and median of values: 1.0 and 1.00 are the same value.
    [Fact]
    public void ModeAndMedianTreatEqualDecimalsAsOneValue()
    {
        PureQLProjection projection = Total(
            Mixed,
            null,
            ("mode", new ModeDecimalNullableTotal(D)),
            ("median", new MedianDecimalNullableTotal(D)),
            ("modeV", new ModeIntegerNullableTotal(V)),
            ("medianV", new MedianDecimalNullableTotal(V))
        );

        Assert.Equal("1", One(projection, "mode"));
        Assert.Equal("1", One(projection, "median"));
        Assert.Equal("3", One(projection, "modeV"));
        Assert.Equal("3", One(projection, "medianV"));
    }

    // concatAll skips null in the order of its own orderBy; distinct lists
    // each value once at its first position.
    [Fact]
    public void ConcatAllSkipsNullsAndDistinctKeepsTheFirstPosition()
    {
        PureQLProjection projection = Total(
            Mixed,
            null,
            (
                "all",
                new ConcatAllTotal(S, new LiteralString(", "), [new OrderItemRow(Id)])
            ),
            (
                "distinct",
                new ConcatAllTotal(
                    S,
                    new LiteralString(", "),
                    [new OrderItemRow(Id)],
                    distinct: true
                )
            ),
            (
                "reversed",
                new ConcatAllTotal(
                    S,
                    new LiteralString("|"),
                    [new OrderItemRow(Id, SortDirection.Desc)]
                )
            )
        );

        Assert.Equal("b, B, b", One(projection, "all"));
        Assert.Equal("b, B", One(projection, "distinct"));
        Assert.Equal("b|B|b", One(projection, "reversed"));
    }

    // any is false and all is true over no rows (where leaves none); with a
    // null predicate value the row does not satisfy it.
    [Fact]
    public void AnyAndAllOverNoRowsAndOverNullPredicates()
    {
        PureQLProjection none = Total(
            Mixed,
            new LiteralBoolean(false),
            ("any", new AnyTotal(new LiteralBoolean(true))),
            ("all", new AllTotal(new LiteralBoolean(false))),
            ("rows", new CountTotal())
        );
        PureQLProjection some = Total(
            Mixed,
            null,
            ("any", new AnyTotal(new GreaterThanDecimalRow(V, new LiteralInteger(4)))),
            ("all", new AllTotal(new GreaterThanDecimalRow(V, new LiteralInteger(2))))
        );

        Assert.Equal("False", One(none, "any"));
        Assert.Equal("True", One(none, "all"));
        Assert.Equal("0", One(none, "rows"));
        Assert.Equal("True", One(some, "any"));
        Assert.Equal("False", One(some, "all"));
    }

    // Aggregates see only the rows left by where, and a predicate narrows
    // them further: where id > 1 leaves ids 2, 3, 4.
    [Fact]
    public void AggregatesSeeTheRowsLeftByWhereAndTheirPredicate()
    {
        PureQLProjection projection = Total(
            Mixed,
            IdAbove(1),
            ("rows", new CountTotal()),
            ("sum", new SumIntegerTotal(V)),
            (
                "sumBig",
                new SumIntegerTotal(V, new GreaterThanDecimalRow(Id, new LiteralInteger(3)))
            ),
            ("max", new MaxIntegerNullableTotal(V)),
            (
                "none",
                new MaxIntegerNullableTotal(V, new LiteralBoolean(false))
            )
        );

        Assert.Equal("3", One(projection, "rows"));
        Assert.Equal("8", One(projection, "sum"));
        Assert.Equal("3", One(projection, "sumBig"));
        Assert.Equal("5", One(projection, "max"));
        Assert.Equal("", One(projection, "none"));
    }

    // Statistics over no rows: all null, also variancePopulation (0 only for
    // one value), and for a single value the sample forms are null while the
    // population forms are 0.
    [Fact]
    public void StatisticsOverOneValueAndOverNoValue()
    {
        PureQLProjection one = Total(
            Mixed,
            new EqualDecimalRow(Id, new LiteralInteger(3)),
            ("varP", new VariancePopulationTotal(D)),
            ("varS", new VarianceSampleTotal(D)),
            ("sdP", new StandardDeviationPopulationTotal(D)),
            ("sdS", new StandardDeviationSampleTotal(D)),
            ("covP", new CovariancePopulationTotal(D, D)),
            ("covS", new CovarianceSampleTotal(D, D)),
            ("corr", new CorrelationTotal(D, D))
        );

        Assert.Equal("0", One(one, "varP"));
        Assert.Equal("", One(one, "varS"));
        Assert.Equal("0", One(one, "sdP"));
        Assert.Equal("", One(one, "sdS"));
        Assert.Equal("0", One(one, "covP"));
        Assert.Equal("", One(one, "covS"));
        Assert.Equal("", One(one, "corr"));
    }

    // percentiles: discrete picks the value number ceil(f * n) among the
    // non-null values 3, 3, 5; continuous interpolates over n - 1.
    [Theory]
    [InlineData("0", "3", "3")]
    [InlineData("0.5", "3", "3")]
    [InlineData("0.7", "5", "3.8")]
    [InlineData("1", "5", "5")]
    public void PercentilesOfThreeValuesFollowTheirPositionRules(
        string fraction,
        string discrete,
        string continuous
    )
    {
        LiteralDecimal f = new(decimal.Parse(fraction, System.Globalization.CultureInfo.InvariantCulture));
        PureQLProjection projection = Total(
            Mixed,
            null,
            ("discrete", new PercentileDiscreteIntegerNullableTotal(V, f)),
            ("continuous", new PercentileContinuousDecimalNullableTotal(V, f))
        );

        Assert.Equal(discrete, One(projection, "discrete"));
        Assert.Equal(continuous, One(projection, "continuous"));
    }
}
