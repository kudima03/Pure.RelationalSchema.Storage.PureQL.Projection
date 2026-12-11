using Pure.RelationalSchema.Storage.PureQL.Projection.Tests.Data;
using static Pure.RelationalSchema.Storage.PureQL.Projection.Tests.Data.ParityCase;

namespace Pure.RelationalSchema.Storage.PureQL.Projection.Tests.Semantics;

// Comparisons, ordering, null handling, conditionals, text matching and
// regular expressions give the value the specification defines, whatever their
// operands are made of (literals, cells, parameters, a mix; ParityCase.Forms).
public sealed class OperandParityLogicTests
{
    private const string Face = "\U0001F600";

    private static readonly Dictionary<string, ParityCase> Cases = new()
    {
        ["two nulls are at least each other"] = new(
            "boolean",
            "true",
            Named("GreaterThanOrEqualDecimal", false, ("left", V(0)), ("right", V(1))),
            ("integer", null),
            ("integer", null)
        ),
        ["two nulls are at most each other"] = new(
            "boolean",
            "true",
            Named("LessThanOrEqualDecimal", false, ("left", V(0)), ("right", V(1))),
            ("decimal", null),
            ("decimal", null)
        ),
        ["two nulls are not greater"] = new(
            "boolean",
            "false",
            Named("GreaterThanDecimal", false, ("left", V(0)), ("right", V(1))),
            ("integer", null),
            ("integer", null)
        ),
        ["two null strings are at least each other"] = new(
            "boolean",
            "true",
            Named("GreaterThanOrEqualString", false, ("left", V(0)), ("right", V(1))),
            ("string", null),
            ("string", null)
        ),
        ["two null dates are at most each other"] = new(
            "boolean",
            "true",
            Named("LessThanOrEqualDate", false, ("left", V(0)), ("right", V(1))),
            ("date", null),
            ("date", null)
        ),
        ["two null uuids are at least each other"] = new(
            "boolean",
            "true",
            Named("GreaterThanOrEqualUuid", false, ("left", V(0)), ("right", V(1))),
            ("uuid", null),
            ("uuid", null)
        ),
        ["a value is not at most null"] = new(
            "boolean",
            "false",
            Named("LessThanOrEqualDecimal", false, ("left", V(0)), ("right", V(1))),
            ("integer", "5"),
            ("integer", null)
        ),
        ["null is not at least a value"] = new(
            "boolean",
            "false",
            Named("GreaterThanOrEqualString", false, ("left", V(0)), ("right", V(1))),
            ("string", null),
            ("string", "a")
        ),
        ["null is not less than a value"] = new(
            "boolean",
            "false",
            Named("LessThanDatetime", false, ("left", V(0)), ("right", V(1))),
            ("datetime", null),
            ("datetime", "2024-01-01T00:00:00Z")
        ),
        ["two nulls are equal"] = new(
            "boolean",
            "true",
            Named("EqualString", false, ("left", V(0)), ("right", V(1))),
            ("string", null),
            ("string", null)
        ),
        ["null differs from a value"] = new(
            "boolean",
            "true",
            Named("NotEqualDecimal", false, ("left", V(0)), ("right", V(1))),
            ("integer", null),
            ("integer", "5")
        ),
        ["an integer equals the same decimal"] = new(
            "boolean",
            "true",
            Named("EqualDecimal", false, ("left", V(0)), ("right", V(1))),
            ("decimal", "2"),
            ("decimal", "2")
        ),
        ["a supplementary character is not less than U+FFFD"] = new(
            "boolean",
            "false",
            Named("LessThanString", false, ("left", V(0)), ("right", V(1))),
            ("string", Face),
            ("string", "\uFFFD")
        ),
        ["a supplementary character is greater than U+FFFD"] = new(
            "boolean",
            "true",
            Named("GreaterThanString", false, ("left", V(0)), ("right", V(1))),
            ("string", Face),
            ("string", "\uFFFD")
        ),
        ["U+FFFD is at most a supplementary character"] = new(
            "boolean",
            "true",
            Named("LessThanOrEqualString", false, ("left", V(0)), ("right", V(1))),
            ("string", "\uFFFD"),
            ("string", Face)
        ),
        ["a prefix sorts before the longer string"] = new(
            "boolean",
            "true",
            Named("LessThanString", false, ("left", V(0)), ("right", V(1))),
            ("string", "ab"),
            ("string", "ab\u0000")
        ),
        ["a lower case letter is after an upper case one"] = new(
            "boolean",
            "true",
            Named("GreaterThanString", false, ("left", V(0)), ("right", V(1))),
            ("string", "a"),
            ("string", "B")
        ),
        ["false is before true"] = new(
            "boolean",
            "true",
            Named("LessThanBoolean", false, ("left", V(0)), ("right", V(1))),
            ("boolean", "false"),
            ("boolean", "true")
        ),
        ["a uuid with a high first byte is greater"] = new(
            "boolean",
            "true",
            Named("GreaterThanUuid", false, ("left", V(0)), ("right", V(1))),
            ("uuid", "80000000-0000-0000-0000-000000000000"),
            ("uuid", "7fffffff-ffff-ffff-ffff-ffffffffffff")
        ),
        ["uuids compare by the bytes read in order"] = new(
            "boolean",
            "true",
            Named("LessThanUuid", false, ("left", V(0)), ("right", V(1))),
            ("uuid", "00000000-0000-0000-0000-0000000000ff"),
            ("uuid", "00000000-0000-0000-0000-000000000100")
        ),
        ["a time is before a later time"] = new(
            "boolean",
            "true",
            Named("LessThanTime", false, ("left", V(0)), ("right", V(1))),
            ("time", "00:00:00"),
            ("time", "23:59:59.999999")
        ),
        ["a time after midnight is not less"] = new(
            "boolean",
            "false",
            Named("LessThanTime", false, ("left", V(0)), ("right", V(1))),
            ("time", "23:59:59.999999"),
            ("time", "00:00:00")
        ),
        ["greatest of strings by code point"] = new(
            "string",
            Face,
            Op("GreatestString", ("values", new[] { V(0), V(1) })),
            ("string", Face),
            ("string", "\uFFFD")
        ),
        ["least of strings by code point"] = new(
            "string",
            "\uFFFD",
            Op("LeastString", ("values", new[] { V(0), V(1) })),
            ("string", Face),
            ("string", "\uFFFD")
        ),
        ["greatest of an integer and a decimal"] = new(
            "decimal",
            "2.5",
            Op("GreatestDecimal", ("values", new[] { V(0), V(1) })),
            ("integer", "2"),
            ("decimal", "2.5")
        ),
        ["greatest skips nothing: null makes null"] = new(
            "integer",
            Null,
            Op("GreatestInteger", ("values", new[] { V(0), V(1), V(2) })),
            ("integer", "1"),
            ("integer", null),
            ("integer", "3")
        ),
        ["least of dates"] = new(
            "date",
            "0001-01-01",
            Op("LeastDate", ("values", new[] { V(0), V(1) })),
            ("date", "0001-01-01"),
            ("date", "9999-12-31")
        ),
        ["least of uuids"] = new(
            "uuid",
            "00000000-0000-0000-0000-0000000000ff",
            Op("LeastUuid", ("values", new[] { V(0), V(1) })),
            ("uuid", "00000000-0000-0000-0000-0000000000ff"),
            ("uuid", "00000000-0000-0000-0000-000000000100")
        ),
        ["coalesce takes the first value"] = new(
            "integer",
            "5",
            Every("CoalesceInteger", ("values", new[] { V(0), V(1), V(2) })),
            ("integer", null),
            ("integer", "5"),
            ("integer", "7")
        ),
        ["coalesce of only nulls is null"] = new(
            "integer",
            Null,
            Every("CoalesceInteger", ("values", new[] { V(0), V(1) })),
            ("integer", null),
            ("integer", null)
        ),
        ["coalesce of a null decimal and an integer"] = new(
            "decimal",
            "2",
            Every("CoalesceDecimal", ("values", new[] { V(0), V(1) })),
            ("decimal", null),
            ("integer", "2")
        ),
        ["nullIfEqual of equal numbers"] = new(
            "integer",
            Null,
            Named("NullIfEqualIntegerNullable", true, ("left", V(0)), ("right", V(1))),
            ("integer", "2"),
            ("decimal", "2")
        ),
        ["nullIfEqual keeps the left integer"] = new(
            "integer",
            "3",
            Named("NullIfEqualIntegerNullable", true, ("left", V(0)), ("right", V(1))),
            ("integer", "3"),
            ("decimal", "2.5")
        ),
        ["nullIfEqual of two nulls"] = new(
            "integer",
            Null,
            Named("NullIfEqualIntegerNullable", true, ("left", V(0)), ("right", V(1))),
            ("integer", null),
            ("decimal", null)
        ),
        ["nullIfEqual of a value and null"] = new(
            "integer",
            "3",
            Named("NullIfEqualIntegerNullable", true, ("left", V(0)), ("right", V(1))),
            ("integer", "3"),
            ("decimal", null)
        ),
        ["nullIfEqual of an empty string"] = new(
            "string",
            Null,
            Named("NullIfEqualStringNullable", true, ("left", V(0)), ("right", V(1))),
            ("string", "a"),
            ("string", "a")
        ),
        ["if takes the branch of a true condition"] = new(
            "decimal",
            "1",
            Over(["then", "else"], "IfDecimal", ("then", V(0)), ("else", V(1)), ("condition", Required(2))),
            ("integer", "1"),
            ("decimal", "2.5"),
            ("boolean", "true")
        ),
        ["if takes the branch of a false condition"] = new(
            "decimal",
            "2.5",
            Over(["then", "else"], "IfDecimal", ("then", V(0)), ("else", V(1)), ("condition", Required(2))),
            ("integer", "1"),
            ("decimal", "2.5"),
            ("boolean", "false")
        ),
        ["if gives null when the branch taken is null"] = new(
            "integer",
            Null,
            Over(["then", "else"], "IfInteger", ("then", V(0)), ("else", V(1)), ("condition", Required(2))),
            ("integer", null),
            ("integer", "1"),
            ("boolean", "true")
        ),
        ["if does not evaluate the branch not taken"] = new(
            "integer",
            "1",
            Over(["then", "else"], "IfInteger", ("then", V(0)), ("else", Op("IntegerDivideInteger", ("left", V(0)), ("right", V(1)))), ("condition", Required(2))),
            ("integer", "1"),
            ("integer", "0"),
            ("boolean", "true")
        ),
        ["not"] = new(
            "boolean",
            "false",
            Named("Not", false, ("condition", Required(0))),
            ("boolean", "true")
        ),
        ["and of comparisons"] = new(
            "boolean",
            "false",
            Named("And", false, ("conditions", new[] { Required(0), Required(1) })),
            ("boolean", "true"),
            ("boolean", "false")
        ),
        ["or of comparisons"] = new(
            "boolean",
            "true",
            Named("Or", false, ("conditions", new[] { Required(0), Required(1) })),
            ("boolean", "false"),
            ("boolean", "true")
        ),
        ["contains of null is false"] = new(
            "boolean",
            "false",
            Named("Contains", false, ("operand", V(0)), ("pattern", V(1))),
            ("string", null),
            ("string", null)
        ),
        ["contains with an empty pattern"] = new(
            "boolean",
            "true",
            Named("Contains", false, ("operand", V(0)), ("pattern", V(1))),
            ("string", "abc"),
            ("string", "")
        ),
        ["contains takes a percent sign literally"] = new(
            "boolean",
            "true",
            Named("Contains", false, ("operand", V(0)), ("pattern", V(1))),
            ("string", "100%"),
            ("string", "%")
        ),
        ["contains does not match a wildcard"] = new(
            "boolean",
            "false",
            Named("Contains", false, ("operand", V(0)), ("pattern", V(1))),
            ("string", "abc"),
            ("string", "a_c")
        ),
        ["startsWith with an empty pattern"] = new(
            "boolean",
            "true",
            Named("StartsWith", false, ("operand", V(0)), ("pattern", V(1))),
            ("string", "abc"),
            ("string", "")
        ),
        ["endsWith a supplementary character"] = new(
            "boolean",
            "true",
            Named("EndsWith", false, ("operand", V(0)), ("pattern", V(1))),
            ("string", "a" + Face + ""),
            ("string", Face)
        ),
        ["startsWith does not fold case"] = new(
            "boolean",
            "false",
            Named("StartsWith", false, ("operand", V(0)), ("pattern", V(1))),
            ("string", "Abc"),
            ("string", "a")
        ),
        ["matchesRegex of null is false"] = new(
            "boolean",
            "false",
            Named("MatchesRegex", false, ("operand", V(0)), ("pattern", Fixed(1))),
            ("string", null),
            ("string", "a")
        ),
        ["matchesRegex anywhere"] = new(
            "boolean",
            "true",
            Named("MatchesRegex", false, ("operand", V(0)), ("pattern", Fixed(1))),
            ("string", "cabd"),
            ("string", "ab")
        ),
        ["a dot does not match a line feed"] = new(
            "boolean",
            "false",
            Named("MatchesRegex", false, ("operand", V(0)), ("pattern", Fixed(1))),
            ("string", "\n"),
            ("string", "^.$")
        ),
        ["a dollar does not match before a final line feed"] = new(
            "boolean",
            "false",
            Named("MatchesRegex", false, ("operand", V(0)), ("pattern", Fixed(1))),
            ("string", "a\n"),
            ("string", "a$")
        ),
        ["a word character is ASCII"] = new(
            "boolean",
            "false",
            Named("MatchesRegex", false, ("operand", V(0)), ("pattern", Fixed(1))),
            ("string", "\u00E9"),
            ("string", "^\\w$")
        ),
        ["a dot matches a supplementary character once"] = new(
            "boolean",
            "true",
            Named("MatchesRegex", false, ("operand", V(0)), ("pattern", Fixed(1))),
            ("string", Face),
            ("string", "^.$")
        ),
        ["extractRegex takes the first alternative"] = new(
            "string",
            "a",
            Named("ExtractRegex", true, ("operand", V(0)), ("pattern", Fixed(1))),
            ("string", "ab"),
            ("string", "a|ab")
        ),
        ["extractRegex of a group"] = new(
            "string",
            "example.com",
            Named("ExtractRegex", true, ("operand", V(0)), ("pattern", Fixed(1)), ("group", Fixed(2))),
            ("string", "ann@example.com"),
            ("string", "@(.+)$"),
            ("integer", "1")
        ),
        ["extractRegex of a group that took no part"] = new(
            "string",
            Null,
            Named("ExtractRegex", true, ("operand", V(0)), ("pattern", Fixed(1)), ("group", Fixed(2))),
            ("string", "b"),
            ("string", "(a)|(b)"),
            ("integer", "1")
        ),
        ["extractRegex of an empty match is not null"] = new(
            "string",
            "",
            Named("ExtractRegex", true, ("operand", V(0)), ("pattern", Fixed(1))),
            ("string", "abc"),
            ("string", "x*")
        ),
        ["extractRegex of null"] = new(
            "string",
            Null,
            Named("ExtractRegex", true, ("operand", V(0)), ("pattern", Fixed(1))),
            ("string", null),
            ("string", "a")
        ),
        ["replaceRegex of white space"] = new(
            "string",
            "a b c",
            Op("ReplaceRegexString", ("operand", V(0)), ("pattern", Fixed(1)), ("replacement", V(2))),
            ("string", "a  b   c"),
            ("string", "\\s+"),
            ("string", " ")
        ),
        ["replaceRegex after an empty match"] = new(
            "string",
            "-a-b-c-",
            Op("ReplaceRegexString", ("operand", V(0)), ("pattern", Fixed(1)), ("replacement", V(2))),
            ("string", "abc"),
            ("string", "x*"),
            ("string", "-")
        ),
        ["replaceRegex by code point"] = new(
            "string",
            "---",
            Op("ReplaceRegexString", ("operand", V(0)), ("pattern", Fixed(1)), ("replacement", V(2))),
            ("string", "a" + Face + "b"),
            ("string", "."),
            ("string", "-")
        ),
        ["replaceRegex replacement is literal text"] = new(
            "string",
            "x$1y",
            Op("ReplaceRegexString", ("operand", V(0)), ("pattern", Fixed(1)), ("replacement", V(2))),
            ("string", "xay"),
            ("string", "a"),
            ("string", "$1")
        ),
    };

