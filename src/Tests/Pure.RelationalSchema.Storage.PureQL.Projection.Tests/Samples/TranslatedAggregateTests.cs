using Pure.RelationalSchema.Storage.PureQL.Projection.Tests.Data;
using PureQL.CSharp.Model;
using PureQL.CSharp.Model.Fields;
using PureQL.CSharp.Model.GroupExpressions;
using PureQL.CSharp.Model.Keys;
using PureQL.CSharp.Model.Lists;
using PureQL.CSharp.Model.Literals;
using PureQL.CSharp.Model.ProjectionExpressions;
using PureQL.CSharp.Model.RowExpressions;
using PureQL.CSharp.Model.TotalExpressions;

namespace Pure.RelationalSchema.Storage.PureQL.Projection.Tests.Samples;

// Aggregates over rows stored in PostgreSQL: the statistics of the
// specification's examples, the pairs of two columns, first, last and
// concatAll with their orders, percentiles, modes, aggregates of groups with
// nulls and of no rows, and temporal means. Each query is run over the
// tables held in memory and over the same tables stored in PostgreSQL; the
// provider either translates it (Execution is Translated) or refuses it with
// NotSupportedException, because a function of this library computes it, and
// it then runs in memory over the stored rows. Both runs must give the rows
// the specification defines. Rows are written as their cells' texts joined
// with '|' (a null is empty). Needs Docker.
[Collection(TranslatedCoverage.Name)]
public sealed class TranslatedAggregateTests(TranslatedCoverageFixtures fixtures)
{
    private const string Stats = "v.stats";

    private const string People = "v.people";

    private const string Totals = "v.totals";

    private readonly TranslatedCoverageFixtures _fixtures = fixtures;

    // ---- Statistics (Aggregate evaluation) ----

    // Over the values 1, 2, 3, 4 (the nulls of two rows skipped): the median
    // is 2.5, percentileContinuous is 3.7 for 0.9, 1 for 0 and 4 for 1,
    // percentileDiscrete is 2 for 0.5 and 4 for 0.9, the population variance
    // is 1.25 and the sample variance 1.666666666666666666666666667, and
    // the standard deviations are the roots of the exact variances.
    [Fact]
    public void StatisticsOfFourValuesAreTheOnesOfTheSpecification()
    {
        _fixtures.AssertFallsBack(
            Total(
                Stats,
                null,
                new SelectItemTotal("median", new MedianDecimalNullableTotal(V)),
                new SelectItemTotal("c9", new PercentileContinuousDecimalNullableTotal(V, new LiteralDecimal(0.9m))),
                new SelectItemTotal("c0", new PercentileContinuousDecimalNullableTotal(V, new LiteralDecimal(0m))),
                new SelectItemTotal("c1", new PercentileContinuousDecimalNullableTotal(V, new LiteralDecimal(1m))),
                new SelectItemTotal("d5", new PercentileDiscreteIntegerNullableTotal(V, new LiteralDecimal(0.5m))),
                new SelectItemTotal("d9", new PercentileDiscreteIntegerNullableTotal(V, new LiteralDecimal(0.9m))),
                new SelectItemTotal("vp", new VariancePopulationTotal(V)),
                new SelectItemTotal("vs", new VarianceSampleTotal(V)),
                new SelectItemTotal("sp", new StandardDeviationPopulationTotal(V)),
                new SelectItemTotal("ss", new StandardDeviationSampleTotal(V))
            ),
            "2.5|3.7|1|4|2|4|1.25|1.666666666666666666666666667"
                + "|1.118033988749894848204586834|1.290994448735805628393088467"
        );
    }

    // The pairs (1, 2), (2, 4), (3, 5), (4, 9): a row counts only when both
    // halves are non-null, so the rows 5 and 6 are out. covariancePopulation
    // is 2.75, covarianceSample 3.666666666666666666666666667, correlation
    // 0.9647638212377321361920414832, the slope 2.2, the intercept -0.5 and
    // the R squared 0.9307692307692307692307692308.
    [Fact]
    public void StatisticsOfPairsReadOnlyTheRowsWithBothHalves()
    {
        _fixtures.AssertFallsBack(
            Total(
                Stats,
                null,
                new SelectItemTotal("cp", new CovariancePopulationTotal(X, Y)),
                new SelectItemTotal("cs", new CovarianceSampleTotal(X, Y)),
                new SelectItemTotal("r", new CorrelationTotal(X, Y)),
                new SelectItemTotal("slope", new RegressionSlopeTotal(Y, X)),
                new SelectItemTotal("intercept", new RegressionInterceptTotal(Y, X)),
                new SelectItemTotal("r2", new RegressionRSquaredTotal(Y, X))
            ),
            "2.75|3.666666666666666666666666667|0.9647638212377321361920414832"
                + "|2.2|-0.5|0.9307692307692307692307692308"
        );
    }

