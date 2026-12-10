using Pure.RelationalSchema.Storage.PureQL.Projection.Tests.Data;
using PureQL.CSharp.Model;
using PureQL.CSharp.Model.Fields;
using PureQL.CSharp.Model.Lists;
using PureQL.CSharp.Model.Literals;
using PureQL.CSharp.Model.ProjectionExpressions;
using PureQL.CSharp.Model.RowExpressions;
using PureQL.CSharp.Model.TotalExpressions;

namespace Pure.RelationalSchema.Storage.PureQL.Projection.Tests.Samples;

// Operators over rows stored in PostgreSQL give the values the specification
// defines, which are also the values of the same query over the same rows
// held in memory. An operator whose tree holds only members of the BCL is
// translated, so its value is the one PostgreSQL computed; one that is a
// function of this library (the string functions that count code points, the
// regular expressions, the conversions that read or write text, the ISO week
// parts, the time zones, decimal remainders) is refused by the provider with
// NotSupportedException and computed in memory over the stored rows. Rows are
// written as their cells' texts joined with '|' (a null is empty), by id.
// Needs Docker.
[Collection(TranslatedCoverage.Name)]
public sealed class TranslatedOperatorTests(TranslatedCoverageFixtures fixtures)
{
    private const string Ints = "n.ints";

    private const string Decimals = "n.decimals";

    private const string Big = "n.big";

    private const string Moments = "m.moments";

    private const string Amounts = "v.amounts";

    private const string Pairs = "v.pairs";

    private const string Unicode = "v.unicode";

    private const string Spellings = "v.spellings";

    private const string Events = "v.events";

    private readonly TranslatedCoverageFixtures _fixtures = fixtures;

    // ---- Arithmetic (Integer and decimal arithmetic) ----

    // divide over a list goes from left to right and rounds each step:
    // divide(2, 3, 2) is divide(0.6666666666666666666666666667, 2), which is
    // 0.3333333333333333333333333334, where divide(2, 6) ends in 3.
    [Fact]
    public void DivisionOverAListRoundsEachStep()
    {
        _fixtures.AssertRows(
            ById(
                Decimals,
                null,
                Select(
                    "q",
                    new DivideDecimalNullableProjection([X, Y, new LiteralInteger(2)])
                )
            ),
            "1|0.1666666666666666666666666667",
            "2|0.3333333333333333333333333334",
            "3|-0.3333333333333333333333333334",
            "4|1.25",
            "5|-1.25",
            "6|0.5",
            "7|",
            "8|0.0714285714285714285714285715"
        );
    }

    // round with digits rounds half away from zero to that many decimal
    // places, a negative digits to tens and hundreds, and digits may be
    // computed: round(2.345, 2) is 2.35, round(1234.5, -2) is 1200; digits
    // beyond the places a decimal has change nothing, and round is lifted
    // over digits too.
    [Fact]
    public void RoundToComputedDigitsRoundsHalfAwayFromZero()
    {
        _fixtures.AssertRows(
            ById(
                Amounts,
                null,
                Select("r", new RoundDecimalNullableProjection(AmountX, Digits))
            ),
            "1|2.35",
            "2|2.36",
            "3|1200",
            "4|-3",
            "5|",
            "6|",
            "7|0",
            "8|1.5"
        );
    }

    // "mode": "halfEven" rounds a value exactly halfway to the neighbour
    // whose last kept digit is even: round(2.345, 2) is 2.34, round(2.355, 2)
    // is 2.36 and round(-2.5, 0) is -2. The provider refuses the tree of
    // computed digits under this mode (the int conversion of a Math.Min), so
    // the rows are computed in memory over the stored ones.
    [Fact]
    public void RoundToComputedDigitsHalfEven()
    {
        _fixtures.AssertFallsBack(
            ById(
                Amounts,
                null,
                Select(
                    "r",
                    new RoundDecimalNullableProjection(
                        AmountX,
                        Digits,
                        RoundingMode.HalfEven
                    )
                )
            ),
            "1|2.34",
            "2|2.36",
            "3|1200",
            "4|-2",
            "5|",
            "6|",
            "7|0",
            "8|1.5"
        );
    }

