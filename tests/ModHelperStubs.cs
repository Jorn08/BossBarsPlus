using System;
using System.Collections;
using System.Collections.Generic;
using Il2CppAssets.Scripts.Unity.UI_New.InGame.Races;
using UnityEngine;
using UnityEngine.UI;

namespace MelonLoader
{
    internal sealed class MelonInfoAttribute : Attribute
    {
        public MelonInfoAttribute(Type type, string name, string version, string owner) { }
    }
    internal sealed class MelonGameAttribute : Attribute
    {
        public MelonGameAttribute(string developer, string name) { }
    }
    internal static class MelonLogger
    {
        public static readonly List<string> Warnings = new();
        public static void Warning(string message) => Warnings.Add(message);
        public static readonly List<string> Messages = new();
        public static void Msg(string message) => Messages.Add(message);
    }
    internal static class MelonCoroutines
    {
        public static void Stop(object token)
        {
            if (token is Il2CppSystem.Collections.IEnumerator loader) loader.Stopped = true;
        }
    }
}

namespace HarmonyLib
{
    internal enum MethodType { Getter }
    internal class HarmonyPatch : Attribute
    {
        public HarmonyPatch(Type type, string name, MethodType method = MethodType.Getter) { }
    }
}

namespace BTD_Mod_Helper
{
    public abstract class BloonsTD6Mod
    {
        public virtual void OnBloonModelUpdated(Il2CppAssets.Scripts.Simulation.Bloons.Bloon bloon, Il2CppAssets.Scripts.Models.Model model) { }
        public virtual void OnMatchStart() { }
        public virtual void OnRestart() { }
        public virtual void OnLateUpdate() { }
        public virtual void OnVictory() { }
        public virtual void OnMatchEnd() { }
        public virtual void OnDeinitializeMelon() { }
    }
}

namespace BTD_Mod_Helper.Api.ModOptions
{
    public class Setting<T>
    {
        public string displayName, description;
        public bool requiresRestart;
        public T Value;
        public Setting(T value) => Value = value;
        public static implicit operator T(Setting<T> setting) => setting.Value;
    }
    public class ModSettingBool : Setting<bool> { public ModSettingBool(bool value) : base(value) { } }
    public class ModSettingInt : Setting<int>
    {
        public ModSettingInt(int value) : base(value) { }
        public string sliderSuffix;
        public bool slider;
        public int min, max;
        public Action<Widget> modifySlider;
    }
    public class ModSettingEnum<T> : Setting<T>
    {
        public ModSettingEnum(T value) : base(value) { }
        public Func<T,string> labelFunction;
        public Action<Widget> modifyDropdown;
    }
    public class Widget
    {
        public Widget Dropdown, Slider;
        public List<Widget> options;
        public Behaviour DefaultNotch;
        public string text;
        public void SetCurrentValue(int value, bool notify) { }
        public void UpdateVisuals() { }
        public void RefreshShownValue() { }
    }
}

namespace BTD_Mod_Helper.Api.Helpers
{
    public class Il2CppEnumerator : IEnumerator
    {
        private readonly IEnumerator source;
        public Il2CppEnumerator(IEnumerator source) => this.source = source;
        public object Current => source.Current;
        public bool MoveNext() => source.MoveNext();
        public void Reset() => source.Reset();
    }
}

namespace BTD_Mod_Helper.Extensions
{
    public static class CoroutineExtensions
    {
        public static object StartCoroutine(this Il2CppSystem.Collections.IEnumerator loader)
        {
            loader.Start();
            return loader;
        }
        public static object StartCoroutine(this IEnumerator routine)
        {
            routine.MoveNext();
            return routine;
        }
    }
}

namespace BossBarsPlus
{

    // Only the canvas geometry and UI widgets are simulated. The callback
    // registered here is the production ToggleColumn method.
    internal class BossBarControls
    {
        public static BossBarControls Current;
        public readonly Canvas Canvas;
        public readonly Action Click;
        public readonly Action<float> Scroll;
        public int LastStart, Start;
        public int Columns = 2, Rows = 12;
        public float TrackY = 1127, RowStep = 90;
        private int extraRows;
        private readonly BossBarControlLayout layout = new();
        public int PositionWrites;
        public float HalfWidth = 960, Scale = 1;
        public BossBarControlLayout.Placement LastPosition;
        public readonly Button ToggleButton = new();
        public Vector3 CenterOf(RectTransform rect) => rect.position;
        public bool IsAlive = true;
        public BossBarControls(Canvas canvas, Action toggle, Action<float> scroll, bool nested)
        {
            Canvas = canvas;
            Click = toggle;
            Scroll = scroll;
            Current = this;
        }
        public void SetVisible(bool visible)
        {
            if (!visible) layout.Reset();
            ToggleButton.enabled = visible;
        }
        public void Position(bool open, int columns, float offset)
        {
            if (!layout.TryPosition(open, columns, 250 + 600 * offset, TrackY, Scale,
                    -HalfWidth, HalfWidth, RowStep, extraRows, out var position)) return;
            LastPosition = position;
            PositionWrites++;
        }
        public void SetScrollRange(int last, int start, int capacity, int count) => (LastStart, Start) = (last, start);
        public void Dispose() => IsAlive = false;
        public (Vector3 Across, Vector3 Down, int Columns, int Rows) Measure(
            BossUI primary, float size, int count, Vector3 correction)
        {
            extraRows = layout.ExtraRows(TrackY, 1127 - Rows * RowStep, 1250, Scale, RowStep - 10, RowStep);
            return (new(600,0), new(0,-RowStep), Columns, extraRows + 1);
        }
    }

}
