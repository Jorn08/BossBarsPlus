using System;
using System.Collections.Generic;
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
    private InGame._InstantiateUiObject_d__189 loader;
    private BossBarLoad load;
    private object creation;
    private object initialization;
    private readonly BossBarAttachmentRetry attachment = new();
    private float attachedAt;
    private int readyFrame = -1;

    public static bool IsOwned(BossUI ui)
    {
        if (OwnedBars.ContainsKey(ui.GetInstanceID())) return true;
        foreach (var bar in Loading)
            if (bar.load.Instance == ui.gameObject) return true;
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
                bar.ObserveLoad();
            }
            catch (Exception ex)
            {
                bar.attachment.LoseUi(Time.unscaledTime);
                bar.StopCreation();
                MelonLogger.Warning($"Boss Bars+ load observation failed for {bar.targetId}: {ex.Message}");
            }
        }
    }

    private void ObserveLoad()
    {
        if (loader == null || load.Instance != null) return;
        var handle = loader._uiObjectHandle_5__7;
        if (handle != null && handle.IsValid() && handle.IsDone && handle.Result)
            load.Observe(handle.Result);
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
        if (disposed)
        {
            return;
        }

        var now = Time.unscaledTime;
        if (Ui)
        {
            if ((Ui.hpBarImg && (!isAdditional || readyFrame >= 0)) || now - attachedAt < 15f)
            {
                return;
            }

            // Give native initialization time to populate the health image.
            // If it never does, retire this instance and retry like a failed load.
            DestroyUi();
            attachment.LoseUi(now);
        }

        if (!attachment.TryBegin(now, out var attempt))
        {
            return;
        }

        try
        {
            // An expired request may still be waiting on its prefab. Do not
            // accumulate creation coroutines across repeated timeouts.
            StopCreation();
            // Use the menu overload so the coroutine owns the actual request,
            // rather than the string overload's nested menu lookup.
            loader = game.InstantiateUiObject(BossMenu(), new Action<GameObject>(instance => Attach(attempt, instance)))
                .Cast<InGame._InstantiateUiObject_d__189>();
            load = new BossBarLoad(HideLoading, DestroyInstance);
            Loading.Add(this);
#if BOSS_BAR_DIAGNOSTICS
            BossBarTrace.Event($"load target={targetId} extra={isAdditional} attempt={attempt}");
#endif
            var token = loader.Cast<Il2CppSystem.Collections.IEnumerator>().StartCoroutine();
            // The callback can finish synchronously before StartCoroutine returns.
            if (attachment.IsCurrent(attempt))
            {
                creation = token;
                ObserveLoad();
            }
        }
        catch (Exception ex)
        {
            StopCreation();
            if (attachment.IsCurrent(attempt))
            {
                attachment.Complete(attempt, success: false, Time.unscaledTime);
            }
            MelonLogger.Warning($"Boss Bars+ could not instantiate a boss bar: {ex.Message}");
        }
    }

    private void StopCreation()
    {
        var request = load;
        var routine = loader;
        var token = creation;
        creation = null;
        load = null;
        loader = null;
        if (request == null) return;
        Loading.Remove(this);
        try
        {
            request.Cancel();
            if (request.Instance == null)
            {
                var handle = routine._uiObjectHandle_5__7;
                if (handle != null && handle.IsValid())
                {
                    if (handle.IsDone) request.Observe(handle.Result);
                    else
                    {
                        // This menu coroutine will never consume the pending instance.
                        // Let Addressables release it on completion, even after match end.
                        handle.ReleaseHandleOnCompletion();
                    }
                }
            }
            if (token != null) MelonCoroutines.Stop(token);
        }
        catch (Exception ex)
        {
            // With no readable handle, leave the callback alive. The expired
            // generation or disposed flag makes Attach destroy its own result.
            MelonLogger.Warning($"Boss Bars+ cancellation failed for {targetId}: {ex.Message}");
        }
    }

    private void Attach(int attempt, GameObject instance)
    {
        if (disposed || !attachment.IsCurrent(attempt))
        {
            DestroyInstance(instance);
            return;
        }

        creation = null;
        Loading.Remove(this);
        var request = load;
        load = null;
        loader = null;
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
            visibilityGroup = stagedGroup;
            if (!visibilityGroup)
            {
                visibilityGroup = BossBarVisibility.ForOwnedBar(instance);
            }
            instance.name = isAdditional ? "Boss Bars+ - Extra bar" : "Boss Bars+ - Main bar";
#if BOSS_BAR_DIAGNOSTICS
            requestedAlpha = visibilityGroup.alpha;
            reportedDrift = false;
            BossBarTrace.Event($"attach target={targetId} ui={ui.GetInstanceID()} staged={(bool)stagedGroup} group={BossBarTrace.Group(visibilityGroup)}");
#endif
            SetOpacity(0);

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
