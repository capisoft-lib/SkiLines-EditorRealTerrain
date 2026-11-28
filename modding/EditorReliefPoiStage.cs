using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using HarmonyLib;
using SkiLines;
using TMPro;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.Networking;
using UnityEngine.UI;
using static SkiLinesModding.EditorReliefLocale;

namespace SkiLinesModding;

internal sealed partial class EditorReliefWindow
{
    private RectTransform poiControls, reviewControls;
    private TextMeshProUGUI reviewTerrain, reviewTotal, reviewPending;
    private Button reviewImport, reviewBack;
    private bool reviewStage, usingSavedTerrain;
    private RectTransform poiMarkers;
    private RectTransform poiTooltip;
    private TextMeshProUGUI poiTooltipText;
    private TextMeshProUGUI poiTooltipTime;
    private static readonly Func<LevelEditorController, PoiType, Sprite> PreviewIcon =
        AccessTools.MethodDelegate<Func<LevelEditorController, PoiType, Sprite>>(AccessTools.Method(typeof(LevelEditorController), "PoiSprite"));
    private Button loadPois, addPois, clearPois, finishImport;
    private TextMeshProUGUI poiCount;
    private Texture2D poiTexture;
    private UnityWebRequest poiRequest;
    private EditorReliefPois poiData;
    private List<AuthoredPoi> stagedPois;
    private readonly List<AuthoredPoi> retainedPois = new();
    private List<AuthoredPoi> optionalPois = new();
    private List<AuthoredPoi> plannedOptionalPois = new();
    private Slider poiBudget;
    private TextMeshProUGUI poiBudgetValue;
    private Button vanillaPace, progressivePace;
    private TextMeshProUGUI paceHint;
    private bool progressiveArrivals;
    private bool generatedStarter, osmStarter, suggestionsAdded;
    private ReliefExtent poiExtent;
    private bool newDraft, poiStage, hasOsmAdditions;
    private string poiMessage = "";

    private void BuildPoiStage()
    {
        poiControls = Place(panel, "PoiControls", 0, 0, 940, PanelHeight);
        poiMarkers = Place(poiControls, "PoiMarkers", 22, WizardMapTop, MapWidth, PreviewMapHeight);
        poiMarkers.gameObject.AddComponent<RectMask2D>();
        poiCount = Label(Place(poiControls, "PoiCount", 22, 55, 710, 25), "", 20, true);
        Label(Place(poiControls, "DayLegend", 22, 86, 700, 23), Get(ReliefText.DayLegend), 16);
        Label(Place(poiControls, "PisteReference", 22, 112, 896, 25), Get(ReliefText.PisteReference), 16);
        ButtonAt(poiControls, "PoiCredit", "© OpenStreetMap ↗", 735, 86, 183, 25,
            () => Application.OpenURL("https://www.openstreetmap.org/copyright"));
        var footer = Place(poiControls, "PoiFooter", 0, WizardFooterTop, 940, WizardFooterHeight);
        BuildSceneryControl(footer);
        loadPois = ButtonAt(footer, "Load", Get(ReliefText.LoadPois), 22, 12, 247, 38, LoadPoiArea);
        addPois = ButtonAt(footer, "Add", Get(ReliefText.AddPois), 646, 63, 272, 40, AddPois, primary: true);
        clearPois = ButtonAt(footer, "Clear", Get(ReliefText.ClearPois), 678, 12, 240, 38, ClearPois);
        NavigationButton(footer, "Back", "‹  " + Get(ReliefText.Previous), BackFromPois, forward: false, footer: true);
        Label(Place(footer, "PoiBudgetLabel", 22, 63, 180, 40), Get(ReliefText.OptionalPois), 19);
        poiBudget = MakeSlider(Place(footer, "PoiBudget", 207, 66, 285, 34), 0, 1, 0);
        poiBudgetValue = Label(Place(footer, "PoiBudgetValue", 514, 63, 104, 40), "", 20, true);
        poiBudget.onValueChanged.AddListener(_ => UpdatePoiSelection());
        Label(Place(footer, "PaceLabel", 22, 113, 180, 40), Get(ReliefText.ArrivalPace), 19);
        vanillaPace = ButtonAt(footer, "VanillaPace", Get(ReliefText.VanillaPace), 207, 113, 125, 38, () => SetPoiPace(false));
        progressivePace = ButtonAt(footer, "ProgressivePace", Get(ReliefText.ProgressivePace), 339, 113, 153, 38, () => SetPoiPace(true));
        paceHint = Label(Place(footer, "PaceHint", 514, 111, 404, 44), "", 17);
        paceHint.textWrappingMode = TextWrappingModes.Normal;
        finishImport = NavigationButton(footer, "Finish", Get(ReliefText.Next) + "  ›", OpenReview, forward: true, footer: true);
        poiControls.gameObject.SetActive(false);
        reviewControls = Place(panel, "ReviewControls", 0, 0, 940, PanelHeight);
        reviewTerrain = Label(Place(reviewControls, "Terrain", 22, 58, 896, 70), "", 21);
        reviewTerrain.textWrappingMode = TextWrappingModes.Normal;
        var reviewFooter = Place(reviewControls, "ReviewFooter", 0, WizardFooterTop, 940, WizardFooterHeight);
        reviewTotal = Label(Place(reviewFooter, "Total", 22, 10, 896, 70), "", 26, true);
        reviewTotal.textWrappingMode = TextWrappingModes.Normal;
        reviewPending = Label(Place(reviewFooter, "Pending", 22, 86, 896, 70), "", 19);
        reviewPending.textWrappingMode = TextWrappingModes.Normal;
        reviewBack = NavigationButton(reviewFooter, "Back", "‹  " + Get(ReliefText.Previous), BackFromReview, forward: false, footer: true);
        reviewImport = NavigationButton(reviewFooter, "Confirm", "", ApplySelection, forward: true, footer: true);
        reviewControls.gameObject.SetActive(false);
    }

