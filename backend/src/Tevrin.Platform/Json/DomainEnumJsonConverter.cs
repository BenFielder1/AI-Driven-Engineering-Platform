using System.Text.Json;
using System.Text.Json.Serialization;
using Tevrin.Domain;
using Tevrin.Engine.Domain;
using Tevrin.Platform.Domain;

namespace Tevrin.Platform.Json;

/// <summary>
/// Domain enums on the wire use the same snake_case names as SPEC.md and the database (<c>SystemRole.Admin</c> ⇄
/// <c>"admin"</c>, <c>StepStatus.InProgress</c> ⇄ <c>"in_progress"</c>, matching <c>EnumStrings</c>). Only Tevrin.Domain,
/// Tevrin.Engine.Domain and (1.0.0, M101: <c>ListingSight</c>) Tevrin.Platform.Domain enums (FR-262: e.g. <c>JobStatus</c>, <c>GateStatus</c>, <c>LlmProvider</c> moved there) are
/// affected, so API-only enums keep their own converters. FR-368 (§4.85): API input accepts the written names only, so a
/// read-only alias (<c>WireAliasAttribute</c>: <c>MergeStrategy</c>'s <c>aide_merges</c>) is a 400 <c>VALIDATION</c> here;
/// stored payloads still read it through <c>EnumStrings</c> (FR-369). In the platform (1.0.0, M103) so the consumer API
/// writes the same wire values (FR-493).
/// </summary>
public sealed class DomainEnumJsonConverter : JsonConverterFactory
{
    public override bool CanConvert(Type typeToConvert)
    {
        ArgumentNullException.ThrowIfNull(typeToConvert);
        return typeToConvert.IsEnum
            && (typeToConvert.Assembly == typeof(DomainAssembly).Assembly
                || typeToConvert.Assembly == typeof(EngineDomainAssembly).Assembly
                || typeToConvert.Assembly == typeof(PlatformDomainAssembly).Assembly);
    }

    public override JsonConverter? CreateConverter(Type typeToConvert, JsonSerializerOptions options)
    {
        var factory = (JsonConverterFactory)Activator.CreateInstance(
            typeof(JsonStringEnumConverter<>).MakeGenericType(typeToConvert),
            JsonNamingPolicy.SnakeCaseLower,
            false)!;
        return factory.CreateConverter(typeToConvert, options);
    }
}
