using System.Net;

/// <summary>Een server die telkens na een stuk ophangt, en drie keer na elkaar niet antwoordt.</summary>
sealed class Flaky(byte[] data) : HttpMessageHandler
{
    private int _calls;
    public bool Changed;

    protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken stop)
    {
        int call = ++_calls;
        if (call is >= 3 and <= 6) throw new HttpRequestException("weg");
        long from = request.Headers.Range?.Ranges.First().From ?? 0;
        var rest = data[(int)from..];
        var answer = new HttpResponseMessage(from > 0 && !Changed ? HttpStatusCode.PartialContent : HttpStatusCode.OK) { Content = new StreamContent(new Cut(rest, 200_000)) };
        answer.Content.Headers.ContentLength = rest.Length;
        if (from > 0 && !Changed) answer.Content.Headers.ContentRange = new(from, data.Length - 1, data.Length);
        return Task.FromResult(answer);
    }

    private sealed class Cut(byte[] data, int most) : MemoryStream(data)
    {
        public override ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken stop = default) => Position >= most ? throw new IOException("verbroken") : base.ReadAsync(buffer[..(int)Math.Min(buffer.Length, most - Position)], stop);
    }
}
