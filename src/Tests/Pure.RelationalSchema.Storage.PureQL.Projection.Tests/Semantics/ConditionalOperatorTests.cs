using Pure.RelationalSchema.ColumnType;
using Pure.RelationalSchema.Storage.Abstractions;
using Pure.RelationalSchema.Storage.PureQL.Projection.Tests.Data;
using PureQL.CSharp.Model;
using PureQL.CSharp.Model.Fields;
using PureQL.CSharp.Model.Literals;
using PureQL.CSharp.Model.ProjectionExpressions;

namespace Pure.RelationalSchema.Storage.PureQL.Projection.Tests.Semantics;

// if, coalesce, greatest, least and nullIfEqual over stored values of every
// type ("Conditional and null handling", "Evaluation", "Null semantics"):
// greatest and least are lifted and compare by the order of the type,
// nullIfEqual compares with equal, coalesce stops at the first non-null
// operand and if takes one branch.
public sealed class ConditionalOperatorTests
{
    private const string V = "t.v";

    // One row. Columns come in pairs where the first value is the smaller by
    // the order of its type, except where noted: the strings "B" and "a"
    // (code point 66 and 97), the booleans false and true, a datetime that is
    // written later (12:00+02:00) but is the earlier instant (10:00Z), and
    // uuids that a signed comparison of their parts would turn around. The
    // columns nul_* hold NULL.
    private static readonly IStoredSchemaDataSet Values = new InlineTable(
        "t",
        "v",
        ("i1", new LongColumnType()),
        ("i2", new LongColumnType()),
        ("d1", new DoubleColumnType()),
        ("zero", new DoubleColumnType()),
        ("s1", new StringColumnType()),
        ("s2", new StringColumnType()),
        ("b1", new BoolColumnType()),
        ("b2", new BoolColumnType()),
        ("day1", new DateColumnType()),
        ("day2", new DateColumnType()),
        ("tm1", new TimeColumnType()),
        ("tm2", new TimeColumnType()),
        ("at1", new DateTimeColumnType()),
        ("at2", new DateTimeColumnType()),
        ("u1", new UuidColumnType()),
        ("u2", new UuidColumnType()),
        ("nul_i", new LongColumnType()),
        ("nul_s", new StringColumnType())
    ).With(
        [
            "7",
            "-2",
            "2.5",
            "0.0",
            "B",
            "a",
            "false",
            "true",
            "2024-02-28",
            "2024-03-01",
            "09:59:59.999999",
            "10:00:00",
            "2024-03-10T12:00:00+02:00",
            "2024-03-10T10:30:00Z",
            "7fffffff-ffff-ffff-ffff-ffffffffffff",
            "80000000-0000-0000-0000-000000000000",
            "",
            "",
        ]
    );

    // "greatest and least ... yield the largest or the smallest by the order
    // of their type": every type, the operands in both orders.
    [Theory]
    [InlineData("integer", false, "7")]
    [InlineData("integer", true, "-2")]
    [InlineData("string", false, "a")]
    [InlineData("string", true, "B")]
    [InlineData("boolean", false, "True")]
    [InlineData("boolean", true, "False")]
    [InlineData("date", false, "2024-03-01")]
    [InlineData("date", true, "2024-02-28")]
    [InlineData("time", false, "10:00:00")]
    [InlineData("time", true, "09:59:59.999999")]
    [InlineData("datetime", false, "2024-03-10T10:30:00Z")]
    [InlineData("datetime", true, "2024-03-10T10:00:00Z")]
    [InlineData("uuid", false, "80000000-0000-0000-0000-000000000000")]
    [InlineData("uuid", true, "7fffffff-ffff-ffff-ffff-ffffffffffff")]
    public void GreatestAndLeastPickByTheOrderOfTheType(
        string type,
        bool least,
        string expected
    )
    {
        Assert.Equal(expected, One(Pick(type, least, false)));
        Assert.Equal(expected, One(Pick(type, least, true)));
    }

