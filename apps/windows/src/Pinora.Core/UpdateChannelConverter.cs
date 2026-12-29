using System.Text.Json;
using System.Text.Json.Serialization;

namespace Pinora.Core;

internal sealed class UpdateChannelConverter : JsonConverter<UpdateChannel>
{
    // An invalid optional field must neither enable preview offers nor discard other settings.
    public override UpdateChannel Read(ref Utf8JsonReader reader, Type type, JsonSerializerOptions options)
    {
        if (reader.TokenType == JsonTokenType.String)
            return reader.GetString() switch
            {
                "rc" => UpdateChannel.Rc,
                "beta" => UpdateChannel.Beta,
                "alpha" => UpdateChannel.Alpha,
                _ => UpdateChannel.Stable
            };
        reader.Skip();
        return UpdateChannel.Stable;
    }

    public override void Write(Utf8JsonWriter writer, UpdateChannel value, JsonSerializerOptions options) =>
        writer.WriteStringValue(value switch
        {
            UpdateChannel.Stable => "stable",
            UpdateChannel.Rc => "rc",
            UpdateChannel.Beta => "beta",
            UpdateChannel.Alpha => "alpha",
            _ => throw new JsonException("Unsupported update channel.")
        });
}