    private bool ResumeImportedPois()
    {
        if (newDraft || !HasFrame) return false;
        var package = EditorReliefPlugin.EditorPackage(Editor);
        var heights = package.heightValues;
        if (heights == null || heights.Length != ReliefMath.NativeSize * ReliefMath.NativeSize) return false;
        var altitude = selectedAltitude;
        if (!altitude.IsValid)
        {
            var level = WorkshopLevelLibrary.CreateTransientLevel(package);
            if (level == null || !MapData.TryGetAltitudeRange(level.mapData, level.region, out var low, out var high)) return false;
            altitude = new ReliefAltitudeRange(low, high);
        }
        usingSavedTerrain = true;
        SetStage(true);
        selectedHeights = (float[])heights.Clone();
        preview = new EditorReliefPreview();
        SetAltitude(altitude);
        sourceMeters = mapMeters;
        SelectPalette(selectedRegion ?? WorkshopLevelLibrary.ResolveRegion(package.regionStyle, package.paletteKey) ?? palettes.First());
        DrawPreview();
        OpenPois();
        return true;
    }

    private void OpenReview()
    {
        if (!poiStage || applying || poiRequest != null || sceneryRequest != null) return;
        reviewStage = true;
        heading.text = Get(ReliefText.ReviewTitle);
        poiControls.gameObject.SetActive(false);
        reviewControls.gameObject.SetActive(true);
        poiMarkers.SetParent(reviewControls, false);
        DrawPoiMarkers(Enumerable.Empty<AuthoredPoi>());
        ShowTexture(previewTexture);
        reviewTerrain.text = $"{Get(ReliefText.Palette)} · {PaletteName(selectedRegion)}   ·   {SkiLocalization.T("level_editor.map_size", "Map size")} · {MapSizeName(mapSize)}   ·   {selection.WidthMeters / 1000:0.##} × {selection.HeightMeters / 1000:0.##} km   ·   {selectedAltitude.Minimum:0}–{selectedAltitude.Maximum:0} m   ·   {Get(ReliefText.ContourCount)} {contourLevels}";
        int atStart = stagedPois.Count(p => ReliefPoiSchedule.ArrivalDay(p) == 1 && ReliefPoiSchedule.ArrivalHour(p) <= 6);
        reviewTotal.text = Format(stagedPois.Count == 1 ? ReliefText.ReviewTotalOne : ReliefText.ReviewScheduleTotal, stagedPois.Count, atStart);
        if (sceneryAdditions.Count > 0) reviewTerrain.text += "\n" + Format(ReliefText.SceneryTotal, sceneryAdditions.Count);
        int pending = suggestionsAdded ? 0 : (int)poiBudget.value;
        var last = stagedPois.OrderByDescending(ReliefPoiSchedule.ArrivalDay).ThenByDescending(ReliefPoiSchedule.ArrivalHour).FirstOrDefault();
        reviewPending.text = last == null ? "" : Format(ReliefText.LastArrival, ReliefPoiSchedule.ArrivalDay(last), ArrivalTime(ReliefPoiSchedule.ArrivalHour(last)));
        if (pending > 0)
            reviewPending.text += (reviewPending.text.Length == 0 ? "" : "\n") + Format(pending == 1 ? ReliefText.ReviewPendingOne : ReliefText.ReviewPending, pending);
        reviewImport.GetComponentInChildren<TextMeshProUGUI>().text = stagedPois.Count == 1 ? Get(ReliefText.ImportOnePoi) : Format(ReliefText.ImportPoiCount, stagedPois.Count);
        SetTerrainStatus("");
        EventSystem.current?.SetSelectedGameObject(pending > 0 ? reviewBack.gameObject : reviewImport.gameObject);
    }

