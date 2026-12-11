using Pure.RelationalSchema.Storage.PureQL.Projection.Tests.Data;
using static Pure.RelationalSchema.Storage.PureQL.Projection.Tests.Data.ParityCase;

namespace Pure.RelationalSchema.Storage.PureQL.Projection.Tests.Semantics;

// A date, time or conversion operator gives the value "Dates and times",
// "Time zones" and "Conversion results" define, whatever its operands are made
// of (literals, cells, parameters, a mix; ParityCase.Forms).
public sealed class OperandParityTemporalTests
{
    private static readonly Dictionary<string, ParityCase> Cases = new()
    {
        ["asDate in Moscow"] = new(
            "date",
            "2024-04-01",
            Op("AsDateDatetimeDate", ("operand", V(0)), ("zone", V(1))),
            ("datetime", "2024-03-31T22:30:00Z"),
            ("string", "Europe/Moscow")
        ),
        ["asTime in Kathmandu"] = new(
            "time",
            "04:15:00",
            Op("AsTimeDatetimeTime", ("operand", V(0)), ("zone", V(1))),
            ("datetime", "2024-03-31T22:30:00Z"),
            ("string", "Asia/Kathmandu")
        ),
        ["asTime with a null zone"] = new(
            "time",
            Null,
            Op("AsTimeDatetimeTime", ("operand", V(0)), ("zone", V(1))),
            ("datetime", "2024-03-31T22:30:00Z"),
            ("string", null)
        ),
        ["dayOfWeek in Moscow"] = new(
            "integer",
            "1",
            Op("DayOfWeekDatetimeInteger", ("operand", V(0)), ("zone", V(1))),
            ("datetime", "2024-03-31T22:30:00Z"),
            ("string", "Europe/Moscow")
        ),
        ["startOfDay in Moscow"] = new(
            "datetime",
            "2024-08-14T21:00:00Z",
            Op("StartOfDayDatetime", ("operand", V(0)), ("zone", V(1))),
            ("datetime", "2024-08-15T18:30:15.25Z"),
            ("string", "Europe/Moscow")
        ),
        ["startOfDay on a 23 hour day"] = new(
            "datetime",
            "2024-03-10T05:00:00Z",
            Op("StartOfDayDatetime", ("operand", V(0)), ("zone", V(1))),
            ("datetime", "2024-03-10T12:00:00Z"),
            ("string", "America/New_York")
        ),
        ["startOfHour in the repeated hour"] = new(
            "datetime",
            "2024-10-27T00:00:00Z",
            Op("StartOfHourDatetime", ("operand", V(0)), ("zone", V(1))),
            ("datetime", "2024-10-27T01:30:00Z"),
            ("string", "Europe/Berlin")
        ),
        ["datetimeFromParts in a skipped time"] = new(
            "datetime",
            "2024-03-10T07:00:00Z",
            Op("DatetimeFromPartsDatetime", ("date", V(0)), ("time", V(1)), ("zone", V(2))),
            ("date", "2024-03-10"),
            ("time", "02:30:00"),
            ("string", "America/New_York")
        ),
        ["datetimeFromParts in a repeated time"] = new(
            "datetime",
            "2024-11-03T05:30:00Z",
            Op("DatetimeFromPartsDatetime", ("date", V(0)), ("time", V(1)), ("zone", V(2))),
            ("date", "2024-11-03"),
            ("time", "01:30:00"),
            ("string", "America/New_York")
        ),
        ["asDatetime of a day a zone skipped"] = new(
            "datetime",
            "2011-12-30T10:00:00Z",
            Op("AsDatetimeDateDatetime", ("operand", V(0)), ("zone", V(1))),
            ("date", "2011-12-30"),
            ("string", "Pacific/Apia")
        ),
        ["datetimeAddMonths to a skipped local time"] = new(
            "datetime",
            "2024-03-10T07:00:00Z",
            Op("DatetimeAddMonthsDatetime", ("operand", V(0)), ("months", V(1)), ("zone", V(2))),
            ("datetime", "2024-02-10T07:30:00Z"),
            ("integer", "1"),
            ("string", "America/New_York")
        ),
        ["datetimeAddMonths clamps the local day"] = new(
            "datetime",
            "2024-04-29T22:00:00Z",
            Op("DatetimeAddMonthsDatetime", ("operand", V(0)), ("months", V(1)), ("zone", V(2))),
            ("datetime", "2024-03-30T22:00:00Z"),
            ("integer", "1"),
            ("string", "Europe/Moscow")
        ),
        ["datetimeDiffMonths in a zone"] = new(
            "integer",
            "1",
            Op("DatetimeDiffMonthsInteger", ("left", V(0)), ("right", V(1)), ("zone", V(2))),
            ("datetime", "2024-03-15T16:30:00Z"),
            ("datetime", "2024-02-15T17:00:00Z"),
            ("string", "America/New_York")
        ),
        ["datetimeDiffMonths in UTC"] = new(
            "integer",
            "0",
            Op("DatetimeDiffMonthsInteger", ("left", V(0)), ("right", V(1))),
            ("datetime", "2024-03-15T16:30:00Z"),
            ("datetime", "2024-02-15T17:00:00Z")
        ),
        ["dateAddMonths clamps to a leap day"] = new(
            "date",
            "2024-02-29",
            Op("DateAddMonthsDate", ("operand", V(0)), ("months", V(1))),
            ("date", "2024-01-31"),
            ("integer", "1")
        ),
        ["dateAddMonths a year from a leap day"] = new(
            "date",
            "2025-02-28",
            Op("DateAddMonthsDate", ("operand", V(0)), ("months", V(1))),
            ("date", "2024-02-29"),
            ("integer", "12")
        ),
        ["dateDiffMonths at a month end"] = new(
            "integer",
            "1",
            Op("DateDiffMonthsInteger", ("left", V(0)), ("right", V(1))),
            ("date", "2023-02-28"),
            ("date", "2023-01-31")
        ),
        ["dateDiffMonths in a leap year"] = new(
            "integer",
            "0",
            Op("DateDiffMonthsInteger", ("left", V(0)), ("right", V(1))),
            ("date", "2024-02-28"),
            ("date", "2024-01-31")
        ),
        ["dateDiffMonths swapped is negative"] = new(
            "integer",
            "-1",
            Op("DateDiffMonthsInteger", ("left", V(0)), ("right", V(1))),
            ("date", "2024-01-31"),
            ("date", "2024-02-29")
        ),
        ["dateDiffDays"] = new(
            "integer",
            "-367",
            Op("DateDiffDaysInteger", ("left", V(0)), ("right", V(1))),
            ("date", "2023-12-31"),
            ("date", "2025-01-01")
        ),
        ["timeAddSeconds wraps midnight"] = new(
            "time",
            "01:00:00",
            Op("TimeAddSecondsTime", ("operand", V(0)), ("seconds", V(1))),
            ("time", "23:00:00"),
            ("integer", "7200")
        ),
        ["timeAddSeconds backwards over midnight"] = new(
            "time",
            "23:59:59.5",
            Op("TimeAddSecondsTime", ("operand", V(0)), ("seconds", V(1))),
            ("time", "00:00:00"),
            ("decimal", "-0.5")
        ),
        ["timeAddSeconds rounds to microseconds"] = new(
            "time",
            "00:00:00.000001",
            Op("TimeAddSecondsTime", ("operand", V(0)), ("seconds", V(1))),
            ("time", "00:00:00"),
            ("decimal", "0.0000005")
        ),
        ["timeDiffSeconds does not wrap"] = new(
            "decimal",
            "-0.5",
            Op("TimeDiffSecondsDecimal", ("left", V(0)), ("right", V(1))),
            ("time", "18:30:00"),
            ("time", "18:30:00.5")
        ),
        ["datetimeAddSeconds"] = new(
            "datetime",
            "2024-03-01T00:00:00.25Z",
            Op("DatetimeAddSecondsDatetime", ("operand", V(0)), ("seconds", V(1))),
            ("datetime", "2024-02-29T23:59:59.5Z"),
            ("decimal", "0.75")
        ),
        ["datetimeDiffSeconds"] = new(
            "decimal",
            "86400.000001",
            Op("DatetimeDiffSecondsDecimal", ("left", V(0)), ("right", V(1))),
            ("datetime", "2024-03-01T00:00:00.000001Z"),
            ("datetime", "2024-02-29T00:00:00Z")
        ),
        ["week of the end of December"] = new(
            "integer",
            "1",
            Op("WeekDateInteger", ("operand", V(0))),
            ("date", "2024-12-30")
        ),
        ["weekYear of the end of December"] = new(
            "integer",
            "2025",
            Op("WeekYearDateInteger", ("operand", V(0))),
            ("date", "2024-12-30")
        ),
        ["week of the start of January"] = new(
            "integer",
            "53",
            Op("WeekDateInteger", ("operand", V(0))),
            ("date", "2021-01-01")
        ),
        ["weekYear of the start of January"] = new(
            "integer",
            "2020",
            Op("WeekYearDateInteger", ("operand", V(0))),
            ("date", "2021-01-01")
        ),
        ["dayOfWeek of a Sunday"] = new(
            "integer",
            "7",
            Op("DayOfWeekDateInteger", ("operand", V(0))),
            ("date", "2024-03-31")
        ),
        ["startOfWeek across a year"] = new(
            "date",
            "2024-12-30",
            Op("StartOfWeekDate", ("operand", V(0))),
            ("date", "2025-01-01")
        ),
        ["startOfQuarter of a datetime"] = new(
            "datetime",
            "2024-07-01T00:00:00Z",
            Op("StartOfQuarterDatetime", ("operand", V(0))),
            ("datetime", "2024-08-15T18:30:15.25Z")
        ),
        ["startOfSecond"] = new(
            "datetime",
            "2024-08-15T18:30:15Z",
            Op("StartOfSecondDatetime", ("operand", V(0))),
            ("datetime", "2024-08-15T18:30:15.25Z")
        ),
        ["microsecond of a datetime"] = new(
            "integer",
            "123456",
            Op("MicrosecondDatetimeInteger", ("operand", V(0))),
            ("datetime", "2024-08-15T18:30:15.123456Z")
        ),
        ["timeFromParts with a fraction"] = new(
            "time",
            "18:30:15.25",
            Op("TimeFromPartsTime", ("hour", V(0)), ("minute", V(1)), ("second", V(2))),
            ("integer", "18"),
            ("integer", "30"),
            ("decimal", "15.25")
        ),
        ["timeFromParts rounds half away from zero"] = new(
            "time",
            "00:00:00.000001",
            Op("TimeFromPartsTime", ("hour", V(0)), ("minute", V(1)), ("second", V(2))),
            ("integer", "0"),
            ("integer", "0"),
            ("decimal", "0.0000005")
        ),
        ["timeFromParts second that rounds to 60"] = new(
            "time",
            Error,
            Op("TimeFromPartsTime", ("hour", V(0)), ("minute", V(1)), ("second", V(2))),
            ("integer", "23"),
            ("integer", "59"),
            ("decimal", "59.9999995")
        ),
        ["dateFromParts of a leap day"] = new(
            "date",
            "2024-02-29",
            Op("DateFromPartsDate", ("year", V(0)), ("month", V(1)), ("day", V(2))),
            ("integer", "2024"),
            ("integer", "2"),
            ("integer", "29")
        ),
        ["dateFromParts of a day in a common year"] = new(
            "date",
            Error,
            Op("DateFromPartsDate", ("year", V(0)), ("month", V(1)), ("day", V(2))),
            ("integer", "2023"),
            ("integer", "2"),
            ("integer", "29")
        ),
        ["asString of a date below year 1000"] = new(
            "string",
            "0987-01-31",
            Op("AsStringDateString", ("operand", V(0))),
            ("date", "0987-01-31")
        ),
        ["asString of a time with a fraction"] = new(
            "string",
            "18:30:00.125",
            Op("AsStringTimeString", ("operand", V(0))),
            ("time", "18:30:00.125")
        ),
        ["asString of a whole time"] = new(
            "string",
            "18:30:00",
            Op("AsStringTimeString", ("operand", V(0))),
            ("time", "18:30:00")
        ),
        ["asString of a decimal drops trailing zeros"] = new(
            "string",
            "20",
            Op(
                "AsStringDecimalString",
                (
                    "operand",
                    Op("MultiplyDecimal", ("values", new[] { V(0), V(1) }))
                )
            ),
            ("decimal", "2.5"),
            ("decimal", "8")
        ),
        ["asString of a whole decimal"] = new(
            "string",
            "1200",
            Op(
                "AsStringDecimalString",
                (
                    "operand",
                    Op("MultiplyDecimal", ("values", new[] { V(0), V(1) }))
                )
            ),
            ("decimal", "2.5"),
            ("integer", "480")
        ),
        ["asString of a datetime"] = new(
            "string",
            "2024-01-31T18:30:00Z",
            Op("AsStringDatetimeString", ("operand", V(0))),
            ("datetime", "2024-01-31T18:30:00Z")
        ),
        ["asString of a boolean"] = new(
            "string",
            "true",
            Op("AsStringBooleanString", ("operand", V(0))),
            ("boolean", "true")
        ),
        ["asDecimal of an integer"] = new(
            "decimal",
            "9223372036854775807",
            Op("AsDecimalIntegerDecimal", ("operand", V(0))),
            ("integer", "9223372036854775807")
        ),
        ["asDatetime of a string"] = new(
            "datetime",
            "2024-01-31T18:30:00.125Z",
            Op("AsDatetimeStringDatetime", ("operand", V(0))),
            ("string", "2024-01-31T18:30:00.125Z")
        ),
        ["asUuid of a string"] = new(
            "uuid",
            "3f2a6c1e-8b4d-4e2a-9c1f-1a2b3c4d5e6f",
            Op("AsUuidUuid", ("operand", V(0))),
            ("string", "3f2a6c1e-8b4d-4e2a-9c1f-1a2b3c4d5e6f")
        ),
        ["tryAsInteger of a leading zero"] = new(
            "integer",
            Null,
            Named("TryAsInteger", true, ("operand", V(0))),
            ("string", "007")
        ),
        ["tryAsDate of a day that does not exist"] = new(
            "date",
            Null,
            Named("TryAsDate", true, ("operand", V(0))),
            ("string", "2024-02-30")
        ),
        ["tryAsDecimal of a literal"] = new(
            "decimal",
            "1.5",
            Named("TryAsDecimal", true, ("operand", V(0))),
            ("string", "1.5")
        ),
        ["tryAsDecimal of a trailing zero"] = new(
            "decimal",
            Null,
            Named("TryAsDecimal", true, ("operand", V(0))),
            ("string", "1.50")
        ),
        ["tryAsBoolean of capitals"] = new(
            "boolean",
            Null,
            Named("TryAsBoolean", true, ("operand", V(0))),
            ("string", "TRUE")
        ),
        ["tryAsDatetime with an offset"] = new(
            "datetime",
            Null,
            Named("TryAsDatetime", true, ("operand", V(0))),
            ("string", "2024-01-31T18:30:00+00:00")
        ),
        ["tryAsInteger of null"] = new(
            "integer",
            Null,
            Named("TryAsInteger", true, ("operand", V(0))),
            ("string", null)
        ),
    };

