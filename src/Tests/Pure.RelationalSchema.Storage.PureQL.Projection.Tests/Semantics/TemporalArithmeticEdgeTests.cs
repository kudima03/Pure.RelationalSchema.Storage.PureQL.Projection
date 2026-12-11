using System.Globalization;
using Pure.RelationalSchema.ColumnType;
using Pure.RelationalSchema.Storage.Abstractions;
using Pure.RelationalSchema.Storage.PureQL.Projection.Tests.Data;
using PureQL.CSharp.Model;
using PureQL.CSharp.Model.Fields;
using PureQL.CSharp.Model.Literals;
using PureQL.CSharp.Model.ProjectionExpressions;

namespace Pure.RelationalSchema.Storage.PureQL.Projection.Tests.Semantics;

// Date, time and datetime arithmetic on values read from stored cells, across
// month, year and leap-day boundaries, at the ends of the calendar, with
// amounts that come from a cell as well. The operators are those of "Dates and
// times" (dateAddDays, dateDiffDays, dateAddMonths, dateDiffMonths,
// datetimeAddSeconds, datetimeDiffSeconds, timeAddSeconds, timeDiffSeconds,
// datetimeAddMonths): the arguments differ from the literal-only tests in
// that every operand is a stored cell, spelled as a store writes it. Expected
// values are worked out with Python's datetime, not with the library.
public sealed class TemporalArithmeticEdgeTests
{
    // "dateAddDays adds whole calendar days": across month ends, a leap day, a
    // year end and the first and last day of the calendar.
    [Theory]
    [InlineData("2024-02-28", 1, "2024-02-29")]
    [InlineData("2023-02-28", 1, "2023-03-01")]
    [InlineData("2024-02-29", 1, "2024-03-01")]
    [InlineData("2023-12-31", 1, "2024-01-01")]
    [InlineData("2024-01-01", -1, "2023-12-31")]
    [InlineData("2024-03-01", -1, "2024-02-29")]
    [InlineData("1900-02-28", 1, "1900-03-01")]
    [InlineData("2000-02-28", 1, "2000-02-29")]
    [InlineData("0001-01-02", -1, "0001-01-01")]
    [InlineData("9999-12-30", 1, "9999-12-31")]
    [InlineData("2023-01-01", 365, "2024-01-01")]
    [InlineData("2024-01-01", 366, "2025-01-01")]
    [InlineData("2024-01-31", 0, "2024-01-31")]
    public void DateAddDaysOfAStoredDateCrossesCalendarBoundaries(
        string date,
        long days,
        string expected
    )
    {
        Assert.Equal(
            expected,
            Value(
                new DateAddDaysDateProjection(
                    new FieldDate("t.c", "d"),
                    new LiteralInteger(days)
                ),
                date
            )
        );
    }

    // The number of days comes from a stored integer cell.
    [Theory]
    [InlineData("2023-01-01", 366, "2024-01-02")]
    [InlineData("2024-12-31", -366, "2023-12-31")]
    [InlineData("0001-01-01", 3652058, "9999-12-31")]
    [InlineData("9999-12-31", -3652058, "0001-01-01")]
    public void DateAddDaysTakesTheDaysFromAStoredIntegerCell(
        string date,
        long days,
        string expected
    )
    {
        Assert.Equal(
            expected,
            Value(
                new DateAddDaysDateProjection(
                    new FieldDate("t.c", "d"),
                    new FieldInteger("t.c", "n")
                ),
                date,
                n: days.ToString(CultureInfo.InvariantCulture)
            )
        );
    }

    // "dateDiffDays is left - right in days": 1900 is not a leap year, 2000
    // is; the whole calendar is 3652058 days.
    [Theory]
    [InlineData("1900-03-01", "1900-02-28", 1)]
    [InlineData("2000-03-01", "2000-02-28", 2)]
    [InlineData("2100-03-01", "2100-02-28", 1)]
    [InlineData("2024-03-01", "2024-02-28", 2)]
    [InlineData("2023-03-01", "2023-02-28", 1)]
    [InlineData("2025-01-01", "2024-01-01", 366)]
    [InlineData("2024-01-01", "2023-01-01", 365)]
    [InlineData("9999-12-31", "0001-01-01", 3652058)]
    [InlineData("0001-01-01", "9999-12-31", -3652058)]
    [InlineData("2024-02-29", "2024-02-29", 0)]
    public void DateDiffDaysOfAStoredDateAndALiteralCountsLeapDays(
        string stored,
        string literal,
        long expected
    )
    {
        Assert.Equal(
            expected.ToString(CultureInfo.InvariantCulture),
            Value(
                new DateDiffDaysIntegerProjection(
                    new FieldDate("t.c", "d"),
                    new LiteralDate(
                        DateOnly.ParseExact(literal, "yyyy-MM-dd", CultureInfo.InvariantCulture)
                    )
                ),
                stored
            )
        );
    }