    // divide, integerDivide and modulo are lifted, so a divisor read through
    // nullIfEqual(divisor, 0) gives null where the divisor is zero, not an
    // error.
    [Fact]
    public void DivisionByNullIfEqualZeroIsNull()
    {
        _fixtures.AssertRows(
            ById(
                Amounts,
                null,
                Select(
                    "q",
                    new DivideDecimalNullableProjection([
                        AmountX,
                        new NullIfEqualIntegerNullableProjection(
                            Number,
                            new LiteralInteger(0)
                        ),
                    ])
                ),
                Select(
                    "i",
                    new IntegerDivideIntegerNullableProjection(
                        Number,
                        new NullIfEqualIntegerNullableProjection(
                            Digits,
                            new LiteralInteger(0)
                        )
                    )
                ),
                Select(
                    "m",
                    new ModuloIntegerNullableProjection(
                        Number,
                        new NullIfEqualIntegerNullableProjection(
                            Digits,
                            new LiteralInteger(0)
                        )
                    )
                )
            ),
            "1|0.335|3|1",
            "2||0|0",
            "3|-411.5|1|-1",
            "4|-0.002||",
            "5|||",
            "6||5|0",
            "7|-0.0001|41|-20",
            "8|0.1666666666666666666666666667|0|9"
        );
    }

    // Division by zero is an error in divide.
    [Fact]
    public void DecimalDivisionByZeroFails()
    {
        _fixtures.AssertFails(
            ById(
                Amounts,
                new EqualDecimalRow(RowId, new LiteralInteger(2)),
                Select("q", new DivideDecimalNullableProjection([AmountX, Number]))
            )
        );
    }

    // An operator over a list goes one step at a time, and a step outside
    // 64 bits is an error even when a later step would bring the value back:
    // add(9223372036854775807, -1, 1) is 9223372036854775807.
    [Fact]
    public void AdditionOverAListStaysIn64BitsWhenEveryStepDoes()
    {
        _fixtures.AssertRows(
            ById(
                Big,
                new EqualDecimalRow(RowId, new LiteralInteger(1)),
                Select(
                    "v",
                    new AddIntegerProjection([
                        new FieldInteger("t", "v"),
                        new LiteralInteger(-1),
                        new LiteralInteger(1),
                    ])
                )
            ),
            "1|9223372036854775807"
        );
    }

    // add(9223372036854775807, 1, -1) is an error, as its first step is
    // beyond 64 bits.
    [Fact]
    public void AdditionOverAListFailsAtItsFirstStepBeyond64Bits()
    {
        _fixtures.AssertFails(
            ById(
                Big,
                new EqualDecimalRow(RowId, new LiteralInteger(1)),
                Select(
                    "v",
                    new AddIntegerProjection([
                        new FieldInteger("t", "v"),
                        new LiteralInteger(1),
                        new LiteralInteger(-1),
                    ])
                )
            )
        );
    }

    // pi is pi rounded to the decimal precision.
    [Fact]
    public void PiIsRoundedToTheDecimalPrecision()
    {
        _fixtures.AssertRows(
            ById(
                Ints,
                new EqualDecimalRow(RowId, new LiteralInteger(1)),
                Select("pi", new PiProjection())
            ),
            "1|3.141592653589793238462643383"
        );
    }

    // ---- Laziness and conditions ----

    // coalesce stops at its first non-null operand, so the division by zero
    // behind a non-null a is never evaluated.
    [Fact]
    public void CoalesceStopsAtItsFirstNonNullOperand()
    {
        _fixtures.AssertRows(
            ById(
                Ints,
                new NotEqualDecimalRow(
                    new FieldIntegerNullable("t", "a"),
                    new LiteralIntegerNullable()
                ),
                Select(
                    "v",
                    new CoalesceIntegerNullableProjection([
                        new FieldIntegerNullable("t", "a"),
                        new IntegerDivideIntegerNullableProjection(
                            new FieldIntegerNullable("t", "b"),
                            new SubtractIntegerNullableProjection([
                                new FieldIntegerNullable("t", "b"),
                                new FieldIntegerNullable("t", "b"),
                            ])
                        ),
                    ])
                )
            ),
            "1|7",
            "2|-7",
            "3|7",
            "4|-7",
            "6|3"
        );
    }

