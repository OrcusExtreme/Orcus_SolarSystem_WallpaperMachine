using System.Globalization;
using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;
using Serilog.Events;
using Serilog.Formatting;

namespace OrcusSolarSystemWallpaperMachine.Core.Logging;

/// <summary>
/// CLEF 한 줄(<c>@t, @l, evt, sid, …</c>). 모든 문자열을 JSON으로 이스케이프하기 전에 <see cref="PiiScrubber"/>로 거르므로
/// 호출하는 쪽이 잊어도 개인정보가 파일에 남지 않는다.
/// </summary>
internal sealed class ScrubbingClefFormatter(PiiScrubber scrubber, string sessionId) : ITextFormatter
{
    private static readonly JsonWriterOptions Json = new() { Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping };

    public void Format(LogEvent logEvent, TextWriter output)
    {
        using var buffer = new MemoryStream();
        using (var json = new Utf8JsonWriter(buffer, Json))
        {
            json.WriteStartObject();
            json.WriteString("@t", logEvent.Timestamp.UtcDateTime.ToString("yyyy-MM-dd'T'HH:mm:ss.fff'Z'", CultureInfo.InvariantCulture));
            json.WriteString("@l", logEvent.Level.ToString());
            if (logEvent.Properties.GetValueOrDefault(LogEvents.EventProperty) is ScalarValue { Value: string evt })
                json.WriteString(LogEvents.EventProperty, evt);
            json.WriteString("sid", sessionId);
            if (logEvent.MessageTemplate.Text.Length > 0)
                json.WriteString("@m", scrubber.Scrub(logEvent.RenderMessage(CultureInfo.InvariantCulture)));
            foreach ((string name, LogEventPropertyValue value) in logEvent.Properties)
            {
                if (name == LogEvents.EventProperty)
                    continue;
                json.WritePropertyName(name);
                Write(json, value, keepNames: name == "bodyId");
            }

            if (logEvent.Exception is { } exception)
                json.WriteString("@x", scrubber.Scrub(exception.ToString()));
            json.WriteEndObject();
        }

        output.WriteLine(Encoding.UTF8.GetString(buffer.GetBuffer(), 0, (int)buffer.Length));
    }

    private void Write(Utf8JsonWriter json, LogEventPropertyValue value, bool keepNames)
    {
        switch (value)
        {
            case ScalarValue { Value: null }:
                json.WriteNullValue();
                break;
            case ScalarValue { Value: bool flag }:
                json.WriteBooleanValue(flag);
                break;
            case ScalarValue { Value: int or long or short or byte } integer:
                json.WriteNumberValue(Convert.ToInt64(integer.Value, CultureInfo.InvariantCulture));
                break;
            case ScalarValue { Value: double number } when double.IsFinite(number):
                json.WriteNumberValue(number);
                break;
            case ScalarValue scalar:
                json.WriteStringValue(scrubber.Scrub(Convert.ToString(scalar.Value, CultureInfo.InvariantCulture) ?? "", keepNames));
                break;
            case SequenceValue sequence:
                json.WriteStartArray();
                foreach (LogEventPropertyValue element in sequence.Elements)
                    Write(json, element, keepNames);
                json.WriteEndArray();
                break;
            default:
                json.WriteStringValue(scrubber.Scrub(value.ToString(null, CultureInfo.InvariantCulture), keepNames));
                break;
        }
    }
}
