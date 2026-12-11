using System.Globalization;
using Pure.RelationalSchema.ColumnType;
using Pure.RelationalSchema.Storage.Abstractions;
using Pure.RelationalSchema.Storage.PureQL.Projection.Tests.Data;
using PureQL.CSharp.Model;
using PureQL.CSharp.Model.Fields;
using PureQL.CSharp.Model.Literals;
using PureQL.CSharp.Model.ProjectionExpressions;

namespace Pure.RelationalSchema.Storage.PureQL.Projection.Tests.Semantics;

// The numeric boundaries of "Integer and decimal arithmetic" with the
// operands read from stored cells, so the values pass through the cell parse
// before the arithmetic: decimals at 28 digits, a result of magnitude 10^28
// or more, long left-to-right chains of one operator, integer extremes in
// every operator that yields an integer. Expected values are worked out with
// Python's decimal module, not with the library.
public sealed class NumericBoundaryTests
{
    private static readonly IStoredSchemaDataSet Cells = new InlineTable(
        "t",
        "c",
        ("big", new DoubleColumnType()),
        ("tiny", new DoubleColumnType()),
        ("max", new LongColumnType()),
        ("min", new LongColumnType())
    ).With(
        [
            "9999999999999999999999999999",
            "0.0000000000000000000000000001",
            "9223372036854775807",
            "-9223372036854775808",
        ]
    );

    // "a result of magnitude 10^28 or more is an error": the largest decimal
    // plus 1 fails, plus -1 and minus 1 do not.
    [Theory]
    [InlineData("add", "1", true)]
    [InlineData("add", "-1", false)]
    [InlineData("subtract", "1", false)]
    [InlineData("subtract", "-1", true)]
    [InlineData("multiply", "1", false)]
    [InlineData("multiply", "1.0000000000000000000000000001", true)]
    [InlineData("add", "0.4", false)]
    [InlineData("add", "0.5", true)]
    public void AStoredDecimalAtTheLimitOverflowsOnlyWhenTheResultIsBeyondIt(
        string operation,
        string operand,
        bool fails
    )
    {
        DecimalProjection[] operands =
        [
            new FieldDecimal("t.c", "big"),
            new LiteralDecimal(decimal.Parse(operand, CultureInfo.InvariantCulture)),
        ];
        ExprProjection expression = operation switch
        {
            "add" => new AddDecimalProjection(operands),
            "subtract" => new SubtractDecimalProjection(operands),
            _ => new MultiplyDecimalProjection(operands),
        };

        if (fails)
        {
            _ = Assert.ThrowsAny<Exception>(() => Selecting(expression).ToList());
        }
        else
        {
            Assert.NotEmpty(ResultColumn.Texts(Selecting(expression), "value"));
        }
    }

    // "Every value is m x 10^-s ... A result that needs more digits is rounded
    // half away from zero to the most decimal places that fit": the smallest
    // decimal times 0.5 is a half of the last place, which rounds away from
    // zero; times 0.4 it is below it and gives 0.
    [Theory]
    [InlineData("0.5", "0.0000000000000000000000000001")]
    [InlineData("-0.5", "-0.0000000000000000000000000001")]
    [InlineData("0.4", "0")]
    [InlineData("-0.4", "0")]
    [InlineData("1.5", "0.0000000000000000000000000002")]
    [InlineData("2.5", "0.0000000000000000000000000003")]
    [InlineData("0.05", "0")]
    public void TheSmallestStoredDecimalTimesAFractionRoundsHalfAwayFromZero(
        string factor,
        string expected
    )
    {
        Assert.Equal(
            expected,
            Value(
                new MultiplyDecimalProjection([
                    new FieldDecimal("t.c", "tiny"),
                    new LiteralDecimal(decimal.Parse(factor, CultureInfo.InvariantCulture)),
                ])
            )
        );
    }

    // "go from left to right, one operation at a time ... Each step is a
    // result of its own": ten additions of 0.1 are exactly 1, never
    // 0.9999999999999999; a quotient chain rounds at every step.
    [Fact]
    public void TenAdditionsOfATenthAreExactlyOne()
    {
        Assert.Equal(
            "1",
            Value(new AddDecimalProjection([.. Enumerable.Repeat(D("0.1"), 10)]))
        );
        Assert.Equal(
            "0.3",
            Value(new AddDecimalProjection([D("0.1"), D("0.2")]))
        );
        Assert.Equal(
            "0",
            Value(new SubtractDecimalProjection([D("0.3"), D("0.1"), D("0.2")]))
        );
    }

