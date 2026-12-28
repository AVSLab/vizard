/*
 ISC License

 Copyright (c) 2026, Autonomous Vehicle Systems Lab, University of Colorado at Boulder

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
#if UNITY_INCLUDE_TESTS
using NUnit.Framework;
using UnityEngine.Profiling;

internal static class AllocationAssert
{
    internal static void NoManagedAllocations(System.Action redraw)
    {
        // Record only the warmed call on the main thread, excluding fixture setup and assertions.
        var recorder = Recorder.Get("GC.Alloc");
        Assert.IsTrue(recorder.isValid);
        recorder.enabled = false;
        recorder.FilterToCurrentThread();
        try
        {
            recorder.enabled = true;
            redraw();
        }
        finally
        {
            recorder.enabled = false;
            recorder.CollectFromAllThreads();
        }
        Assert.AreEqual(0, recorder.sampleBlockCount, "Managed allocations during redraw");
    }
}
#endif
