using System.Text;
using Cnblogs.Architecture.Ddd.Infrastructure.Abstractions;

namespace Cnblogs.Architecture.UnitTests.Infrastructure;

public class CursorEncoderTests
{
    private enum Status
    {
        Active,
        Inactive
    }

    private record Item(
        int Id,
        long BigId,
        string Title,
        DateTimeOffset DateAdded,
        Guid Key,
        Status Status,
        bool Enabled,
        decimal Price,
        double Score);

    private static readonly OrderBySegment IdKey = OrderBySegment.Create<Item, int>(false, x => x.Id);

    private static readonly OrderBySegment TitleKey = OrderBySegment.Create<Item, string>(false, x => x.Title);

    private static readonly OrderBySegment DescendingDateAddedKey =
        OrderBySegment.Create<Item, DateTimeOffset>(true, x => x.DateAdded);

    public static TheoryData<OrderBySegment, object?> Values => new()
    {
        { IdKey, 15 },
        { OrderBySegment.Create<Item, long>(false, x => x.BigId), 123456789012L },
        { OrderBySegment.Create<Item, string>(false, x => x.Title), "hello world" },
        { DescendingDateAddedKey, new DateTimeOffset(2026, 1, 2, 3, 4, 5, TimeSpan.FromHours(8)) },
        { OrderBySegment.Create<Item, Guid>(false, x => x.Key), Guid.Parse("3F2504E0-4F89-11D3-9A0C-0305E82C3301") },
        { OrderBySegment.Create<Item, Status>(false, x => x.Status), Status.Active },
        { OrderBySegment.Create<Item, bool>(false, x => x.Enabled), true },
        { OrderBySegment.Create<Item, decimal>(false, x => x.Price), 12.5m },
        { OrderBySegment.Create<Item, double>(false, x => x.Score), 1.25d },
    };

    [Fact]
    public void Encode_PlainInt_ReturnsPlainValue()
    {
        var cursor = CursorEncoder.Encode(CursorEncoding.Plain, [IdKey], [15]);

        Assert.Equal("15", cursor);
    }

    [Fact]
    public void EncodePrevious_PlainInt_ReturnsValueWithPreviousPrefix()
    {
        var cursor = CursorEncoder.EncodePrevious(CursorEncoding.Plain, [IdKey], [15]);

        Assert.Equal("-15", cursor);
    }

    [Theory]
    [MemberData(nameof(Values))]
    public void EncodeThenDecode_Plain_ValueRoundTrips(OrderBySegment key, object? value)
    {
        // Act
        var cursor = CursorEncoder.Encode(CursorEncoding.Plain, [key], [value]);
        var decoded = CursorEncoder.TryDecode(CursorEncoding.Plain, cursor, [key], out var values, out var isPrevious);

        // Assert
        Assert.True(decoded);
        Assert.False(isPrevious);
        Assert.Equal(value, Assert.Single(values!));
    }

    [Theory]
    [MemberData(nameof(Values))]
    public void EncodePreviousThenDecode_Plain_ValueRoundTripsAsPrevious(OrderBySegment key, object? value)
    {
        // Act
        var cursor = CursorEncoder.EncodePrevious(CursorEncoding.Plain, [key], [value]);
        var decoded = CursorEncoder.TryDecode(CursorEncoding.Plain, cursor, [key], out var values, out var isPrevious);

        // Assert
        Assert.True(decoded);
        Assert.True(isPrevious);
        Assert.Equal(value, Assert.Single(values!));
    }

    [Fact]
    public void Encode_NegativeNumber_LooksLikePreviousCursor_IsEscaped()
    {
        // Act
        var cursor = CursorEncoder.Encode(CursorEncoding.Plain, [IdKey], [-5]);
        var decoded = CursorEncoder.TryDecode(CursorEncoding.Plain, cursor, [IdKey], out var values, out var isPrevious);

        // Assert — "-5" would be taken for the previous page of 5, so the next cursor of -5 is escaped.
        Assert.Equal("~-5", cursor);
        Assert.True(decoded);
        Assert.False(isPrevious);
        Assert.Equal(-5, Assert.Single(values!));
    }

    [Theory]
    [InlineData("-post")]
    [InlineData("~post")]
    [InlineData("~~post")]
    public void Encode_StringStartingWithMarker_IsEscaped(string value)
    {
        // Act
        var cursor = CursorEncoder.Encode(CursorEncoding.Plain, [TitleKey], [value]);
        var decoded = CursorEncoder.TryDecode(CursorEncoding.Plain, cursor, [TitleKey], out var values, out var isPrevious);

        // Assert
        Assert.Equal("~" + value, cursor);
        Assert.True(decoded);
        Assert.False(isPrevious);
        Assert.Equal(value, Assert.Single(values!));
    }

