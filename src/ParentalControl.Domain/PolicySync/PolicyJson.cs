using System.Text.Json;
using System.Text.Json.Serialization.Metadata;

namespace ParentalControl.Domain.PolicySync;

/// <summary>
/// The JSON rules of the signed documents (Policy Revision, Server Command). The parse is strict: a missing required
/// value, a null for a value that is not nullable, or a duplicate property is an error. An unknown property is
/// ignored, so a newer server can add a field.
/// </summary>
public static class PolicyJson
{
    private static readonly JsonSerializerOptions Options = CreateOptions();

    public static byte[] Serialize<T>(T value) => JsonSerializer.SerializeToUtf8Bytes(value, Options);

    /// <summary>Parses UTF-8 JSON. Throws <see cref="JsonException"/> for a document that does not fit the model.</summary>
    public static T Deserialize<T>(ReadOnlySpan<byte> utf8Json) =>
        JsonSerializer.Deserialize<T>(utf8Json, Options) ?? throw new JsonException("The document is null.");

    private static JsonSerializerOptions CreateOptions()
    {
        var options = new JsonSerializerOptions
        {
            RespectNullableAnnotations = true,
            RespectRequiredConstructorParameters = true,
            AllowDuplicateProperties = false,
            TypeInfoResolver = new DefaultJsonTypeInfoResolver(),
        };
        options.MakeReadOnly();
        return options;
    }
}
