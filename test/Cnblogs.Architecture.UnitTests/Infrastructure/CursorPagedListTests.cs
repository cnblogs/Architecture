using System.Text.Json;
using Cnblogs.Architecture.Ddd.Infrastructure.Abstractions;

namespace Cnblogs.Architecture.UnitTests.Infrastructure;

public class CursorPagedListTests
{
    [Fact]
    public void CursorPagedListSerializableToAndFromJson()
    {
        // Arrange
        CursorPagedList<string> list = new(["a", "b"], "next", "-prev", 10);

        // Act
        var json = JsonSerializer.Serialize(list);
        var deserialized = JsonSerializer.Deserialize<CursorPagedList<string>>(json);

        // Assert
        Assert.Equivalent(deserialized, list);
        Assert.Contains("\"NextCursor\":\"next\"", json);
        Assert.Contains("\"PrevCursor\":\"-prev\"", json);
    }

    [Fact]
    public void CursorPagedList_DeserializedFromCamelCaseJson()
    {
        // Arrange
        const string json = """{"items":["a"],"nextCursor":null,"prevCursor":"-p","totalCount":5}""";

        // Act
        var deserialized = JsonSerializer.Deserialize<CursorPagedList<string>>(
            json,
            new JsonSerializerOptions(JsonSerializerDefaults.Web));

        // Assert
        Assert.NotNull(deserialized);
        Assert.Equal(["a"], deserialized.Items);
        Assert.Null(deserialized.NextCursor);
        Assert.Equal("-p", deserialized.PrevCursor);
        Assert.Equal(5, deserialized.TotalCount);
    }

    [Fact]
    public void CursorPagedList_DeserializedWithoutPrevCursor_HasNoPreviousPage()
    {
        // Arrange — a payload produced before PrevCursor existed.
        const string json = """{"items":["a"],"nextCursor":"abc","totalCount":1}""";

        // Act
        var deserialized = JsonSerializer.Deserialize<CursorPagedList<string>>(
            json,
            new JsonSerializerOptions(JsonSerializerDefaults.Web));

        // Assert
        Assert.NotNull(deserialized);
        Assert.True(deserialized.HasNext);
        Assert.Null(deserialized.PrevCursor);
        Assert.False(deserialized.HasPrev);
    }

    [Fact]
    public void GetItems_CursorPagedList_ReturnsItems()
    {
        // Arrange
        ICursorPagedList list = new CursorPagedList<string>(["a", "b"], null, null, 2);

        // Act
        var items = list.GetItems().Cast<string>().ToList();

        // Assert
        Assert.Equal(["a", "b"], items);
    }

    [Fact]
    public void CursorPagedList_HasNext_DerivedFromNextCursor()
    {
        // Arrange / Act / Assert
        Assert.True(new CursorPagedList<string>(["a"], "abc", null, 1).HasNext);
        Assert.False(new CursorPagedList<string>(["a"], null, null, 1).HasNext);
        Assert.False(new CursorPagedList<string>().HasNext);
    }

    [Fact]
    public void CursorPagedList_HasPrev_DerivedFromPrevCursor()
    {
        // Arrange / Act / Assert
        Assert.True(new CursorPagedList<string>(["a"], null, "-abc", 1).HasPrev);
        Assert.False(new CursorPagedList<string>(["a"], null, null, 1).HasPrev);
        Assert.False(new CursorPagedList<string>().HasPrev);
    }

    [Fact]
    public void CursorPagedList_HasNextAndHasPrev_SerializedEvenWhenFalse()
    {
        // Arrange — serializers that omit null values (like MCP) still need an explicit "no more pages" signal.
        CursorPagedList<string> list = new(["a"], null, null, 1);

        // Act
        var json = JsonSerializer.Serialize(list);

        // Assert
        Assert.Contains("\"HasNext\":false", json);
        Assert.Contains("\"HasPrev\":false", json);
    }
}