    // "with a decimal operand the result is a decimal whichever operand it
    // comes from": the integer 7 is the greatest, the decimal 2.5 the least.
    [Fact]
    public void GreatestAndLeastOfAnIntegerAndADecimalCompareByValue()
    {
        Assert.Equal(
            "7",
            One(
                new GreatestDecimalProjection(
                    [new FieldInteger(V, "i1"), new FieldDecimal(V, "d1")]
                )
            )
        );
        Assert.Equal(
            "2.5",
            One(
                new LeastDecimalProjection(
                    [new FieldInteger(V, "i1"), new FieldDecimal(V, "d1")]
                )
            )
        );
    }

    // "Operands that are equal are the same value": 2.50 against 2.5.
    [Fact]
    public void GreatestOfEqualDecimalsOfOtherScalesIsTheSameValue()
    {
        Assert.Equal(
            "2.5",
            One(
                new GreatestDecimalProjection(
                    [new FieldDecimal(V, "d1"), new LiteralDecimal(2.50m)]
                )
            )
        );
    }

    // "or null when any operand is null": greatest and least do not skip it.
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void GreatestAndLeastAreNullWhenAnOperandIsNull(bool least)
    {
        IntegerNullableProjection[] operands =
        [
            new FieldInteger(V, "i1"),
            new FieldIntegerNullable(V, "nul_i"),
            new FieldInteger(V, "i2"),
        ];

        Assert.Equal(
            "",
            One(
                least
                    ? new LeastIntegerNullableProjection(operands)
                    : new GreatestIntegerNullableProjection(operands)
            )
        );
    }

    // coalesce gives a null operand a default, so greatest then compares it.
    [Fact]
    public void GreatestOverCoalescedNullUsesTheDefault()
    {
        Assert.Equal(
            "100",
            One(
                new GreatestIntegerProjection(
                    [
                        new CoalesceIntegerProjection(
                            [new FieldIntegerNullable(V, "nul_i"), new LiteralInteger(100)]
                        ),
                        new FieldInteger(V, "i1"),
                    ]
                )
            )
        );
    }

    // Strings compare code point by code point: U+10000 is above U+FFFD
    // although its first UTF-16 unit is below.
    [Fact]
    public void GreatestOfStringsComparesCodePoints()
    {
        Assert.Equal(
            "\U00010000",
            One(
                new GreatestStringProjection(
                    [new LiteralString("�"), new LiteralString("\U00010000")]
                )
            )
        );
        Assert.Equal(
            "�",
            One(
                new LeastStringProjection(
                    [new LiteralString("\U00010000"), new LiteralString("�")]
                )
            )
        );
    }

    // "nullIfEqual(x, 0) is null for every zero, integer or decimal".
    [Fact]
    public void NullIfEqualOfADecimalZeroAndAnIntegerZeroIsNull()
    {
        Assert.Equal(
            "",
            One(
                new NullIfEqualDecimalNullableProjection(
                    new FieldDecimal(V, "zero"),
                    new LiteralInteger(0)
                )
            )
        );
        Assert.Equal(
            "",
            One(
                new NullIfEqualIntegerNullableProjection(
                    new FieldInteger(V, "i1"),
                    new LiteralDecimal(7.000m)
                )
            )
        );
    }

    // The left operand is returned as it is: an integer next to a decimal.
    [Fact]
    public void NullIfEqualReturnsTheLeftOperandWhenTheyDiffer()
    {
        Assert.Equal(
            "7",
            One(
                new NullIfEqualIntegerNullableProjection(
                    new FieldInteger(V, "i1"),
                    new LiteralDecimal(7.5m)
                )
            )
        );
    }

