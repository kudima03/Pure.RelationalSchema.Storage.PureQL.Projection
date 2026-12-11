using System.Globalization;
using Pure.RelationalSchema.ColumnType;
using Pure.RelationalSchema.Storage.Abstractions;
using Pure.RelationalSchema.Storage.PureQL.Projection.Tests.Data;
using PureQL.CSharp.Model;
using PureQL.CSharp.Model.Fields;
using PureQL.CSharp.Model.Literals;
using PureQL.CSharp.Model.Parameters;
using PureQL.CSharp.Model.ProjectionExpressions;
using IParameter = Pure.RelationalSchema.Storage.PureQL.Projection.Parameters.Abstractions.Parameter.IParameter;

namespace Pure.RelationalSchema.Storage.PureQL.Projection.Tests.Semantics;

// "Implicit conversions": an integer stands wherever a decimal is expected,
// and converts exactly ("Mixed operands": an integer operand of a decimal
// operation is converted exactly; comparisons compare numeric values, so 2
// equals 2.0). The conversion is at the position, not in the declaration: an
// operator over integers is still an integer. Integers beyond 2^53 are the
// ones a binary floating point conversion would round, so they are used where
// the exactness matters. Expected values are derived from the specification.
public sealed class ImplicitConversionTests
{
    private const long Max = long.MaxValue;

    private static readonly IStoredSchemaDataSet Numbers = new InlineTable(
        "t",
        "n",
        ("big", new LongColumnType()),
        ("hole", new LongColumnType()),
        ("price", new DoubleColumnType())
    ).With(["9223372036854775807", "", "2.50"], ["9007199254740993", "7", "0.5"]);

    // "Mixed operands": the conversion is exact, so the integer 2^63 - 1 plus
    // the decimal 0.5 keeps every digit; as a double it would be 2^63.
    [Fact]
    public void AnIntegerStoredCellAddedToADecimalKeepsEveryDigit()
    {
        Assert.Equal(
            ["9223372036854775807.5", "9007199254740993.5"],
            Column(new AddDecimalProjection([Big(), D("0.5")]))
        );
    }

    // The same exactness for a literal, and for a product beyond 64 bits:
    // 9223372036854775807 x 1.5 is 13835058055282163710.5.
    [Theory]
    [InlineData("add", "9223372036854775807.5")]
    [InlineData("subtract", "9223372036854775806.5")]
    [InlineData("multiply", "13835058055282163710.5")]
    [InlineData("divide", "6148914691236517204.666666667")]
    public void AnIntegerLiteralBeyondDoublePrecisionIsConvertedExactly(
        string operation,
        string expected
    )
    {
        decimal other = operation == "divide" ? 1.5m : operation == "multiply" ? 1.5m : 0.5m;
        DecimalProjection[] operands = [new LiteralInteger(Max), new LiteralDecimal(other)];
        ExprProjection expression = operation switch
        {
            "add" => new AddDecimalProjection(operands),
            "subtract" => new SubtractDecimalProjection(operands),
            "multiply" => new MultiplyDecimalProjection(operands),
            _ => new DivideDecimalProjection(operands),
        };

        Assert.Equal(expected, Value(expression));
    }