    // "the day of the month is kept, and clamped when the month is shorter";
    // "A year is 12 months: 2024-02-29 plus 12 months is 2025-02-28".
    [Theory]
    [InlineData("2024-02-29", 12, "2025-02-28")]
    [InlineData("2024-02-29", -12, "2023-02-28")]
    [InlineData("2024-02-29", 48, "2028-02-29")]
    [InlineData("2024-02-29", 24, "2026-02-28")]
    [InlineData("2024-12-31", 2, "2025-02-28")]
    [InlineData("2024-12-31", 1, "2025-01-31")]
    [InlineData("2024-10-31", 4, "2025-02-28")]
    [InlineData("2023-01-31", 1, "2023-02-28")]
    [InlineData("2024-01-31", 1, "2024-02-29")]
    [InlineData("2024-01-31", 2, "2024-03-31")]
    [InlineData("0001-12-31", -11, "0001-01-31")]
    [InlineData("9999-01-31", 11, "9999-12-31")]
    public void DateAddMonthsOfAStoredDateKeepsOrClampsTheDay(
        string date,
        long months,
        string expected
    )
    {
        Assert.Equal(
            expected,
            Value(
                new DateAddMonthsDateProjection(
                    new FieldDate("t.c", "d"),
                    new LiteralInteger(months)
                ),
                date
            )
        );
    }

    // "dateDiffMonths(dateAddMonths(d, n), d) is n for every n, negative too".
    [Theory]
    [InlineData("2024-01-31", -13)]
    [InlineData("2024-01-31", 13)]
    [InlineData("2024-02-29", 12)]
    [InlineData("2024-02-29", -12)]
    [InlineData("2023-03-31", 11)]
    [InlineData("2024-05-31", -3)]
    [InlineData("2000-01-01", 0)]
    public void DateDiffMonthsUndoesDateAddMonthsForAStoredDate(string date, long months)
    {
        DateAddMonthsDateProjection moved = new(
            new FieldDate("t.c", "d"),
            new LiteralInteger(months)
        );

        Assert.Equal(
            months.ToString(CultureInfo.InvariantCulture),
            Value(new DateDiffMonthsIntegerProjection(moved, new FieldDate("t.c", "d")), date)
        );
    }

    // "datetimeAddSeconds works on the instant": a stored cell written with an
    // offset is the instant it denotes, and the sum crosses the day and the year.
    [Theory]
    [InlineData("2024-12-31T23:00:00-05:00", "-14401", "2024-12-31T23:59:59Z")]
    [InlineData("2024-12-31T23:00:00-05:00", "14400", "2025-01-01T08:00:00Z")]
    [InlineData("2024-02-29T23:59:59.999999Z", "0.000001", "2024-03-01T00:00:00Z")]
    [InlineData("2024-03-01T00:00:00+00:00", "-0.000001", "2024-02-29T23:59:59.999999Z")]
    [InlineData("2024-01-01T00:00:00+14:00", "0", "2023-12-31T10:00:00Z")]
    [InlineData("2023-02-28T12:00:00Z", "86400", "2023-03-01T12:00:00Z")]
    [InlineData("2024-02-28T12:00:00Z", "172800", "2024-03-01T12:00:00Z")]
    public void DatetimeAddSecondsOfAStoredInstantCrossesBoundaries(
        string instant,
        string seconds,
        string expected
    )
    {
        Assert.Equal(
            expected,
            Value(
                new DatetimeAddSecondsDatetimeProjection(
                    new FieldDatetime("t.c", "ts"),
                    new LiteralDecimal(decimal.Parse(seconds, CultureInfo.InvariantCulture))
                ),
                ts: instant
            )
        );
    }