    // "Time zones": local dates and times, local periods (a 23 hour day, a
    // repeated hour), a local time that never occurs gives the first instant
    // at or after it, a skipped day gives the first instant after it, months
    // in a local calendar, and a null zone gives null.
    [Theory]
    [InlineData("asDate in Moscow")]
    [InlineData("asTime in Kathmandu")]
    [InlineData("asTime with a null zone")]
    [InlineData("dayOfWeek in Moscow")]
    [InlineData("startOfDay in Moscow")]
    [InlineData("startOfDay on a 23 hour day")]
    [InlineData("startOfHour in the repeated hour")]
    [InlineData("datetimeFromParts in a skipped time")]
    [InlineData("datetimeFromParts in a repeated time")]
    [InlineData("asDatetime of a day a zone skipped")]
    [InlineData("datetimeAddMonths to a skipped local time")]
    [InlineData("datetimeAddMonths clamps the local day")]
    [InlineData("datetimeDiffMonths in a zone")]
    public void ZonesAndLocalPeriodsAreTheSameInEveryForm(string name)
    {
        Cases[name].CheckForms(typeof(OperandParityTemporalTests), name);
    }

    // "Dates and times": months clamp to the end of the month and are counted
    // as the inverse, ISO weeks go with weekYear, startOf and parts are built
    // from exact ranges, and day counts are calendar days.
    [Theory]
    [InlineData("datetimeDiffMonths in UTC")]
    [InlineData("dateAddMonths clamps to a leap day")]
    [InlineData("dateAddMonths a year from a leap day")]
    [InlineData("dateDiffMonths at a month end")]
    [InlineData("dateDiffMonths in a leap year")]
    [InlineData("dateDiffMonths swapped is negative")]
    [InlineData("dateDiffDays")]
    [InlineData("timeAddSeconds rounds to microseconds")]
    [InlineData("week of the end of December")]
    [InlineData("weekYear of the end of December")]
    [InlineData("week of the start of January")]
    [InlineData("weekYear of the start of January")]
    [InlineData("dayOfWeek of a Sunday")]
    [InlineData("startOfWeek across a year")]
    [InlineData("startOfQuarter of a datetime")]
    [InlineData("startOfSecond")]
    [InlineData("microsecond of a datetime")]
    [InlineData("timeFromParts with a fraction")]
    [InlineData("timeFromParts rounds half away from zero")]
    [InlineData("timeFromParts second that rounds to 60")]
    [InlineData("dateFromParts of a leap day")]
    [InlineData("dateFromParts of a day in a common year")]
    public void CalendarOperatorsAreTheSameInEveryForm(string name)
    {
        Cases[name].CheckForms(typeof(OperandParityTemporalTests), name);
    }

