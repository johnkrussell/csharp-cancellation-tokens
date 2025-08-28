using System.Buffers;

namespace CancellationTokensWebApp.Helpers
{
    public static class DemoHelpers
    {
        /// <summary>
        /// Small helper to set consistent no-cache headers for streaming endpoints.
        /// </summary>
        public static void SetNoCache(HttpResponse response)
        {
            response.Headers["Cache-Control"] = "no-cache, no-store, must-revalidate";
            response.Headers["Pragma"] = "no-cache";
            response.Headers["Expires"] = "0";
        }

        /// <summary>
        /// Simple cancellation-aware delay that returns a value after the given milliseconds.
        /// </summary>
        public static async Task<string> DelayReturn(string value, int milliseconds, CancellationToken ct)
        {
            await Task.Delay(milliseconds, ct);
            return value;
        }

        /// <summary>
        /// Copy with basic bandwidth throttling (approx bytes/second), using ArrayPool for the buffer.
        /// </summary>
        public static async Task<long> ThrottledCopyAsync(
            Stream src,
            Stream dst,
            int bytesPerSecond,
            int minChunkSize,
            CancellationToken ct)
        {
            var bufferSize = Math.Max(minChunkSize, Math.Max(1024, bytesPerSecond / 10)); // ~10 ticks/sec
            var pool = ArrayPool<byte>.Shared;
            var buffer = pool.Rent(bufferSize);

            try
            {
                long total = 0;
                var sw = System.Diagnostics.Stopwatch.StartNew();
                long sentThisWindow = 0;

                while (true)
                {
                    ct.ThrowIfCancellationRequested();

                    int read = await src.ReadAsync(buffer.AsMemory(0, bufferSize), ct);
                    if (read == 0) break;

                    await dst.WriteAsync(buffer.AsMemory(0, read), ct);
                    total += read;
                    sentThisWindow += read;

                    // Pace to ~bytesPerSecond: if we've sent more than allowed for elapsed time, wait
                    var expectedMs = (sentThisWindow * 1000.0) / bytesPerSecond;
                    var behindMs = expectedMs - sw.Elapsed.TotalMilliseconds;
                    if (behindMs > 1)
                    {
                        await Task.Delay(TimeSpan.FromMilliseconds(behindMs), ct);
                    }

                    // Reset the accounting window about once a second
                    if (sw.ElapsedMilliseconds >= 1000)
                    {
                        sw.Restart();
                        sentThisWindow = 0;
                    }
                }

                await dst.FlushAsync(ct);
                return total;
            }
            finally
            {
                pool.Return(buffer);
            }
        }
    }
}