    // An ordering comparison of two nulls holds exactly when it holds for
    // two equal values, and one with one null is false, for every type: of
    // the pairs (null, null), (value, null), (null, value), two equal values
    // and a lesser and a greater one, lessThanOrEqual holds for three,
    // greaterThanOrEqual for two and lessThan for one.
    [Fact]
    public void InclusiveComparisonsOfTwoNullsHoldForEveryType()
    {
        _fixtures.AssertRows(
            new MainTotalQuery(
                from: new FromEntity(Pairs, "t"),
                aggregate:
                [
                    Count("sle", new LessThanOrEqualStringRow(S1, S2)),
                    Count("sge", new GreaterThanOrEqualStringRow(S1, S2)),
                    Count("slt", new LessThanStringRow(S1, S2)),
                    Count("dle", new LessThanOrEqualDateRow(D1, D2)),
                    Count("dge", new GreaterThanOrEqualDateRow(D1, D2)),
                    Count("dlt", new LessThanDateRow(D1, D2)),
                    Count("tle", new LessThanOrEqualTimeRow(T1, T2)),
                    Count("tge", new GreaterThanOrEqualTimeRow(T1, T2)),
                    Count("tlt", new LessThanTimeRow(T1, T2)),
                    Count("ile", new LessThanOrEqualDatetimeRow(I1, I2)),
                    Count("ige", new GreaterThanOrEqualDatetimeRow(I1, I2)),
                    Count("ilt", new LessThanDatetimeRow(I1, I2)),
                    Count("ule", new LessThanOrEqualUuidRow(U1, U2)),
                    Count("uge", new GreaterThanOrEqualUuidRow(U1, U2)),
                    Count("ult", new LessThanUuidRow(U1, U2)),
                    Count("fle", new LessThanOrEqualBooleanRow(F1, F2)),
                    Count("fge", new GreaterThanOrEqualBooleanRow(F1, F2)),
                    Count("flt", new LessThanBooleanRow(F1, F2)),
                ]
            ),
            "3|2|1|3|2|1|3|2|1|3|2|1|3|2|1|3|2|1"
        );
    }

    // A nullable boolean is a condition through coalesce(x, false) or
    // equal(x, true); notEqual(x, true) holds for false and for null.
    [Fact]
    public void NullableBooleanIsAConditionThroughCoalesceAndEqual()
    {
        _fixtures.AssertRows(
            ById(
                Moments,
                new CoalesceBooleanRow([Flag, new LiteralBoolean(false)]),
                Select("c", new EqualBooleanProjection(Flag, new LiteralBoolean(false))),
                Select(
                    "n",
                    new NotEqualBooleanProjection(Flag, new LiteralBoolean(true))
                )
            ),
            "1|False|False",
            "3|False|False",
            "5|False|False"
        );
        _fixtures.AssertRows(
            ById(
                Moments,
                new NotEqualBooleanRow(Flag, new LiteralBoolean(true)),
                Select("c", new EqualBooleanProjection(Flag, new LiteralBoolean(false)))
            ),
            "2|True",
            "4|True",
            "6|False"
        );
    }

    // ---- Strings ----

    // normalize returns its operand in a Unicode normalization form: NFC
    // composes e and a combining acute accent into one code point, NFD
    // decomposes it, and the compatibility forms also turn the ligature fi
    // into fi and a superscript 2 into 2. It is lifted.
    [Fact]
    public void NormalizeGivesTheOperandInTheForm()
    {
        _fixtures.AssertRows(
            ById(
                Unicode,
                null,
                Select("c", new NormalizeStringNullableProjection(S, NormalizationForm.NFC)),
                Select("d", new NormalizeStringNullableProjection(S, NormalizationForm.NFD)),
                Select(
                    "kc",
                    new NormalizeStringNullableProjection(S, NormalizationForm.NFKC)
                ),
                Select(
                    "kd",
                    new NormalizeStringNullableProjection(S, NormalizationForm.NFKD)
                )
            ),
            "1|a\U0001F600b|a\U0001F600b|a\U0001F600b|a\U0001F600b",
            "2|é|é|é|é",
            "3|é|é|é|é",
            "4|straße|straße|straße|straße",
            "5|ΟΔΟΣ|ΟΔΟΣ"
                + "|ΟΔΟΣ|ΟΔΟΣ",
            "6||||",
            "7|ﬁ²|ﬁ²|fi2|fi2"
        );
    }

