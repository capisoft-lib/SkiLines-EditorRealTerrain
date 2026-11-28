using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Runtime.CompilerServices;
using BepInEx;
using HarmonyLib;
using SkiLines;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

namespace SkiLinesModding;

[BepInPlugin(Id, "Editor Real Terrain", Version)]
public sealed class EditorReliefPlugin : BaseUnityPlugin
{
    private const string Id = "local.skilines.editorrelief";
    internal const string Version = "1.16.4";
    private static readonly Type EditorType = typeof(LevelEditorController);
    private static readonly FieldInfo Package = AccessTools.Field(EditorType, "_package");
    private static readonly FieldInfo Regions = AccessTools.Field(EditorType, "_regions");
    private static readonly FieldInfo Description = AccessTools.Field(EditorType, "descriptionInput");
    private static readonly FieldInfo BackdropKey = AccessTools.Field(EditorType, "_backdropKey");
    private static readonly MethodInfo RecordEdit = AccessTools.Method(EditorType, "RecordEditorEdit", new[] { typeof(Action) });
    private static readonly MethodInfo Refresh = AccessTools.Method(EditorType, "RequestPreviewRefresh", new[] { typeof(bool) });
    private static readonly MethodInfo MarkUnsaved = AccessTools.Method(EditorType, "MarkUnsavedChange");
    private static readonly MethodInfo RefreshFields = AccessTools.Method(EditorType, "RefreshUiFromPackage");
    private static readonly ConditionalWeakTable<object, string> ImportFooters = new();
    private Harmony patches;
    private static EditorReliefPlugin instance;

    private void Awake()
    {
        if (DemoMode.IsDemo) return;
        instance = this;
        patches = new Harmony(Id);
        try
        {
            if (Package == null || Regions == null || Description == null || BackdropKey == null || RecordEdit == null ||
                Refresh == null || MarkUnsaved == null || RefreshFields == null)
                throw new MissingMemberException("Les points d’intégration de l’éditeur ont changé.");
            patches.Patch(AccessTools.Method(EditorType, "Awake"),
                prefix: Hook(nameof(BeforeEditorAwake)), postfix: Hook(nameof(AfterEditorAwake)));
            patches.Patch(AccessTools.Method(EditorType, "Update"), prefix: Hook(nameof(BeforeEditorUpdate)));
            patches.Patch(AccessTools.Method(EditorType, "GenerateRandomTerrainCore"), prefix: Hook(nameof(ClearReplacedRelief)));
            patches.Patch(AccessTools.Method(EditorType, "ApplyZoneBrush"), prefix: Hook(nameof(PreserveEditedSnow)));
            var editState = AccessTools.Inner(typeof(LevelEditorEditHistory), "State");
            patches.Patch(AccessTools.Constructor(editState, new[] { typeof(WorkshopLevelPackage) }), postfix: Hook(nameof(CaptureSnowHistory)));
            patches.Patch(AccessTools.Method(editState, "Same"), postfix: Hook(nameof(CompareSnowHistory)));
            patches.Patch(AccessTools.Method(editState, "Restore"), postfix: Hook(nameof(RestoreSnowHistory)));
            Logger.LogInfo("EditorRelief : éditeur du jeu complet détecté.");
        }
        catch (Exception error)
        {
            patches.UnpatchSelf();
            Logger.LogError(error);
        }
    }

    private void OnDestroy()
    {
        patches?.UnpatchSelf();
        instance = null;
    }

    private static HarmonyMethod Hook(string name) => new(AccessTools.Method(typeof(EditorReliefPlugin), name));

    private static void BeforeEditorAwake(out bool __state)
    {
        __state = WorkshopLevelLibrary.PendingEditIsNewDraft && !WorkshopLevelLibrary.IsEditingOfficialMap;
    }

    private static void AfterEditorAwake(LevelEditorController __instance, bool __state)
    {
        if (WorkshopLevelLibrary.IsEditingOfficialMap) return;
        AddImportButton(__instance);
        if (__state) OpenImporter(__instance, newDraft: true);
    }