    // Over no rows every statistic is null; over one value the population
    // variance is 0 and the sample variance null.
    [Fact]
    public void StatisticsOverNoRowsAreNull()
    {
        _fixtures.AssertFallsBack(
            Total(
                Stats,
                new GreaterThanDecimalRow(RowId, new LiteralInteger(100)),
                new SelectItemTotal("median", new MedianDecimalNullableTotal(V)),
                new SelectItemTotal("c", new PercentileContinuousDecimalNullableTotal(V, new LiteralDecimal(0.5m))),
                new SelectItemTotal("d", new PercentileDiscreteIntegerNullableTotal(V, new LiteralDecimal(0.5m))),
                new SelectItemTotal("vp", new VariancePopulationTotal(V)),
                new SelectItemTotal("sp", new StandardDeviationPopulationTotal(V)),
                new SelectItemTotal("cp", new CovariancePopulationTotal(X, Y)),
                new SelectItemTotal("r", new CorrelationTotal(X, Y)),
                new SelectItemTotal("slope", new RegressionSlopeTotal(Y, X)),
                new SelectItemTotal("mode", new ModeIntegerNullableTotal(V))
            ),
            "||||||||"
        );
    }

    [Fact]
    public void StatisticsOverOneValueOrOnePair()
    {
        _fixtures.AssertFallsBack(
            Total(
                Stats,
                new EqualDecimalRow(RowId, new LiteralInteger(1)),
                new SelectItemTotal("vp", new VariancePopulationTotal(V)),
                new SelectItemTotal("vs", new VarianceSampleTotal(V)),
                new SelectItemTotal("ss", new StandardDeviationSampleTotal(V)),
                new SelectItemTotal("cp", new CovariancePopulationTotal(X, Y)),
                new SelectItemTotal("cs", new CovarianceSampleTotal(X, Y)),
                new SelectItemTotal("r", new CorrelationTotal(X, Y)),
                new SelectItemTotal("slope", new RegressionSlopeTotal(Y, X)),
                new SelectItemTotal("median", new MedianDecimalNullableTotal(V))
            ),
            "0|||0||||1"
        );
    }

    // A column with the same value in every pair has no line: correlation,
    // slope and intercept are null, where x - x is 0 in every row.
    [Fact]
    public void ARegressionOnAConstantColumnIsNull()
    {
        DecimalNullableRow constant = new SubtractDecimalNullableRow([X, X]);

        _fixtures.AssertFallsBack(
            Total(
                Stats,
                null,
                new SelectItemTotal("r", new CorrelationTotal(constant, Y)),
                new SelectItemTotal("slope", new RegressionSlopeTotal(Y, constant)),
                new SelectItemTotal("intercept", new RegressionInterceptTotal(Y, constant))
            ),
            "||"
        );
    }

    // ---- first, last, concatAll, mode, percentiles ----

    // first and last pick a row by their own order, with null first
    // ascending, and return its value whether or not it is null; a predicate
    // leaves the rows without a value out.
    [Fact]
    public void FirstAndLastPickARowByTheirOrderWhetherOrNotItsValueIsNull()
    {
        _fixtures.AssertRows(
            Total(
                Stats,
                null,
                new SelectItemTotal("firstDesc", new FirstIntegerNullableTotal(V, [ById(SortDirection.Desc)])),
                new SelectItemTotal("lastDesc", new LastIntegerNullableTotal(V, [ById(SortDirection.Desc)])),
                new SelectItemTotal("lastByValue", new LastIntegerNullableTotal(V, [new OrderItemRow(V), ById(SortDirection.Asc)])),
                new SelectItemTotal("firstByValue", new FirstIntegerNullableTotal(V, [new OrderItemRow(V), ById(SortDirection.Asc)])),
                new SelectItemTotal(
                    "firstOfValues",
                    new FirstIntegerNullableTotal(
                        V,
                        [ById(SortDirection.Desc)],
                        new NotEqualDecimalRow(V, new LiteralIntegerNullable())
                    )
                )
            ),
            "|1|4||4"
        );
    }