    // contains, startsWith and endsWith match code point by code point and
    // normalize nothing: e with a combining accent starts with e and ends
    // with the accent, and does not contain the composed letter; a character
    // outside the Basic Multilingual Plane is found as itself.
    [Fact]
    public void StringMatchingIsByCodePoint()
    {
        _fixtures.AssertRows(
            ById(
                Unicode,
                null,
                Select("emoji", new ContainsProjection(S, new LiteralString("\U0001F600"))),
                Select("e", new StartsWithProjection(S, new LiteralString("e"))),
                Select("accent", new EndsWithProjection(S, new LiteralString("́"))),
                Select("composed", new ContainsProjection(S, new LiteralString("é")))
            ),
            "1|True|False|False|False",
            "2|False|True|True|False",
            "3|False|False|False|True",
            "4|False|False|False|False",
            "5|False|False|False|False",
            "6|False|False|False|False",
            "7|False|False|False|False"
        );
    }

    // An empty pattern matches every non-null operand, and no null one.
    [Fact]
    public void EmptyPatternMatchesEveryNonNullOperand()
    {
        _fixtures.AssertRows(
            ById(
                Unicode,
                new AndRow([
                    new ContainsRow(RowS, new LiteralString("")),
                    new StartsWithRow(RowS, new LiteralString("")),
                    new EndsWithRow(RowS, new LiteralString("")),
                ])
            ),
            "1",
            "2",
            "3",
            "4",
            "5",
            "7"
        );
    }

    // ---- Dates and times ----

    // asTime reads the time of day of an instant in UTC, with its fraction,
    // and datetimeFromParts(asDate(dt), asTime(dt)) is dt.
    [Fact]
    public void TimeOfAnInstantAndTheInstantOfItsParts()
    {
        _fixtures.AssertRows(
            ById(
                Moments,
                null,
                Select("t", new AsTimeDatetimeTimeNullableProjection(Instant)),
                Select(
                    "dt",
                    new DatetimeFromPartsDatetimeNullableProjection(
                        new AsDateDatetimeDateNullableProjection(Instant),
                        new AsTimeDatetimeTimeNullableProjection(Instant)
                    )
                )
            ),
            "1|23:59:59.999999|2024-01-31T23:59:59.999999Z",
            "2|00:00:00.5|2024-02-29T00:00:00.5Z",
            "3|12:00:00|2021-01-01T12:00:00Z",
            "4|23:59:59|1999-12-31T23:59:59Z",
            "5|18:30:15.25|2024-08-15T18:30:15.25Z",
            "6||"
        );
    }

    // dateFromParts is the inverse of the parts:
    // dateFromParts(year(d), month(d), day(d)) is d, February 29 included.
    [Fact]
    public void DateFromItsPartsIsTheDate()
    {
        _fixtures.AssertRows(
            ById(
                Moments,
                null,
                Select(
                    "d",
                    new DateFromPartsDateNullableProjection(
                        new YearDateIntegerNullableProjection(Day),
                        new MonthDateIntegerNullableProjection(Day),
                        new DayDateIntegerNullableProjection(Day)
                    )
                )
            ),
            "1|2024-01-31",
            "2|2023-01-31",
            "3|2024-12-30",
            "4|2021-01-03",
            "5|2024-02-29",
            "6|"
        );
    }