    private void BackFromReview()
    {
        if (applying) return;
        reviewStage = false;
        poiMarkers.SetParent(poiControls, false);
        reviewControls.gameObject.SetActive(false);
        poiControls.gameObject.SetActive(true);
        heading.text = Get(ReliefText.PoiTitle);
        RefreshPoiStage();
        EventSystem.current?.SetSelectedGameObject(finishImport.gameObject);
    }

    private void OpenPois()
    {
        if (!TryAltitude(out _)) return;
        if (redrawPreview && selectedHeights != null && !applying) DrawPreview();
        if (selectedHeights == null || applying || !import.interactable) return;
        if (stagedPois == null || !selection.Equals(poiExtent))
        {
            ResetScenery();
            poiExtent = selection;
            retainedPois.Clear();
            if (!newDraft) retainedPois.AddRange(EditorReliefPlugin.EditorPackage(Editor).pois.Where(p => p != null));
            generatedStarter = false;
            if (!usingSavedTerrain)
            {
                var first = retainedPois.Where(p => p.type == PoiType.Station)
                    .OrderBy(p => p.spawnDay).ThenBy(p => p.spawnHour).FirstOrDefault();
                generatedStarter = first == null;
                if (generatedStarter) first = EditorReliefPois.ValleyStation(sourceMeters, retainedPois);
                else
                {
                    retainedPois.Remove(first);
                    if (first.spawnDay != 1 || first.spawnHour != 6)
                        first = new AuthoredPoi { type = PoiType.Station, label = first.label, worldPosition = first.worldPosition, spawnDay = 1, spawnHour = 6 };
                }
                retainedPois.Insert(0, first);
            }
            stagedPois = new List<AuthoredPoi>();
            suggestionsAdded = osmStarter = false;
            optionalPois.Clear();
            SetPoiBudget(0);
            poiData = null;
            poiMessage = "";
        }
        poiStage = true;
        previewControls.gameObject.SetActive(false);
        rotationControls.gameObject.SetActive(false);
        map.GetComponent<EditorReliefMapInput>().enabled = false;
        heading.text = Get(ReliefText.PoiTitle);
        poiControls.gameObject.SetActive(true);
        RefreshPoiStage();
        EventSystem.current?.SetSelectedGameObject(loadPois.gameObject);
    }

    private void BackFromPois()
    {
        if (applying) return;
        CancelSceneryRequest();
        sceneryLayer.gameObject.SetActive(false);
        CancelPoiRequest();
        poiStage = false;
        poiControls.gameObject.SetActive(false);
        rotationControls.gameObject.SetActive(true);
        map.GetComponent<EditorReliefMapInput>().enabled = true;
        SetStage(true);
        if (usingSavedTerrain)
        {
            usingSavedTerrain = false;
            LoadSelection();
        }
        else DrawPreview();
        EventSystem.current?.SetSelectedGameObject(import.gameObject);
    }

    private void LoadPoiArea()
    {
        if (poiRequest == null && poiData == null) StartCoroutine(ReadPoiArea());
    }

    private static string PoiCacheDirectory() => Path.Combine(Application.persistentDataPath, "EditorRelief", "PoiCache");

