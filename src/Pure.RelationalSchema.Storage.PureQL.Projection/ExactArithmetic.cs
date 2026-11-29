using System.Linq.Expressions;
using System.Reflection;

namespace Pure.RelationalSchema.Storage.PureQL.Projection;

// The arithmetic of a tree as the specification defines it. A tree names
// decimal operations as C# does (+, -, *, /, Math.Round of a quotient, Sum,
// Average), which a provider translates to its store's exact arithmetic;
// computed by .NET they would keep 29 digits where 96 bits hold them, round
// half to even, reach 7.9 x 10^28, round a quotient before it is rounded to
// a whole number, and fail on a partial sum. So a tree that is computed
// here, when it runs in memory or when a constant is folded, computes
// - a decimal sum, difference, product and quotient exactly, rounded once,
//   half away from zero, to 28 digits (PureQLMath);
// - Math.Round of a quotient from the exact quotient, in one rounding;
// - the power of ten a number of digits scales by without a double;
// - a remainder of the least integer by -1 as 0;
// - a product of integers within 64 bits or not at all: the ticks of a
//   number of microseconds, which a store's integers refuse beyond them;
// - Sum and Average from the exact sum of the values, in any order.
// A tree also names string.Normalize, Contains, StartsWith and EndsWith,
// which here read a string as the code points the specification defines it
// by (PureQLText), not as UTF-16 code units.
internal class ExactArithmetic : ExpressionVisitor
{
    private static readonly MethodInfo PowerMethod = Functions.Method(
        typeof(Math),
        nameof(Math.Pow),
        typeof(double),
        typeof(double)
    );

    private static readonly MethodInfo RoundMethod = Functions.Method(
        typeof(Math),
        nameof(Math.Round),
        typeof(decimal),
        typeof(MidpointRounding)
    );

    private static readonly MethodInfo SelectMethod = typeof(Enumerable)
        .GetMethods()
        .Single(method =>
            method.Name == nameof(Enumerable.Select)
            && method.GetParameters()[1].ParameterType.GetGenericArguments().Length == 2
        );

    protected ExactArithmetic() { }

    public static Expression Rewrite(Expression node)
    {
        return new ExactArithmetic().Visit(node);
    }

    // Math.Round(value / power, mode) over decimals, the power one of ten:
    // how a value is rounded to tens, hundreds and so on
    // (Arithmetic.RoundedToDigits), in one rounding. Any other quotient under
    // Math.Round is a divide that round reads, as it does once the check of
    // a guarded divisor is taken out of it (Typed.ValueOf), and divide rounds
    // its quotient to the decimal precision before round sees it.
    public static bool IsRoundedQuotient(MethodCallExpression call)
    {
        return call.Method == RoundMethod
            && call.Arguments[0]
                is BinaryExpression { NodeType: ExpressionType.Divide } quotient
            && IsScale(quotient.Right);
    }

    public static bool IsPowerOfTen(MethodCallExpression call)
    {
        return call.Method == PowerMethod;
    }

    // A power of ten: a constant, or Math.Pow(10, digits) as a decimal.
    private static bool IsScale(Expression divisor)
    {
        return divisor switch
        {
            ConstantExpression { Value: decimal power } => Enumerable
                .Range(0, Exact.Digits + 1)
                .Any(digits => Exact.Parts(power) == (Exact.PowerOfTen(digits), 0)),
            UnaryExpression
            {
                NodeType: ExpressionType.Convert,
                Operand: MethodCallExpression power
            } => IsPowerOfTen(power),
            _ => false,
        };
    }

    protected override Expression VisitBinary(BinaryExpression node)
    {
        Expression left = Visit(node.Left);
        Expression right = Visit(node.Right);
        Type type = Nullable.GetUnderlyingType(left.Type) ?? left.Type;
        string? name =
            type == typeof(long)
                ? node.NodeType == ExpressionType.Modulo ? nameof(PureQLMath.Modulo) : null
            : type != typeof(decimal) ? null
            : node.NodeType == ExpressionType.Add ? nameof(PureQLMath.Add)
            : node.NodeType == ExpressionType.Subtract ? nameof(PureQLMath.Subtract)
            : node.NodeType == ExpressionType.Multiply ? nameof(PureQLMath.Multiply)
            : node.NodeType == ExpressionType.Divide ? nameof(PureQLMath.Divide)
            : null;

        return type == typeof(long) && node.NodeType == ExpressionType.Multiply
                ? Expression.MultiplyChecked(left, right)
            : name is null
                ? node.Update(
                    left,
                    VisitAndConvert(node.Conversion, nameof(VisitBinary)),
                    right
                )
            : Expression.MakeBinary(
                node.NodeType,
                left,
                right,
                node.IsLiftedToNull,
                Functions.Method(typeof(PureQLMath), name, type, type)
            );
    }

