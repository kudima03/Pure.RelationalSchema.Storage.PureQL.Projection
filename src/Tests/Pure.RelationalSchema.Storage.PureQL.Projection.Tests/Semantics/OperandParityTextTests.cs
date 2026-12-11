using Pure.RelationalSchema.Storage.PureQL.Projection.Tests.Data;
using PureQL.CSharp.Model;
using static Pure.RelationalSchema.Storage.PureQL.Projection.Tests.Data.ParityCase;

namespace Pure.RelationalSchema.Storage.PureQL.Projection.Tests.Semantics;

// A string operator gives the value the specification defines for its operands
// wherever they come from (literals folded at build time, stored cells,
// parameters, a mix; ParityCase.Forms), in the code points of "Strings": the
// face U+1F600 is one position, though UTF-16 holds it in two units.
public sealed class OperandParityTextTests
{
    private const string Face = "\U0001F600";

    private static readonly Dictionary<string, ParityCase> Cases = new()
    {
        ["length counts a surrogate pair once"] = new(
            "integer",
            "3",
            Op("LengthInteger", ("operand", V(0))),
            ("string", "a" + Face + "b")
        ),
        ["length counts every code point of a combining sequence"] = new(
            "integer",
            "2",
            Op("LengthInteger", ("operand", V(0))),
            ("string", "é")
        ),
        ["substring in code points"] = new(
            "string",
            Face + "b" + Face,
            Op("SubstringString", ("operand", V(0)), ("start", V(1)), ("length", V(2))),
            ("string", "a" + Face + "b" + Face + "c"),
            ("integer", "2"),
            ("integer", "3")
        ),
        ["substring length past the end"] = new(
            "string",
            "lo",
            Op("SubstringString", ("operand", V(0)), ("start", V(1)), ("length", V(2))),
            ("string", "hello"),
            ("integer", "4"),
            ("integer", "10")
        ),
        ["substring start past the end"] = new(
            "string",
            "",
            Op("SubstringString", ("operand", V(0)), ("start", V(1))),
            ("string", "hello"),
            ("integer", "6")
        ),
        ["substring of null start"] = new(
            "string",
            Null,
            Op("SubstringString", ("operand", V(0)), ("start", V(1))),
            ("string", "hello"),
            ("integer", null)
        ),
        ["upper of sharp s"] = new(
            "string",
            "STRASSE",
            Op("UpperString", ("operand", V(0))),
            ("string", "straße")
        ),
        ["lower of a final sigma"] = new(
            "string",
            "οδος",
            Op("LowerString", ("operand", V(0))),
            ("string", "ΟΔΟΣ")
        ),
        ["foldCase of sharp s"] = new(
            "string",
            "strasse",
            Op("FoldCaseString", ("operand", V(0))),
            ("string", "Straße")
        ),
        ["reverse by code points"] = new(
            "string",
            "b" + Face + "a",
            Op("ReverseString", ("operand", V(0))),
            ("string", "a" + Face + "b")
        ),
        ["replace does not search the text it puts in"] = new(
            "string",
            "ba",
            Op("ReplaceString", ("operand", V(0)), ("pattern", V(1)), ("replacement", V(2))),
            ("string", "aaa"),
            ("string", "aa"),
            ("string", "b")
        ),
        ["replace a surrogate pair"] = new(
            "string",
            "a-b-",
            Op("ReplaceString", ("operand", V(0)), ("pattern", V(1)), ("replacement", V(2))),
            ("string", "a" + Face + "b" + Face),
            ("string", Face),
            ("string", "-")
        ),
        ["position counts code points"] = new(
            "integer",
            "4",
            Op("PositionInteger", ("operand", V(0)), ("pattern", V(1))),
            ("string", "a" + Face + "bc"),
            ("string", "c")
        ),
        ["position from a start"] = new(
            "integer",
            "4",
            Op("PositionInteger", ("operand", V(0)), ("pattern", V(1)), ("start", V(2))),
            ("string", "banana"),
            ("string", "an"),
            ("integer", "3")
        ),
        ["padStart cuts the last fill"] = new(
            "string",
            "xyxabc",
            Op("PadStartString", ("operand", V(0)), ("length", V(1)), ("fill", V(2))),
            ("string", "abc"),
            ("integer", "6"),
            ("string", "xy")
        ),
        ["padEnd cuts a fill between code points"] = new(
            "string",
            Face + Face + "x",
            Op("PadEndString", ("operand", V(0)), ("length", V(1)), ("fill", V(2))),
            ("string", Face),
            ("integer", "3"),
            ("string", Face + "x")
        ),
        ["splitPart from the end"] = new(
            "string",
            "c",
            Op("SplitPartString", ("operand", V(0)), ("delimiter", V(1)), ("index", V(2))),
            ("string", "a-b-c"),
            ("string", "-"),
            ("integer", "-1")
        ),
        ["repeat"] = new(
            "string",
            "ababab",
            Op("RepeatString", ("operand", V(0)), ("count", V(1))),
            ("string", "ab"),
            ("integer", "3")
        ),
        ["trimStart takes the longest removable"] = new(
            "string",
            "",
            Op(
                "TrimStartString",
                ("operand", V(0)),
                ("removables", new[] { Required(1), Required(2) })
            ),
            ("string", "abab"),
            ("string", "a"),
            ("string", "ab")
        ),
        ["trimEnd of a number"] = new(
            "string",
            "12.5",
            Op(
                "TrimEndString",
                ("operand", V(0)),
                ("removables", new[] { Required(1), Required(2), Required(3) })
            ),
            ("string", "12.50 USD"),
            ("string", " USD"),
            ("string", "0"),
            ("string", ".")
        ),
        ["concat with null is null"] = new(
            "string",
            Null,
            Op("ConcatString", ("values", new[] { V(0), V(1) })),
            ("string", "a"),
            ("string", null)
        ),
        ["concatWith skips null"] = new(
            "string",
            "Ann Lee",
            Named("ConcatWith", false, ("values", new[] { V(0), V(1), V(2) }), ("separator", Required(3))),
            ("string", "Ann"),
            ("string", null),
            ("string", "Lee"),
            ("string", " ")
        ),
        ["concatWith of only nulls is empty"] = new(
            "string",
            "",
            Named("ConcatWith", false, ("values", new[] { V(0), V(1) }), ("separator", Required(2))),
            ("string", null),
            ("string", null),
            ("string", "-")
        ),
        ["normalize composes"] = new(
            "string",
            "é",
            Op("NormalizeString", ("operand", V(0)), ("form", NormalizationForm.NFC)),
            ("string", "é")
        ),
        ["removeDiacritics"] = new(
            "string",
            "Creme Brulee",
            Op("RemoveDiacriticsString", ("operand", V(0))),
            ("string", "Crème Brûlée")
        ),
    };