    private IEnumerator ReadPoiArea()
    {
        var area = new ReliefPoiArea(selection);
        var directory = PoiCacheDirectory();
        try
        {
            var cached = area.ReadCache(directory);
            if (cached != null) poiData = EditorReliefPois.Parse(cached, selection, sourceMeters);
        }
        catch (Exception error) { Debug.LogWarning("EditorRelief POI cache: " + error.Message); }
        if (poiData != null)
        {
            PreparePoiSuggestions();
            poiMessage = Get(ReliefText.PoiCached);
            RefreshPoiStage();
            yield break;
        }
        var query = UnityWebRequest.EscapeURL(area.Query());
        foreach (var endpoint in new[] { "https://overpass-api.de/api/interpreter", "https://maps.mail.ru/osm/tools/overpass/api/interpreter" })
        {
            using var request = UnityWebRequest.Get(endpoint + "?data=" + query);
            request.timeout = endpoint.Contains("overpass-api.de") ? 15 : 40;
            request.SetRequestHeader("Accept", "application/json");
            poiRequest = request;
            poiMessage = Get(ReliefText.PoiLoading);
            UpdatePoiButtons();
            yield return request.SendWebRequest();
            if (poiRequest != request || !poiStage || closing) yield break;
            poiRequest = null;
            try
            {
                if (request.result != UnityWebRequest.Result.Success) throw new IOException(request.error);
                string json = request.downloadHandler.text;
                poiData = EditorReliefPois.Parse(json, selection, sourceMeters);
                try { area.SaveCache(directory, json); }
                catch (Exception error) { Debug.LogWarning("EditorRelief POI cache: " + error.Message); }
                PreparePoiSuggestions();
                poiMessage = "";
                break;
            }
            catch (Exception error)
            {
                Debug.LogWarning("EditorRelief POI: " + error.Message);
                poiMessage = Get(ReliefText.PoiUnavailable);
            }
        }
        RefreshPoiStage();
    }

    private void CancelPoiRequest()
    {
        if (poiRequest == null) return;
        poiRequest.Abort();
        poiRequest = null;
        poiMessage = "";
    }

    private void PreparePoiSuggestions()
    {
        if (generatedStarter && !osmStarter)
        {
            var station = poiData.Missing(retainedPois.Skip(1)).FirstOrDefault(p => p.type == PoiType.Station);
            if (station != null)
            {
                retainedPois[0] = station;
                osmStarter = true;
            }
        }
        optionalPois = poiData.Missing(retainedPois);
        SetPoiBudget(retainedPois.Count == 0 ? 0 : optionalPois.Count);
    }

    private void SetPoiBudget(int value)
    {
        // Set the value first so reducing the range cannot fire a spurious change event.
        poiBudget.SetValueWithoutNotify(0);
        poiBudget.maxValue = Math.Max(1, optionalPois.Count);
        poiBudget.SetValueWithoutNotify(value);
    }

    private void AddPois()
    {
        if (poiData == null || applying || poiBudget.value == 0) return;
        suggestionsAdded = true;
        UpdatePoiSelection();
    }

    private void ClearPois()
    {
        if (applying) return;
        retainedPois.Clear();
        generatedStarter = osmStarter = false;
        suggestionsAdded = false;
        if (poiData != null) optionalPois = poiData.Missing(retainedPois);
        SetPoiBudget(0);
        UpdatePoiSelection();
    }

    private void SetPoiPace(bool progressive)
    {
        progressiveArrivals = progressive;
        UpdatePoiSelection();
    }

    private void UpdatePoiSelection()
    {
        int budget = (int)poiBudget.value;
        plannedOptionalPois = ReliefPoiSchedule.Plan(retainedPois, optionalPois.Take(budget), progressiveArrivals);
        stagedPois.Clear();
        stagedPois.AddRange(retainedPois);
        if (suggestionsAdded) stagedPois.AddRange(plannedOptionalPois);
        hasOsmAdditions = osmStarter || (suggestionsAdded && budget > 0);
        RefreshScenery();
        UpdatePoiButtons();
        DrawPoiMarkers(suggestionsAdded ? Enumerable.Empty<AuthoredPoi>() : plannedOptionalPois);
    }