    private static void AddImportButton(LevelEditorController editor)
    {
        var buttons = editor.GetComponentsInChildren<Button>(true);
        var regenerate = buttons.FirstOrDefault(button => button.name == "Btn_RandomGen" && button.gameObject.activeSelf)
            ?? buttons.FirstOrDefault(button => button.name == "Btn_Régénérer" && button.gameObject.activeSelf);
        if (regenerate == null || regenerate.transform.parent.Find("Btn_EditorReliefImport") != null)
            return;

        var parent = regenerate.transform.parent;
        var import = Instantiate(regenerate, parent, false);
        import.name = "Btn_EditorReliefImport";
        import.transform.SetSiblingIndex(regenerate.transform.GetSiblingIndex() + 1);
        import.onClick = new Button.ButtonClickedEvent();
        import.onClick.AddListener(() => OpenImporter(editor));
        import.transform.Find("Icon")?.gameObject.SetActive(false);

        var label = import.transform.Find("Label")?.GetComponent<TextMeshProUGUI>()
            ?? import.GetComponentInChildren<TextMeshProUGUI>(true);
        if (label != null)
        {
            var labelLayout = label.GetComponent<LayoutElement>() ?? label.gameObject.AddComponent<LayoutElement>();
            labelLayout.ignoreLayout = true;
            var labelRect = label.rectTransform;
            labelRect.anchorMin = Vector2.zero;
            labelRect.anchorMax = Vector2.one;
            labelRect.offsetMin = new Vector2(8f, 0f);
            labelRect.offsetMax = new Vector2(-8f, 0f);
            label.margin = Vector4.zero;
            label.alignment = TextAlignmentOptions.Center;
            label.overflowMode = TextOverflowModes.Ellipsis;
            import.gameObject.AddComponent<EditorReliefImportLabel>().Bind(label);
        }
        if (parent is RectTransform layout)
            LayoutRebuilder.MarkLayoutForRebuild(layout);
    }

    private static void OpenImporter(LevelEditorController editor, bool newDraft = false)
    {
        if (editor == null || EditorReliefWindow.Current != null) return;
        try
        {
            EditorReliefWindow.Open(editor, newDraft, (heights, region, altitude, extent, mapSize, contourLevels, snow, preserveSnow, snowline, forest, mappedForestCredit, pois, osmCredit, scenery) =>
                Apply(editor, heights, region, altitude, extent, mapSize, contourLevels, snow, preserveSnow, snowline, forest, mappedForestCredit, pois, osmCredit, scenery));
        }
        catch (Exception error)
        {
            // A failed optional importer must leave the native editor usable.
            instance?.Logger.LogError(error);
        }
    }

    private static bool BeforeEditorUpdate(LevelEditorController __instance)
    {
        return EditorReliefWindow.Current == null || EditorReliefWindow.Current.Editor != __instance;
    }

    internal static WorkshopLevelPackage EditorPackage(LevelEditorController editor) => (WorkshopLevelPackage)Package.GetValue(editor);

    internal static void RefreshEditorTerrain(LevelEditorController editor) => Refresh.Invoke(editor, new object[] { true });

    private static void ClearReplacedRelief(LevelEditorController __instance)
    {
        var package = EditorPackage(__instance);
        if (WorkshopLevelLibrary.ResolveRegion(package.regionStyle, package.paletteKey) != null)
            UpdateDescription(__instance, package, EditorReliefContours.RemoveAttribution(package.description));
    }

    private static void UpdateDescription(LevelEditorController editor, WorkshopLevelPackage package, string description)
    {
        if (description == package.description) return;
        package.description = description;
        ((TMP_InputField)Description.GetValue(editor))?.SetTextWithoutNotify(description);
    }

    private static void PreserveEditedSnow(LevelEditorController __instance, bool isForest)
    {
        if (isForest) return;
        var package = EditorPackage(__instance);
        UpdateDescription(__instance, package, EditorReliefContours.SetAuthoredSnow(package.description, true));
    }

    // The game's undo snapshots keep the mask but omit the map description.
    private static void CaptureSnowHistory(object __instance, WorkshopLevelPackage package)
    {
        string footer = EditorReliefContours.ReadFooter(package.description);
        if (footer != null) ImportFooters.Add(__instance, footer);
    }

    private static void CompareSnowHistory(object __instance, object other, ref bool __result)
    {
        if (!__result) return;
        ImportFooters.TryGetValue(__instance, out var left);
        ImportFooters.TryGetValue(other, out var right);
        __result = left == right;
    }

