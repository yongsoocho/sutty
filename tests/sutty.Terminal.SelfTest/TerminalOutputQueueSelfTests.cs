using sutty.UI.Helpers;
using System.Diagnostics;

/// <summary>Output between a shell and its page: complete and in order, whatever the page's speed.</summary>
internal static class TerminalOutputQueueSelfTests
{
    public static void Run()
    {
        JoinsSmallReads();
        SlowPageLosesNothing();
        PageThatIsNotReadyKeepsABound();
        HungPageDoesNotHoldTheReader();
        ClosingAndClearingReleaseTheReader();
        Console.WriteLine("Terminal output queue self-tests passed.");
    }

    private static void JoinsSmallReads()
    {
        var queue = new TerminalOutputQueue();
        Check(queue.Take(out var none) is null && none == 0, "an empty queue has nothing to send");
        for (var value = 0; value < 200; value++) queue.Add([(byte)value, (byte)(value + 1)]);
        var joined = queue.Take(out _)!;
        Check(joined.Length == 400 && joined[0] == 0 && joined[398] == 199 && joined[399] == 200,
            "small reads become one write in their order");

        queue.Add(new byte[TerminalOutputQueue.MaxWriteBytes - 1]);
        queue.Add([1, 2]);
        Check(queue.Take(out _)!.Length == TerminalOutputQueue.MaxWriteBytes - 1 && queue.Take(out _)!.Length == 2,
            "a write never grows past its limit and no read is split");
    }

    private static void SlowPageLosesNothing()
    {
        const int reads = 6000, size = 4096; // About 23 MiB, several times every limit.
        var queue = new TerminalOutputQueue();
        queue.PageReady();
        var reader = new Thread(() =>
        {
            for (var index = 0; index < reads; index++)
            {
                var data = new byte[size];
                BitConverter.TryWriteBytes(data, index);
                queue.WaitForRoom();
                queue.Add(data);
            }
        });
        reader.Start();

        var next = 0;
        long dropped = 0;
        var largest = 0;
        while (next < reads)
        {
            var write = queue.Take(out var lost);
            dropped += lost;
            if (write is null)
            {
                Thread.Yield();
                continue;
            }
            largest = Math.Max(largest, write.Length);
            for (var offset = 0; offset < write.Length; offset += size)
                Check(BitConverter.ToInt32(write, offset) == next++, "every read arrives once and in order");
            if (next % 512 == 0) Thread.Sleep(1);
            queue.Confirm();
        }
        reader.Join();
        Check(dropped == 0, "a slow page slows the reader down instead of losing output");
        Check(largest is > size and <= TerminalOutputQueue.MaxWriteBytes, "a page that is behind gets larger writes");
    }

    private static void PageThatIsNotReadyKeepsABound()
    {
        // A local tab can run a command for Multi Command before its page was ever shown.
        var queue = new TerminalOutputQueue();
        var chunk = new byte[64 * 1024];
        var added = 0L;
        while (added <= TerminalOutputQueue.MaxBytes)
        {
            queue.WaitForRoom(); // Must not wait: nothing would ever wake it.
            queue.Add(chunk);
            added += chunk.Length;
        }
        queue.PageReady();
        var kept = 0L;
        long dropped = 0;
        while (queue.Take(out var lost) is { } write)
        {
            dropped += lost;
            kept += write.Length;
            queue.Confirm();
        }
        Check(dropped == TerminalOutputQueue.MaxBytes && kept + dropped == added,
            "without a page the oldest output is dropped as a whole and counted");
    }

    private static void HungPageDoesNotHoldTheReader()
    {
        var queue = new TerminalOutputQueue(TimeSpan.FromMilliseconds(60));
        queue.PageReady();
        queue.Add(new byte[TerminalOutputQueue.WaitAbove + 1]);
        _ = queue.Take(out _); // Sent, and never confirmed.
        var watch = Stopwatch.StartNew();
        queue.WaitForRoom();
        Check(watch.ElapsedMilliseconds is >= 40 and < 5000, "a page that hangs holds the reader for a limited time");
        watch.Restart();
        for (var index = 0; index < 50; index++) queue.WaitForRoom();
        Check(watch.ElapsedMilliseconds < 50, "the reader does not wait again for a page that still hangs");

        queue.Confirm();
        queue.Add(new byte[TerminalOutputQueue.WaitAbove + 1]);
        watch.Restart();
        queue.WaitForRoom();
        Check(watch.ElapsedMilliseconds >= 40, "a page that answers again is waited for again");
    }

    private static void ClosingAndClearingReleaseTheReader()
    {
        foreach (var release in new Action<TerminalOutputQueue>[] { queue => queue.Close(), queue => queue.Clear() })
        {
            var queue = new TerminalOutputQueue(TimeSpan.FromSeconds(30));
            queue.PageReady();
            queue.Add(new byte[TerminalOutputQueue.WaitAbove + 1]);
            using var waiting = new ManualResetEventSlim();
            var reader = new Thread(() =>
            {
                waiting.Set();
                queue.WaitForRoom();
            });
            reader.Start();
            waiting.Wait();
            Thread.Sleep(30);
            Check(reader.IsAlive, "the reader waits while the page is behind");
            release(queue);
            Check(reader.Join(TimeSpan.FromSeconds(5)), "closing the tab or starting a new shell lets the reader go");
        }

        var closed = new TerminalOutputQueue();
        closed.Close();
        closed.Add([1]);
        Check(closed.Take(out _) is null, "a closed terminal takes no more output");
    }

    private static void Check(bool condition, string message)
    {
        if (!condition) throw new InvalidOperationException("Terminal output queue test failed: " + message);
    }
}
