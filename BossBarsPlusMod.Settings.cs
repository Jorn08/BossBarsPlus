using System;
using BTD_Mod_Helper.Api.ModOptions;
using BTD_Mod_Helper.Extensions;

namespace BossBarsPlus;

public sealed partial class BossBarsPlusMod
{
    private const int MinSize = 50;
    private const int MaxSize = 125;
    public static readonly ModSettingInt BossBarSize = PercentageSetting("Boss Bar Size",
        "Resize all boss bars. 100% is the original size.", MinSize, MaxSize);
    public static readonly ModSettingInt BossBarOpacity = PercentageSetting("Boss Bar Opacity",
        "Set the opacity of all boss bars. 0% hides the bars and 100% is fully opaque.", 0, 100);
    public static readonly ModSettingEnum<BossSortMode> BossBarSorting = new(BossSortMode.SpawnOrder)
    {
        displayName = "Boss Bar Sorting",
        description = "Sort by spawn order, path progress or remaining HP. Ties use spawn order.",
        labelFunction = mode => mode switch
        {
            BossSortMode.TrackProgress => "Track Progress",
            BossSortMode.LowestHp => "Lowest HP First",
            BossSortMode.HighestHp => "Highest HP First",
            _ => "Spawn Order"
        },
        modifyDropdown = component =>
        {
            // Mod Helper's localization fallback splits "HP" after labelFunction runs.
            var dropdown = component.Dropdown;
            var options = dropdown.options;
            for (var i = 0; i < options.Count; i++)
            {
                var option = options[i];
                if (option.text is { } label && label.Contains(" H P "))
                    option.text = label.Replace(" H P ", " HP ");
            }
            dropdown.RefreshShownValue();
        },
        requiresRestart = false
    };
#if BOSS_BAR_DIAGNOSTICS
    public static readonly ModSettingBool BossBarDiagnostics = new(false)
    {
        displayName = "Boss Bar Diagnostics",
        description = "Log clicks, layout, visibility and loading to MelonLoader/Latest.log. Search for [BB+].",
        requiresRestart = false
    };
#endif

    private static ModSettingInt PercentageSetting(string name, string description, int min, int max)
    {
        var setting = new ModSettingInt(100)
        {
            displayName = name,
            description = description,
            slider = true,
            sliderSuffix = "%",
            min = min,
            max = max,
            requiresRestart = false
        };
        setting.modifySlider = component =>
        {
            // At the minimum Unity may skip refreshing the newly created handle.
            component.SetCurrentValue(Math.Clamp((int)setting, min, max), false);
            component.Slider.UpdateVisuals();

            // Keep the 100% reset marker from looking like a second handle.
            var marker = component.DefaultNotch;
            if (marker)
            {
                marker.gameObject.SetActive(false);
            }
        };
        return setting;
    }
}