    // "length is the number of code points", so a character outside the Basic
    // Multilingual Plane counts once and a combining sequence counts each of
    // its code points.
    [Theory]
    [InlineData("length counts a surrogate pair once")]
    [InlineData("length counts every code point of a combining sequence")]
    [InlineData("position counts code points")]
    public void CountsAndPositionsAreInCodePointsInEveryForm(string name)
    {
        Cases[name].CheckForms(typeof(OperandParityTextTests), name);
    }

    // "Positions are code points", "a length that runs past the end gives the
    // rest", "a start past the end gives the empty string", and the result is
    // null when start is null.
    [Theory]
    [InlineData("substring in code points")]
    [InlineData("substring length past the end")]
    [InlineData("substring start past the end")]
    [InlineData("substring of null start")]
    [InlineData("position from a start")]
    public void SubstringsAreTheSameInEveryForm(string name)
    {
        Cases[name].CheckForms(typeof(OperandParityTextTests), name);
    }

    // The full case mappings of "upper and lower" (STRASSE, a final sigma) and
    // of foldCase (strasse), "no locale".
    [Theory]
    [InlineData("upper of sharp s")]
    [InlineData("lower of a final sigma")]
    [InlineData("foldCase of sharp s")]
    [InlineData("normalize composes")]
    [InlineData("removeDiacritics")]
    public void CaseAndNormalizationAreTheSameInEveryForm(string name)
    {
        Cases[name].CheckForms(typeof(OperandParityTextTests), name);
    }

    // "reverse works on code points", replace "matched code point by code
    // point", "the text put in is not searched again", padding by code
    // points with the last repetition cut, splitPart's negative index and
    // repeat.
    [Theory]
    [InlineData("reverse by code points")]
    [InlineData("replace does not search the text it puts in")]
    [InlineData("replace a surrogate pair")]
    [InlineData("padStart cuts the last fill")]
    [InlineData("padEnd cuts a fill between code points")]
    [InlineData("splitPart from the end")]
    [InlineData("repeat")]
    public void RearrangementsAreTheSameInEveryForm(string name)
    {
        Cases[name].CheckForms(typeof(OperandParityTextTests), name);
    }

    // "At each step it removes the longest removable": trimStart("abab",
    // ["a", "ab"]) is "", never "bab"; and trimEnd("12.50 USD", [" USD", "0",
    // "."]) is "12.5". The removables are operands too.
    [Theory]
    [InlineData("trimStart takes the longest removable")]
    [InlineData("trimEnd of a number")]
    public void TrimmingIsTheSameInEveryForm(string name)
    {
        Cases[name].CheckForms(typeof(OperandParityTextTests), name);
    }

    // "concat is lifted and gives null", while concatWith "is never null":
    // null operands are skipped, and when every operand is null it is the
    // empty string.
    [Theory]
    [InlineData("concat with null is null")]
    [InlineData("concatWith skips null")]
    [InlineData("concatWith of only nulls is empty")]
    public void ConcatenationTreatsNullAsTheSpecificationSaysInEveryForm(string name)
    {
        Cases[name].CheckForms(typeof(OperandParityTextTests), name);
    }
}
