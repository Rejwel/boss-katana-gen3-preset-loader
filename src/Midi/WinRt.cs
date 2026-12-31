using System;
using System.Diagnostics;
using System.Threading;
using System.Threading.Tasks;
using Windows.Foundation;
using Windows.Storage.Streams;

namespace KatanaLoader
{
    /// <summary>
    /// The compiler that comes with Windows can't await these calls by itself. And they need a time limit anyway:
    /// when the amp is off, some of them take minutes to notice.
    /// </summary>
    static class WinRt
    {
        /// <param name="what">goes to the log together with the time it took; null keeps quiet</param>
        public static async Task<T> Within<T>(this IAsyncOperation<T> call, int seconds, string what)
        {
            var clock = Stopwatch.StartNew();
            var done = new TaskCompletionSource<T>(TaskCreationOptions.RunContinuationsAsynchronously);
            call.Completed = (c, status) =>
            {
                try { done.TrySetResult(c.GetResults()); }
                catch (Exception e) { done.TrySetException(e); }
            };
            if (await Task.WhenAny(done.Task, Task.Delay(seconds * 1000)).ConfigureAwait(false) != done.Task)
            {
                done.TrySetCanceled();
                call.Cancel();
                throw new TimeoutException((what ?? "a call to Windows") + " took more than " + seconds + " s");
            }
            if (what != null) Log.Write("  " + what + ": " + clock.ElapsedMilliseconds + " ms");
            return await done.Task.ConfigureAwait(false);
        }

        /// <summary>The same for a thread that stands and waits.</summary>
        public static T Wait<T>(this IAsyncOperation<T> call, int ms)
        {
            var done = new ManualResetEventSlim();
            call.Completed = (c, status) => done.Set();
            if (done.Wait(ms)) return call.GetResults();
            call.Cancel();
            throw new TimeoutException("nothing for " + ms + " ms");
        }

        public static byte[] Bytes(this IBuffer buffer)
        {
            if (buffer == null || buffer.Length == 0) return new byte[0];
            var bytes = new byte[buffer.Length];
            using (var reader = DataReader.FromBuffer(buffer)) reader.ReadBytes(bytes);
            return bytes;
        }

        public static IBuffer Buffer(byte[] bytes)
        {
            using (var writer = new DataWriter())
            {
                writer.WriteBytes(bytes);
                return writer.DetachBuffer();
            }
        }
    }
}