    // concatAll sorts by its own order, skips the nulls, and with distinct
    // keeps the first of equal values: the names by id are Ann, Bob, Cy, Dee,
    // Bob (the null name of the row 4 skipped).
    [Fact]
    public void ConcatAllSkipsNullsAndKeepsTheOrderOfItsKeys()
    {
        _fixtures.AssertRows(
            Total(
                People,
                null,
                new SelectItemTotal("byId", new ConcatAllTotal(Name, new LiteralString(", "), [ById(SortDirection.Asc)])),
                new SelectItemTotal("distinct", new ConcatAllTotal(Name, new LiteralString(", "), [ById(SortDirection.Asc)], distinct: true)),
                new SelectItemTotal("byName", new ConcatAllTotal(Name, new LiteralString("/"), [new OrderItemRow(Name)])),
                new SelectItemTotal("desc", new ConcatAllTotal(Name, new LiteralString("/"), [new OrderItemRow(Name, SortDirection.Desc), ById(SortDirection.Asc)], distinct: true))
            ),
            "Ann, Bob, Cy, Dee, Bob|Ann, Bob, Cy, Dee|Ann/Bob/Bob/Cy/Dee|Dee/Cy/Bob/Ann"
        );
    }

    [Fact]
    public void ConcatAllOverNoRowsIsTheEmptyString()
    {
        _fixtures.AssertRows(
            Total(
                People,
                new GreaterThanDecimalRow(RowId, new LiteralInteger(100)),
                new SelectItemTotal("all", new ConcatAllTotal(Name, new LiteralString(", "), [ById(SortDirection.Asc)])),
                new SelectItemTotal("first", new FirstIntegerNullableTotal(Score, [ById(SortDirection.Asc)]))
            ),
            "|"
        );
    }

    // mode is the value that occurs most often, the least of several: of the
    // scores 10, 30, 20, 30, 5 it is 30; of 1 to 4, each once, 1.
    [Fact]
    public void ModeIsTheMostFrequentValueAndTheLeastOfTies()
    {
        _fixtures.AssertFallsBack(
            Total(
                People,
                null,
                new SelectItemTotal("mode", new ModeIntegerNullableTotal(Score)),
                new SelectItemTotal("tie", new ModeIntegerNullableTotal(new FieldIntegerNullable("t", "id")))
            ),
            "30|1"
        );
    }

    // percentileDiscrete is the value number ceil(fraction * n) among the n
    // non-null values: of the scores 5, 10, 20, 30, 30 the one at 0.5 is the
    // third (20), at 0 the first (5), at 0.2 the first and at 0.21 the second.
    [Fact]
    public void PercentileDiscreteIsTheValueAtTheCeilingOfFractionTimesCount()
    {
        _fixtures.AssertFallsBack(
            Total(
                People,
                null,
                new SelectItemTotal("p5", new PercentileDiscreteIntegerNullableTotal(Score, new LiteralDecimal(0.5m))),
                new SelectItemTotal("p0", new PercentileDiscreteIntegerNullableTotal(Score, new LiteralDecimal(0m))),
                new SelectItemTotal("p20", new PercentileDiscreteIntegerNullableTotal(Score, new LiteralDecimal(0.2m))),
                new SelectItemTotal("p21", new PercentileDiscreteIntegerNullableTotal(Score, new LiteralDecimal(0.21m))),
                new SelectItemTotal("p1", new PercentileDiscreteIntegerNullableTotal(Score, new LiteralDecimal(1m)))
            ),
            "20|5|5|10|30"
        );
    }

    // countDistinct counts the different non-null values.
    [Fact]
    public void CountDistinctSkipsNullsAndCountsEachValueOnce()
    {
        _fixtures.AssertRows(
            Total(
                People,
                null,
                new SelectItemTotal("scores", new CountDistinctTotal(Score)),
                new SelectItemTotal("teams", new CountDistinctTotal(new FieldStringNullable("t", "team"))),
                new SelectItemTotal("rows", new CountTotal())
            ),
            "4|2|6"
        );
    }

    // ---- Grouped aggregates ----

    // Per team, null first: the least and the greatest name skipping nulls,
    // the mean and the median of the scores skipping nulls, and the names by
    // id with nulls skipped.
    [Fact]
    public void GroupedAggregatesSkipTheNullsOfEachGroup()
    {
        _fixtures.AssertFallsBack(
            new MainGroupedQueryWithoutPagination(
                from: new FromEntity(People, "t"),
                groupBy: [new GroupKey("team", new FieldStringNullable("t", "team"))],
                select:
                [
                    new SelectItemGroup("team", new KeyStringNullable("team")),
                    new SelectItemGroup("min", new MinStringNullableGroup(Name)),
                    new SelectItemGroup("max", new MaxStringNullableGroup(Name)),
                    new SelectItemGroup("avg", new AverageDecimalNullableGroup(Score)),
                    new SelectItemGroup("median", new MedianDecimalNullableGroup(Score)),
                    new SelectItemGroup(
                        "names",
                        new ConcatAllGroup(Name, new LiteralString("/"), [ById(SortDirection.Asc)])
                    ),
                ],
                orderBy: [new OrderItemGroupColumn("team")]
            ),
            "|Dee|Dee|30|30|Dee",
            "A|Ann|Bob|7.5|7.5|Ann/Bob/Bob",
            "B|Cy|Cy|25|25|Cy"
        );
    }

