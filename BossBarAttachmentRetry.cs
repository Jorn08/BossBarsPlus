namespace BossBarsPlus;

internal sealed class BossBarAttachmentRetry
{
    internal const float InitialTimeoutSeconds = 5f;
    private const float MaximumTimeoutSeconds = 60f;
    private const float RetrySeconds = 1f;
    private enum State { Idle, Loading, Ready, Failed }

    private State state;
    private float nextActionAt;
    private int generation;
    private float timeoutSeconds = InitialTimeoutSeconds;

    internal bool TryBegin(float now, out int attempt)
    {
        attempt = default;
        if (state == State.Ready || now < nextActionAt)
        {
            return false;
        }

        // A missing callback may otherwise hold the row in Loading forever.
        // Each attempt has a generation so a late callback cannot replace it.
        if (state == State.Loading)
        {
            timeoutSeconds = System.Math.Min(timeoutSeconds * 2f, MaximumTimeoutSeconds);
        }
        state = State.Loading;
        nextActionAt = now + timeoutSeconds;
        attempt = ++generation;
        return true;
    }

    internal bool IsCurrent(int attempt) => state == State.Loading && attempt == generation;

    internal void Complete(int attempt, bool success, float now)
    {
        if (!IsCurrent(attempt))
        {
            return;
        }

        if (success)
        {
            state = State.Ready;
            timeoutSeconds = InitialTimeoutSeconds;
        }
        else
        {
            LoseUi(now);
        }
    }

    internal void LoseUi(float now)
    {
        state = State.Failed;
        nextActionAt = now + RetrySeconds;
    }
}