    // "Null semantics" and "Ordering and equality": two nulls are equal, so they
    // are at least and at most each other and neither greater nor less; one
    // null makes every ordering comparison false and notEqual true.
    [Theory]
    [InlineData("two nulls are at least each other")]
    [InlineData("two nulls are at most each other")]
    [InlineData("two nulls are not greater")]
    [InlineData("two null strings are at least each other")]
    [InlineData("two null dates are at most each other")]
    [InlineData("two null uuids are at least each other")]
    [InlineData("a value is not at most null")]
    [InlineData("null is not at least a value")]
    [InlineData("null is not less than a value")]
    [InlineData("two nulls are equal")]
    [InlineData("null differs from a value")]
    [InlineData("an integer equals the same decimal")]
    [InlineData("nullIfEqual of two nulls")]
    public void ComparisonsOfNullAreTheSameInEveryForm(string name)
    {
        Cases[name].CheckForms(typeof(OperandParityLogicTests), name);
    }

    // "lexicographic by code point" (a character beyond U+FFFF is after U+FFFD,
    // though UTF-16 puts it before), a prefix sorts first, false before true, a
    // uuid by its bytes in order, a time from midnight.
    [Theory]
    [InlineData("a supplementary character is not less than U+FFFD")]
    [InlineData("a supplementary character is greater than U+FFFD")]
    [InlineData("U+FFFD is at most a supplementary character")]
    [InlineData("a prefix sorts before the longer string")]
    [InlineData("a lower case letter is after an upper case one")]
    [InlineData("false is before true")]
    [InlineData("a uuid with a high first byte is greater")]
    [InlineData("uuids compare by the bytes read in order")]
    [InlineData("a time is before a later time")]
    [InlineData("a time after midnight is not less")]
    public void OrderingIsTheSameInEveryForm(string name)
    {
        Cases[name].CheckForms(typeof(OperandParityLogicTests), name);
    }

