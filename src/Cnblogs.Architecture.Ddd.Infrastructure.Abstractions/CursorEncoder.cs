using System.Buffers.Text;
using System.Diagnostics.CodeAnalysis;
using System.Globalization;
using System.Text.Json;

namespace Cnblogs.Architecture.Ddd.Infrastructure.Abstractions;

/// <summary>
///     游标编解码器，在游标键对应的值与游标字符串之间转换。
///     下一页的游标直接是编码后的值，上一页的游标带 <c>-</c> 前缀，调用方把两种游标回传到同一个参数即可。
/// </summary>
public static class CursorEncoder
{
    /// <summary>
    ///     游标字符串的最大长度，更长的输入会被视为无效游标。
    /// </summary>
    public const int MaxCursorLength = 2048;

    // 上一页游标的前缀。
    private const char PreviousCursorPrefix = '-';

    // 转义前缀：以 - 开头的下一页游标会被当成上一页游标，以 ~ 开头的去掉转义前缀后会变成别的值，两种都需要转义。
    private const char EscapePrefix = '~';

    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.General);

    /// <summary>
    ///     把游标键对应的值编码为下一页的游标。
    /// </summary>
    /// <param name="encoding">编码方式。</param>
    /// <param name="keys">游标键。</param>
    /// <param name="values">与 <paramref name="keys" /> 一一对应的值。</param>
    /// <returns>下一页的游标字符串。</returns>
    /// <exception cref="ArgumentException"><paramref name="keys" /> 为空，或 <paramref name="values" /> 的数量与 <paramref name="keys" /> 不一致。</exception>
    /// <exception cref="InvalidOperationException">值为 <c>null</c>，或使用 <see cref="CursorEncoding.Plain" /> 时包含多个游标键。</exception>
    public static string Encode(CursorEncoding encoding, IReadOnlyList<OrderBySegment> keys, IReadOnlyList<object?> values)
    {
        return Escape(EncodeValues(encoding, keys, values));
    }

    /// <summary>
    ///     把游标键对应的值编码为上一页的游标。
    /// </summary>
    /// <param name="encoding">编码方式。</param>
    /// <param name="keys">游标键。</param>
    /// <param name="values">与 <paramref name="keys" /> 一一对应的值。</param>
    /// <returns>上一页的游标字符串。</returns>
    /// <exception cref="ArgumentException"><paramref name="keys" /> 为空，或 <paramref name="values" /> 的数量与 <paramref name="keys" /> 不一致。</exception>
    /// <exception cref="InvalidOperationException">值为 <c>null</c>，或使用 <see cref="CursorEncoding.Plain" /> 时包含多个游标键。</exception>
    public static string EncodePrevious(CursorEncoding encoding, IReadOnlyList<OrderBySegment> keys, IReadOnlyList<object?> values)
    {
        return PreviousCursorPrefix + Escape(EncodeValues(encoding, keys, values));
    }

    /// <summary>
    ///     把游标字符串还原为游标键对应的值，游标无效时返回 <c>false</c>。
    /// </summary>
    /// <param name="encoding">编码方式。</param>
    /// <param name="cursor">游标字符串。</param>
    /// <param name="keys">游标键。</param>
    /// <param name="values">还原出的、与 <paramref name="keys" /> 一一对应的值。</param>
    /// <param name="isPrevious">游标是否是上一页的游标。</param>
    /// <returns>游标是否有效。</returns>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="encoding" /> 不是已知的编码方式。</exception>
    public static bool TryDecode(
        CursorEncoding encoding,
        string? cursor,
        IReadOnlyList<OrderBySegment> keys,
        [NotNullWhen(true)] out IReadOnlyList<object?>? values,
        out bool isPrevious)
    {
        ArgumentNullException.ThrowIfNull(keys);
        values = null;
        isPrevious = false;
        if (string.IsNullOrEmpty(cursor) || cursor.Length > MaxCursorLength || keys.Count == 0)
        {
            return false;
        }

        var isPreviousCursor = cursor[0] == PreviousCursorPrefix;
        if (cursor[0] is PreviousCursorPrefix or EscapePrefix)
        {
            cursor = cursor[1..];
        }

        // 上一页游标去掉前缀后剩下的是转义过的值。
        if (isPreviousCursor && cursor.StartsWith(EscapePrefix))
        {
            cursor = cursor[1..];
        }

        if (cursor.Length == 0)
        {
            return false;
        }

        var decoded = encoding switch
        {
            CursorEncoding.Plain => keys.Count == 1 && TryDecodePlain(cursor, keys[0], out values),
            CursorEncoding.Base64 => TryDecodeBase64(cursor, keys, out values),
            _ => throw new ArgumentOutOfRangeException(nameof(encoding), encoding, "Unknown cursor encoding.")
        };

        // 游标无效时不区分方向，调用方按从头开始处理。
        if (decoded)
        {
            isPrevious = isPreviousCursor;
        }

        return decoded;
    }

    private static string EncodeValues(CursorEncoding encoding, IReadOnlyList<OrderBySegment> keys, IReadOnlyList<object?> values)
    {
        ArgumentNullException.ThrowIfNull(keys);
        ArgumentNullException.ThrowIfNull(values);
        if (keys.Count == 0)
        {
            throw new ArgumentException("Cursor keys cannot be empty.", nameof(keys));
        }

        if (values.Count != keys.Count)
        {
            throw new ArgumentException(
                $"Cursor values count ({values.Count}) does not match cursor keys count ({keys.Count}).",
                nameof(values));
        }

        if (values.Any(value => value == null))
        {
            throw new InvalidOperationException("Cursor key values cannot be null.");
        }

        if (encoding == CursorEncoding.Plain && keys.Count > 1)
        {
            throw new InvalidOperationException(
                "Plain cursor encoding supports only one cursor key, use Base64 cursor encoding for multiple cursor keys.");
        }

        return encoding switch
        {
            CursorEncoding.Plain => EncodePlain(values[0]!),
            CursorEncoding.Base64 => EncodeBase64(keys, values),
            _ => throw new ArgumentOutOfRangeException(nameof(encoding), encoding, "Unknown cursor encoding.")
        };
    }

    private static string Escape(string cursor)
    {
        return cursor.Length > 0 && cursor[0] is PreviousCursorPrefix or EscapePrefix
            ? EscapePrefix + cursor
            : cursor;
    }

    private static string EncodePlain(object value)
    {
        return value switch
        {
            string text => text,
            DateTimeOffset dateTimeOffset => dateTimeOffset.ToString("O", CultureInfo.InvariantCulture),
            DateTime dateTime => dateTime.ToString("O", CultureInfo.InvariantCulture),
            Guid guid => guid.ToString("D"),
            Enum e => e.ToString(),
            IConvertible convertible => convertible.ToString(CultureInfo.InvariantCulture),
            _ => throw new NotSupportedException($"Type '{value.GetType()}' is not supported as a plain cursor key.")
        };
    }

    private static bool TryDecodePlain(
        string cursor,
        OrderBySegment key,
        [NotNullWhen(true)] out IReadOnlyList<object?>? values)
    {
        values = null;
        var keyType = Nullable.GetUnderlyingType(key.PropertyExpression.Body.Type) ?? key.PropertyExpression.Body.Type;
        object? value;
        if (keyType == typeof(string))
        {
            value = cursor;
        }
        else if (keyType == typeof(DateTimeOffset))
        {
            if (DateTimeOffset.TryParseExact(
                    cursor,
                    "O",
                    CultureInfo.InvariantCulture,
                    DateTimeStyles.None,
                    out var dateTimeOffset) == false)
            {
                return false;
            }

            value = dateTimeOffset;
        }
        else if (keyType == typeof(DateTime))
        {
            if (DateTime.TryParseExact(
                    cursor,
                    "O",
                    CultureInfo.InvariantCulture,
                    DateTimeStyles.RoundtripKind,
                    out var dateTime) == false)
            {
                return false;
            }

            value = dateTime;
        }
        else if (keyType == typeof(Guid))
        {
            if (Guid.TryParseExact(cursor, "D", out var guid) == false)
            {
                return false;
            }

            value = guid;
        }
        else if (keyType.IsEnum)
        {
            if (Enum.TryParse(keyType, cursor, false, out var enumValue) == false
                || Enum.IsDefined(keyType, enumValue) == false)
            {
                return false;
            }

            value = enumValue;
        }
        else if (typeof(IConvertible).IsAssignableFrom(keyType))
        {
            try
            {
                value = Convert.ChangeType(cursor, keyType, CultureInfo.InvariantCulture);
            }
            catch (Exception e) when (e is FormatException or InvalidCastException or OverflowException)
            {
                return false;
            }
        }
        else
        {
            return false;
        }

        values = [value];
        return true;
    }

    private static string EncodeBase64(IReadOnlyList<OrderBySegment> keys, IReadOnlyList<object?> values)
    {
        // 游标键的字符串形式作为指纹，游标键变化后旧的游标会自动失效。
        var payload = new
        {
            k = OrderBySegment.ToDisplayString(keys),
            v = values.Select(value => JsonSerializer.SerializeToElement(value)).ToList()
        };
        return Base64Url.EncodeToString(JsonSerializer.SerializeToUtf8Bytes(payload));
    }

    private static bool TryDecodeBase64(
        string cursor,
        IReadOnlyList<OrderBySegment> keys,
        [NotNullWhen(true)] out IReadOnlyList<object?>? values)
    {
        values = null;
        byte[] json;
        try
        {
            json = Base64Url.DecodeFromChars(cursor);
        }
        catch (FormatException)
        {
            return false;
        }

        JsonDocument document;
        try
        {
            document = JsonDocument.Parse(json);
        }
        catch (JsonException)
        {
            return false;
        }

        using (document)
        {
            var root = document.RootElement;
            if (root.ValueKind != JsonValueKind.Object
                || root.TryGetProperty("k", out var fingerprint) == false
                || fingerprint.ValueKind != JsonValueKind.String
                || fingerprint.GetString() != OrderBySegment.ToDisplayString(keys)
                || root.TryGetProperty("v", out var valueNodes) == false
                || valueNodes.ValueKind != JsonValueKind.Array
                || valueNodes.GetArrayLength() != keys.Count)
            {
                return false;
            }

            var result = new List<object?>(keys.Count);
            foreach (var (key, valueNode) in keys.Zip(valueNodes.EnumerateArray()))
            {
                object? value;
                try
                {
                    value = valueNode.ValueKind == JsonValueKind.Null
                        ? null
                        : JsonSerializer.Deserialize(valueNode.GetRawText(), key.PropertyExpression.Body.Type, JsonOptions);
                }
                catch (Exception e) when (e is JsonException or NotSupportedException)
                {
                    return false;
                }

                if (value == null)
                {
                    return false;
                }

                result.Add(value);
            }

            values = result;
            return true;
        }
    }
}