    private void UpdatePoiButtons()
    {
        int budget = (int)poiBudget.value;
        int suggested = suggestionsAdded ? 0 : budget;
        poiCount.text = Format(stagedPois.Count == 1 ? ReliefText.SelectedOnePoi : ReliefText.SelectedPoiCount, stagedPois.Count)
            + "   ·   " + Format(suggested == 1 ? ReliefText.SuggestedOnePoi : ReliefText.SuggestedPoiCount, suggested);
        addPois.GetComponentInChildren<TextMeshProUGUI>().text = budget == 1 ? Get(ReliefText.AddOnePoi) : Format(ReliefText.AddPoiCount, budget);
        poiBudgetValue.text = $"{budget} / {optionalPois.Count}";
        poiBudget.interactable = optionalPois.Count > 0 && !applying;
        StyleButton(vanillaPace, !progressiveArrivals, vanillaPace.GetComponentInChildren<TextMeshProUGUI>());
        StyleButton(progressivePace, progressiveArrivals, progressivePace.GetComponentInChildren<TextMeshProUGUI>());
        vanillaPace.interactable = progressivePace.interactable = !applying;
        paceHint.text = Get(progressiveArrivals ? ReliefText.ProgressivePaceHint : ReliefText.VanillaPaceHint);
        loadPois.interactable = poiData == null && poiRequest == null && !applying;
        addPois.interactable = !suggestionsAdded && budget > 0 && !applying;
        StyleButton(finishImport, !addPois.interactable, finishImport.GetComponentInChildren<TextMeshProUGUI>());
        clearPois.interactable = stagedPois.Count > 0 && !applying;
        reviewImport.interactable = !applying;
        finishImport.interactable = !applying && poiRequest == null && sceneryRequest == null;
        SetTerrainStatus(poiMessage, poiRequest != null);
    }

    private void RefreshPoiStage()
    {
        UpdatePoiSelection();
        int w = previewTexture.width, h = previewTexture.height;
        var pixels = previewTexture.GetPixels32();
        Vector2 Pixel(Vector2 p) => new(p.x * (w - 1) / 192, p.y * (h - 1) / 108);
        void Dot(Vector2 p, int radius, Color32 color)
        {
            int x = Mathf.RoundToInt(p.x), y = Mathf.RoundToInt(p.y);
            for (int dy = -radius; dy <= radius; dy++)
                for (int dx = -radius; dx <= radius; dx++)
                    if ((uint)(x + dx) < w && (uint)(y + dy) < h && dx * dx + dy * dy <= radius * radius)
                        pixels[(y + dy) * w + x + dx] = color;
        }
        if (poiData != null)
        {
            var ink = new Color32(32, 109, 139, 255);
            foreach (var line in poiData.Runs)
                for (int i = 1; i < line.Length; i++)
                {
                    var a = Pixel(line[i - 1]);
                    var delta = Pixel(line[i]) - a;
                    float start = 0, end = 1;
                    if (!ReliefMath.Clip(a.x, delta.x, w - 1, ref start, ref end) || !ReliefMath.Clip(a.y, delta.y, h - 1, ref start, ref end)) continue;
                    int steps = Math.Max(1, Mathf.CeilToInt(Mathf.Max(Mathf.Abs(delta.x), Mathf.Abs(delta.y)) * (end - start)));
                    for (int j = 0; j <= steps; j++)
                        Dot(a + delta * Mathf.Lerp(start, end, j / (float)steps), 1, ink);
                }
        }
        int insetX = Mathf.RoundToInt(EditorReliefPois.EdgeInset / 192 * (w - 1));
        int insetY = Mathf.RoundToInt(EditorReliefPois.EdgeInset / 108 * (h - 1));
        var border = new Color32(180, 57, 52, 255);
        for (int x = insetX; x < w - insetX; x++)
            pixels[insetY * w + x] = pixels[(h - 1 - insetY) * w + x] = border;
        for (int y = insetY; y < h - insetY; y++)
            pixels[y * w + insetX] = pixels[y * w + w - 1 - insetX] = border;
        PresentTexture(ref poiTexture, pixels, w, h);
    }