    [Theory]
    [InlineData("-post")]
    [InlineData("~post")]
    [InlineData("~~post")]
    public void EncodePrevious_StringStartingWithMarker_RoundTrips(string value)
    {
        // Act — the value is escaped before the previous prefix is added, so the prefix is never confused with the value.
        var cursor = CursorEncoder.EncodePrevious(CursorEncoding.Plain, [TitleKey], [value]);
        var decoded = CursorEncoder.TryDecode(CursorEncoding.Plain, cursor, [TitleKey], out var values, out var isPrevious);

        // Assert
        Assert.Equal("-~" + value, cursor);
        Assert.True(decoded);
        Assert.True(isPrevious);
        Assert.Equal(value, Assert.Single(values!));
    }

    [Fact]
    public void Encode_PreviousOfEscapedValue_IsNotMistakenForNextCursor()
    {
        // Arrange — the next cursor of -5 is "~-5", the previous cursor of 5 is "-5": they differ in the first character.
        var next = CursorEncoder.Encode(CursorEncoding.Plain, [IdKey], [-5]);
        var previous = CursorEncoder.EncodePrevious(CursorEncoding.Plain, [IdKey], [5]);

        // Act
        var nextDecoded = CursorEncoder.TryDecode(CursorEncoding.Plain, next, [IdKey], out var nextValues, out var nextIsPrevious);
        var previousDecoded = CursorEncoder.TryDecode(CursorEncoding.Plain, previous, [IdKey], out var previousValues, out var previousIsPrevious);

        // Assert
        Assert.NotEqual(next, previous);
        Assert.True(nextDecoded);
        Assert.Equal(-5, Assert.Single(nextValues!));
        Assert.False(nextIsPrevious);
        Assert.True(previousDecoded);
        Assert.Equal(5, Assert.Single(previousValues!));
        Assert.True(previousIsPrevious);
    }

    [Fact]
    public void Encode_PlainWithMultipleKeys_ThrowsInvalidOperationException()
    {
        Assert.Throws<InvalidOperationException>(
            () => CursorEncoder.Encode(CursorEncoding.Plain, [DescendingDateAddedKey, IdKey], [DateTimeOffset.UnixEpoch, 1]));
    }

    [Theory]
    [InlineData(CursorEncoding.Plain)]
    [InlineData(CursorEncoding.Base64)]
    public void Encode_NullValue_ThrowsInvalidOperationException(CursorEncoding encoding)
    {
        Assert.Throws<InvalidOperationException>(() => CursorEncoder.Encode(encoding, [IdKey], [null]));
    }

    [Theory]
    [InlineData(CursorEncoding.Plain)]
    [InlineData(CursorEncoding.Base64)]
    public void EncodePrevious_NullValue_ThrowsInvalidOperationException(CursorEncoding encoding)
    {
        Assert.Throws<InvalidOperationException>(() => CursorEncoder.EncodePrevious(encoding, [IdKey], [null]));
    }

    [Theory]
    [InlineData(CursorEncoding.Plain)]
    [InlineData(CursorEncoding.Base64)]
    public void Encode_ValuesCountMismatch_ThrowsArgumentException(CursorEncoding encoding)
    {
        Assert.Throws<ArgumentException>(() => CursorEncoder.Encode(encoding, [IdKey], [1, 2]));
    }

    [Theory]
    [InlineData(CursorEncoding.Plain)]
    [InlineData(CursorEncoding.Base64)]
    public void Encode_EmptyKeys_ThrowsArgumentException(CursorEncoding encoding)
    {
        Assert.Throws<ArgumentException>(() => CursorEncoder.Encode(encoding, [], []));
    }

    [Theory]
    [InlineData("abc")]
    [InlineData("")]
    [InlineData("1.5")]
    [InlineData("2147483648")]
    public void TryDecode_PlainInvalidValue_ReturnsFalse(string cursor)
    {
        var decoded = CursorEncoder.TryDecode(CursorEncoding.Plain, cursor, [IdKey], out var values, out var isPrevious);

        Assert.False(decoded);
        Assert.Null(values);
        Assert.False(isPrevious);
    }

    [Theory]
    [InlineData("-")]
    [InlineData("-abc")]
    [InlineData("~")]
    [InlineData("~abc")]
    public void TryDecode_PrefixedInvalidValue_ReturnsFalseWithoutDirection(string cursor)
    {
        var decoded = CursorEncoder.TryDecode(CursorEncoding.Plain, cursor, [IdKey], out var values, out var isPrevious);

        Assert.False(decoded);
        Assert.Null(values);
        Assert.False(isPrevious);
    }

    [Fact]
    public void TryDecode_PlainWithMultipleKeys_ReturnsFalse()
    {
        var decoded = CursorEncoder.TryDecode(
            CursorEncoding.Plain,
            "1",
            [DescendingDateAddedKey, IdKey],
            out var values,
            out _);

        Assert.False(decoded);
        Assert.Null(values);
    }

