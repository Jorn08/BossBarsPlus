using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using UiHandle = UnityEngine.ResourceManagement.AsyncOperations.AsyncOperationHandle<UnityEngine.GameObject>;
using UiRoutine = Il2CppSystem.Collections.IEnumerator;
using BTD_Mod_Helper.Api.Helpers;
using BTD_Mod_Helper.Extensions;
using Il2CppAssets.Scripts.Unity.UI_New.InGame;
using Il2CppAssets.Scripts.Unity.UI_New.InGame.Races;
using MelonLoader;
using UnityEngine;
using Object = UnityEngine.Object;

namespace BossBarsPlus;

// Track each asynchronous request through staging, attachment and cancellation.
internal sealed partial class NativeBossBar
{
    private static readonly List<NativeBossBar> Loading = new();
    internal static bool UnsupportedLoader { get; private set; }
    internal static void ResetCompatibility() => UnsupportedLoader = false;
    private BossBarLoad load;
    private object initialization;
    private readonly BossBarAttachmentRetry attachment = new();
    private float attachedAt;
    private int readyFrame = -1;

    public static bool IsOwned(BossUI ui)
    {
        if (OwnedBars.ContainsKey(ui.GetInstanceID())) return true;
        foreach (var bar in Loading)
            if (bar.load.Instance && bar.load.Instance.GetInstanceID() == ui.gameObject.GetInstanceID()) return true;
        return false;
    }

    // Addressables can finish a frame before InGame forwards the result.
    // Read only the handles created by our own menu coroutines, before rendering.
    internal static void ObserveLoads()
    {
        for (var i = Loading.Count - 1; i >= 0; i--)
        {
            var bar = Loading[i];
            try
            {
                bar.load.Observe();
            }
            catch (Exception ex)
            {
                bar.attachment.LoseUi(Time.unscaledTime);
                bar.StopCreation();
                MelonLogger.Warning($"Boss Bars+ load observation failed for {bar.targetId}: {ex.Message}");
            }
        }
    }

    private static CanvasGroup HideLoading(GameObject instance)
    {
        var group = BossBarVisibility.Maintain(instance, BossBarVisibility.ForOwnedBar(instance), 0, true);
        if (instance.TryGetComponent(out BossUI ui)) HideCountdown(ui);
        return group;
    }

    // Our clones always target a live boss. The prefab's next-round message
    // can be reactivated during Initialise or the first Update after Resume.
    private static void HideCountdown(BossUI ui)
    {
        var countdown = ui ? ui.noBossObj : null;
        if (countdown && countdown.activeSelf) countdown.SetActive(false);
    }

    private InGame.InGameMenuDef BossMenu()
    {
        var menus = game.inGameMenuDefs;
        for (var i = 0; i < menus.Count; i++)
        {
            var menu = menus[i];
            if (menu.id == "BossUI") return menu;
        }
        throw new InvalidOperationException("The BossUI menu definition is missing.");
    }

    public void EnsureAttached()
    {
        if (disposed || UnsupportedLoader) return;

        var now = Time.unscaledTime;
        if (Ui)
        {
            var initialized = Ui.hpBarImg && (!isAdditional || readyFrame >= 0);
            if (initialized || now - attachedAt < 15f) return;

            // Give native initialization time to populate the health image.
            // If it never does, retire this instance and retry like a failed load.
            DestroyUi();
            attachment.LoseUi(now);
        }

        if (!attachment.TryBegin(now, out var attempt)) return;

        try
        {
            // An expired request may still be waiting on its prefab. Do not
            // accumulate creation coroutines across repeated timeouts.
            StopCreation();
            var loader = game.InstantiateUiObject(BossMenu(), new Action<GameObject>(instance => Attach(attempt, instance)));
            // InstantiateUiObject returns a lazy iterator. Refuse an unknown
            // iterator before its first MoveNext can spawn an unowned prefab.
            var read = UiRequestHandle.Bind(loader);
            if (read == null)
            {
                UnsupportedLoader = true;
                throw new InvalidOperationException("cannot monitor this menu loader. Extra bars disabled for this match.");
            }
            load = new BossBarLoad(HideLoading, DestroyInstance, read);
            Loading.Add(this);
#if BOSS_BAR_DIAGNOSTICS
            BossBarTrace.Event($"load target={targetId} extra={isAdditional} attempt={attempt}");
#endif
            var token = loader.StartCoroutine();
            // The callback can finish synchronously before StartCoroutine returns.
            if (attachment.IsCurrent(attempt))
            {
                load.Coroutine = token;
                load.Observe();
            }
        }
        catch (Exception ex)
        {
            StopCreation();
            attachment.Complete(attempt, success: false, Time.unscaledTime);
            MelonLogger.Warning($"Boss Bars+ could not instantiate a boss bar: {ex.Message}");
        }
    }

    private BossBarLoad TakeLoad()
    {
        var request = load;
        load = null;
        if (request != null) Loading.Remove(this);
        return request;
    }