    // "A number of seconds with more than 6 fractional digits is rounded to
    // microseconds, half away from zero", for an instant as for a time.
    [Theory]
    [InlineData("0.0000004", "2024-06-01T12:00:00Z")]
    [InlineData("0.0000005", "2024-06-01T12:00:00.000001Z")]
    [InlineData("-0.0000004", "2024-06-01T12:00:00Z")]
    [InlineData("-0.0000005", "2024-06-01T11:59:59.999999Z")]
    [InlineData("0.0000015", "2024-06-01T12:00:00.000002Z")]
    [InlineData("1.9999995", "2024-06-01T12:00:02Z")]
    [InlineData("-1.9999995", "2024-06-01T11:59:58Z")]
    [InlineData("0.99999949999", "2024-06-01T12:00:00.999999Z")]
    public void DatetimeAddSecondsRoundsTheAmountToMicrosecondsHalfAwayFromZero(
        string seconds,
        string expected
    )
    {
        Assert.Equal(
            expected,
            Value(
                new DatetimeAddSecondsDatetimeProjection(
                    new FieldDatetime("t.c", "ts"),
                    new LiteralDecimal(decimal.Parse(seconds, CultureInfo.InvariantCulture))
                ),
                ts: "2024-06-01T12:00:00Z"
            )
        );
    }

    // "datetimeDiffSeconds works on the instant": two cells that spell one
    // instant with different offsets are 0 apart, and the difference carries
    // the microseconds.
    [Theory]
    [InlineData("2024-01-01T03:00:00+03:00", "2023-12-31T19:00:00-05:00", "0")]
    [InlineData("2024-03-01T00:00:00Z", "2024-02-29T00:00:00Z", "86400")]
    [InlineData("2023-03-01T00:00:00Z", "2023-02-28T00:00:00Z", "86400")]
    [InlineData("2024-01-01T00:00:00.000001Z", "2024-01-01T00:00:00Z", "0.000001")]
    [InlineData("2024-01-01T00:00:00Z", "2024-01-01T00:00:00.000001Z", "-0.000001")]
    [InlineData("2025-01-01T00:00:00Z", "2024-01-01T00:00:00Z", "31622400")]
    [InlineData("2024-12-31T23:59:59.999999Z", "2024-01-01T00:00:00Z", "31622399.999999")]
    public void DatetimeDiffSecondsOfTwoStoredInstantsIsTheirDistance(
        string left,
        string right,
        string expected
    )
    {
        Assert.Equal(
            expected,
            Value(
                new DatetimeDiffSecondsDecimalProjection(
                    new FieldDatetime("t.c", "ts"),
                    new LiteralDatetime(
                        DateTimeOffset.Parse(right, CultureInfo.InvariantCulture)
                    )
                ),
                ts: left
            )
        );
    }

    // "timeAddSeconds wraps around midnight"; "timeDiffSeconds is left - right
    // without wrapping, so it is negative when left is earlier".
    [Theory]
    [InlineData("23:59:59.999999", "0.000001", "00:00:00")]
    [InlineData("00:00:00", "-1", "23:59:59")]
    [InlineData("23:00:00", "7200", "01:00:00")]
    [InlineData("12:00:00.5", "43200", "00:00:00.5")]
    [InlineData("12:00:00", "-129600.25", "23:59:59.75")]
    public void TimeAddSecondsOfAStoredTimeWrapsAroundMidnight(
        string time,
        string seconds,
        string expected
    )
    {
        Assert.Equal(
            expected,
            Value(
                new TimeAddSecondsTimeProjection(
                    new FieldTime("t.c", "t"),
                    new LiteralDecimal(decimal.Parse(seconds, CultureInfo.InvariantCulture))
                ),
                t: time
            )
        );
    }

