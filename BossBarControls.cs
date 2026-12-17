using System;
using BTD_Mod_Helper.Api.Components;
using BTD_Mod_Helper.Api.Enums;
using BTD_Mod_Helper.Extensions;
using Il2CppAssets.Scripts.Unity.UI_New.InGame.Races;
using Il2CppInterop.Runtime;
using UnityEngine;
using UnityEngine.Events;
using UnityEngine.UI;
using Object = UnityEngine.Object;

namespace BossBarsPlus;

internal sealed class BossBarControls : IDisposable
{
    private const float ButtonRadius = 19;
    private const float ButtonGap = 14;
    private static readonly Vector2 Center = new(0.5f, 0.5f);
    private static readonly Color LightBlue = new Color32(97, 187, 255, 255);
    private static readonly Color TrackBlue = new Color32(25, 55, 90, 245);

    private readonly RectTransform root;
    private readonly RectTransform button;
    private readonly RectTransform arrow;
    private readonly RectTransform scrollTrack;
    private readonly Scrollbar scrollbar;
    private Vector3 right;
    private float scale, pitch, step;
    private int capacity;

    public BossBarControls(Canvas canvas, Action onToggle, Action<float> onScroll, bool insideBar)
    {
        Canvas = canvas;
        root = CreateRect("Boss Bars+ - Controls", canvas.transform);
        if (insideBar)
        {
            // Some prefabs only provide a canvas inside the boss UI.
            root.gameObject.AddComponent<CanvasGroup>().ignoreParentGroups = true;
        }
        Stretch(root);

        button = CreateRect("Boss toggle position", root);
        var nativeButton = button.gameObject.AddButton(new Info("Toggle additional bosses", 2 * ButtonRadius),
            VanillaSprites.BlueBtnCircleSmall, onToggle);
        ToggleButton = nativeButton.Button;
        arrow = CreateRect("Arrow", nativeButton.RectTransform);
        arrow.sizeDelta = Vector2.one * 19;
        var arrowImage = AddImage(arrow, Color.white);
        arrowImage.preserveAspect = true;
        arrowImage.SetSprite(VanillaSprites.NextArrowSmall);

        scrollTrack = CreateRect("Scroll additional bosses", root);
        scrollTrack.pivot = new Vector2(0.5f, 1);
        AddImage(scrollTrack, TrackBlue, raycast: true);
        var slidingArea = CreateRect("Sliding area", scrollTrack);
        Stretch(slidingArea);
        var handle = CreateRect("Scroll thumb", slidingArea);
        Stretch(handle);
        var handleImage = AddImage(handle, LightBlue, raycast: true);
        scrollbar = scrollTrack.gameObject.AddComponent<Scrollbar>();
        scrollbar.direction = Scrollbar.Direction.BottomToTop;
        scrollbar.handleRect = handle;
        scrollbar.targetGraphic = handleImage;
        scrollbar.onValueChanged.AddListener((UnityAction<float>)onScroll);
        scrollTrack.gameObject.SetActive(false);
    }

    public Canvas Canvas { get; }
    internal Button ToggleButton { get; }
    public bool IsAlive => root && ToggleButton && arrow && scrollbar;
#if BOSS_BAR_DIAGNOSTICS
    internal Vector2 CenterOf(RectTransform rect) => root.InverseTransformPoint(rect.TransformPoint(rect.rect.center));
#endif

    public void SetVisible(bool visible)
    {
        if (root && root.gameObject.activeSelf != visible)
        {
            root.gameObject.SetActive(visible);
        }
    }