    protected override Expression VisitUnary(UnaryExpression node)
    {
        return node.NodeType == ExpressionType.Convert
            && node.Type == typeof(decimal)
            && node.Operand is MethodCallExpression power
            && IsPowerOfTen(power)
            && power.Arguments[1]
                is UnaryExpression { NodeType: ExpressionType.Convert } exponent
            && exponent.Operand.Type == typeof(long)
            ? Functions.Call(
                typeof(PureQLMath),
                nameof(PureQLMath.PowerOfTen),
                Visit(exponent.Operand)
            )
            : base.VisitUnary(node);
    }

    protected override Expression VisitMethodCall(MethodCallExpression node)
    {
        if (IsRoundedQuotient(node))
        {
            BinaryExpression quotient = (BinaryExpression)node.Arguments[0];

            return Functions.Call(
                typeof(PureQLMath),
                nameof(PureQLMath.RoundQuotient),
                Visit(quotient.Left),
                Visit(quotient.Right),
                node.Arguments[1]
            );
        }

        return base.VisitMethodCall(node) is MethodCallExpression call
            ? Exactly(call)
            : throw new InvalidOperationException("A call is visited as a call.");
    }

    // Enumerable.Sum and Enumerable.Average of integers or decimals over a
    // selector, as the exact aggregate over the selected values, and the
    // methods of a string that read it by UTF-16 code unit, as the
    // specification's operators over code points.
    protected static Expression Exactly(MethodCallExpression call)
    {
        MethodInfo method = call.Method;

        return method.DeclaringType == typeof(string) && call.Object is not null
                ? ByCodePoint(call)
            : method.DeclaringType != typeof(Enumerable)
            || method.Name is not (nameof(Enumerable.Sum) or nameof(Enumerable.Average))
            || call.Arguments.Count != 2
            || !method.IsGenericMethod
            || (method.ReturnType != typeof(long?) && method.ReturnType != typeof(decimal?))
            || call.Arguments[1].Type.GetGenericArguments()[^1] != method.ReturnType
            ? call
            : Expression.Call(
                Functions.Method(
                    typeof(PureQLAggregates),
                    method.Name,
                    typeof(IEnumerable<>).MakeGenericType(method.ReturnType)
                ),
                Expression.Call(
                    SelectMethod.MakeGenericMethod(
                        method.GetGenericArguments()[0],
                        method.ReturnType
                    ),
                    call.Arguments
                )
            );
    }

    // string.Normalize, Contains, StartsWith and EndsWith as the
    // specification's operators over code points (PureQLText): .NET refuses
    // to normalize a string that holds U+FFFE or half a surrogate pair, and
    // matches a pattern by UTF-16 code unit, so finds half a pair in the
    // pair.
    private static Expression ByCodePoint(MethodCallExpression call)
    {
        Type[] operands = [.. call.Arguments.Select(argument => argument.Type)];
        bool ordinal =
            operands.Length == 2
            && operands[0] == typeof(string)
            && call.Arguments[1] is ConstantExpression { Value: StringComparison.Ordinal };
        bool pattern = operands.Length == 1 && operands[0] == typeof(string);

        return call.Method.Name switch
        {
            nameof(string.Normalize) when operands is [Type form]
                && form == typeof(System.Text.NormalizationForm) => Functions.Call(
                typeof(PureQLText),
                nameof(PureQLText.Normalize),
                call.Object!,
                call.Arguments[0]
            ),
            nameof(string.Contains) when pattern => Functions.Call(
                typeof(PureQLText),
                nameof(PureQLText.Contains),
                call.Object!,
                call.Arguments[0]
            ),
            nameof(string.StartsWith) or nameof(string.EndsWith) when ordinal =>
                Functions.Call(
                    typeof(PureQLText),
                    call.Method.Name,
                    call.Object!,
                    call.Arguments[0]
                ),
            _ => call,
        };
    }
}
