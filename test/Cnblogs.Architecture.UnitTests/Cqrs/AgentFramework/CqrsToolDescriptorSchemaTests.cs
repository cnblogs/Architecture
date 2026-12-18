using System.Text.Json;
using Cnblogs.Architecture.Ddd.Cqrs.AgentFramework;
using Cnblogs.Architecture.Ddd.Infrastructure.Abstractions;
using Microsoft.Extensions.AI;

namespace Cnblogs.Architecture.UnitTests.Cqrs.AgentFramework;

public class CqrsToolDescriptorSchemaTests
{
    private static CqrsToolDescriptor Descriptor(Type type, RequestKind kind, CqrsAgentOptions? options = null)
    {
        return new CqrsToolDescriptor(type, kind, options ?? new CqrsAgentOptions(), new XmlDocumentationProvider());
    }

    private static HashSet<string> Properties(CqrsToolDescriptor descriptor)
    {
        return descriptor.JsonSchema.GetProperty("properties").EnumerateObject().Select(p => p.Name)
            .ToHashSet(StringComparer.OrdinalIgnoreCase);
    }

    private static List<string> Required(CqrsToolDescriptor descriptor)
    {
        return descriptor.JsonSchema.TryGetProperty("required", out var required)
            ? required.EnumerateArray().Select(x => x.GetString()!).ToList()
            : [];
    }

    [Fact]
    public void Schema_CommandIncludesCtorParams_HidesValidateOnly()
    {
        var descriptor = Descriptor(typeof(AgentCreateCommand), RequestKind.Command);
        var properties = Properties(descriptor);

        Assert.Contains("title", properties);
        Assert.Contains("count", properties);
        Assert.DoesNotContain("validateOnly", properties);
        Assert.DoesNotContain("validateOnly", Required(descriptor));
    }

    [Fact]
    public void Schema_AllowValidateOnly_ExposesValidateOnly()
    {
        var descriptor = Descriptor(typeof(AgentValidateCommand), RequestKind.Command);
        Assert.Contains("validateOnly", Properties(descriptor));
    }

    [Fact]
    public void Schema_PageableQuery_FlattensPagingParams()
    {
        var descriptor = Descriptor(typeof(AgentPagedQuery), RequestKind.Query);
        var properties = Properties(descriptor);

        Assert.Contains("pageIndex", properties);
        Assert.Contains("pageSize", properties);
        Assert.DoesNotContain("pagingParams", properties);
        Assert.DoesNotContain("orderByString", properties);
    }

    [Fact]
    public void Schema_CursorPagedQuery_ExposesCursorAndLimit()
    {
        var descriptor = Descriptor(typeof(AgentCursorPagedQuery), RequestKind.Query);
        var properties = Properties(descriptor);

        Assert.Contains("cursor", properties);
        Assert.Contains("limit", properties);
        Assert.DoesNotContain("limit", Required(descriptor));
        Assert.DoesNotContain("cursor", Required(descriptor));
    }

    [Fact]
    public void Bind_CursorPagedQuery_ClampsLimitAndKeepsCursor()
    {
        // Arrange
        var descriptor = Descriptor(typeof(AgentCursorPagedQuery), RequestKind.Query);
        var arguments = new AIFunctionArguments { ["cursor"] = "-abc", ["limit"] = 999 };

        // Act
        var request = Assert.IsType<AgentCursorPagedQuery>(descriptor.BindRequest(arguments));

        // Assert — a previous-page cursor is passed back unchanged.
        Assert.Equal("-abc", request.Cursor);
        Assert.Equal(descriptor.MaxPageSize, request.Limit);
    }

    [Fact]
    public void Bind_CursorPagedQuery_WhenModelOmitsLimit_PageSizeIsDecidedByServer()
    {
        // Arrange
        var descriptor = Descriptor(typeof(AgentCursorPagedQuery), RequestKind.Query);

        // Act
        var request = Assert.IsType<AgentCursorPagedQuery>(descriptor.BindRequest(new AIFunctionArguments()));

        // Assert — the limit is optional, the server picks the page size instead of returning everything.
        Assert.Null(request.Cursor);
        Assert.Equal(descriptor.MaxPageSize, request.Limit);
    }

    [Fact]
    public void Bind_CursorPagedQuery_InfrastructureExposed_LimitIsLeftToTheModel()
    {
        // Arrange — like PagingParams of pageable queries, an exposed limit is whatever the model sends, here nothing.
        var descriptor = Descriptor(
            typeof(AgentCursorPagedQuery),
            RequestKind.Query,
            new CqrsAgentOptions { HideCqrsInfrastructureParameters = false });

        // Act
        var request = Assert.IsType<AgentCursorPagedQuery>(descriptor.BindRequest(new AIFunctionArguments()));

        // Assert
        Assert.Null(request.Limit);
    }

    [Fact]
    public void Bind_CursorPagedQuery_NumericCursor_KeptAsString()
    {
        // Arrange — a plain cursor is often the key's value itself, which the model may send as a JSON number.
        var descriptor = Descriptor(typeof(AgentCursorPagedQuery), RequestKind.Query);
        var arguments = new AIFunctionArguments { ["cursor"] = JsonSerializer.SerializeToElement(15) };

        // Act
        var request = Assert.IsType<AgentCursorPagedQuery>(descriptor.BindRequest(arguments));

        // Assert
        Assert.Equal("15", request.Cursor);
    }

    [Fact]
    public void Schema_NestedRecord_HasPayloadProperty()
    {
        var descriptor = Descriptor(typeof(AgentCreateArticleCommand), RequestKind.Command);
        Assert.Contains("payload", Properties(descriptor));
    }

    [Fact]
    public void Name_DefaultsToRecordName()
    {
        var descriptor = Descriptor(typeof(AgentCreateCommand), RequestKind.Command);
        Assert.Equal("AgentCreateCommand", descriptor.Name);
    }

    [Fact]
    public void Description_TakenFromAttribute()
    {
        var descriptor = Descriptor(typeof(AgentCreateCommand), RequestKind.Command);
        Assert.Equal("Create an article.", descriptor.Description);
    }
}