    [Theory]
    [MemberData(nameof(Values))]
    public void EncodeThenDecode_Base64SingleKey_ValueRoundTrips(OrderBySegment key, object? value)
    {
        // Act
        var cursor = CursorEncoder.Encode(CursorEncoding.Base64, [key], [value]);
        var decoded = CursorEncoder.TryDecode(CursorEncoding.Base64, cursor, [key], out var values, out _);

        // Assert
        Assert.True(decoded);
        Assert.Equal(value, Assert.Single(values!));
    }

    [Fact]
    public void EncodeThenDecode_Base64MultipleKeys_ValueRoundTrips()
    {
        var keys = new[] { DescendingDateAddedKey, IdKey };
        var dateAdded = new DateTimeOffset(2026, 1, 2, 3, 4, 5, TimeSpan.Zero);

        var cursor = CursorEncoder.Encode(CursorEncoding.Base64, keys, [dateAdded, 15]);
        var decoded = CursorEncoder.TryDecode(CursorEncoding.Base64, cursor, keys, out var values, out _);

        Assert.True(decoded);
        Assert.Equal([dateAdded, 15], values!);
    }

    [Fact]
    public void EncodePreviousThenDecode_Base64MultipleKeys_RoundTripsAsPrevious()
    {
        // Arrange — the direction is carried outside the payload, so it is covered for both encodings the same way.
        var keys = new[] { DescendingDateAddedKey, IdKey };
        var dateAdded = new DateTimeOffset(2026, 1, 2, 3, 4, 5, TimeSpan.Zero);

        // Act
        var cursor = CursorEncoder.EncodePrevious(CursorEncoding.Base64, keys, [dateAdded, 15]);
        var decoded = CursorEncoder.TryDecode(CursorEncoding.Base64, cursor, keys, out var values, out var isPrevious);

        // Assert
        Assert.StartsWith("-", cursor);
        Assert.True(decoded);
        Assert.True(isPrevious);
        Assert.Equal([dateAdded, 15], values!);
    }

    [Fact]
    public void Encode_Base64_CursorIsUrlSafeWithoutPadding()
    {
        var cursor = CursorEncoder.Encode(CursorEncoding.Base64, [IdKey], [15]);

        Assert.DoesNotContain("=", cursor);
        Assert.DoesNotContain("+", cursor);
        Assert.DoesNotContain("/", cursor);
    }

    [Theory]
    [InlineData("not base64!!")]
    [InlineData("AAAA")]
    [InlineData("")]
    public void TryDecode_Base64InvalidPayload_ReturnsFalse(string cursor)
    {
        var decoded = CursorEncoder.TryDecode(CursorEncoding.Base64, cursor, [IdKey], out var values, out _);

        Assert.False(decoded);
        Assert.Null(values);
    }

    [Fact]
    public void TryDecode_Base64KeysChanged_ReturnsFalse()
    {
        var keys = new[] { DescendingDateAddedKey, IdKey };
        var cursor = CursorEncoder.Encode(CursorEncoding.Base64, keys, [DateTimeOffset.UnixEpoch, 1]);

        var decoded = CursorEncoder.TryDecode(CursorEncoding.Base64, cursor, [IdKey, DescendingDateAddedKey], out var values, out _);

        Assert.False(decoded);
        Assert.Null(values);
    }

    [Fact]
    public void TryDecode_Base64KeyTypeMismatch_ReturnsFalse()
    {
        // The payload carries a string where the key type is int.
        var cursor = ToBase64Url($$"""{"k":"{{OrderBySegment.ToDisplayString(IdKey)}}","v":["15"]}""");

        var decoded = CursorEncoder.TryDecode(CursorEncoding.Base64, cursor, [IdKey], out var values, out _);

        Assert.False(decoded);
        Assert.Null(values);
    }

    [Fact]
    public void TryDecode_Base64NullValue_ReturnsFalse()
    {
        var cursor = ToBase64Url($$"""{"k":"{{OrderBySegment.ToDisplayString(IdKey)}}","v":[null]}""");

        var decoded = CursorEncoder.TryDecode(CursorEncoding.Base64, cursor, [IdKey], out var values, out _);

        Assert.False(decoded);
        Assert.Null(values);
    }

    [Fact]
    public void TryDecode_TooLongCursor_ReturnsFalse()
    {
        var cursor = new string('a', CursorEncoder.MaxCursorLength + 1);

        Assert.False(CursorEncoder.TryDecode(CursorEncoding.Plain, cursor, [IdKey], out _, out _));
        Assert.False(CursorEncoder.TryDecode(CursorEncoding.Base64, cursor, [IdKey], out _, out _));
    }

    [Fact]
    public void TryDecode_NullCursor_ReturnsFalse()
    {
        Assert.False(CursorEncoder.TryDecode(CursorEncoding.Plain, null, [IdKey], out _, out _));
        Assert.False(CursorEncoder.TryDecode(CursorEncoding.Base64, null, [IdKey], out _, out _));
    }

    private static string ToBase64Url(string json)
    {
        return Convert.ToBase64String(Encoding.UTF8.GetBytes(json)).TrimEnd('=').Replace('+', '-').Replace('/', '_');
    }
}