    private void DrawPoiMarkers(IEnumerable<AuthoredPoi> suggestions)
    {
        HidePoiTooltip();
        int used = 0;
        void Mark(AuthoredPoi poi, Color tint)
        {
            if (poi == null) return;
            var rect = used < poiMarkers.childCount ? (RectTransform)poiMarkers.GetChild(used) : Rect("PoiIcon", poiMarkers);
            used++;
            var icon = rect.GetComponent<Image>();
            if (icon == null)
            {
                icon = rect.gameObject.AddComponent<Image>();
                icon.raycastTarget = true;
                icon.preserveAspect = true;
                rect.sizeDelta = new Vector2(20, 20);
                var badgeRect = Place(rect, "DayBadge", -7, 18, 34, 20);
                var background = badgeRect.gameObject.AddComponent<Image>();
                background.raycastTarget = true;
                var label = Label(Rect("Text", badgeRect), "", 16, true);
                Stretch(label.rectTransform, new Vector2(2, 0), new Vector2(-2, 0));
                label.fontSizeMin = 14;
                label.alignment = TextAlignmentOptions.Center;
                var hover = rect.gameObject.AddComponent<ReliefPoiHover>();
                hover.Window = this;
            }
            rect.anchorMin = rect.anchorMax = new Vector2(poi.worldPosition.x / 192, poi.worldPosition.y / 108);
            rect.anchoredPosition = Vector2.zero;
            icon.sprite = PreviewIcon(Editor, poi.type);
            icon.color = tint;
            var badge = (RectTransform)rect.Find("DayBadge");
            badge.GetComponent<Image>().color = tint;
            var dayLabel = badge.GetComponentInChildren<TextMeshProUGUI>();
            dayLabel.text = Format(ReliefText.DayBadge, ReliefPoiSchedule.ArrivalDay(poi));
            float badgeWidth = Mathf.Max(34, dayLabel.GetPreferredValues(dayLabel.text).x + 5);
            badge.sizeDelta = new Vector2(badgeWidth, 20);
            float left = Mathf.Clamp(poi.worldPosition.x / 192 * MapWidth - badgeWidth / 2, 0, MapWidth - badgeWidth);
            float top = Mathf.Clamp((1 - poi.worldPosition.y / 108) * PreviewMapHeight + 8, 0, PreviewMapHeight - 20);
            badge.anchoredPosition = new Vector2(left - poi.worldPosition.x / 192 * MapWidth + 10,
                -top + (1 - poi.worldPosition.y / 108) * PreviewMapHeight - 10);
            rect.GetComponent<ReliefPoiHover>().Poi = poi;
            rect.gameObject.SetActive(true);
        }
        foreach (var poi in suggestions) Mark(poi, new Color32(255, 207, 98, 255));
        foreach (var poi in stagedPois) Mark(poi, Color.white);
        for (int i = used; i < poiMarkers.childCount; i++) poiMarkers.GetChild(i).gameObject.SetActive(false);
    }

    internal void ShowPoiTooltip(Transform marker, AuthoredPoi poi)
    {
        if (poiTooltip == null)
        {
            poiTooltip = Place(panel, "PoiTooltip", 0, 0, 300, 62);
            poiTooltip.gameObject.AddComponent<Image>().color = Paper;
            poiTooltip.GetComponent<Image>().raycastTarget = false;
            poiTooltipText = Label(Place(poiTooltip, "Text", 10, 4, 280, 27), "", 16, true);
            poiTooltipTime = Label(Place(poiTooltip, "Time", 10, 31, 280, 27), "", 16);
        }
        string type = SkiLocalization.PoiTypeName(poi.type);
        poiTooltipText.text = string.IsNullOrWhiteSpace(poi.label) ? type : type + " · " + poi.label;
        poiTooltipTime.text = Format(ReliefText.SpawnAt, ReliefPoiSchedule.ArrivalDay(poi), ArrivalTime(ReliefPoiSchedule.ArrivalHour(poi)));
        Vector3 local = panel.InverseTransformPoint(marker.position);
        float x = Mathf.Clamp(local.x - panel.rect.xMin + 12, 22, panel.rect.width - 322);
        float top = Mathf.Clamp(panel.rect.yMax - local.y + 24, 108, panel.rect.height - 84);
        poiTooltip.anchoredPosition = new Vector2(x, -top);
        poiTooltip.SetAsLastSibling();
        poiTooltip.gameObject.SetActive(true);
    }

    internal void HidePoiTooltip()
    {
        if (poiTooltip != null) poiTooltip.gameObject.SetActive(false);
    }

    private static string ArrivalTime(float hour)
    {
        int minutes = Mathf.RoundToInt(hour * 60);
        return (minutes / 60).ToString("00", Culture) + ":" + (minutes % 60).ToString("00", Culture);
    }
}

internal sealed class ReliefPoiHover : MonoBehaviour, IPointerEnterHandler, IPointerExitHandler
{
    internal EditorReliefWindow Window;
    internal AuthoredPoi Poi;

    public void OnPointerEnter(PointerEventData data) => Window.ShowPoiTooltip(transform, Poi);
    public void OnPointerExit(PointerEventData data) => Window.HidePoiTooltip();
    private void OnDisable() => Window?.HidePoiTooltip();
}

