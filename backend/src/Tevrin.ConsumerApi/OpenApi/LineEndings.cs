using Microsoft.OpenApi;

namespace Tevrin.ConsumerApi.OpenApi;

/// <summary>
/// FR-496: XML-doc descriptions reach the document with the build machine's line endings, so a contract generated on
/// Windows would differ from CI's. Normalises every description on the finished document to <c>\n</c> (as the API's
/// contract does): component schemas and what they nest, and the operations. A reference's own description override is
/// normalised on its reference object, never through the read-through property.
/// </summary>
internal static class LineEndings
{
    public static void Normalise(OpenApiDocument document)
    {
        ArgumentNullException.ThrowIfNull(document);
        foreach (var schema in document.Components?.Schemas?.Values ?? [])
        {
            Normalise(schema);
        }

        foreach (var operation in document.Paths?.Values.SelectMany(p => p.Operations?.Values.AsEnumerable() ?? []) ?? [])
        {
            operation.Summary = Lf(operation.Summary) ?? operation.Summary;
            operation.Description = Lf(operation.Description) ?? operation.Description;
            foreach (var parameter in operation.Parameters?.OfType<OpenApiParameter>() ?? [])
            {
                parameter.Description = Lf(parameter.Description) ?? parameter.Description;
            }
        }
    }

    private static void Normalise(IOpenApiSchema? schema)
    {
        switch (schema)
        {
            case OpenApiSchema inline:
                if (Lf(inline.Description) is { } description)
                {
                    inline.Description = description;
                }

                foreach (var nested in (inline.Properties?.Values ?? []).Concat(inline.AllOf ?? []).Concat(inline.AnyOf ?? []).Concat(inline.OneOf ?? []))
                {
                    Normalise(nested);
                }

                Normalise(inline.Items);
                Normalise(inline.AdditionalProperties);
                break;
            case OpenApiSchemaReference { Reference: { } reference }:
                if (Lf(reference.Description) is { } referenceDescription)
                {
                    reference.Description = referenceDescription;
                }

                break;
            default:
                break;
        }
    }

    /// <summary>The text with <c>\n</c> line endings when it has a <c>\r</c>, else <c>null</c> (leave it untouched).</summary>
    private static string? Lf(string? text) =>
        text is null || !text.Contains('\r', StringComparison.Ordinal) ? null : text.ReplaceLineEndings("\n");
}
