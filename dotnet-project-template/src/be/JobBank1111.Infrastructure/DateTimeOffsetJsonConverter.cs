using System.Globalization;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace JobBank1111.Infrastructure;

public class DateTimeOffsetJsonConverter : JsonConverter<DateTimeOffset>
{
    public override DateTimeOffset Read(
        ref Utf8JsonReader reader,
        Type typeToConvert,
        JsonSerializerOptions options)
    {
        var raw = reader.GetString()
            ?? throw new JsonException("DateTimeOffset 字串不可為 null。");
        return DateTimeOffset.Parse(
            raw,
            DateTimeExtensions.DefaultDateTimeCultureInfo,
            DateTimeStyles.AdjustToUniversal);
    }

    public override void Write(
        Utf8JsonWriter writer,
        DateTimeOffset dateTimeValue,
        JsonSerializerOptions options)
    {
        writer.WriteStringValue(dateTimeValue.ToUtcString());
    }
}