using System.Diagnostics;
using System.Text.Json;
using Sira.Api.Data;
using Sira.Core.Reading;

namespace Sira.Api.Work;

/// <param name="Error">A code such as "file.damaged", when there is no document.</param>
public sealed record FileResult(ReadDocument? Document, byte[]? View, string? Error);

public interface IFileReader
{
    Task<FileResult> ReadAsync(byte[] file, CancellationToken stop);
}

/// <summary>Reads in this process. Used for the samples, which Sira wrote itself, and in tests.</summary>
public sealed class DirectReader : IFileReader
{
    public static FileResult Read(byte[] file, CancellationToken stop = default)
    {
        try
        {
            var result = CvReader.Read(file, stop);
            return new FileResult(result.Document, result.View, null);
        }
        catch (UnreadableFileException e)
        {
            return new FileResult(null, null, e.Code);
        }
    }

    public Task<FileResult> ReadAsync(byte[] file, CancellationToken stop) => Task.Run(() => Read(file, stop), stop);
}

/// <summary>
/// Reads files of strangers in a second process with a limited memory. A PDF that nests without end, asks for
/// gigabytes or never finishes costs that process its life and not the API. It is started again for the next file.
/// </summary>
public sealed class SandboxReader(ILogger<SandboxReader> log) : IFileReader, IDisposable
{
    public static readonly TimeSpan TimeLimit = TimeSpan.FromSeconds(20);
    private const long HeapLimit = 192L * 1024 * 1024;

    private readonly SemaphoreSlim _turn = new(1);
    private Process? _child;

    public async Task<FileResult> ReadAsync(byte[] file, CancellationToken stop)
    {
        await _turn.WaitAsync(stop);
        try
        {
            _child ??= Start();
            using var limit = CancellationTokenSource.CreateLinkedTokenSource(stop);
            limit.CancelAfter(TimeLimit);
            try
            {
                await Wire.WriteAsync(_child.StandardInput.BaseStream, file, limit.Token);
                var answer = await Wire.ReadAsync(_child.StandardOutput.BaseStream, 64 * 1024 * 1024, limit.Token) ?? throw new EndOfStreamException();
                var view = await Wire.ReadAsync(_child.StandardOutput.BaseStream, 64 * 1024 * 1024, limit.Token) ?? throw new EndOfStreamException();
                var result = JsonSerializer.Deserialize<FileResult>(answer, Db.Json)!;
                return result with { View = view.Length > 0 ? view : null };
            }
            catch (Exception e) when (e is IOException or OperationCanceledException or JsonException or InvalidOperationException)
            {
                Stop();
                stop.ThrowIfCancellationRequested();
                var slow = e is OperationCanceledException;
                log.LogWarning("The reader was stopped: {Reason}", slow ? "too slow" : "it ended");
                return new FileResult(null, null, slow ? "file.slow" : "file.heavy");
            }
        }
        finally
        {
            _turn.Release();
        }
    }

    private static Process Start()
    {
        var own = Environment.ProcessPath ?? "dotnet";
        var assembly = typeof(SandboxReader).Assembly.Location;
        // Under "dotnet Sira.Api.dll" and in tests the program is not the process itself.
        var direct = Path.GetFileNameWithoutExtension(own).Equals("Sira.Api", StringComparison.OrdinalIgnoreCase);
        var start = new ProcessStartInfo(direct ? own : "dotnet")
        {
            RedirectStandardInput = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            UseShellExecute = false,
            CreateNoWindow = true,
        };
        if (!direct) start.ArgumentList.Add(assembly);
        start.ArgumentList.Add("read");
        // It gets no secrets and no way to the database.
        foreach (var name in new[] { "DATABASE_URL", "JWT_SECRET", "ANTHROPIC_API_KEY" }) start.Environment.Remove(name);
        start.Environment["DOTNET_GCHeapHardLimit"] = $"0x{HeapLimit:X}";
        start.Environment["DOTNET_gcServer"] = "0";
        start.Environment["DOTNET_DbgEnableMiniDump"] = "0";
        var child = Process.Start(start) ?? throw new InvalidOperationException("The reader did not start.");
        // Emptied and forgotten: a crash report could quote the file.
        child.ErrorDataReceived += static (_, _) => { };
        child.BeginErrorReadLine();
        return child;
    }

    private void Stop()
    {
        var child = Interlocked.Exchange(ref _child, null);
        if (child is null) return;
        try
        {
            child.Kill(true);
        }
        catch (InvalidOperationException)
        {
            // It has ended by itself.
        }
        child.Dispose();
    }

    public void Dispose()
    {
        Stop();
        _turn.Dispose();
    }

    /// <summary>Ends the process without a word to this side, as the system does. For tests.</summary>
    public void Kill() => _child?.Kill(true);

    /// <summary>The other side: "Sira.Api read".</summary>
    public static async Task ServeAsync(Stream input, Stream output)
    {
        while (await Wire.ReadAsync(input, FileCheck.MaxBytes + 1024, CancellationToken.None) is { } file)
        {
            var result = DirectReader.Read(file);
            await Wire.WriteAsync(output, JsonSerializer.SerializeToUtf8Bytes(result with { View = null }, Db.Json), CancellationToken.None);
            await Wire.WriteAsync(output, result.View ?? [], CancellationToken.None);
        }
    }

    /// <summary>Four bytes with the length, then the content.</summary>
    private static class Wire
    {
        public static async Task WriteAsync(Stream stream, byte[] data, CancellationToken stop)
        {
            await stream.WriteAsync(BitConverter.GetBytes(data.Length), stop);
            await stream.WriteAsync(data, stop);
            await stream.FlushAsync(stop);
        }

        public static async Task<byte[]?> ReadAsync(Stream stream, int max, CancellationToken stop)
        {
            var head = new byte[4];
            if (await stream.ReadAtLeastAsync(head, 4, false, stop) < 4) return null;
            var length = BitConverter.ToInt32(head);
            if (length < 0 || length > max) throw new IOException("A message of an impossible length.");
            var data = new byte[length];
            await stream.ReadExactlyAsync(data, stop);
            return data;
        }
    }
}
