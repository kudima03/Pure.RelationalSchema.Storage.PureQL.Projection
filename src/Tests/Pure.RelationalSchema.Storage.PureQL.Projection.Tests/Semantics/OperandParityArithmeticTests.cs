using Pure.RelationalSchema.Storage.PureQL.Projection.Tests.Data;
using PureQL.CSharp.Model;
using static Pure.RelationalSchema.Storage.PureQL.Projection.Tests.Data.ParityCase;

namespace Pure.RelationalSchema.Storage.PureQL.Projection.Tests.Semantics;

// A numeric operator gives the value the specification defines for its
// operands wherever they come from: literals (folded when the projection is
// built), stored cells read through fields declared non-null or nullable,
// bound parameters declared non-null or nullable, and a literal or a
// parameter next to a field (ParityCase.Forms). Each case is selected by a
// plain query in every form; the expected values are those of "Integer and
// decimal arithmetic", worked out by hand or with Python's decimal.
public sealed class OperandParityArithmeticTests
{
    private const string Max = "9223372036854775807";

    private static readonly Dictionary<string, ParityCase> Cases = new()
    {
        ["add to the largest integer"] = new(
            "integer",
            Max,
            Op("AddInteger", ("values", new[] { V(0), V(1) })),
            ("integer", "9223372036854775806"),
            ("integer", "1")
        ),
        ["subtract a decimal from an integer"] = new(
            "decimal",
            "0.1",
            Op("SubtractDecimal", ("values", new[] { V(0), V(1) })),
            ("integer", "1"),
            ("decimal", "0.9")
        ),
        ["multiply to 29 places"] = new(
            "decimal",
            "0.1",
            Op("MultiplyDecimal", ("values", new[] { V(0), V(1) })),
            ("decimal", "0.3333333333333333333333333333"),
            ("decimal", "0.3")
        ),
        ["divide 1 by 7"] = new(
            "decimal",
            "0.1428571428571428571428571429",
            Op("DivideDecimal", ("values", new[] { V(0), V(1) })),
            ("integer", "1"),
            ("integer", "7")
        ),
        ["divide 20 by 3"] = new(
            "decimal",
            "6.666666666666666666666666667",
            Op("DivideDecimal", ("values", new[] { V(0), V(1) })),
            ("integer", "20"),
            ("integer", "3")
        ),
        ["multiply a rounded quotient"] = new(
            "decimal",
            "2",
            Op(
                "MultiplyDecimal",
                (
                    "values",
                    new[] { Op("DivideDecimal", ("values", new[] { V(0), V(1) })), V(1) }
                )
            ),
            ("integer", "2"),
            ("integer", "3")
        ),
        ["integerDivide 19.95 by 0.05"] = new(
            "integer",
            "399",
            Op("IntegerDivideInteger", ("left", V(0)), ("right", V(1))),
            ("decimal", "19.95"),
            ("decimal", "0.05")
        ),
        ["modulo of 3 by a little over 1"] = new(
            "decimal",
            "0.999999999999999999999999998",
            Op("ModuloDecimal", ("left", V(0)), ("right", V(1))),
            ("integer", "3"),
            ("decimal", "1.000000000000000000000000001")
        ),
        ["modulo by a negative number"] = new(
            "decimal",
            "1.5",
            Op("ModuloDecimal", ("left", V(0)), ("right", V(1))),
            ("decimal", "7.5"),
            ("integer", "-2")
        ),
        ["floor of -2.5"] = new(
            "integer",
            "-3",
            Op("FloorInteger", ("operand", V(0))),
            ("decimal", "-2.5")
        ),
        ["ceiling of -2.5"] = new(
            "integer",
            "-2",
            Op("CeilingInteger", ("operand", V(0))),
            ("decimal", "-2.5")
        ),
        ["round -2.5"] = new(
            "integer",
            "-3",
            Op("RoundWithoutDigitsInteger", ("operand", V(0))),
            ("decimal", "-2.5")
        ),
        ["round -2.5 half to even"] = new(
            "integer",
            "-2",
            Op(
                "RoundWithoutDigitsInteger",
                ("operand", V(0)),
                ("mode", RoundingMode.HalfEven)
            ),
            ("decimal", "-2.5")
        ),
        ["truncate -2.7"] = new(
            "integer",
            "-2",
            Op("TruncateWithoutDigitsInteger", ("operand", V(0))),
            ("decimal", "-2.7")
        ),
        ["round a decimal to hundreds"] = new(
            "decimal",
            "1200",
            Op("RoundDecimal", ("operand", V(0)), ("digits", V(1))),
            ("decimal", "1234.5"),
            ("integer", "-2")
        ),
        ["round a decimal to two places half to even"] = new(
            "decimal",
            "2.36",
            Op(
                "RoundDecimal",
                ("operand", V(0)),
                ("digits", V(1)),
                ("mode", RoundingMode.HalfEven)
            ),
            ("decimal", "2.355"),
            ("integer", "2")
        ),
        ["round a negative integer to hundreds"] = new(
            "integer",
            "-1300",
            Op("RoundWithDigitsInteger", ("operand", V(0)), ("digits", V(1))),
            ("integer", "-1250"),
            ("integer", "-2")
        ),
        ["round an integer to hundreds half to even"] = new(
            "integer",
            "1200",
            Op(
                "RoundWithDigitsInteger",
                ("operand", V(0)),
                ("digits", V(1)),
                ("mode", RoundingMode.HalfEven)
            ),
            ("integer", "1250"),
            ("integer", "-2")
        ),
        ["truncate to two places"] = new(
            "decimal",
            "1234.56",
            Op("TruncateDecimal", ("operand", V(0)), ("digits", V(1))),
            ("decimal", "1234.567"),
            ("integer", "2")
        ),
        ["abs of a decimal"] = new(
            "decimal",
            "2.5",
            Op("AbsDecimal", ("operand", V(0))),
            ("decimal", "-2.5")
        ),
        ["sign of a decimal"] = new(
            "integer",
            "-1",
            Op("SignInteger", ("operand", V(0))),
            ("decimal", "-0.5")
        ),
        ["power to a negative exponent"] = new(
            "decimal",
            "0.25",
            Op("PowerDecimal", ("operand", V(0)), ("exponent", V(1))),
            ("integer", "2"),
            ("integer", "-2")
        ),
        ["power of a decimal"] = new(
            "decimal",
            "1.62889462677744140625",
            Op("PowerDecimal", ("operand", V(0)), ("exponent", V(1))),
            ("decimal", "1.05"),
            ("integer", "10")
        ),
        ["sqrt of 2"] = new(
            "decimal",
            "1.414213562373095048801688724",
            Op("SqrtDecimal", ("operand", V(0))),
            ("integer", "2")
        ),
        ["exp of 64"] = new(
            "decimal",
            "6235149080811616882909238709",
            Op("ExpDecimal", ("operand", V(0))),
            ("integer", "64")
        ),
        ["ln of 2"] = new(
            "decimal",
            "0.6931471805599453094172321215",
            Op("LnDecimal", ("operand", V(0))),
            ("integer", "2")
        ),
        ["log of 8 to base 2"] = new(
            "decimal",
            "3",
            Op("LogDecimal", ("operand", V(0)), ("base", V(1))),
            ("integer", "8"),
            ("integer", "2")
        ),
        ["atan2 in the second quadrant"] = new(
            "decimal",
            "2.356194490192344928846982537",
            Op("Atan2Decimal", ("y", V(0)), ("x", V(1))),
            ("integer", "1"),
            ("integer", "-1")
        ),
        ["cos of pi"] = new(
            "decimal",
            "-1",
            Op("CosDecimal", ("operand", V(0))),
            ("decimal", "3.141592653589793238462643383")
        ),
        ["asin of a half"] = new(
            "decimal",
            "0.5235987755982988730771072305",
            Op("AsinDecimal", ("operand", V(0))),
            ("decimal", "0.5")
        ),
        ["pi"] = new("decimal", "3.141592653589793238462643383", Named("Pi", false)),
        ["add to null"] = new(
            "integer",
            Null,
            Op("AddInteger", ("values", new[] { V(0), V(1) })),
            ("integer", "1"),
            ("integer", null)
        ),
        ["divide null by zero"] = new(
            "decimal",
            Null,
            Op("DivideDecimal", ("values", new[] { V(0), V(1) })),
            ("decimal", null),
            ("integer", "0")
        ),
        ["round to null digits"] = new(
            "decimal",
            Null,
            Op("RoundDecimal", ("operand", V(0)), ("digits", V(1))),
            ("decimal", "2.5"),
            ("integer", null)
        ),
        ["power of null"] = new(
            "decimal",
            Null,
            Op("PowerDecimal", ("operand", V(0)), ("exponent", V(1))),
            ("decimal", null),
            ("integer", "2")
        ),
    };

