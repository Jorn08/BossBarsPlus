#if BOSS_BAR_DIAGNOSTICS
namespace BossBarsPlus;

internal sealed class BossBarLogBudget
{
    private float start;
    private int normal;
    private int important;

    // Reserve room for clicks and layout changes even during a large snapshot.
    internal bool TryReserve(float now, bool priority)
    {
        if (now - start >= 1f || now < start)
        {
            start = now;
            normal = important = 0;
        }
        if (priority)
        {
            if (important >= 20) return false;
            important++;
        }
        else
        {
            if (normal >= 100) return false;
            normal++;
        }
        return true;
    }
}
#endif
