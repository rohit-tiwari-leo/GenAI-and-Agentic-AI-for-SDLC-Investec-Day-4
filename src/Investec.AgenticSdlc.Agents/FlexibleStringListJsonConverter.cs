using System.Text.Json;
using System.Text.Json.Serialization;

namespace Investec.AgenticSdlc.Agents;

/// <summary>
/// Preserves model-produced scalar or structured values when a report field expects string items.
/// Normal schema and evidence validation still runs after deserialization.
/// </summary>
internal sealed class FlexibleStringListJsonConverter : JsonConverter<List<string>>
{
    public override bool HandleNull => true;

    public override List<string> Read(
        ref Utf8JsonReader reader,
        Type typeToConvert,
        JsonSerializerOptions options)
    {
        if (reader.TokenType == JsonTokenType.Null)
        {
            return null!;
        }

        if (reader.TokenType == JsonTokenType.String)
        {
            return [reader.GetString() ?? string.Empty];
        }

        if (reader.TokenType == JsonTokenType.StartArray)
        {
            var values = new List<string>();
            while (reader.Read())
            {
                if (reader.TokenType == JsonTokenType.EndArray)
                {
                    return values;
                }

                values.Add(ReadValueAsText(ref reader));
            }

            throw new JsonException("The string list was not terminated.");
        }

        return [ReadValueAsText(ref reader)];
    }

    public override void Write(Utf8JsonWriter writer, List<string> value, JsonSerializerOptions options)
    {
        if (value is null)
        {
            writer.WriteNullValue();
            return;
        }

        writer.WriteStartArray();
        foreach (var item in value)
        {
            writer.WriteStringValue(item);
        }

        writer.WriteEndArray();
    }

    private static string ReadValueAsText(ref Utf8JsonReader reader)
    {
        if (reader.TokenType == JsonTokenType.String)
        {
            return reader.GetString() ?? string.Empty;
        }

        using var document = JsonDocument.ParseValue(ref reader);
        return document.RootElement.ValueKind == JsonValueKind.Null
            ? string.Empty
            : document.RootElement.GetRawText();
    }
}