    // "integer is a signed 64-bit integer", "an integer operand of a decimal
    // operation is converted exactly", and a decimal result "that needs more
    // digits is rounded half away from zero to the most decimal places that
    // fit": 0.3333333333333333333333333333 x 0.3 has 29 places and rounds to
    // 0.1, 20 / 3 keeps 27 places next to its whole digit, and 2 / 3 x 3 is
    // 0.6666666666666666666666666667 x 3 = 2.0000000000000000000000000001,
    // which rounds to 2.
    [Theory]
    [InlineData("add to the largest integer")]
    [InlineData("subtract a decimal from an integer")]
    [InlineData("multiply to 29 places")]
    [InlineData("divide 1 by 7")]
    [InlineData("divide 20 by 3")]
    [InlineData("multiply a rounded quotient")]
    public void SumsProductsAndQuotientsAreTheSameInEveryForm(string name)
    {
        Cases[name].CheckForms(typeof(OperandParityArithmeticTests), name);
    }

    // "integerDivide is the exact quotient truncated toward zero, and modulo
    // is what is left, which takes the sign of left": the rows of the
    // specification's table (the last with a divisor of 28 digits, the most a
    // decimal holds: 3 - 2 x 1.000000000000000000000000001), and 7.5 modulo
    // -2, which is 7.5 - (-2 x -3).
    [Theory]
    [InlineData("integerDivide 19.95 by 0.05")]
    [InlineData("modulo of 3 by a little over 1")]
    [InlineData("modulo by a negative number")]
    public void QuotientsAndRemaindersOfDecimalsAreTheSameInEveryForm(string name)
    {
        Cases[name].CheckForms(typeof(OperandParityArithmeticTests), name);
    }