    // "A null left gives null, and a null right leaves left as it is."
    [Fact]
    public void NullIfEqualWithANullOperand()
    {
        Assert.Equal(
            "",
            One(
                new NullIfEqualStringNullableProjection(
                    new FieldStringNullable(V, "nul_s"),
                    new LiteralString("x")
                )
            )
        );
        Assert.Equal(
            "B",
            One(
                new NullIfEqualStringNullableProjection(
                    new FieldStringNullable(V, "s1"),
                    new FieldStringNullable(V, "nul_s")
                )
            )
        );
        Assert.Equal(
            "",
            One(
                new NullIfEqualStringNullableProjection(
                    new FieldStringNullable(V, "nul_s"),
                    new FieldStringNullable(V, "nul_s")
                )
            )
        );
    }

    // Strings are equal only code point by code point: "B" is not "b".
    [Fact]
    public void NullIfEqualOfStringsIsCaseSensitive()
    {
        Assert.Equal(
            "B",
            One(
                new NullIfEqualStringNullableProjection(
                    new FieldStringNullable(V, "s1"),
                    new LiteralString("b")
                )
            )
        );
        Assert.Equal(
            "",
            One(
                new NullIfEqualStringNullableProjection(
                    new FieldStringNullable(V, "s1"),
                    new LiteralString("B")
                )
            )
        );
    }

    // equal compares datetimes by instant: 12:00+02:00 is 10:00Z.
    [Fact]
    public void NullIfEqualOfDatetimesComparesInstants()
    {
        Assert.Equal(
            "",
            One(
                new NullIfEqualDatetimeNullableProjection(
                    new FieldDatetimeNullable(V, "at1"),
                    new LiteralDatetime(
                        new DateTimeOffset(2024, 3, 10, 10, 0, 0, TimeSpan.Zero)
                    )
                )
            )
        );
    }

    // if takes the branch of its condition; its value may be null.
    [Theory]
    [InlineData(true, "7")]
    [InlineData(false, "")]
    public void IfWithANullBranchReturnsTheBranchTaken(bool condition, string expected)
    {
        Assert.Equal(
            expected,
            One(
                new IfIntegerNullableProjection(
                    new FieldInteger(V, "i1"),
                    new FieldIntegerNullable(V, "nul_i"),
                    new GreaterThanDecimalProjection(
                        new FieldInteger(V, condition ? "i1" : "i2"),
                        new FieldInteger(V, condition ? "i2" : "i1")
                    )
                )
            )
        );
    }

    // "decimal if either branch is": the integer branch is a decimal too.
    [Fact]
    public void IfOverAnIntegerAndADecimalBranchIsADecimal()
    {
        Assert.Equal(
            "2.5",
            One(
                new IfDecimalProjection(
                    new FieldInteger(V, "i1"),
                    new FieldDecimal(V, "d1"),
                    new LessThanDecimalProjection(
                        new FieldInteger(V, "i1"),
                        new FieldInteger(V, "i2")
                    )
                )
            )
        );
        Assert.Equal(
            "7",
            One(
                new IfDecimalProjection(
                    new FieldInteger(V, "i1"),
                    new FieldDecimal(V, "d1"),
                    new GreaterThanDecimalProjection(
                        new FieldInteger(V, "i1"),
                        new FieldInteger(V, "i2")
                    )
                )
            )
        );
    }

    // coalesce gives its first non-null operand, in order.
    [Fact]
    public void CoalesceGivesTheFirstNonNullOperand()
    {
        Assert.Equal(
            "B",
            One(
                new CoalesceStringProjection(
                    [
                        new FieldStringNullable(V, "nul_s"),
                        new FieldStringNullable(V, "s1"),
                        new FieldStringNullable(V, "s2"),
                    ]
                )
            )
        );
    }

    // The empty string is a value, not null, so coalesce stops at it.
    [Fact]
    public void CoalesceStopsAtTheEmptyString()
    {
        Assert.Equal(
            "",
            One(
                new CoalesceStringProjection(
                    [
                        new FieldStringNullable(V, "nul_s"),
                        new LiteralString(""),
                        new FieldStringNullable(V, "s2"),
                    ]
                )
            )
        );
        Assert.Equal(
            "False",
            One(
                new EqualStringProjection(
                    new CoalesceStringProjection(
                        [
                            new FieldStringNullable(V, "nul_s"),
                            new LiteralString(""),
                        ]
                    ),
                    new LiteralStringNullable()
                )
            )
        );
    }