    // "greatest and least ... by the order of T; decimal if any operand is",
    // lifted: a null operand makes the result null.
    [Theory]
    [InlineData("two nulls are at least each other")]
    [InlineData("two null strings are at least each other")]
    [InlineData("two null uuids are at least each other")]
    [InlineData("null is not at least a value")]
    [InlineData("greatest of strings by code point")]
    [InlineData("least of strings by code point")]
    [InlineData("greatest of an integer and a decimal")]
    [InlineData("greatest skips nothing: null makes null")]
    [InlineData("least of dates")]
    [InlineData("least of uuids")]
    public void GreatestAndLeastAreTheSameInEveryForm(string name)
    {
        Cases[name].CheckForms(typeof(OperandParityLogicTests), name);
    }

    // "coalesce", "nullIfEqual" (null when equal as equal compares them, the
    // type of left kept), "if" (the value of the branch taken only) and the
    // boolean operators.
    [Theory]
    [InlineData("coalesce takes the first value")]
    [InlineData("coalesce of only nulls is null")]
    [InlineData("coalesce of a null decimal and an integer")]
    [InlineData("nullIfEqual of equal numbers")]
    [InlineData("nullIfEqual keeps the left integer")]
    [InlineData("nullIfEqual of a value and null")]
    [InlineData("nullIfEqual of an empty string")]
    [InlineData("if takes the branch of a true condition")]
    [InlineData("if takes the branch of a false condition")]
    [InlineData("if gives null when the branch taken is null")]
    [InlineData("if does not evaluate the branch not taken")]
    [InlineData("not")]
    [InlineData("and of comparisons")]
    [InlineData("or of comparisons")]
    [InlineData("contains does not match a wildcard")]
    [InlineData("startsWith does not fold case")]
    [InlineData("extractRegex of an empty match is not null")]
    public void ConditionalsAreTheSameInEveryForm(string name)
    {
        Cases[name].CheckForms(typeof(OperandParityLogicTests), name);
    }