    // A group whose scores are all null: the sum is 0, the count of the
    // scores 0, the mean, the least and the first value null; the rows of the
    // group still count.
    [Fact]
    public void AGroupWhoseValuesAreAllNullHasZeroSumAndNullMean()
    {
        _fixtures.AssertRows(
            new MainGroupedQueryWithoutPagination(
                from: new FromEntity(People, "t"),
                where: new EqualDecimalRow(Score, new LiteralIntegerNullable()),
                groupBy: [new GroupKey("team", new FieldStringNullable("t", "team"))],
                select:
                [
                    new SelectItemGroup("team", new KeyStringNullable("team")),
                    new SelectItemGroup("rows", new CountGroup()),
                    new SelectItemGroup("sum", new SumIntegerGroup(Score)),
                    new SelectItemGroup("avg", new AverageDecimalNullableGroup(Score)),
                    new SelectItemGroup("min", new MinIntegerNullableGroup(Score)),
                    new SelectItemGroup(
                        "first",
                        new FirstIntegerNullableGroup(Score, [ById(SortDirection.Asc)])
                    ),
                ],
                orderBy: [new OrderItemGroupColumn("team")]
            ),
            "A|1|0|||"
        );
    }

    // In a plain select an aggregate runs over all rows left by where and is
    // repeated on every row: the three people of the team A (scores 10, null
    // and 5) each show 3 rows and the greatest score 10.
    [Fact]
    public void AnAggregateOfAPlainSelectSeesTheRowsLeftByWhere()
    {
        _fixtures.AssertRows(
            new MainPlainQueryWithoutPagination(
                from: new FromEntity(People, "t"),
                where: new EqualStringRow(
                    new FieldStringNullable("t", "team"),
                    new LiteralString("A")
                ),
                select:
                [
                    new SelectItemProjection("id", RowId),
                    new SelectItemProjection("n", new CountProjection()),
                    new SelectItemProjection("max", new MaxIntegerNullableProjection(Score)),
                ],
                orderBy: [new OrderItemProjectionColumn("id")]
            ),
            "1|3|10",
            "2|3|10",
            "6|3|10"
        );
    }

    // ---- Temporal means ----

    // A mean exactly halfway between two days is the later one: the mean of
    // 2024-01-31 and 2024-02-01 is 2024-02-01, and the median of 2024-01-31
    // and 2024-02-29, 29 days apart, is 14.5 days on, so 2024-02-15.
    [Fact]
    public void AMeanBetweenTwoDaysIsTheLaterOne()
    {
        _fixtures.AssertRows(
            Total(
                Totals,
                new InDecimalRow(RowId, new ListLiteralInteger([1, 2])),
                new SelectItemTotal("avg", new AverageDateNullableTotal(Day))
            ),
            "2024-02-01"
        );
    }

    [Fact]
    public void AMedianBetweenTwoDaysIsTheLaterOne()
    {
        _fixtures.AssertFallsBack(
            Total(
                Totals,
                new InDecimalRow(RowId, new ListLiteralInteger([1, 3])),
                new SelectItemTotal("median", new MedianDateNullableTotal(Day))
            ),
            "2024-02-15"
        );
    }

    // ---- helpers ----

    private static FieldInteger RowId => new FieldInteger("t", "id");

    private static FieldIntegerNullable V => new FieldIntegerNullable("t", "v");

    private static FieldIntegerNullable X => new FieldIntegerNullable("t", "x");

    private static FieldIntegerNullable Y => new FieldIntegerNullable("t", "y");

    private static FieldIntegerNullable Score => new FieldIntegerNullable("t", "score");

    private static FieldStringNullable Name => new FieldStringNullable("t", "name");

    private static FieldDateNullable Day => new FieldDateNullable("t", "day");

    private static OrderItemRow ById(SortDirection direction)
    {
        return new OrderItemRow(RowId, direction);
    }

    private static MainTotalQuery Total(
        string entity,
        BooleanRow? where,
        params SelectItemTotal[] aggregate
    )
    {
        return new MainTotalQuery(
            from: new FromEntity(entity, "t"),
            aggregate: aggregate,
            where: where
        );
    }
}
