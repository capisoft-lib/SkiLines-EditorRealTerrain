using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using SkiLines;
using TMPro;
using UnityEngine;
using UnityEngine.Networking;
using UnityEngine.UI;
using static SkiLinesModding.EditorReliefLocale;

namespace SkiLinesModding;

internal sealed partial class EditorReliefWindow
{
    private Button sceneryButton;
    private RectTransform sceneryLayer;
    private PropSpriteLibrary scenerySprites;
    private UnityWebRequest sceneryRequest;
    private List<AuthoredProp> sceneryOptions;
    private readonly List<AuthoredProp> sceneryAdditions = new();
    private string sceneryJson;
    private float[] sceneryMeters;
    private bool includeScenery, sceneryFailed;

    private void BuildSceneryControl(RectTransform footer)
    {
        sceneryButton = ButtonAt(footer, "Scenery", Get(ReliefText.AddScenery), 283, 12, 381, 38, ToggleScenery);
        sceneryLayer = Rect("SceneryPreview", map);
        Stretch(sceneryLayer, Vector2.zero, Vector2.zero);
        sceneryLayer.gameObject.AddComponent<RectMask2D>();
        sceneryLayer.gameObject.SetActive(false);
    }

    private void ToggleScenery()
    {
        if (applying || !poiStage || reviewStage || sceneryRequest != null) return;
        if (sceneryOptions == null) StartCoroutine(LoadScenery());
        else
        {
            includeScenery = !includeScenery;
            RefreshScenery();
        }
    }

    private static string SceneryCacheDirectory() => Path.Combine(Application.persistentDataPath, "EditorRelief", "SceneryCache", "geometry-v1");

    private IEnumerator LoadScenery()
    {
        var area = new ReliefPoiArea(selection);
        var directory = SceneryCacheDirectory();
        sceneryFailed = false;
        try
        {
            string json = area.ReadCache(directory);
            if (json != null) ParseScenery(json);
        }
        catch (Exception error) { Debug.LogWarning("EditorRelief scenery cache: " + error.Message); }
        if (sceneryOptions == null)
        {
            var query = UnityWebRequest.EscapeURL(EditorReliefScenery.Query(area));
            foreach (var endpoint in new[] { "https://maps.mail.ru/osm/tools/overpass/api/interpreter", "https://overpass-api.de/api/interpreter" })
            {
                using var request = UnityWebRequest.Get(endpoint + "?data=" + query);
                request.timeout = 50;
                request.SetRequestHeader("Accept", "application/json");
                sceneryRequest = request;
                RefreshScenery();
                UpdatePoiButtons();
                yield return request.SendWebRequest();
                if (sceneryRequest != request || closing || !poiStage) yield break;
                sceneryRequest = null;
                try
                {
                    if (request.result != UnityWebRequest.Result.Success) throw new IOException(request.error);
                    var json = request.downloadHandler.text;
                    ParseScenery(json);
                    try { area.SaveCache(directory, json); }
                    catch (Exception error) { Debug.LogWarning("EditorRelief scenery cache: " + error.Message); }
                    break;
                }
                catch (Exception error) { Debug.LogWarning("EditorRelief scenery: " + error.Message); }
            }
        }
        includeScenery = sceneryOptions != null;
        sceneryFailed = sceneryOptions == null;
        RefreshScenery();
        UpdatePoiButtons();
    }

    private void CancelSceneryRequest()
    {
        sceneryRequest?.Abort();
        sceneryRequest = null;
    }

    private void ParseScenery(string json)
    {
        sceneryOptions = EditorReliefScenery.Parse(json, selection, mapMeters);
        sceneryJson = json;
        sceneryMeters = mapMeters;
    }

    private void ResetScenery()
    {
        CancelSceneryRequest();
        includeScenery = sceneryFailed = false;
        sceneryOptions = null;
        sceneryJson = null;
        sceneryMeters = null;
        sceneryAdditions.Clear();
    }

    private void RefreshScenery()
    {
        if (sceneryJson != null && sceneryMeters != mapMeters) ParseScenery(sceneryJson);
        var existing = EditorReliefPlugin.EditorPackage(Editor).props;
        sceneryAdditions.Clear();
        if (includeScenery && sceneryOptions != null)
        {
            foreach (var p in sceneryOptions)
            {
                float gap = p.size * .65f + 1;
                if (stagedPois.Any(q => Vector2.Distance(p.worldPosition, q.worldPosition) < gap)) continue;
                if (existing.Any(q => q != null && Vector2.Distance(p.worldPosition, q.worldPosition) < (q.size + p.size) * .65f)) continue;
                sceneryAdditions.Add(p);
            }
        }
        var label = sceneryButton.GetComponentInChildren<TextMeshProUGUI>();
        label.text = sceneryRequest != null ? Get(ReliefText.SceneryLoading) : sceneryFailed ? Get(ReliefText.RetryScenery)
            : !includeScenery ? Get(ReliefText.AddScenery) : sceneryAdditions.Count > 0 ? Format(ReliefText.RemoveScenery, sceneryAdditions.Count)
            : Get(ReliefText.NoNewScenery);
        sceneryButton.interactable = sceneryRequest == null && !applying;
        StyleButton(sceneryButton, includeScenery && sceneryAdditions.Count > 0, label);

        int used = 0;
        foreach (var p in existing.Concat(sceneryAdditions))
        {
            if (p == null) continue;
            if (scenerySprites == null) scenerySprites = PropSpriteLibrary.LoadDefault();
            var sprite = scenerySprites?.GetSprite(p.spriteId);
            if (sprite == null) continue;
            var rect = used < sceneryLayer.childCount ? (RectTransform)sceneryLayer.GetChild(used) : Rect("Prop", sceneryLayer);
            var icon = rect.GetComponent<Image>() ?? rect.gameObject.AddComponent<Image>();
            icon.raycastTarget = false;
            icon.sprite = sprite;
            rect.anchorMin = rect.anchorMax = new Vector2(p.worldPosition.x / 192, p.worldPosition.y / 108);
            rect.anchoredPosition = Vector2.zero;
            rect.pivot = new Vector2(sprite.pivot.x / sprite.rect.width, sprite.pivot.y / sprite.rect.height);
            float height = p.size * MapWidth / 192;
            rect.sizeDelta = new Vector2(height * sprite.rect.width / sprite.rect.height, height);
            rect.gameObject.SetActive(true);
            used++;
        }
        for (int i = used; i < sceneryLayer.childCount; i++) sceneryLayer.GetChild(i).gameObject.SetActive(false);
        sceneryLayer.gameObject.SetActive(used > 0);
    }
}
