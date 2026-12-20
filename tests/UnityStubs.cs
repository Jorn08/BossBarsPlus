using System;
using System.Collections.Generic;
using Il2CppAssets.Scripts.Unity.UI_New.InGame.Races;

// Deliberately keep managed reference equality. Two IL2CPP wrappers can point
// to one Unity instance, with one shared component list and lifetime.
namespace UnityEngine
{
    public class Object
    {
        private static int nextId;
        private readonly Object instance;
        private readonly int id;
        private bool isDestroyed;
        public Object()
        {
            instance = this;
            id = ++nextId;
        }
        protected Object(Object source) => instance = source.instance;
        public int GetInstanceID() => instance.id;
        public IntPtr Pointer => (IntPtr)GetInstanceID();
        public bool WasCollected => false;
        public bool destroyed { get => instance.isDestroyed; set => instance.isDestroyed = value; }
        public static implicit operator bool(Object obj) => obj != null && !obj.destroyed;
        private static readonly List<Object> pending = new();
        public static void Destroy(Object obj)
        {
            if (obj) pending.Add(obj);
        }
        public static void EndFrame()
        {
            // Harmony normally runs the ownership cleanup around OnDestroy.
            // Its callbacks can schedule additional objects for destruction.
            for (var i = 0; i < pending.Count; i++)
            {
                var obj = pending[i];
                if (obj.destroyed) continue;
                if (obj is GameObject go && go.TryGetComponent<BossUI>(out var ui))
                {
                    BossBarsPlus.NativeBossBar.NativeBarDestroyedPatch.Prefix(ui);
                    ui.OnDestroy();
                    BossBarsPlus.NativeBossBar.NativeBarDestroyedPatch.Postfix(ui);
                }
                obj.destroyed = true;
            }
            pending.Clear();
        }
        public static int SceneSearches;
        public static T[] FindObjectsByType<T>(FindObjectsInactive _, FindObjectsSortMode __)
        {
            SceneSearches++;
            return new[] { (T)(object)BossUI.Original };
        }
        public T TryCast<T>() where T : class => this as T;
    }

    public enum FindObjectsInactive { Exclude, Include }
    public enum FindObjectsSortMode { None }
    public record struct Scene(bool Valid) { public bool IsValid() => Valid; }

    public sealed class GameObject : Object
    {
        private readonly GameObject native;
        private readonly List<Object> components = new();
        public GameObject() => native = this;
        public GameObject(GameObject source) : base(source)
        {
            native = source.native;
            components = native.components;
        }
        public string name;
        public Scene scene = new(true);
        private bool active = true;
        public GameObject Parent;
        public float EffectiveAlpha
        {
            get
            {
                if (!this || !activeSelf) return 0;
                var alpha = native.Parent?.EffectiveAlpha ?? 1f;
                foreach (var item in components)
                    if (item is CanvasGroup group && group && group.enabled) alpha *= group.alpha;
                return alpha;
            }
        }
        public bool activeSelf => native.active;
        public void SetActive(bool value) => native.active = value;
        public T GetComponent<T>() where T : Object
        {
            foreach (var item in components)
                if (item is T value && value) return value;
            return null;
        }
        public bool TryGetComponent<T>(out T value) where T : Object => value = GetComponent<T>();
        public T AddComponent<T>() where T : Object, new()
        {
            if (!native) return null;
            var component = new T();
            if (component is Behaviour behaviour) behaviour.gameObject = native;
            components.Add(component);
            return component;
        }
    }

    public class Behaviour : Object
    {
        public Behaviour() { }
        protected Behaviour(Behaviour source) : base(source) => gameObject = source.gameObject;
        public bool enabled = true;
        public bool isActiveAndEnabled => enabled && this;
        public GameObject gameObject = new();
        public RectTransform transform = new();
        public T GetComponent<T>() where T : Object => transform as T ?? gameObject.GetComponent<T>();
    }

    public sealed class CanvasGroup : Behaviour
    {
        private float opacity = 1;
        public int AlphaReads;
        public float alpha
        {
            get { AlphaReads++; return opacity; }
            set => opacity = value;
        }
        public bool blocksRaycasts = true;
        public bool interactable = true;
    }

    public static class Time
    {
        public static float unscaledTime;
        public static int frameCount;
        public static float unscaledDeltaTime = 1f / 60;
    }
    public static class Mathf { public static int RoundToInt(float value) => (int)Math.Round(value); }
    public class Canvas : Behaviour { }
    public readonly record struct Vector3(float x, float y, float z = 0)
    {
        public static Vector3 zero => default;
        public static Vector3 operator +(Vector3 a, Vector3 b) => new(a.x+b.x,a.y+b.y,a.z+b.z);
        public static Vector3 operator -(Vector3 a, Vector3 b) => new(a.x-b.x,a.y-b.y,a.z-b.z);
        public static Vector3 operator *(Vector3 a, float b) => new(a.x*b,a.y*b,a.z*b);
    }

    public class RectTransform : Object
    {
        public RectTransform parent;
        public Vector3 localScale = new(1,1,1);
        public Vector3 anchoredPosition3D;
        public static int PositionWrites;
        public Vector3 position
        {
            get => anchoredPosition3D;
            set { PositionWrites++; anchoredPosition3D = value; }
        }
        public Vector3 localPosition => anchoredPosition3D;
        public (float width, float height, Vector3 center) rect => (500,80,default);
        public Vector3 TransformPoint(Vector3 v) => v + position;
        public Vector3 InverseTransformPoint(Vector3 v) => v - position;
        public Vector3 TransformVector(Vector3 v) => v;
        public Vector3 InverseTransformVector(Vector3 v) => v;
        public bool IsChildOf(RectTransform _) => false;
        public UnityEngine.UI.GraphicRaycaster Raycaster;
        public T GetComponentInParent<T>(bool includeInactive) where T : class =>
            Raycaster as T ?? parent?.GetComponentInParent<T>(includeInactive);
    }
}

namespace UnityEngine.UI
{
    public sealed class GraphicRaycaster : Behaviour { }
    public sealed class Button : Behaviour
    {
        public Graphic targetGraphic = new();
        public bool IsInteractable() => enabled;
    }
    public class Graphic : Behaviour
    {
        public bool raycastTarget = true;
        public RectTransform rectTransform => transform;
        public Renderer canvasRenderer = new();
    }
    public sealed class Renderer
    {
        public static int Reads;
        public float GetInheritedAlpha() { Reads++; return 1; }
        public float GetAlpha() => 1;
        public bool cull => false;
    }
    public sealed class Image : Graphic
    {
        private static readonly Canvas Root = new();
        public T GetComponentInParent<T>(bool includeInactive = false) where T : class =>
            transform.GetComponentInParent<T>(includeInactive) ?? Root as T;
    }
}

namespace UnityEngine.ResourceManagement.AsyncOperations
{
    public sealed class AsyncOperationHandle<T> : UnityEngine.Object
    {
        public T Result;
        public bool Valid = true;
        public bool IsValid() => Valid;
        public int Polls, ReleasesOnCompletion;
        public bool Complete = true;
        public bool IsDone { get { Polls++; return Complete; } }
        public void ReleaseHandleOnCompletion() => ReleasesOnCompletion++;
    }
}
