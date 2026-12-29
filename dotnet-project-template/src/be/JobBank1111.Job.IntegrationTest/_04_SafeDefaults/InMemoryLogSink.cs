using System.Collections.Concurrent;
using System.Diagnostics;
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

    private static readonly TimeSpan RequestLogTimeout = TimeSpan.FromSeconds(10);

    public IReadOnlyList<LogEvent> Events => _events.ToArray();

    /// <summary>
    /// 等到 Serilog 請求日誌寫入後回傳全部日誌；回應可能早於請求日誌，
    /// 斷言前（尤其是「不應包含」）一律用這個方法取日誌。
    /// </summary>
    public async Task<IReadOnlyList<LogEvent>> WaitForRequestLogAsync()
    {
        var stopwatch = Stopwatch.StartNew();
        while (true)
        {
            var events = Events;
            if (events.Any(IsRequestLog))
            {
                return events;
            }

            if (stopwatch.Elapsed > RequestLogTimeout)
            {
                throw new TimeoutException(
                    $"{RequestLogTimeout.TotalSeconds} 秒內沒有收到 Serilog 請求日誌，目前共 {events.Count} 筆日誌");
            }

            await Task.Delay(10);
        }
    }

    public static bool IsRequestLog(LogEvent logEvent) =>
        logEvent.Properties.TryGetValue("SourceContext", out var source)
        && source.ToString().Contains("Serilog.AspNetCore.RequestLoggingMiddleware", StringComparison.Ordinal);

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