    // divide(1, 3) is 0.3333333333333333333333333333; times 3 it is 28 nines,
    // not 1; divide(1, 3, 3) is 28 ones; divide(1, 3, 3, 3) 0.0370370370...
    [Fact]
    public void ChainsOfDivisionAndMultiplicationRoundAtEveryStep()
    {
        Assert.Equal(
            "0.9999999999999999999999999999",
            Value(new MultiplyDecimalProjection([new DivideDecimalProjection([I(1), I(3)]), I(3)]))
        );
        Assert.Equal(
            "0.1111111111111111111111111111",
            Value(new DivideDecimalProjection([I(1), I(3), I(3)]))
        );
        Assert.Equal(
            "0.037037037037037037037037037",
            Value(new DivideDecimalProjection([I(1), I(3), I(3), I(3)]))
        );
        Assert.Equal(
            "0.6666666666666666666666666667",
            Value(new DivideDecimalProjection([I(2), I(3)]))
        );
        Assert.Equal(
            "0.3333333333333333333333333334",
            Value(new DivideDecimalProjection([I(2), I(3), I(2)]))
        );
    }

    // "Exact": no step of these additions needs rounding, so
    // a hundred additions of the smallest decimal are exactly 100 x 10^-28.
    [Fact]
    public void ManyAdditionsOfTheSmallestStoredDecimalAreExact()
    {
        Assert.Equal(
            "0.00000000000000000000000001",
            Value(
                new AddDecimalProjection([
                    .. Enumerable.Repeat<DecimalProjection>(new FieldDecimal("t.c", "tiny"), 100),
                ])
            )
        );
    }

    // "Any integer result outside that range is an error" for stored extremes
    // in every operator that yields an integer.
    [Theory]
    [InlineData("add max + 1")]
    [InlineData("subtract min - 1")]
    [InlineData("multiply max x 2")]
    [InlineData("multiply min x -1")]
    [InlineData("abs min")]
    [InlineData("integerDivide min by -1")]
    [InlineData("multiply max x max x min")]
    public void StoredIntegerExtremesFailOutsideTheRange(string example)
    {
        FieldInteger max = new("t.c", "max");
        FieldInteger min = new("t.c", "min");
        ExprProjection expression = example switch
        {
            "add max + 1" => new AddIntegerProjection([max, I(1)]),
            "subtract min - 1" => new SubtractIntegerProjection([min, I(1)]),
            "multiply max x 2" => new MultiplyIntegerProjection([max, I(2)]),
            "multiply min x -1" => new MultiplyIntegerProjection([min, I(-1)]),
            "abs min" => new AbsIntegerProjection(min),
            "integerDivide min by -1" => new IntegerDivideIntegerProjection(min, I(-1)),
            _ => new MultiplyIntegerProjection([max, max, min]),
        };

        _ = Assert.ThrowsAny<Exception>(() => Selecting(expression).ToList());
    }

    // The extremes that do fit, and the sign rules of integerDivide and
    // modulo: -2^63 = -3 x 3074457345618258602 - 2, "the sign of left".
    [Fact]
    public void StoredIntegerExtremesThatFitAreExact()
    {
        FieldInteger max = new("t.c", "max");
        FieldInteger min = new("t.c", "min");

        Assert.Equal("-1", Value(new AddIntegerProjection([max, min])));
        Assert.Equal("9223372036854775807", Value(new AddIntegerProjection([min, max, max, I(1)])));
        Assert.Equal("-3074457345618258602", Value(new IntegerDivideIntegerProjection(min, I(3))));
        Assert.Equal("-2", Value(new ModuloIntegerProjection(min, I(3))));
        Assert.Equal("-2", Value(new ModuloIntegerProjection(min, I(-3))));
        Assert.Equal("1", Value(new ModuloIntegerProjection(max, I(3))));
        Assert.Equal("0", Value(new ModuloIntegerProjection(min, I(2))));
        Assert.Equal("4611686018427387904", Value(new IntegerDivideIntegerProjection(min, I(-2))));
    }

    private static LiteralInteger I(long value)
    {
        return new LiteralInteger(value);
    }

    private static LiteralDecimal D(string text)
    {
        return new LiteralDecimal(decimal.Parse(text, CultureInfo.InvariantCulture));
    }

    private static PureQLProjection Selecting(ExprProjection expression)
    {
        return new PureQLProjection(
            [Cells],
            new MainPlainQueryWithoutPagination(
                from: new FromEntity("t.c"),
                select: [new SelectItemProjection("value", expression)]
            )
        );
    }

    private static string Value(ExprProjection expression)
    {
        return Assert.Single(ResultColumn.Texts(Selecting(expression), "value"));
    }
}