    // "Comparisons and equal between integer and decimal compare numeric
    // values": 2^63 - 1 equals the decimal 9223372036854775807 and is below
    // 9223372036854775807.5 and above 9223372036854775806.999999999.
    [Theory]
    [InlineData("equal", "9223372036854775807", true)]
    [InlineData("equal", "9223372036854775807.5", false)]
    [InlineData("lessThan", "9223372036854775807.5", true)]
    [InlineData("lessThan", "9223372036854775807", false)]
    [InlineData("greaterThan", "9223372036854775806.999999999", true)]
    [InlineData("greaterThan", "9223372036854775807", false)]
    [InlineData("greaterThanOrEqual", "9223372036854775807", true)]
    [InlineData("lessThanOrEqual", "9223372036854775806.999999999", false)]
    [InlineData("notEqual", "9223372036854775807.000000001", true)]
    public void ComparingAnIntegerWithADecimalComparesTheExactValues(
        string comparison,
        string decimalText,
        bool expected
    )
    {
        LiteralInteger left = new(Max);
        LiteralDecimal right = new(decimal.Parse(decimalText, CultureInfo.InvariantCulture));
        ExprProjection expression = comparison switch
        {
            "equal" => new EqualDecimalProjection(left, right),
            "lessThan" => new LessThanDecimalProjection(left, right),
            "greaterThan" => new GreaterThanDecimalProjection(left, right),
            "greaterThanOrEqual" => new GreaterThanOrEqualDecimalProjection(left, right),
            "lessThanOrEqual" => new LessThanOrEqualDecimalProjection(left, right),
            _ => new NotEqualDecimalProjection(left, right),
        };

        Assert.Equal(expected ? "True" : "False", Value(expression));
    }

    // The same, with the integer read from a stored cell: 2^53 + 1 is not a
    // double, so it differs from the decimal 2^53 although both round to it.
    [Fact]
    public void AnIntegerCellBeyondDoublePrecisionIsNotEqualToTheNeighbouringDecimal()
    {
        Assert.Equal(
            ["False", "False"],
            Column(new EqualDecimalProjection(Big(), D("9007199254740992")))
        );
        Assert.Equal(
            ["False", "True"],
            Column(new EqualDecimalProjection(Big(), D("9007199254740993.0")))
        );
    }

    // "if": the branches meet in a decimal, so a branch that is an integer is
    // written as the decimal it is, and the column is a decimal column.
    [Theory]
    [InlineData(true, "1")]
    [InlineData(false, "2.5")]
    public void AnIntegerBranchOfAnIfWithADecimalBranchIsADecimal(bool taken, string expected)
    {
        IfDecimalProjection expression = new(
            new LiteralInteger(1),
            D("2.5"),
            new EqualDecimalProjection(new LiteralInteger(taken ? 1 : 2), new LiteralInteger(1))
        );

        Assert.Equal(expected, Value(expression));
        Assert.Equal("decimal", ColumnType(expression));
    }

    // "coalesce" of an integer operand and a decimal operand: the first
    // non-null operand, converted; a null one is skipped.
    [Fact]
    public void CoalesceOfANullableIntegerCellAndADecimalTakesTheFirstNonNull()
    {
        CoalesceDecimalProjection expression = new([
            new FieldIntegerNullable("t.n", "hole"),
            new LiteralDecimal(0.25m),
        ]);

        Assert.Equal(["0.25", "7"], Column(expression));
        Assert.Equal("decimal", ColumnType(expression));
    }

    // "greatest" and "least" over integers and decimals are decimal ("Numbers":
    // integer only when every operand is integer), exact beyond double.
    [Theory]
    [InlineData("greatest", "9223372036854775807.5")]
    [InlineData("least", "9223372036854775807")]
    public void GreatestAndLeastOfAnIntegerAndADecimalCompareExactly(
        string name,
        string expected
    )
    {
        DecimalProjection[] operands = [new LiteralInteger(Max), D("9223372036854775807.5")];
        ExprProjection expression = name == "greatest"
            ? new GreatestDecimalProjection(operands)
            : new LeastDecimalProjection(operands);

        Assert.Equal(expected, Value(expression));
        Assert.Equal("decimal", ColumnType(expression));
    }

    // "Numbers": add, subtract, multiply of integers are integers; one decimal
    // operand makes the whole operation a decimal; divide is always a decimal.
    [Fact]
    public void OperatorsOverIntegersKeepTheIntegerColumnAndOneDecimalChangesIt()
    {
        Assert.Equal("long", ColumnType(new AddIntegerProjection([I(1), I(2)])));
        Assert.Equal("long", ColumnType(new MultiplyIntegerProjection([I(1), I(2)])));
        Assert.Equal("decimal", ColumnType(new AddDecimalProjection([I(1), D("2")])));
        Assert.Equal("decimal", ColumnType(new AddDecimalProjection([D("1"), I(2)])));
        Assert.Equal("decimal", ColumnType(new DivideDecimalProjection([I(4), I(2)])));
        Assert.Equal("2", Value(new DivideDecimalProjection([I(4), I(2)])));
    }

