using System.Linq.Expressions;
using System.Reflection;
using MudBlazor;

namespace BoltonCup.Admin.Components.Shared;

/// <summary>
/// Reads and writes the value behind a MudBlazor <see cref="PropertyColumn{T, TProperty}"/>, whose own
/// accessors are internal to MudBlazor. Only direct members (<c>x => x.Name</c>) are supported.
/// </summary>
sealed class PropertyColumnAccessor<T>
    where T : class
{
    static readonly HashSet<Type> _numberTypes =
    [
        typeof(byte),
        typeof(short),
        typeof(int),
        typeof(long),
        typeof(float),
        typeof(double),
        typeof(decimal),
    ];

    readonly PropertyInfo _property;
    readonly Type _valueType;

    PropertyColumnAccessor(PropertyInfo property)
    {
        _property = property;
        _valueType = Nullable.GetUnderlyingType(property.PropertyType) ?? property.PropertyType;
    }

    public bool IsString => _valueType == typeof(string);

    public bool IsNumber => _numberTypes.Contains(_valueType);

    public static PropertyColumnAccessor<T>? TryCreate(Column<T> column)
    {
        var columnType = column.GetType();
        if (!columnType.IsGenericType || columnType.GetGenericTypeDefinition() != typeof(PropertyColumn<,>))
        {
            return null;
        }

        var expression = columnType.GetProperty(nameof(PropertyColumn<T, object>.Property))?.GetValue(column) as LambdaExpression;
        var body = expression?.Body is UnaryExpression unary
            ? unary.Operand
            : expression?.Body;
        if (body is not MemberExpression { Member: PropertyInfo { CanWrite: true } property, Expression: ParameterExpression })
        {
            return null;
        }

        return new PropertyColumnAccessor<T>(property);
    }

    public string? GetString(T item) => _property.GetValue(item) as string;

    public double? GetNumber(T item)
    {
        var value = _property.GetValue(item);
        return value is null
            ? null
            : Convert.ToDouble(value);
    }

    public void SetString(T item, string? value) => _property.SetValue(item, value);

    public void SetNumber(T item, double? value)
    {
        if (value is null)
        {
            if (_valueType != _property.PropertyType)
            {
                _property.SetValue(item, null);
            }

            return;
        }

        try
        {
            _property.SetValue(item, Convert.ChangeType(value.Value, _valueType));
        }
        catch (OverflowException)
        {
            // Out of range for the property type: keep the previous value rather than end the circuit.
        }
    }
}