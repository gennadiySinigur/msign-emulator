using System.Text;
using Microsoft.EntityFrameworkCore;
using MSignEmulator.Data;

namespace MSignEmulator.Control;

/// <summary>Records what applications sent to the SOAP service and what they got back.</summary>
public sealed class SoapJournal(IDbContextFactory<EmulatorDb> factory, EmulatorOptions options, TimeProvider time)
{
    /// <summary>Documents make messages large, so only the beginning of each message is kept.</summary>
    private const int MaxRecordedBytes = 64 * 1024;

    private static readonly object EntryKey = new();

    /// <summary>The entry of the current SOAP call; null when the journal is off.</summary>
    public static JournalEntity? Current(HttpContext? http) => http?.Items[EntryKey] as JournalEntity;

    public async Task RecordAsync(HttpContext http, RequestDelegate next)
    {
        if (options.JournalSize <= 0 || !HttpMethods.IsPost(http.Request.Method))
        {
            await next(http);
            return;
        }

        var entry = new JournalEntity
        {
            At = time.GetUtcNow().UtcDateTime,
            Operation = Operation(http.Request.Headers["SOAPAction"].ToString()),
        };
        http.Items[EntryKey] = entry;
        var input = new RecordingStream(http.Request.Body);
        http.Request.Body = input;

        // The answer is held until the entry is stored, so an application that has its answer finds the entry too.
        var body = http.Response.Body;
        var output = new MemoryStream();
        http.Response.Body = output;
        try
        {
            await next(http);
        }
        finally
        {
            http.Response.Body = body;
        }

        var answer = output.ToArray(); // CoreWCF may have closed the stream, which only this method allows
        entry.HttpStatus = http.Response.StatusCode;
        entry.SoapIn = input.Text;
        entry.SoapOut = Encoding.UTF8.GetString(answer, 0, Math.Min(answer.Length, MaxRecordedBytes));
        await StoreAsync(entry);

        await body.WriteAsync(answer, http.RequestAborted);
    }

    /// <summary>The newest entries first.</summary>
    public async Task<List<JournalEntity>> GetAsync(string? requestId, int limit)
    {
        await using var db = await factory.CreateDbContextAsync();
        return await db.Journal.AsNoTracking().Where(e => requestId == null || e.RequestId == requestId)
            .OrderByDescending(e => e.Id).Take(limit).ToListAsync();
    }

    private async Task StoreAsync(JournalEntity entry)
    {
        await using var db = await factory.CreateDbContextAsync();
        db.Add(entry);
        await db.SaveChangesAsync();
        var oldest = entry.Id - options.JournalSize;
        await db.Journal.Where(e => e.Id <= oldest).ExecuteDeleteAsync();
    }

    private static string Operation(string soapAction)
    {
        var name = soapAction.Trim('"').Split('/')[^1];
        return name.Length <= 100 ? name : name[..100];
    }

    /// <summary>Passes the message on and remembers its beginning.</summary>
    private sealed class RecordingStream(Stream inner) : Stream
    {
        private readonly MemoryStream _beginning = new();

        public string Text => Encoding.UTF8.GetString(_beginning.GetBuffer(), 0, (int)_beginning.Length);

        public override async ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken cancellationToken = default)
        {
            var count = await inner.ReadAsync(buffer, cancellationToken);
            Record(buffer.Span[..count]);
            return count;
        }

        public override Task<int> ReadAsync(byte[] buffer, int offset, int count, CancellationToken cancellationToken) =>
            ReadAsync(buffer.AsMemory(offset, count), cancellationToken).AsTask();

        public override int Read(byte[] buffer, int offset, int count)
        {
            var read = inner.Read(buffer, offset, count);
            Record(buffer.AsSpan(offset, read));
            return read;
        }

        private void Record(ReadOnlySpan<byte> bytes) =>
            _beginning.Write(bytes[..Math.Min(bytes.Length, MaxRecordedBytes - (int)_beginning.Length)]);

        public override bool CanRead => true;
        public override bool CanSeek => false;
        public override bool CanWrite => false;
        public override long Length => throw new NotSupportedException();
        public override long Position { get => throw new NotSupportedException(); set => throw new NotSupportedException(); }
        public override void Flush() { }
        public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();
        public override void SetLength(long value) => throw new NotSupportedException();
        public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();
    }
}