    [Theory]
    [InlineData("23:59:59.999999", "00:00:00", "86399.999999")]
    [InlineData("00:00:00", "23:59:59.999999", "-86399.999999")]
    [InlineData("12:30:00.5", "12:30:00.500", "0")]
    [InlineData("00:00:00.000001", "00:00:00", "0.000001")]
    [InlineData("00:00:00", "12:00:00", "-43200")]
    public void TimeDiffSecondsOfAStoredTimeDoesNotWrap(
        string left,
        string right,
        string expected
    )
    {
        Assert.Equal(
            expected,
            Value(
                new TimeDiffSecondsDecimalProjection(
                    new FieldTime("t.c", "t"),
                    new LiteralTime(TimeOnly.Parse(right, CultureInfo.InvariantCulture))
                ),
                t: left
            )
        );
    }

    // "A datetime is moved in UTC and keeps its time of day": a cell written
    // in another offset is first the instant, so the calendar month it moves
    // in is the UTC one ("2024-01-31T22:00:00-03:00" is February 1 01:00 UTC).
    [Theory]
    [InlineData("2024-01-31T22:00:00-03:00", 1, "2024-03-01T01:00:00Z")]
    [InlineData("2024-01-31T22:00:00-03:00", -1, "2024-01-01T01:00:00Z")]
    [InlineData("2024-03-01T01:00:00+02:00", 1, "2024-03-29T23:00:00Z")]
    [InlineData("2024-02-29T12:00:00Z", 12, "2025-02-28T12:00:00Z")]
    [InlineData("2024-03-31T23:59:59.999999Z", -1, "2024-02-29T23:59:59.999999Z")]
    public void DatetimeAddMonthsOfAStoredInstantMovesTheUtcCalendar(
        string instant,
        long months,
        string expected
    )
    {
        Assert.Equal(
            expected,
            Value(
                new DatetimeAddMonthsDatetimeProjection(
                    new FieldDatetime("t.c", "ts"),
                    new LiteralInteger(months)
                ),
                ts: instant
            )
        );
    }

    // "Null semantics": date and time math is lifted, so a NULL cell, a NULL
    // amount or both give NULL.
    [Fact]
    public void DateMathOverANullCellOrANullAmountIsNull()
    {
        Assert.Equal(
            "",
            Value(
                new DateAddDaysDateNullableProjection(
                    new FieldDateNullable("t.c", "d"),
                    new LiteralInteger(1)
                ),
                d: ""
            )
        );
        Assert.Equal(
            "",
            Value(
                new DateAddMonthsDateNullableProjection(
                    new FieldDate("t.c", "d"),
                    new FieldIntegerNullable("t.c", "n")
                ),
                "2024-01-31",
                n: ""
            )
        );
        Assert.Equal(
            "",
            Value(
                new DatetimeDiffSecondsDecimalNullableProjection(
                    new FieldDatetimeNullable("t.c", "ts"),
                    new LiteralDatetime(DateTimeOffset.UnixEpoch)
                ),
                ts: ""
            )
        );
    }

    // The result of the date math is a date of the same column type, which the
    // next operator can read: dateDiffDays(dateAddDays(d, n), d) is n.
    [Theory]
    [InlineData(3652058)]
    [InlineData(-3652058)]
    [InlineData(366)]
    [InlineData(-1)]
    public void DateDiffDaysUndoesDateAddDaysAcrossTheWholeCalendar(long days)
    {
        string start = days > 0 ? "0001-01-01" : "9999-12-31";
        DateAddDaysDateProjection moved = new(
            new FieldDate("t.c", "d"),
            new LiteralInteger(days)
        );

        Assert.Equal(
            days.ToString(CultureInfo.InvariantCulture),
            Value(new DateDiffDaysIntegerProjection(moved, new FieldDate("t.c", "d")), start)
        );
    }

    private static string Value(
        ExprProjection expression,
        string d = "2000-01-01",
        string t = "00:00:00",
        string ts = "2000-01-01T00:00:00Z",
        string n = "0"
    )
    {
        IStoredSchemaDataSet table = new InlineTable(
            "t",
            "c",
            ("d", new DateColumnType()),
            ("t", new TimeColumnType()),
            ("ts", new DateTimeColumnType()),
            ("n", new LongColumnType())
        ).With([d, t, ts, n]);

        PureQLProjection projection = new(
            [table],
            new MainPlainQueryWithoutPagination(
                from: new FromEntity("t.c"),
                select: [new SelectItemProjection("value", expression)]
            )
        );

        return Assert.Single(ResultColumn.Texts(projection, "value"));
    }
}