    // "contains, startsWith and endsWith": by code point, literal text, an empty
    // pattern matches every non-null operand, false for null.
    [Theory]
    [InlineData("contains of null is false")]
    [InlineData("contains with an empty pattern")]
    [InlineData("contains takes a percent sign literally")]
    [InlineData("contains does not match a wildcard")]
    [InlineData("startsWith with an empty pattern")]
    [InlineData("endsWith a supplementary character")]
    [InlineData("startsWith does not fold case")]
    public void TextMatchingIsTheSameInEveryForm(string name)
    {
        Cases[name].CheckForms(typeof(OperandParityLogicTests), name);
    }

    // "Regular expressions": dot, dollar and the ASCII classes, the leftmost
    // first alternative, groups that took no part, empty matches, matching by
    // code point and a replacement that is literal text.
    [Theory]
    [InlineData("matchesRegex of null is false")]
    [InlineData("matchesRegex anywhere")]
    [InlineData("a dot does not match a line feed")]
    [InlineData("a dollar does not match before a final line feed")]
    [InlineData("a word character is ASCII")]
    [InlineData("a dot matches a supplementary character once")]
    [InlineData("extractRegex takes the first alternative")]
    [InlineData("extractRegex of a group")]
    [InlineData("extractRegex of a group that took no part")]
    [InlineData("extractRegex of null")]
    [InlineData("replaceRegex of white space")]
    [InlineData("replaceRegex after an empty match")]
    [InlineData("replaceRegex by code point")]
    [InlineData("replaceRegex replacement is literal text")]
    public void RegularExpressionsAreTheSameInEveryForm(string name)
    {
        Cases[name].CheckForms(typeof(OperandParityLogicTests), name);
    }
}
