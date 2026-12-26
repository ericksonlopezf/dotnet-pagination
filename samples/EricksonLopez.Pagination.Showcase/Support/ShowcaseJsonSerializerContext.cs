// Copyright © Erickson Lopez. MIT License.
using System.Text.Json.Serialization;
using EricksonLopez.Pagination.AspNetCore;
using EricksonLopez.Pagination.Relay;

namespace EricksonLopez.Pagination.Showcase.Support;

[JsonSourceGenerationOptions(
    PropertyNamingPolicy = JsonKnownNamingPolicy.CamelCase,
    DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull)]
[JsonSerializable(typeof(PagedResponse<ShowcaseProductDto>))]
[JsonSerializable(typeof(CursorPagedResponse<ShowcaseProductDto>))]
[JsonSerializable(typeof(PaginationErrorResponse))]
[JsonSerializable(typeof(RelayPageInfo))]
internal partial class ShowcaseJsonSerializerContext : JsonSerializerContext
{
}

/// <summary>
/// Separate source-generated Native AOT JSON serializer context for GraphQL Relay
/// <see cref="Connection{TNode}"/> envelopes (isolated to avoid <c>Edge&lt;T&gt;</c> metadata name collision).
/// </summary>
[JsonSourceGenerationOptions(
    PropertyNamingPolicy = JsonKnownNamingPolicy.CamelCase,
    DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull)]
[JsonSerializable(typeof(Connection<ShowcaseProductDto>))]
internal partial class ShowcaseRelayJsonSerializerContext : JsonSerializerContext
{
}
