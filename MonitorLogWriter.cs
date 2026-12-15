using System.Text;
using System.Threading.Channels;

namespace LocalToolkit;

// File access stays on this worker. The producer only enqueues immutable CSV rows.
internal sealed class MonitorLogWriter
{
    private const int Capacity = 512;
    private const int MaxBatchSize = 128;
    private const long DefaultMaxBytes = 8 * 1024 * 1024;
    private static readonly UTF8Encoding Utf8 = new(false);

    private readonly Channel<WriteRequest> queue = Channel.CreateBounded<WriteRequest>(new BoundedChannelOptions(Capacity)
    {
        SingleReader = true,
        FullMode = BoundedChannelFullMode.Wait,
    });
    private readonly TaskCompletionSource flushNow = new(TaskCreationOptions.RunContinuationsAsynchronously);
    private readonly string filePath;
    private readonly string header;
    private readonly Action<Exception> reportError;
    private readonly long maxBytes;
    private readonly Task worker;
    private int droppedRows;
    private long nextWarningAt;

    private readonly record struct WriteRequest(string? Line, TaskCompletionSource<bool>? Clear);

    internal MonitorLogWriter(string filePath, string header, Action<Exception> reportError, long maxBytes = DefaultMaxBytes)
    {
        this.filePath = filePath;
        this.header = header + "\n";
        this.reportError = reportError;
        this.maxBytes = maxBytes;
        worker = Task.Run(WorkAsync);
    }

    internal int DroppedRows => Volatile.Read(ref droppedRows);

    internal bool TryWrite(string line)
    {
        if (queue.Writer.TryWrite(new WriteRequest(line, null)))
            return true;
        Interlocked.Increment(ref droppedRows);
        return false;
    }

    internal Task<bool>? RequestClear()
    {
        var completion = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        return queue.Writer.TryWrite(new WriteRequest(null, completion)) ? completion.Task : null;
    }

    internal Task Complete()
    {
        queue.Writer.TryComplete();
        flushNow.TrySetResult();
        return worker;
    }

    private async Task WorkAsync()
    {
        // Leave existing diagnostics untouched until the first sample or explicit clear.
        if (!await queue.Reader.WaitToReadAsync().ConfigureAwait(false)) return;
        Initialize();
        var buffer = new StringBuilder();
        while (await queue.Reader.WaitToReadAsync().ConfigureAwait(false))
        {
            if (queue.Reader.Count < MaxBatchSize && !flushNow.Task.IsCompleted)
                await Task.WhenAny(Task.Delay(1000), flushNow.Task).ConfigureAwait(false);

            var rows = 0;
            for (var n = 0; n < MaxBatchSize && queue.Reader.TryRead(out var request); n++)
            {
                if (request.Clear is { } clear)
                {
                    Flush(buffer, rows);
                    rows = 0;
                    Clear(clear);
                }
                else
                {
                    buffer.Append(request.Line).Append('\n');
                    rows++;
                }
            }
            Flush(buffer, rows);
        }
    }

    private void Initialize()
    {
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(filePath)!);
            var current = new FileInfo(filePath);
            var legacyPath = Path.ChangeExtension(filePath, "legacy.csv");
            if (current.Exists && current.Length > maxBytes && !File.Exists(legacyPath))
            {
                File.Move(filePath, legacyPath);
                current = new FileInfo(filePath);
            }

            if (!current.Exists || current.Length == 0)
                File.WriteAllText(filePath, header, Utf8);
        }
        catch (Exception ex)
        {
            Warn(ex);
        }
    }

    private void Flush(StringBuilder buffer, int rows)
    {
        if (rows == 0)
            return;

        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(filePath)!);
            var content = buffer.ToString();
            var current = new FileInfo(filePath);
            if (current.Exists && current.Length > 0 && current.Length + Utf8.GetByteCount(content) > maxBytes)
            {
                var legacyPath = Path.ChangeExtension(filePath, "legacy.csv");
                if (current.Length > maxBytes && !File.Exists(legacyPath))
                    File.Move(filePath, legacyPath);
                else
                    File.Move(filePath, Path.ChangeExtension(filePath, "previous.csv"), overwrite: true);
                current = new FileInfo(filePath);
            }

            if (!current.Exists || current.Length == 0)
                content = header + content;
            File.AppendAllText(filePath, content, Utf8);
        }
        catch (Exception ex)
        {
            Interlocked.Add(ref droppedRows, rows);
            Warn(ex);
        }
        finally
        {
            buffer.Clear();
        }
    }

    private void Clear(TaskCompletionSource<bool> completion)
    {
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(filePath)!);
            File.WriteAllText(filePath, header, Utf8);
            completion.TrySetResult(true);
        }
        catch (Exception ex)
        {
            completion.TrySetResult(false);
            Warn(ex);
        }
    }

    private void Warn(Exception ex)
    {
        var now = Environment.TickCount64;
        if (now < nextWarningAt)
            return;
        nextWarningAt = now + 30_000;
        reportError(ex);
    }
}
