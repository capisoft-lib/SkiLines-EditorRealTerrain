using SkiLines;
using TMPro;
using UnityEngine;
using UnityEngine.UI;
using static SkiLinesModding.EditorReliefLocale;

namespace SkiLinesModding;

internal sealed partial class EditorReliefWindow
{
    private bool useAutomaticMapSize;
    private MapSize? recommendedMapSize;
    private Button sizeButton, selectionSizeButton, automaticSizeButton, selectionAutomaticSizeButton;
    private TextMeshProUGUI mapSizeLabel, selectionMapSizeLabel, mapSizeAdvice, selectionMapSizeAdvice;

    private void BuildMapSizeChoices()
    {
        BuildMapSizeChoice(selectionControls, out selectionMapSizeLabel, out selectionSizeButton,
            out selectionAutomaticSizeButton, out selectionMapSizeAdvice);
        BuildMapSizeChoice(previewControls, out mapSizeLabel, out sizeButton,
            out automaticSizeButton, out mapSizeAdvice);
    }

    private void BuildMapSizeChoice(Transform parent, out TextMeshProUGUI label, out Button choice,
        out Button automatic, out TextMeshProUGUI advice)
    {
        label = Label(Place(parent, "SizeLabel", 454, WizardFooterTop + 43, 150, 25), "", 16, true);
        choice = ButtonAt(parent, "MapSize", "", 614, WizardFooterTop + 38, 203, 34, CycleMapSize);
        automatic = ButtonAt(parent, "AutoMapSize", Get(ReliefText.AutoSnowline), 827, WizardFooterTop + 38, 91, 34, UseAutomaticMapSize);
        advice = Label(Place(parent, "MapSizeAdvice", 454, WizardFooterTop + 74, 464, 20), "", 15);
    }

    private void CycleMapSize()
    {
        if (applying) return;
        useAutomaticMapSize = false;
        mapSize = mapSize == MapSize.Large ? MapSize.Small : mapSize + 1;
        redrawPreview = true;
        UpdateSizeLabel();
    }

    private void UseAutomaticMapSize()
    {
        if (!HasSelection || applying) return;
        useAutomaticMapSize = true;
        UpdateMapSizeRecommendation();
    }

    private void UpdateMapSizeRecommendation()
    {
        recommendedMapSize = HasSelection ? ReliefMath.SuggestMapSize(selection.WidthMeters) : null;
        if (useAutomaticMapSize && recommendedMapSize.HasValue && mapSize != recommendedMapSize.Value)
        {
            mapSize = recommendedMapSize.Value;
            redrawPreview = true;
        }
        UpdateSizeLabel();
    }

    private void UpdateSizeLabel()
    {
        mapSizeLabel.text = selectionMapSizeLabel.text = SkiLocalization.T("level_editor.map_size", "Map size");
        var size = MapData.WorldSizeFor(mapSize, default);
        var caption = $"{MapSizeName(mapSize)} · {size.x:0} × {size.y:0}";
        sizeButton.GetComponentInChildren<TextMeshProUGUI>().text = caption;
        selectionSizeButton.GetComponentInChildren<TextMeshProUGUI>().text = caption;
        var advice = recommendedMapSize.HasValue
            ? Format(ReliefText.SuggestedMapSize, MapSizeName(recommendedMapSize.Value),
                Get(useAutomaticMapSize ? ReliefText.AutomaticSizeChoice : ReliefText.ManualSizeChoice))
            : Get(ReliefText.SelectAreaForMapSize);
        mapSizeAdvice.text = selectionMapSizeAdvice.text = advice;
        selectionSizeButton.interactable = !applying;
        selectionAutomaticSizeButton.interactable = HasSelection && !useAutomaticMapSize && !applying;
        automaticSizeButton.interactable = sizeButton.interactable && HasSelection && !useAutomaticMapSize && !applying;
    }

    private static string MapSizeName(MapSize value)
    {
        var key = value.ToString();
        return SkiLocalization.T("level_editor.map_size." + key.ToLowerInvariant(), key);
    }
}