    // "floor and ceiling round toward -inf and +inf. round rounds half away
    // from zero", halfEven "to the neighbour whose last kept digit is even",
    // truncate "toward zero"; with digits they keep the type of the operand,
    // and "a negative digits rounds to tens, hundreds and so on". The digits
    // are an operand too: a literal, a cell or a parameter.
    [Theory]
    [InlineData("floor of -2.5")]
    [InlineData("ceiling of -2.5")]
    [InlineData("round -2.5")]
    [InlineData("round -2.5 half to even")]
    [InlineData("truncate -2.7")]
    [InlineData("round a decimal to hundreds")]
    [InlineData("round a decimal to two places half to even")]
    [InlineData("round a negative integer to hundreds")]
    [InlineData("round an integer to hundreds half to even")]
    [InlineData("truncate to two places")]
    [InlineData("abs of a decimal")]
    [InlineData("sign of a decimal")]
    public void RoundingIsTheSameInEveryForm(string name)
    {
        Cases[name].CheckForms(typeof(OperandParityArithmeticTests), name);
    }

    // "Each result is the exact mathematical value, rounded as every decimal
    // result is": power(2, -2) is 0.25, 1.05 to the tenth has 20 places and
    // is exact, sqrt(2), ln(2) and asin(0.5) are the specification's digits,
    // "exp(64) fits", log(8, 2) is 3, atan2(1, -1) is three quarters of pi
    // and "cos(pi) is -1".
    [Theory]
    [InlineData("power to a negative exponent")]
    [InlineData("power of a decimal")]
    [InlineData("sqrt of 2")]
    [InlineData("exp of 64")]
    [InlineData("ln of 2")]
    [InlineData("log of 8 to base 2")]
    [InlineData("atan2 in the second quadrant")]
    [InlineData("cos of pi")]
    [InlineData("asin of a half")]
    [InlineData("pi")]
    public void PowersLogarithmsAndAnglesAreTheSameInEveryForm(string name)
    {
        Cases[name].CheckForms(typeof(OperandParityArithmeticTests), name);
    }

    // "Lifted operators: the result is null when any operand is null", the
    // digits of round and the exponent of power included, whether the null
    // is a literal, an empty cell or a typed null parameter; a null dividend
    // over zero is null, not a division by zero.
    [Theory]
    [InlineData("add to null")]
    [InlineData("divide null by zero")]
    [InlineData("round to null digits")]
    [InlineData("power of null")]
    public void ANullOperandGivesNullInEveryForm(string name)
    {
        Cases[name].CheckForms(typeof(OperandParityArithmeticTests), name);
    }
}