    // The calendar and clock parts of an instant are read in UTC: the second
    // without its fraction, and the day of the year of a leap year.
    [Fact]
    public void PartsOfInstantsAreReadInUtc()
    {
        _fixtures.AssertRows(
            ById(
                Moments,
                null,
                Select("mo", new MonthDatetimeIntegerNullableProjection(Instant)),
                Select("d", new DayDatetimeIntegerNullableProjection(Instant)),
                Select("mi", new MinuteDatetimeIntegerNullableProjection(Instant)),
                Select("s", new SecondDatetimeIntegerNullableProjection(Instant)),
                Select("doy", new DayOfYearDatetimeIntegerNullableProjection(Instant))
            ),
            "1|1|31|59|59|31",
            "2|2|29|0|0|60",
            "3|1|1|0|0|1",
            "4|12|31|59|59|365",
            "5|8|15|30|15|228",
            "6|||||"
        );
    }

    // A number of seconds with more than 6 fractional digits is rounded to
    // microseconds, half away from zero: half a microsecond moves an instant
    // and a time by one, backwards for a negative number, and less than half
    // by none.
    [Fact]
    public void SecondsAreRoundedToMicrosecondsHalfAwayFromZero()
    {
        _fixtures.AssertRows(
            ById(
                Moments,
                new EqualDecimalRow(RowId, new LiteralInteger(3)),
                Select("later", InstantPlus(0.0000005m)),
                Select("earlier", InstantPlus(-0.0000005m)),
                Select("same", InstantPlus(0.0000004m)),
                Select(
                    "t",
                    new TimeAddSecondsTimeNullableProjection(
                        new FieldTimeNullable("t", "t"),
                        new LiteralDecimal(-0.0000005m)
                    )
                )
            ),
            "3|2021-01-01T12:00:00.000001Z|2021-01-01T11:59:59.999999Z"
                + "|2021-01-01T12:00:00Z|11:59:59.999999"
        );
    }

    // A date outside the years 0001-9999 is an error, also when it is only
    // compared and never returned.
    [Fact(
        Skip = "Gap (translator Linq.Expressions.Translation.PostgreSql "
            + "0.1.0-preview.0.11.0): a date outside the years 0001-9999 is an error "
            + "by the spec, and dateAddDays(d, 3000000) fails in memory "
            + "(ArgumentOutOfRangeException); translated, DateOnly.AddDays is "
            + "written date + 3000000, which PostgreSQL computes up to the year "
            + "5874897, so where greaterThan(dateAddDays(d, 3000000), d) returns the "
            + "rows 1 to 5 instead of failing"
    )]
    public void DateBeyondTheYear9999FailsWhereItIsOnlyCompared()
    {
        _fixtures.AssertFails(
            ById(
                Moments,
                new GreaterThanDateRow(
                    new DateAddDaysDateNullableRow(
                        new FieldDateNullable("t", "d"),
                        new LiteralInteger(3_000_000)
                    ),
                    new FieldDateNullable("t", "d")
                )
            )
        );
    }

    // ---- Functions of this library: refused, computed in memory ----

    // integerDivide and modulo take decimals: integerDivide(1, 0.3) is 3 and
    // modulo(1, 0.3) is 0.1, exact and with the sign of left.
    [Fact]
    public void DecimalRemaindersAreComputedOverStoredRows()
    {
        _fixtures.AssertFallsBack(
            ById(
                Decimals,
                null,
                Select(
                    "q",
                    new IntegerDivideIntegerNullableProjection(
                        X,
                        new LiteralDecimal(0.3m)
                    )
                ),
                Select("m", new ModuloDecimalNullableProjection(X, new LiteralDecimal(0.3m)))
            ),
            "1|3|0.1",
            "2|6|0.2",
            "3|-6|-0.2",
            "4|8|0.1",
            "5|-8|-0.1",
            "6|0|0.111111111111111",
            "7||",
            "8|3|0.1"
        );
    }

