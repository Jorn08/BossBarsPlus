using System;
using Il2CppAssets.Scripts.Unity.UI_New.InGame.Races;
using UnityEngine;
using UiHandle = UnityEngine.ResourceManagement.AsyncOperations.AsyncOperationHandle<UnityEngine.GameObject>;

namespace BossBarsPlus;

// The game may switch between normal and small timers while this boss trails.
// Mask the graphics so promoting it never reactivates an obsolete variant.
internal sealed class BossBarTimerMask
{
    private CanvasGroup normal, small, penalty;

    internal void Hide(BossUI ui)
    {
        Hide(ref normal, ui.bossTimerObj);
        Hide(ref small, ui.bossSmallTimerObj);
        Hide(ref penalty, ui.bossPenaltyTimerObj);
    }

    private static void Hide(ref CanvasGroup mask, GameObject node)
    {
        if (mask && mask.gameObject == node)
        {
            if (!mask.enabled || mask.alpha != 0) BossBarVisibility.Apply(mask, 0);
            return;
        }
        Release(ref mask);
        if (!node || !node.activeSelf) return;
        mask = BossBarVisibility.Create(node);
        BossBarVisibility.Apply(mask, 0);
    }

    private static void Release(ref CanvasGroup mask)
    {
        if (mask)
        {
            // Destroy is deferred until the end of the frame.
            BossBarVisibility.Apply(mask, 1);
            UnityEngine.Object.Destroy(mask);
        }
        mask = null;
    }

    internal void Clear()
    {
        Release(ref normal);
        Release(ref small);
        Release(ref penalty);
    }
}

internal static class BossBarVisibility
{
    public static CanvasGroup Create(GameObject owner)
    {
        var group = owner.AddComponent<CanvasGroup>();
        if (!group) throw new InvalidOperationException("Unity did not create the boss bar CanvasGroup.");
        return group;
    }

    // The loader may already have put a CanvasGroup on this clone. Only
    // reuse groups on mod-owned clones, never on the game's original bar.
    public static CanvasGroup ForOwnedBar(GameObject owner)
    {
        var existing = owner.GetComponent<CanvasGroup>();
        return existing ? existing : Create(owner);
    }

    // The loader may remove or disable a temporary group after the prefab callback.
    // Reconcile cached rows too, including frames where the grid stays closed.
    public static CanvasGroup Maintain(GameObject owner, CanvasGroup group, float alpha, bool isAdditional)
    {
        if (!group) group = Create(owner);
        Apply(group, alpha, isAdditional);
        return group;
    }

    public static (float Alpha, bool Enabled) Apply(CanvasGroup group, float alpha, bool isAdditional = false)
    {
        var previous = group.alpha;
        var enabled = group.enabled;
        var interactive = alpha > 0 && !isAdditional;
        if (group.blocksRaycasts != interactive) group.blocksRaycasts = interactive;
        if (group.interactable != interactive) group.interactable = interactive;
        if (previous != alpha) group.alpha = alpha;
        if (!enabled) group.enabled = true;
        return (previous, enabled);
    }
}

// One owner per native request. Only its operation result may be hidden.
// A cancelled operation can still finish after its menu coroutine was stopped.
internal sealed class BossBarLoad
{
    private readonly Action<GameObject> destroy;
    private readonly Func<GameObject, CanvasGroup> hide;
    private CanvasGroup group;
    private bool cancelled;
    internal GameObject Instance { get; private set; }
    internal object Coroutine { get; set; }
    private Func<UiHandle> readHandle;

    internal BossBarLoad(Func<GameObject, CanvasGroup> hide, Action<GameObject> destroy,
        Func<UiHandle> readHandle = null)
    {
        this.hide = hide;
        this.destroy = destroy;
        this.readHandle = readHandle;
    }

    internal void Observe()
    {
        if (Instance != null) return;
        var handle = readHandle?.Invoke();
        if (handle == null || !handle.IsValid()) return;
        if (handle.IsDone) Observe(handle.Result);
        else if (cancelled) handle.ReleaseHandleOnCompletion();
    }

    internal void Observe(GameObject instance)
    {
        if (!instance || Instance || !instance.scene.IsValid()) return;
        Instance = instance;
        if (cancelled) destroy(instance);
        else group = hide(instance);
    }

    internal void Cancel()
    {
        if (cancelled) return;
        cancelled = true;
        if (Instance != null) destroy(Instance);
        else Observe();
    }

    internal CanvasGroup Claim(GameObject instance)
    {
        // Once the callback owns the result, cancellation must never poll it again.
        readHandle = null;
        if (!Instance || cancelled) return null;
        // The operation result and callback can be different managed wrappers
        // for the same Unity object. Destroying one destroys both.
        if (!instance || Instance.GetInstanceID() != instance.GetInstanceID())
        {
            Cancel();
            return null;
        }
        Instance = null;
        return group;
    }
}