    // "Declared types": an integer operator stands where a decimal is expected
    // as a field would, so a nested integer sum is a decimal operand whose
    // value is the integer sum, with no rounding in between.
    [Fact]
    public void AnIntegerOperatorStandsWhereADecimalIsExpected()
    {
        AddDecimalProjection expression = new([
            new AddIntegerProjection([I(Max), I(-1)]),
            D("0.25"),
        ]);

        Assert.Equal("9223372036854775806.25", Value(expression));
    }

    // "Implicit conversions": the integer overflow check belongs to the
    // integer operation; a decimal one widens only the steps it takes part in.
    [Fact]
    public void AnIntegerSumBeyondSixtyFourBitsStillFailsInADecimalPosition()
    {
        PureQLProjection projection = Selecting(
            new AddDecimalProjection([
                new AddIntegerProjection([I(Max), I(1)]),
                D("0.25"),
            ])
        );

        _ = Assert.ThrowsAny<Exception>(() => projection.ToList());
    }

    // "Parameters": an integer value binds a decimal parameter ("an integer
    // binds a decimal"), converted exactly, and the column is a decimal.
    [Theory]
    [InlineData("9223372036854775807", "9223372036854775807.5")]
    [InlineData("-9223372036854775808", "-9223372036854775807.5")]
    [InlineData("0", "0.5")]
    public void AnIntegerValueBoundToADecimalParameterIsConvertedExactly(
        string text,
        string expected
    )
    {
        PureQLProjection projection = new(
            [Numbers],
            new MainPlainQueryWithoutPagination(
                from: new FromEntity("t.n"),
                select:
                [
                    new SelectItemProjection(
                        "value",
                        new AddDecimalProjection([new ParamDecimal("p"), D("0.5")])
                    ),
                ],
                where: null
            ),
            new Dictionary<string, IParameter>
            {
                ["p"] = new TextParameter("integer", text),
            }
        );

        Assert.Equal(expected, ResultColumn.Texts(projection, "value")[0]);
    }

    // "Implicit conversions": T converts to T nullable, so a non-null integer
    // and a null decimal meet in a nullable decimal, and a null operand makes
    // an arithmetic result null.
    [Fact]
    public void AnIntegerOperandAndANullDecimalGiveANullDecimal()
    {
        AddDecimalNullableProjection expression = new([I(1), new LiteralDecimalNullable()]);

        Assert.Equal("", Value(expression));
        Assert.Equal("decimal", ColumnType(expression));
    }

    // "abs", "round" with digits keep the type of the operand: an integer
    // stays an integer, written without a fraction.
    [Fact]
    public void AbsAndRoundOfAnIntegerKeepTheIntegerColumn()
    {
        Assert.Equal("long", ColumnType(new AbsIntegerProjection(I(-5))));
        Assert.Equal("5", Value(new AbsIntegerProjection(I(-5))));
        Assert.Equal("long", ColumnType(new RoundWithDigitsIntegerProjection(I(1250), I(-2))));
        Assert.Equal("1300", Value(new RoundWithDigitsIntegerProjection(I(1250), I(-2))));
    }

    private static FieldInteger Big()
    {
        return new FieldInteger("t.n", "big");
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
            [Numbers],
            new MainPlainQueryWithoutPagination(
                from: new FromEntity("t.n"),
                select: [new SelectItemProjection("value", expression)]
            )
        );
    }

    private static IReadOnlyList<string> Column(ExprProjection expression)
    {
        return ResultColumn.Texts(Selecting(expression), "value");
    }

    private static string Value(ExprProjection expression)
    {
        return Column(expression)[0];
    }

    private static string ColumnType(ExprProjection expression)
    {
        return Assert
            .Single(Selecting(expression).TableSchema.Columns)
            .Type.Name.TextValue;
    }
}