    // An integer rounded with digits stays an integer: round(1250, -2) is
    // 1300, 1200 with halfEven, and truncate(1250, -2) is 1200.
    [Fact]
    public void IntegersRoundedToHundredsAreComputedOverStoredRows()
    {
        _fixtures.AssertFallsBack(
            ById(
                Amounts,
                null,
                Select(
                    "r",
                    new RoundWithDigitsIntegerNullableProjection(
                        Number,
                        new LiteralInteger(-2)
                    )
                ),
                Select(
                    "e",
                    new RoundWithDigitsIntegerNullableProjection(
                        Number,
                        new LiteralInteger(-2),
                        RoundingMode.HalfEven
                    )
                ),
                Select(
                    "t",
                    new TruncateWithDigitsIntegerNullableProjection(
                        Number,
                        new LiteralInteger(-2)
                    )
                )
            ),
            "1|0|0|0",
            "2|0|0|0",
            "3|0|0|0",
            "4|1300|1200|1200",
            "5|||",
            "6|0|0|0",
            "7|-1300|-1200|-1200",
            "8|0|0|0"
        );
    }

    // length, substring and reverse work on code points: a character outside
    // the Basic Multilingual Plane counts once and is one position, and a
    // combining sequence counts each of its code points and is reversed too.
    [Fact]
    public void CodePointsOfStoredStringsAreCountedCutAndReversed()
    {
        _fixtures.AssertFallsBack(
            ById(
                Unicode,
                null,
                Select("n", new LengthIntegerNullableProjection(S)),
                Select(
                    "second",
                    new SubstringStringNullableProjection(
                        S,
                        new LiteralInteger(2),
                        new LiteralInteger(1)
                    )
                ),
                Select("r", new ReverseStringNullableProjection(S))
            ),
            "1|3|\U0001F600|b\U0001F600a",
            "2|2|́|́e",
            "3|1||é",
            "4|6|t|eßarts",
            "5|4|Δ|ΣΟΔΟ",
            "6|||",
            "7|2|²|²ﬁ"
        );
    }

    // upper and lower apply the full case mappings of the Unicode Standard:
    // the sharp s becomes SS, a ligature its letters, and a final sigma is
    // written in its final form.
    [Fact]
    public void CaseOfStoredStringsFollowsTheFullMappings()
    {
        _fixtures.AssertFallsBack(
            ById(
                Unicode,
                null,
                Select("u", new UpperStringNullableProjection(S)),
                Select("l", new LowerStringNullableProjection(S))
            ),
            "1|A\U0001F600B|a\U0001F600b",
            "2|É|é",
            "3|É|é",
            "4|STRASSE|straße",
            "5|ΟΔΟΣ|οδος",
            "6||",
            "7|FI²|ﬁ²"
        );
    }

    // A regular expression matches by code point: a dot and a negated class
    // take a character outside the Basic Multilingual Plane as one, so
    // replaceRegex writes one replacement for it; extractRegex gives what a
    // group captured, and is null for a null operand.
    [Fact]
    public void RegularExpressionsMatchStoredStringsByCodePoint()
    {
        _fixtures.AssertFallsBack(
            ById(
                Unicode,
                null,
                Select("m", new MatchesRegexProjection(S, new LiteralString("^a.b$"))),
                Select(
                    "last",
                    new ExtractRegexProjection(
                        S,
                        new LiteralString("(.)$"),
                        new LiteralInteger(1)
                    )
                ),
                Select(
                    "r",
                    new ReplaceRegexStringNullableProjection(
                        S,
                        new LiteralString("-"),
                        new LiteralString("[^a-z]")
                    )
                )
            ),
            "1|True|b|a-b",
            "2|False|́|e-",
            "3|False|é|-",
            "4|False|e|stra-e",
            "5|False|Σ|----",
            "6|False||",
            "7|False|²|--"
        );
    }

    // tryAs... reads exactly the text asString writes for the type and gives
    // null for any other: no leading zeros, sign, spaces, trailing zeros or
    // exponent, an integer within 64 bits, a real calendar date, true in
    // lower case.
    [Fact]
    public void StoredTextIsReadAsALiteralOfTheTypeOrNull()
    {
        _fixtures.AssertFallsBack(
            ById(
                Spellings,
                null,
                Select("i", new TryAsIntegerProjection(S)),
                Select("x", new TryAsDecimalProjection(S)),
                Select("d", new TryAsDateProjection(S)),
                Select("b", new TryAsBooleanProjection(S))
            ),
            "1|12|12||",
            "2|-7|-7||",
            "3||||",
            "4||||",
            "5||||",
            "6||||",
            "7||1.5||",
            "8||||",
            "9||9223372036854775808||",
            "10||||",
            "11|||2024-02-29|",
            "12||||",
            "13||||True",
            "14||||"
        );
    }