    // coalesce is nullable only when every operand is null.
    [Fact]
    public void CoalesceOfOnlyNullsIsNull()
    {
        Assert.Equal(
            "",
            One(
                new CoalesceIntegerNullableProjection(
                    [
                        new FieldIntegerNullable(V, "nul_i"),
                        new FieldIntegerNullable(V, "nul_i"),
                    ]
                )
            )
        );
    }

    // "decimal if any operand is": a decimal operand after a null integer.
    [Fact]
    public void CoalesceOfANullIntegerAndADecimalIsADecimal()
    {
        Assert.Equal(
            "2.5",
            One(
                new CoalesceDecimalProjection(
                    [new FieldIntegerNullable(V, "nul_i"), new FieldDecimal(V, "d1")]
                )
            )
        );
    }

    private static ExprProjection Pick(string type, bool least, bool reversed)
    {
        (string First, string Second) names = type switch
        {
            "integer" => ("i1", "i2"),
            "string" => ("s1", "s2"),
            "boolean" => ("b1", "b2"),
            "date" => ("day1", "day2"),
            "time" => ("tm1", "tm2"),
            "datetime" => ("at1", "at2"),
            "uuid" => ("u1", "u2"),
            _ => throw new ArgumentException(type),
        };
        (string, string) order = reversed ? (names.Second, names.First) : names;
        (string a, string b) = order;
        return (type, least) switch
        {
            ("integer", false) => new GreatestIntegerProjection(
                [new FieldInteger(V, a), new FieldInteger(V, b)]
            ),
            ("integer", true) => new LeastIntegerProjection(
                [new FieldInteger(V, a), new FieldInteger(V, b)]
            ),
            ("string", false) => new GreatestStringProjection(
                [new FieldString(V, a), new FieldString(V, b)]
            ),
            ("string", true) => new LeastStringProjection(
                [new FieldString(V, a), new FieldString(V, b)]
            ),
            ("boolean", false) => new GreatestBooleanProjection(
                [new FieldBoolean(V, a), new FieldBoolean(V, b)]
            ),
            ("boolean", true) => new LeastBooleanProjection(
                [new FieldBoolean(V, a), new FieldBoolean(V, b)]
            ),
            ("date", false) => new GreatestDateProjection(
                [new FieldDate(V, a), new FieldDate(V, b)]
            ),
            ("date", true) => new LeastDateProjection(
                [new FieldDate(V, a), new FieldDate(V, b)]
            ),
            ("time", false) => new GreatestTimeProjection(
                [new FieldTime(V, a), new FieldTime(V, b)]
            ),
            ("time", true) => new LeastTimeProjection(
                [new FieldTime(V, a), new FieldTime(V, b)]
            ),
            ("datetime", false) => new GreatestDatetimeProjection(
                [new FieldDatetime(V, a), new FieldDatetime(V, b)]
            ),
            ("datetime", true) => new LeastDatetimeProjection(
                [new FieldDatetime(V, a), new FieldDatetime(V, b)]
            ),
            ("uuid", false) => new GreatestUuidProjection(
                [new FieldUuid(V, a), new FieldUuid(V, b)]
            ),
            ("uuid", true) => new LeastUuidProjection(
                [new FieldUuid(V, a), new FieldUuid(V, b)]
            ),
            _ => throw new ArgumentException(type),
        };
    }

    private static string One(ExprProjection expression)
    {
        PureQLProjection projection = new(
            [Values],
            new MainPlainQueryWithoutPagination(
                from: new FromEntity(V),
                select: [new SelectItemProjection("v", expression)]
            )
        );

        return Assert.Single(ResultColumn.Texts(projection, "v"));
    }
}
