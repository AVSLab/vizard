/*
 ISC License

 Copyright (c) 2025, Autonomous Vehicle Systems Lab, University of Colorado at Boulder

 Permission to use, copy, modify, and/or distribute this software for any
 purpose with or without fee is hereby granted, provided that the above
 copyright notice and this permission notice appear in all copies.

 THE SOFTWARE IS PROVIDED "AS IS" AND THE AUTHOR DISCLAIMS ALL WARRANTIES
 WITH REGARD TO THIS SOFTWARE INCLUDING ALL IMPLIED WARRANTIES OF
 MERCHANTABILITY AND FITNESS. IN NO EVENT SHALL THE AUTHOR BE LIABLE FOR
 ANY SPECIAL, DIRECT, INDIRECT, OR CONSEQUENTIAL DAMAGES OR ANY DAMAGES
 WHATSOEVER RESULTING FROM LOSS OF USE, DATA OR PROFITS, WHETHER IN AN
 ACTION OF CONTRACT, NEGLIGENCE OR OTHER TORTIOUS ACTION, ARISING OUT OF
 OR IN CONNECTION WITH THE USE OR PERFORMANCE OF THIS SOFTWARE.

 */

using System.Threading;
using System.Threading.Tasks;

/// <summary>One outstanding REQ/REP capture. A late result belongs only to its original request.</summary>
internal sealed class AtomicImageBuffer
{
    private static AtomicImageBuffer pending;
    private readonly TaskCompletionSource<byte[]> result = new TaskCompletionSource<byte[]>();
    internal readonly long CameraID;

    private AtomicImageBuffer(long cameraID) => CameraID = cameraID;
    internal static AtomicImageBuffer Pending => Volatile.Read(ref pending);
    internal static bool IsRequestPending => Pending != null;

    internal static byte[] RequestScreenshot(long cameraID, CancellationToken stopping, int timeoutMs = 30_000)
    {
        var request = new AtomicImageBuffer(cameraID);
        if (Interlocked.CompareExchange(ref pending, request, null) != null) return null;
        try
        {
            return request.result.Task.Wait(timeoutMs, stopping) ? request.result.Task.Result : null;
        }
        catch (System.OperationCanceledException)
        {
            return null;
        }
        finally
        {
            Interlocked.CompareExchange(ref pending, null, request);
        }
    }

    internal void Complete(byte[] image)
    {
        if (Interlocked.CompareExchange(ref pending, null, this) == this)
            result.TrySetResult(image);
    }
}
