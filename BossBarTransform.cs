using Il2CppAssets.Scripts.Unity.UI_New.InGame.Races;
using UnityEngine;

namespace BossBarsPlus;

// Capture the native pose, account for changes made by the game and only
// undo adjustments that are still ours when changing the primary bar.
internal sealed class BossBarTransform
{
    private RectTransform scaledBar;
    private Vector3 originalScale;
    private Vector3 originalPosition;
    private Vector3 appliedPosition;
    private Vector3 appliedScale;

    internal bool Measured => scaledBar;

    internal Vector3 Measure(BossUI mainBar, float size)
    {
        // Even at 100%, keep the native anchor for a promoted bar sliding up.
        var bar = mainBar.GetComponent<RectTransform>();
        if (scaledBar != bar)
        {
            Restore();
        }
        if (!bar || !bar.parent)
        {
            return Vector3.zero;
        }

        var scale = bar.localScale;
        var position = bar.anchoredPosition3D;
        if (!scaledBar || scale != appliedScale)
        {
            originalScale = scale;
        }
        if (!scaledBar || position != appliedPosition)
        {
            originalPosition = position;
        }

        var track = mainBar.hpBarImg.rectTransform;
        var rect = track.rect;
        if (rect.width <= 0 || rect.height <= 0 || scale.x == 0 || scale.y == 0)
        {
            Restore();
            return Vector3.zero;
        }

        var distance = bar.parent.InverseTransformPoint(track.TransformPoint(rect.center)) - bar.localPosition;
        scaledBar = bar;
        appliedScale = new Vector3(originalScale.x * size, originalScale.y * size, originalScale.z);
        appliedPosition = originalPosition + new Vector3(
            BossBarLayout.Adjustment(distance.x, scale.x, originalScale.x, size),
            BossBarLayout.Adjustment(distance.y, scale.y, originalScale.y, size));
        if (scale != appliedScale)
        {
            bar.localScale = appliedScale;
        }
        return bar.parent.TransformVector(appliedPosition - position);
    }

    internal void Restore()
    {
        if (scaledBar)
        {
            if (scaledBar.localScale == appliedScale)
            {
                scaledBar.localScale = originalScale;
            }
            if (scaledBar.anchoredPosition3D == appliedPosition)
            {
                scaledBar.anchoredPosition3D = originalPosition;
            }
        }
        scaledBar = null;
    }

    internal void Position(Vector3 offset)
    {
        if (!scaledBar) return;
        appliedPosition += scaledBar.parent.InverseTransformVector(offset);
        if (scaledBar.anchoredPosition3D == appliedPosition) return;
        scaledBar.anchoredPosition3D = appliedPosition;
        appliedPosition = scaledBar.anchoredPosition3D;
    }
}
