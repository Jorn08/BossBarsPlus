using System;
using System.Collections.Generic;
using BossBarsPlus;
using static TestSuite;

internal static class LoadingTests
{
    internal static void Run()
    {
        Expect("cancellation after a claim cannot read or destroy the transferred operation", () =>
        {
            var clone = new UnityEngine.GameObject();
            var handle = new UnityEngine.ResourceManagement.AsyncOperations.AsyncOperationHandle<UnityEngine.GameObject>
                { Result = clone };
            var request = new BossBarLoad(BossBarVisibility.ForOwnedBar, UnityEngine.Object.Destroy, () => handle);
            request.Observe();
            Check(request.Claim(clone));
            request.Cancel();
            Check(handle.Polls == 1 && clone);
        });

        Expect("only a known menu iterator can expose the yielded or stored operation", () =>
        {
            Check(UiRequestHandle.Bind(new Il2CppSystem.Collections.IEnumerator()) == null);
            var routine = new Il2CppAssets.Scripts.Unity.UI_New.InGame.InGame.MenuRoutine();
            var read = UiRequestHandle.Bind(routine);
            Check(read != null && read() == null);
            var handle = new UnityEngine.ResourceManagement.AsyncOperations.AsyncOperationHandle<UnityEngine.GameObject>();
            routine.Current = handle;
            Check(read() == handle);
            routine.Current = null;
            routine.Operation = handle;
            Check(read() == handle);
        });

        Expect("a staged clone is claimed by Unity ID without destroying it or touching the source asset", () =>
        {
            var asset = new UnityEngine.GameObject { scene = new(false) };
            var clone = new UnityEngine.GameObject();
            var wrapper = new UnityEngine.GameObject(clone);
            var request = new BossBarLoad(BossBarVisibility.ForOwnedBar, UnityEngine.Object.Destroy);
            request.Observe(asset);
            Check(request.Instance == null && !asset.GetComponent<UnityEngine.CanvasGroup>());
            request.Observe(clone);
            var group = clone.GetComponent<UnityEngine.CanvasGroup>();
            Check(group && request.Claim(wrapper) == group && !clone.destroyed);
            request.Cancel();
            Check(!clone.destroyed && !asset.destroyed);
        });

        Expect("cancelling a load destroys the same Unity object across callback wrappers", () =>
        {
            var clone = new UnityEngine.GameObject();
            var callback = new UnityEngine.GameObject(clone);
            var request = new BossBarLoad(BossBarVisibility.ForOwnedBar, UnityEngine.Object.Destroy);
            request.Observe(clone);
            request.Cancel();
            Check(clone && callback);
            UnityEngine.Object.EndFrame();
            Check(!clone && !callback);
        });

        Expect("two overlapping loads stage only their own results and claim out of order", () =>
        {
            var hidden = new HashSet<object>();
            var original = new UnityEngine.GameObject();
            var left = new UnityEngine.GameObject();
            var right = new UnityEngine.GameObject();
            UnityEngine.CanvasGroup Hide(object ui)
            {
                Check(hidden.Add(ui));
                return new UnityEngine.CanvasGroup { alpha = 0 };
            }
            var first = new BossBarLoad(Hide, _ => throw new InvalidOperationException());
            var second = new BossBarLoad(Hide, _ => throw new InvalidOperationException());
            first.Observe(left);
            second.Observe(right);
            first.Observe(left);
            Check(!hidden.Contains(original) && hidden.Count == 2);
            Check(second.Claim(right).alpha == 0 && first.Instance == left);
            Check(first.Claim(left).alpha == 0 && first.Instance == null);
        });

        Expect("a cancelled load destroys the staged instance exactly once, including late results", () =>
        {
            foreach (var alreadyLoaded in new[] { false, true })
            {
                var destroyed = new List<object>();
                var prefab = new UnityEngine.GameObject();
                var request = new BossBarLoad(_ => new UnityEngine.CanvasGroup(), destroyed.Add);
                if (alreadyLoaded) request.Observe(prefab);
                request.Cancel();
                request.Cancel();
                request.Observe(prefab);
                Check(destroyed.Count == 1 && destroyed[0] == prefab && request.Claim(prefab) == null);
            }
        });

        Expect("a cancelled attempt cannot take a later attempt's UI", () =>
        {
            var destroyed = new List<object>();
            var old = new BossBarLoad(_ => new UnityEngine.CanvasGroup(), destroyed.Add);
            var retry = new BossBarLoad(_ => new UnityEngine.CanvasGroup(), destroyed.Add);
            var first = new UnityEngine.GameObject();
            var second = new UnityEngine.GameObject();
            old.Cancel();
            retry.Observe(second);
            old.Observe(first);
            Check(retry.Claim(second) != null && destroyed.Count == 1 && destroyed[0] == first);
        });

        Expect("a failed hide leaves the request able to destroy its instance", () =>
        {
            var destroyed = new List<object>();
            var prefab = new UnityEngine.GameObject();
            var request = new BossBarLoad(_ => throw new InvalidOperationException(), destroyed.Add);
            try { request.Observe(prefab); }
            catch (InvalidOperationException) { request.Cancel(); }
            Check(destroyed.Count == 1 && destroyed[0] == prefab);
        });

        Expect("a native initialization failure after yielding retires the bar and allows retry", () =>
        {
            static System.Collections.IEnumerator BrokenInitialization()
            {
                yield return "first frame";
                throw new NullReferenceException();
            }

            var retry = new BossBarAttachmentRetry();
            Check(retry.TryBegin(0, out var first));
            var errors = 0;
            var routine = BossBarAttachmentRetry.Initialize(BrokenInitialization(), error =>
            {
                Check(error is NullReferenceException);
                errors++;
                retry.LoseUi(1);
            });
            Check(routine.MoveNext() && (string)routine.Current == "first frame");
            retry.Complete(first, true, 0);
            Check(!routine.MoveNext() && !routine.MoveNext() && errors == 1);
            Check(!retry.TryBegin(1.5f, out _));
            Check(retry.TryBegin(2, out var second) && second != first);
        });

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
    }
}