    // "time wraps around midnight", differences do not wrap, and seconds are
    // rounded to microseconds half away from zero.
    [Theory]
    [InlineData("timeAddSeconds wraps midnight")]
    [InlineData("timeAddSeconds backwards over midnight")]
    [InlineData("timeDiffSeconds does not wrap")]
    [InlineData("datetimeAddSeconds")]
    [InlineData("datetimeDiffSeconds")]
    public void ClockOperatorsAreTheSameInEveryForm(string name)
    {
        Cases[name].CheckForms(typeof(OperandParityTemporalTests), name);
    }

    // "Conversion results": the one spelling of each type, and tryAs gives
    // null for text that is not that spelling or for null.
    [Theory]
    [InlineData("asString of a date below year 1000")]
    [InlineData("asString of a time with a fraction")]
    [InlineData("asString of a whole time")]
    [InlineData("asString of a decimal drops trailing zeros")]
    [InlineData("asString of a whole decimal")]
    [InlineData("asString of a datetime")]
    [InlineData("asString of a boolean")]
    [InlineData("asDecimal of an integer")]
    [InlineData("asDatetime of a string")]
    [InlineData("asUuid of a string")]
    [InlineData("tryAsInteger of a leading zero")]
    [InlineData("tryAsDate of a day that does not exist")]
    [InlineData("tryAsDecimal of a literal")]
    [InlineData("tryAsDecimal of a trailing zero")]
    [InlineData("tryAsBoolean of capitals")]
    [InlineData("tryAsDatetime with an offset")]
    [InlineData("tryAsInteger of null")]
    public void ConversionsAreTheSameInEveryForm(string name)
    {
        Cases[name].CheckForms(typeof(OperandParityTemporalTests), name);
    }
}
