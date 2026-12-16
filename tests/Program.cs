using System;
using BossBarsPlus;

Expect("failure retries after cooldown", () =>
{
    var retry = new BossBarAttachmentRetry();
    Check(retry.TryBegin(0f, out var first));
    retry.Complete(first, false, 0.25f);
    Check(!retry.TryBegin(1.24f, out _));
    Check(retry.TryBegin(1.25f, out var next));
    retry.Complete(next, true, 1.25f);
    Check(!retry.TryBegin(60f, out _));
});

Expect("a loading instance times out and stale callbacks are ignored", () =>
{
    var retry = new BossBarAttachmentRetry();
    Check(retry.TryBegin(0f, out var first));
    Check(!retry.TryBegin(BossBarAttachmentRetry.InitialTimeoutSeconds - 0.01f, out _));
    Check(retry.TryBegin(BossBarAttachmentRetry.InitialTimeoutSeconds, out var next));
    Check(!retry.IsCurrent(first));
    retry.Complete(first, true, BossBarAttachmentRetry.InitialTimeoutSeconds);
    Check(retry.IsCurrent(next));
    retry.Complete(next, true, BossBarAttachmentRetry.InitialTimeoutSeconds);
    Check(!retry.TryBegin(60f, out _));
});

Expect("a six-second callback can complete after the first timeout", () =>
{
    var retry = new BossBarAttachmentRetry();
    Check(retry.TryBegin(0f, out var first));
    Check(retry.TryBegin(5f, out var next));
    retry.Complete(first, true, 6f);
    Check(!retry.TryBegin(10f, out _));
    Check(retry.IsCurrent(next));
    retry.Complete(next, true, 11f);
    Check(!retry.IsCurrent(next));
    Check(!retry.TryBegin(60f, out _));
});

Expect("a destroyed active UI can be recreated", () =>
{
    var retry = new BossBarAttachmentRetry();
    Check(retry.TryBegin(0f, out var first));
    retry.Complete(first, true, 0.25f);
    retry.LoseUi(2f);
    Check(!retry.TryBegin(2.99f, out _));
    Check(retry.TryBegin(3f, out var next));
    Check(first != next);
});

static void Expect(string title, Action run)
{
    run();
    Console.WriteLine($"PASS: {title}");
}

static void Check(bool condition)
{
    if (!condition)
    {
        throw new InvalidOperationException("Regression assertion failed.");
    }
}