    public (Vector3 Across, Vector3 Down, int Columns, int Rows) Measure(
        BossUI primary, float barSize, int count, Vector3 centerCorrection)
    {
        var bounds = root.rect;
        scale = Mathf.Min(bounds.width / 1920f, bounds.height / 1080f);
        if (scale <= 0)
        {
            return (Vector3.zero, Vector3.zero, 1, 0);
        }

        var track = primary.hpBarImg.rectTransform;
        var nativeRect = track.rect;
        right = root.InverseTransformPoint(track.TransformPoint(new Vector3(nativeRect.xMax, nativeRect.center.y)) + centerCorrection);

        var portraitHeight = primary.bossImg ? HeightInCanvas(primary.bossImg.rectTransform) : 0;
        var rowHeight = Mathf.Max(portraitHeight, 2.5f * HeightInCanvas(track));
        step = Mathf.Max(rowHeight + 10 * scale * barSize, 76 * scale * barSize);
        var availableHeight = right.y - bounds.yMin - (rowHeight * 0.5f + 16 * scale);
        capacity = Mathf.Max(0, Mathf.FloorToInt(availableHeight / step));
        var center = root.InverseTransformPoint(track.TransformPoint(nativeRect.center) + centerCorrection);
        var halfWidth = Mathf.Abs(right.x - center.x);
        var extent = halfWidth + rowHeight;
        if (primary.bossImg)
        {
            var portrait = primary.bossImg.rectTransform;
            var left = root.InverseTransformPoint(portrait.TransformPoint(portrait.rect.min) + centerCorrection);
            extent = Mathf.Max(extent, center.x - left.x);
        }
        pitch = 2 * extent + 16 * scale;
        var columns = BossBarLayout.Columns(barSize, count, pitch,
            center.x - bounds.xMin - 16 * scale, bounds.xMax - center.x - 32 * scale);
        return (root.TransformVector(new Vector3(pitch, 0)), root.TransformVector(new Vector3(0, -step)),
            columns, capacity + 1);
    }

    public void Position(bool open, int columns, float buttonOffset)
    {
        if (scale <= 0) return;
        var bounds = root.rect;
        arrow.localEulerAngles = new Vector3(0, 0, open ? -180 : -90);
        var rightEdge = right.x + pitch * buttonOffset;
        var x = Mathf.Clamp(rightEdge + (ButtonRadius + ButtonGap) * scale,
            bounds.xMin + ButtonRadius * scale, bounds.xMax - (ButtonRadius + 8) * scale);
        button.anchoredPosition = new Vector2(x, right.y);
        button.localScale = new Vector3(scale, scale, 1);
        var singleRow = capacity == 0 && columns == 2;
        scrollTrack.anchoredPosition = singleRow
            ? new Vector2(x + (ButtonRadius + 10) * scale, right.y + step * 0.5f)
            : new Vector2(x, right.y - Mathf.Max(step * 0.5f, (ButtonRadius + 4) * scale));
        scrollTrack.sizeDelta = new Vector2(12 * scale, singleRow ? step : capacity * step);
    }

    public void SetScrollRange(int lastStart, int start, int visibleCount, int count)
    {
        var visible = lastStart > 0 && visibleCount > 0;
        if (scrollTrack.gameObject.activeSelf != visible)
        {
            scrollTrack.gameObject.SetActive(visible);
        }
        if (visible)
        {
            scrollbar.size = (float)visibleCount / count;
            scrollbar.SetValueWithoutNotify(1 - (float)start / lastStart);
        }
    }

    public void Dispose()
    {
        if (root)
        {
            Object.Destroy(root.gameObject);
        }
    }

    private float HeightInCanvas(RectTransform rect)
    {
        var height = root.InverseTransformVector(rect.TransformVector(Vector3.up * rect.rect.height));
        return Mathf.Abs(height.y);
    }

    private static RectTransform CreateRect(string name, Transform parent)
    {
        var node = new GameObject(name, Il2CppType.Of<RectTransform>());
        var rect = node.GetComponent<RectTransform>();
        rect.SetParent(parent, false);
        rect.anchorMin = Center;
        rect.anchorMax = Center;
        rect.sizeDelta = Vector2.zero;
        return rect;
    }

    private static void Stretch(RectTransform rect)
    {
        rect.anchorMin = Vector2.zero;
        rect.anchorMax = Vector2.one;
        rect.offsetMin = Vector2.zero;
        rect.offsetMax = Vector2.zero;
    }

    private static Image AddImage(RectTransform rect, Color color, bool raycast = false)
    {
        var image = rect.gameObject.AddComponent<Image>();
        image.color = color;
        image.raycastTarget = raycast;
        return image;
    }
}