    // as... of a string that is not a literal of the type is an error.
    [Fact]
    public void StoredTextThatIsNotAnIntegerLiteralFailsAsInteger()
    {
        _fixtures.AssertFallsBackAndFails(
            ById(
                Spellings,
                new EqualDecimalRow(RowId, new LiteralInteger(3)),
                Select("i", new AsIntegerIntegerNullableProjection(S))
            )
        );
    }

    // asString writes a stored value as a literal of its type is written: a
    // time with its fraction and no trailing zeros, an instant with T and Z,
    // a boolean in lower case; null stays null.
    [Fact]
    public void StoredValuesAreWrittenAsLiteralsOfTheirTypes()
    {
        _fixtures.AssertFallsBack(
            ById(
                Moments,
                new InDecimalRow(RowId, new ListLiteralInteger([1, 2, 6])),
                Select("d", new AsStringDateStringNullableProjection(Day)),
                Select(
                    "t",
                    new AsStringTimeStringNullableProjection(
                        new FieldTimeNullable("t", "t")
                    )
                ),
                Select("dt", new AsStringDatetimeStringNullableProjection(Instant)),
                Select(
                    "u",
                    new AsStringUuidStringNullableProjection(
                        new FieldUuidNullable("t", "u")
                    )
                ),
                Select(
                    "f",
                    new AsStringBooleanStringNullableProjection(
                        new FieldBooleanNullable("t", "f")
                    )
                )
            ),
            "1|2024-01-31|23:00:00|2024-01-31T23:59:59.999999Z"
                + "|00000000-0000-0000-0000-000000000003|true",
            "2|2023-01-31|00:30:00.25|2024-02-29T00:00:00.5Z"
                + "|10000000-0000-0000-0000-000000000000|false",
            "6|||||"
        );
    }

    // dayOfWeek, week and weekYear follow ISO 8601: 2024-12-30 is a Monday
    // of week 1 of 2025, and 2021-01-03 a Sunday of week 53 of 2020;
    // startOfWeek is the Monday on or before the day.
    [Fact]
    public void IsoWeekPartsOfStoredDates()
    {
        _fixtures.AssertFallsBack(
            ById(
                Moments,
                null,
                Select("dow", new DayOfWeekDateIntegerNullableProjection(Day)),
                Select("w", new WeekDateIntegerNullableProjection(Day)),
                Select("wy", new WeekYearDateIntegerNullableProjection(Day)),
                Select("q", new QuarterDateIntegerNullableProjection(Day)),
                Select("monday", new StartOfWeekDateNullableProjection(Day))
            ),
            "1|3|5|2024|1|2024-01-29",
            "2|2|5|2023|1|2023-01-30",
            "3|1|1|2025|4|2024-12-30",
            "4|7|53|2020|1|2020-12-28",
            "5|4|9|2024|1|2024-02-26",
            "6|||||"
        );
    }

