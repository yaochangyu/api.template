using System.Collections.Concurrent;
using System.Text;
using Serilog.Core;
using Serilog.Events;

namespace JobBank1111.Job.WebAPI.IntegrationTest._04_SafeDefaults;

/// <summary>
/// 記憶體 Serilog sink，收集請求期間產生的所有日誌事件（訊息、例外內容與結構化屬性）供測試驗證。
/// </summary>
public sealed class InMemoryLogSink : ILogEventSink
{
    private readonly ConcurrentQueue<LogEvent> _events = new();

    public IReadOnlyList<LogEvent> Events => _events.ToArray();

    public void Emit(LogEvent logEvent)
    {
        _events.Enqueue(logEvent);
    }

    public void Clear()
    {
        while (_events.TryDequeue(out _))
        {
        }
    }

    public static string FormatEventText(LogEvent logEvent)
    {
        var sb = new StringBuilder();
        sb.AppendLine(logEvent.RenderMessage());

        if (logEvent.Exception != null)
        {
            sb.AppendLine(logEvent.Exception.ToString());
        }

        foreach (var (key, value) in logEvent.Properties)
        {
            sb.Append(key).Append('=');
            AppendPropertyValue(sb, value);
            sb.AppendLine();
        }

        return sb.ToString();
    }

    private static void AppendPropertyValue(StringBuilder sb, LogEventPropertyValue value)
    {
        switch (value)
        {
            case ScalarValue scalar:
                sb.Append(scalar.Value);
                break;
            case SequenceValue sequence:
                sb.Append('[');
                for (var i = 0; i < sequence.Elements.Count; i++)
                {
                    if (i > 0) sb.Append(", ");
                    AppendPropertyValue(sb, sequence.Elements[i]);
                }

                sb.Append(']');
                break;
            case StructureValue structure:
                sb.Append('{');
                for (var i = 0; i < structure.Properties.Count; i++)
                {
                    if (i > 0) sb.Append(", ");
                    sb.Append(structure.Properties[i].Name).Append(':');
                    AppendPropertyValue(sb, structure.Properties[i].Value);
                }

                sb.Append('}');
                break;
            case DictionaryValue dictionary:
                sb.Append('{');
                var first = true;
                foreach (var (k, v) in dictionary.Elements)
                {
                    if (!first) sb.Append(", ");
                    first = false;
                    AppendPropertyValue(sb, k);
                    sb.Append(':');
                    AppendPropertyValue(sb, v);
                }

                sb.Append('}');
                break;
            default:
                sb.Append(value);
                break;
        }
    }
}