    private static void RestoreSnowHistory(object __instance, WorkshopLevelPackage package)
    {
        ImportFooters.TryGetValue(__instance, out var footer);
        package.description = EditorReliefContours.WithFooter(package.description, footer);
    }

    private static string PoiAttribution(string description, int count, bool osmCredit)
    {
        const string poiCredit = "© OpenStreetMap contributors · https://www.openstreetmap.org/copyright";
        string prior = description ?? "";
        if (count == 0 && prior.StartsWith(poiCredit + "\n\n", StringComparison.Ordinal)) prior = prior.Substring(poiCredit.Length + 2);
        if (osmCredit && !prior.Contains(poiCredit)) prior = poiCredit + "\n\n" + prior;
        return prior;
    }

    internal static void ApplyPoints(LevelEditorController editor, List<AuthoredPoi> pois, bool osmCredit, List<AuthoredProp> scenery)
    {
        var package = EditorPackage(editor);
        string description = PoiAttribution(package.description, pois.Count + package.props.Count + scenery.Count, osmCredit || scenery.Count > 0);
        if (scenery.Count == 0 && package.pois.SequenceEqual(pois) && package.description == description) return;
        Action change = () =>
        {
            package.pois.Clear();
            package.pois.AddRange(pois);
            package.props.AddRange(scenery);
            UpdateDescription(editor, package, description);
            RefreshFields.Invoke(editor, null);
            RefreshEditorTerrain(editor);
            MarkUnsaved.Invoke(editor, null);
        };
        RecordEdit.Invoke(editor, new object[] { change });
    }

    private static void Apply(LevelEditorController editor, float[] heights, MountainRegion region, ReliefAltitudeRange altitude,
        ReliefExtent extent, MapSize mapSize, int contourLevels, bool[] previewSnow, bool preserveSnow, int? snowline, ForestDensityLevel[] forest, bool mappedForestCredit, List<AuthoredPoi> pois, bool osmCredit, List<AuthoredProp> scenery)
    {
        var package = (WorkshopLevelPackage)Package.GetValue(editor);
        int spacing = ReliefMath.Spacing(extent);
        bool[] snow = preserveSnow ? package.snowMask : previewSnow ?? new bool[128 * 72];
        string prior = PoiAttribution(package.description, pois.Count + package.props.Count + scenery.Count, osmCredit || scenery.Count > 0);
        string description = EditorReliefContours.SaveAttribution(prior, extent, altitude,
            preserveSnow ? null : EditorReliefSnow.Stamp(snow), mappedForestCredit, snowline, !preserveSnow && previewSnow == null);
        Action apply = () =>
        {
            package.mapSize = mapSize;
            package.contourLevels = contourLevels;
            package.minAltitudeMeters = Mathf.RoundToInt(altitude.Minimum);
            package.maxAltitudeMeters = Mathf.RoundToInt(altitude.Maximum);
            package.heightValues = heights;
            package.snowMask = snow;
            if (forest != null) package.forestDensityMask = forest;
            package.regionStyle = region.style;
            package.paletteKey = region.terrainPalette.name;
            package.terrainSeed = region.seed;
            package.pois.Clear();
            package.pois.AddRange(pois);
            package.props.AddRange(scenery);
            package.ClearReliefShadowAtlas();
            package.description = description;
            BackdropKey.SetValue(editor, 0);
            RefreshFields.Invoke(editor, null);
            RefreshEditorTerrain(editor);
            MarkUnsaved.Invoke(editor, null);
        };
        RecordEdit.Invoke(editor, new object[] { apply });
        instance?.Logger.LogInfo($"EditorRelief : relief appliqué au brouillon {package.id}, pas {spacing} m.");
    }

}

internal sealed class EditorReliefImportLabel : MonoBehaviour
{
    private TextMeshProUGUI label;

    internal void Bind(TextMeshProUGUI value)
    {
        label = value;
        Refresh();
    }

    private void OnEnable()
    {
        SkiLocalization.LocaleChanged += Refresh;
        Refresh();
    }

    private void OnDisable() => SkiLocalization.LocaleChanged -= Refresh;

    private void Refresh()
    {
        if (label != null)
            label.text = EditorReliefLocale.Get(ReliefText.ImportButton);
    }
}