    // With a zone an instant is read in the local time of that zone, here
    // the zone of each row: 2024-03-31T22:30:00Z is April 1, 01:30 in
    // Europe/Moscow; 00:30Z and 01:30Z of 2024-10-27 both read 02:30 in
    // Europe/Berlin, an hour that starts at 00:00Z; in Asia/Kathmandu hours
    // start at a quarter past. A null zone gives null.
    [Fact]
    public void StoredInstantsAreReadInTheZoneOfTheirRow()
    {
        _fixtures.AssertFallsBack(
            ById(
                Events,
                null,
                Select("d", new AsDateDatetimeDateNullableProjection(At, Zone)),
                Select("t", new AsTimeDatetimeTimeNullableProjection(At, Zone)),
                Select("h", new HourDatetimeIntegerNullableProjection(At, Zone)),
                Select("hour", new StartOfHourDatetimeNullableProjection(At, Zone)),
                Select("day", new StartOfDayDatetimeNullableProjection(At, Zone))
            ),
            "1|2024-04-01|01:30:00|1|2024-03-31T22:00:00Z|2024-03-31T21:00:00Z",
            "2|2024-10-27|02:30:00|2|2024-10-27T00:00:00Z|2024-10-26T22:00:00Z",
            "3|2024-10-27|02:30:00|2|2024-10-27T00:00:00Z|2024-10-26T22:00:00Z",
            "4|2024-08-16|00:15:15.25|0|2024-08-15T18:15:00Z|2024-08-15T18:15:00Z",
            "5|2024-03-10|01:30:00|1|2024-03-10T06:00:00Z|2024-03-10T05:00:00Z",
            "6|||||",
            "7|||||"
        );
    }

    private static FieldInteger RowId => new FieldInteger("t", "id");

    private static FieldDecimalNullable X => new FieldDecimalNullable("t", "x");

    private static FieldDecimalNullable Y => new FieldDecimalNullable("t", "y");

    private static FieldDecimalNullable AmountX => new FieldDecimalNullable("t", "x");

    private static FieldIntegerNullable Number => new FieldIntegerNullable("t", "n");

    private static FieldIntegerNullable Digits => new FieldIntegerNullable("t", "d");

    private static FieldStringNullable S => new FieldStringNullable("t", "s");

    private static FieldStringNullable RowS => new FieldStringNullable("t", "s");

    private static FieldDateNullable Day => new FieldDateNullable("t", "d");

    private static FieldDatetimeNullable Instant => new FieldDatetimeNullable("t", "dt");

    private static FieldBooleanNullable Flag => new FieldBooleanNullable("t", "f");

    private static FieldDatetimeNullable At => new FieldDatetimeNullable("t", "at");

    private static FieldStringNullable Zone => new FieldStringNullable("t", "zone");

    private static FieldStringNullable S1 => new FieldStringNullable("t", "s1");

    private static FieldStringNullable S2 => new FieldStringNullable("t", "s2");

    private static FieldDateNullable D1 => new FieldDateNullable("t", "d1");

    private static FieldDateNullable D2 => new FieldDateNullable("t", "d2");

    private static FieldTimeNullable T1 => new FieldTimeNullable("t", "t1");

    private static FieldTimeNullable T2 => new FieldTimeNullable("t", "t2");

    private static FieldDatetimeNullable I1 => new FieldDatetimeNullable("t", "i1");

    private static FieldDatetimeNullable I2 => new FieldDatetimeNullable("t", "i2");

    private static FieldUuidNullable U1 => new FieldUuidNullable("t", "u1");

    private static FieldUuidNullable U2 => new FieldUuidNullable("t", "u2");

    private static FieldBooleanNullable F1 => new FieldBooleanNullable("t", "f1");

    private static FieldBooleanNullable F2 => new FieldBooleanNullable("t", "f2");

    private static DatetimeAddSecondsDatetimeNullableProjection InstantPlus(
        decimal seconds
    )
    {
        return new DatetimeAddSecondsDatetimeNullableProjection(
            Instant,
            new LiteralDecimal(seconds)
        );
    }

    private static SelectItemTotal Count(string alias, BooleanRow predicate)
    {
        return new SelectItemTotal(alias, new CountTotal(predicate));
    }

    private static SelectItemProjection Select(string alias, ExprProjection expression)
    {
        return new SelectItemProjection(alias, expression);
    }

    // The id and the given columns of the rows of entity (as t) for which
    // where holds, by id.
    private static MainPlainQueryWithoutPagination ById(
        string entity,
        BooleanRow? where,
        params SelectItemProjection[] select
    )
    {
        return new MainPlainQueryWithoutPagination(
            from: new FromEntity(entity, "t"),
            select:
            [
                new SelectItemProjection("id", new FieldInteger("t", "id")),
                .. select,
            ],
            where: where,
            orderBy: [new OrderItemProjectionExpression(new FieldInteger("t", "id"))]
        );
    }
}