    private void StopCreation()
    {
        var request = TakeLoad();
        if (request == null) return;
        try
        {
            request.Cancel();
        }
        catch (Exception ex)
        {
            MelonLogger.Warning($"Boss Bars+ cancellation failed for {targetId}: {ex.Message}");
        }
        finally
        {
            // Even a missing, invalid or throwing handle must not leave the
            // coroutine running alongside a retry or beyond match teardown.
            if (request.Coroutine != null) MelonCoroutines.Stop(request.Coroutine);
        }
    }

    private void Attach(int attempt, GameObject instance)
    {
        if (disposed || !attachment.IsCurrent(attempt))
        {
            DestroyInstance(instance);
            return;
        }

        var request = TakeLoad();
        try
        {
            var stagedGroup = request.Claim(instance);
            if (!instance || !HasActiveTarget || !instance.TryGetComponent(out BossUI ui) || !ui)
            {
                attachment.Complete(attempt, success: false, Time.unscaledTime);
                DestroyInstance(instance);
                return;
            }

            Ui = ui;
            readyFrame = -1;
            attachedAt = Time.unscaledTime;
            visibilityGroup = stagedGroup ? stagedGroup : BossBarVisibility.ForOwnedBar(instance);
            instance.name = isAdditional ? "Boss Bars+ - Extra bar" : "Boss Bars+ - Main bar";
#if BOSS_BAR_DIAGNOSTICS
            requestedAlpha = visibilityGroup.alpha;
            reportedDrift = false;
            BossBarTrace.Event($"attach target={targetId} ui={ui.GetInstanceID()} staged={(bool)stagedGroup} group={BossBarTrace.Group(visibilityGroup)}");
#endif
            SetOpacity(0);

            BossBarsPlusMod.ForgetCandidate(ui);
            OwnedBars.Add(ui.GetInstanceID(), this);
            ui.FollowRoundBosses();
            var routine = new Il2CppEnumerator(ui.Initialise());
            var token = BossBarAttachmentRetry.Initialize(routine, error =>
            {
                if (disposed || Ui != ui) return;
                initialization = null;
                HandleInitializationFailure(error);
            }).StartCoroutine();
            if (Ui != ui) return;
            initialization = token;
            attachment.Complete(attempt, success: true, Time.unscaledTime);
        }
        catch (Exception ex)
        {
            if (!Ui)
            {
                attachment.LoseUi(Time.unscaledTime);
                try { request?.Cancel(); }
                finally { DestroyInstance(instance); }
                MelonLogger.Warning($"Boss Bars+ attach failed for {targetId}: {ex.Message}");
                return;
            }
            HandleInitializationFailure(ex);
        }
    }

    private void HandleInitializationFailure(Exception error)
    {
        attachment.LoseUi(Time.unscaledTime);
        DestroyUi();
        MelonLogger.Warning($"Boss Bars+ could not initialize boss {targetId}: {error}");
    }

    private static void DestroyInstance(GameObject instance)
    {
        if (instance)
        {
            try { instance.SetActive(false); }
            finally { Object.Destroy(instance); }
        }
    }

    private void DestroyUi()
    {
        var ui = Ui;
        try { Unbind(ui); }
        finally
        {
            if (ui) DestroyInstance(ui.gameObject);
        }
    }
}

// Resolve ownership before starting a menu coroutine. Awake alone cannot
// distinguish our clone from a new native HUD arriving on the same frame.
internal static class UiRequestHandle
{
    private static readonly Lazy<Func<UiRoutine, Func<UiHandle>>> Reader = new(FindReader);

    internal static Func<UiHandle> Bind(UiRoutine routine)
    {
        try { return routine == null ? null : Reader.Value?.Invoke(routine); }
        catch (Exception ex)
        {
            MelonLogger.Warning($"Boss Bars+ menu inspection failed: {ex.Message}");
            return null;
        }
    }

    // Some BTD6 iterators yield null while waiting. Look for an unambiguous
    // menu + GameObject operation pair, never a numbered compiler-generated name.
    private static Func<UiRoutine, Func<UiHandle>> FindReader()
    {
        var handles = typeof(InGame).GetNestedTypes(BindingFlags.Public | BindingFlags.NonPublic)
            .Select(type => type.GetProperties(BindingFlags.Instance | BindingFlags.Public))
            .Where(props => props.Any(p => p.PropertyType == typeof(InGame.InGameMenuDef)))
            .SelectMany(props => props)
            .Where(p => p.PropertyType == typeof(UiHandle) && p.CanRead && p.GetIndexParameters().Length == 0)
            .ToArray();
        if (handles.Length != 1) return null;

        var handle = handles[0];
        var cast = typeof(UiRoutine).GetMethod(nameof(UiRoutine.TryCast))?.MakeGenericMethod(handle.DeclaringType);
        if (cast == null) return null;
        return routine =>
        {
            var iterator = cast.Invoke(routine, null);
            if (iterator == null) return null;
            // Bind once per request. Polling no longer uses reflection every frame.
            var read = handle.GetMethod.CreateDelegate<Func<UiHandle>>(iterator);
            return () =>
            {
                // Current can throw once an iterator stops yielding. Its own
                // stored operation is still usable for staging and cancellation.
                var stored = read();
                if (stored != null && stored.IsValid()) return stored;
                return routine.Current?.TryCast<UiHandle>();
            };
        };
    }
}
