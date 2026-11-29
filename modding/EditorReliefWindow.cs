using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using SkiLines;
using TMPro;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.InputSystem;
using UnityEngine.Networking;
using UnityEngine.SceneManagement;
using UnityEngine.UI;
using static SkiLinesModding.EditorReliefLocale;

namespace SkiLinesModding;

internal delegate void ApplyRelief(float[] heights, MountainRegion region, ReliefAltitudeRange altitude, ReliefExtent extent,
    MapSize mapSize, int contourLevels, bool[] snow, bool preserveSnow, int? snowline, ForestDensityLevel[] forest, bool mappedForestCredit, List<AuthoredPoi> pois, bool osmCredit, List<AuthoredProp> scenery);

internal sealed partial class EditorReliefWindow : MonoBehaviour
{
    private static readonly Color32 Blue = new(12, 45, 97, 255);
    private static readonly Color32 Paper = new(244, 242, 234, 255);
    private static readonly Color32 Pale = new(220, 233, 243, 255);
    private static readonly Color32 Line = new(157, 177, 197, 255);
    private const float MapWidth = 896;
    private const float PreviewMapHeight = (float)(MapWidth / ReliefExtent.Aspect);
    private const float PreviewMapTop = 105;
    private const float AltitudeRowHeight = 40;
    private const float PanelHeight = 916;
    private const float WizardMapTop = PreviewMapTop + AltitudeRowHeight;
    private const float WizardNavigationTop = 848;
    private const float WizardStatusTop = 816;
    private const float WizardFooterTop = WizardMapTop + PreviewMapHeight;
    private const float WizardFooterHeight = PanelHeight - WizardFooterTop;
    private const double DefaultMapWidth = (double)EditorReliefTiles.BasemapPixelWidth / (256 * (1 << 12));
    private const double MapAspect = MapWidth / (double)PreviewMapHeight;
    private readonly EditorReliefTiles tiles = new();
    private readonly Dictionary<(string locale, string query), EditorReliefPlaces.Result[]> placeCache = new();
    private ReliefExtent view = ReliefExtent.Centered(46.199082, 6.806374, DefaultMapWidth, MapAspect);
    private ReliefExtent selection, mapCoverage, renderedPreviewExtent;
    private ApplyRelief apply;
    private TMP_FontAsset font;
    private RectTransform panel, map, placeResults;
    private CanvasGroup panelInputs;
    private EditorReliefMapImage image, difficultyLayer;
    private readonly EditorReliefDifficulty difficulty = new();
    private readonly Image[] gradeSwatches = new Image[4];
    private Toggle showDifficulty;
    private RectTransform outline, selectionControls, previewControls, navigation, rotationControls, palettePopup;
    private TextMeshProUGUI heading, contourCountValue, contourValue, statusText, sizeText, previewSizeText, placeStatus, rotationValue;
    private RectTransform terrainSpinner, searchSpinner;
    private TMP_InputField coordinates, placeQuery;
    private Button nativePrimary, nativeSecondary;
    private Button openPreview, import, retry, findPlaces, resetRotation, paletteButton;
    private UnityWebRequest placeRequest;
    private readonly Button[] placeRows = new Button[EditorReliefPlaces.Limit];
    private readonly TextMeshProUGUI[] placeNames = new TextMeshProUGUI[EditorReliefPlaces.Limit];
    private readonly TextMeshProUGUI[] placeDetails = new TextMeshProUGUI[EditorReliefPlaces.Limit];
    private EditorReliefPlaces.Result[] places;
    private Slider contours, contourSpacing, rotation;
    private int contourLevels;
    private TMP_InputField minimumAltitude, maximumAltitude;
    private TextMeshProUGUI altitudeSummary;
    private Button resetAltitude;
    private ReliefAltitudeRange extractedAltitude;
    private float altitudeCenter;
    private ReliefExtent altitudeExtent;
    private float[] mapMeters;
    private Texture2D mapTexture, previewTexture;
    private double mappedViewWidth;
    private float[] selectedHeights, sourceMeters;
    private MapSize mapSize, automaticMapSize;

    private Toggle automaticSnow, mappedForest;
    private Slider forestDensity;
    private Slider snowAltitude;
    private TextMeshProUGUI snowValue;
    private bool hasCustomSnow;
    private bool PreserveSnow => hasCustomSnow && !automaticSnow.isOn;
    private int? snowline;
    private bool[] previewSnow, automaticMask;
    private float[] automaticHeights;
    private MountainRegion automaticRegion;
    private TextMeshProUGUI densityValue;
    private ForestDensityLevel[] mappedCover, previewForest;
    private ReliefExtent coverExtent;
    private UnityWebRequest coverRequest;
    private bool coverFailed;
    private ReliefExtent dragSelection;
    private bool moveSelection;
    private MountainRegion selectedRegion;
    private MountainRegion[] palettes;
    private ReliefAltitudeRange selectedAltitude;
    private EditorReliefPreview preview;
    private int revision;
    private float refreshAt = -1;
    private bool showingPreview, mapReady, closing, redrawPreview, applying, rotatingWithMouse, rotationChanged;

    internal static EditorReliefWindow Current { get; private set; }
    internal LevelEditorController Editor { get; private set; }

    internal static void Open(LevelEditorController editor, bool newDraft, ApplyRelief apply)
    {
        var root = new GameObject("EditorRelief", typeof(RectTransform), typeof(Canvas), typeof(CanvasScaler), typeof(GraphicRaycaster));
        if (root.scene != editor.gameObject.scene && editor.gameObject.scene.isLoaded)
            SceneManager.MoveGameObjectToScene(root, editor.gameObject.scene);
        var window = root.AddComponent<EditorReliefWindow>();
        window.Editor = editor;
        window.apply = apply;
        window.newDraft = newDraft;
        try
        {
            window.Build();
            Current = window;
            if (!window.ResumeImportedPois()) window.QueueMap();
        }
        catch
        {
            Destroy(root);
            throw;
        }
    }

    private void Build()
    {
        var canvas = GetComponent<Canvas>();
        canvas.renderMode = RenderMode.ScreenSpaceOverlay;
        canvas.overrideSorting = true;
        // LevelEditorLayoutBootstrap raises the native editor canvas to order 2000.
        canvas.sortingOrder = 3000;
        var scaler = GetComponent<CanvasScaler>();
        scaler.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;
        scaler.referenceResolution = new Vector2(1100, 946);
        scaler.screenMatchMode = CanvasScaler.ScreenMatchMode.Expand;
        var editorButtons = Editor.GetComponentsInChildren<Button>(true);
        nativePrimary = editorButtons.FirstOrDefault(b => b.name == "Btn_Tester");
        nativeSecondary = editorButtons.FirstOrDefault(b => b.name == "Btn_RandomGen")
            ?? editorButtons.FirstOrDefault(b => b.name == "Btn_Retour");
        font = Editor.GetComponentInChildren<TextMeshProUGUI>(true)?.font;
        var backdrop = Fill(transform, "Backdrop", new Color32(12, 35, 64, 190), true);
        Stretch(backdrop.rectTransform, Vector2.zero, Vector2.zero);
        panel = Fill(transform, "ReliefPanel", Paper, true).rectTransform;
        panelInputs = panel.gameObject.AddComponent<CanvasGroup>();
        panel.anchorMin = panel.anchorMax = panel.pivot = new Vector2(.5f, .5f);
        panel.sizeDelta = new Vector2(940, PanelHeight);

        heading = Label(Place(panel, "Heading", 22, 12, 710, 46), Get(ReliefText.SelectTitle), 31, true);
        selectionControls = Place(panel, "SelectionControls", 0, 0, 940, PanelHeight);
        previewControls = Place(panel, "PreviewControls", 0, 0, 940, PanelHeight);
        placeQuery = InputField(Place(selectionControls, "PlaceQuery", 22, 62, 333, 34),
            Get(ReliefText.PlacePlaceholder), EditorReliefPlaces.MaxQueryLength, SearchPlaces);
        placeQuery.onValueChanged.AddListener(_ => DismissPlaces());
        findPlaces = ButtonAt(selectionControls, "Search", Get(ReliefText.Search), 365, 62, 117, 34, SearchPlaces);
        Label(Place(selectionControls, "GpsLabel", 513, 62, 47, 34), "GPS", 16, true);
        coordinates = InputField(Place(selectionControls, "Coordinates", 568, 62, 208, 34), "", 64, CenterOnCoordinates);
        ButtonAt(selectionControls, "Center", Get(ReliefText.Center), 785, 62, 133, 34, CenterOnCoordinates);
        ButtonAt(panel, "Skip", Get(ReliefText.Skip), 752, 21, 166, 32, Close);

        map = Place(panel, "ReliefMap", 22, WizardMapTop, MapWidth, PreviewMapHeight);
        image = map.gameObject.AddComponent<EditorReliefMapImage>();
        image.color = Pale;
        var overlay = Rect("FallLineOverlay", map);
        Stretch(overlay, Vector2.zero, Vector2.zero);
        difficultyLayer = overlay.gameObject.AddComponent<EditorReliefMapImage>();
        difficultyLayer.raycastTarget = false;
        difficultyLayer.color = new Color(1, 1, 1, .53f);
        var legend = Place(overlay, "Legend", 9, 9, 356, 28);
        var background = legend.gameObject.AddComponent<Image>();
        background.color = Paper;
        background.raycastTarget = false;
        string[] names = Get(ReliefText.GradeNames).Split('|');
        for (int i = 0; i < gradeSwatches.Length; i++)
        {
            var swatch = Place(legend, "Swatch" + i, 8 + i * 88, 8, 12, 12).gameObject.AddComponent<Image>();
            swatch.raycastTarget = false;
            gradeSwatches[i] = swatch;
            Label(Place(legend, "Grade" + i, 24 + i * 88, 1, 63, 26), names[i], 14, true);
        }
        overlay.gameObject.SetActive(false);
        var input = map.gameObject.AddComponent<EditorReliefMapInput>();
        input.Window = this;
        outline = Fill(map, "Selection", new Color32(164, 216, 248, 61)).rectTransform;
        var frame = new Color32(17, 77, 128, 255);
        for (int side = 0; side < 4; side++)
        {
            bool vertical = side < 2;
            float position = side % 2;
            var border = Fill(outline, "Edge", frame).rectTransform;
            border.anchorMin = vertical ? new Vector2(position, 0) : new Vector2(0, position);
            border.anchorMax = vertical ? new Vector2(position, 1) : new Vector2(1, position);
            border.sizeDelta = vertical ? new Vector2(2, 0) : new Vector2(0, 2);
        }
        outline.gameObject.SetActive(false);
        navigation = Place(map, "Navigation", 0, 0, MapWidth, PreviewMapHeight);
        ButtonAt(navigation, "ZoomIn", "+", 810, 12, 34, 34, () => Zoom(new Vector2(.5f, .5f), .5));
        ButtonAt(navigation, "ZoomOut", "−", 850, 12, 34, 34, () => Zoom(new Vector2(.5f, .5f), 2));
        retry = ButtonAt(map, "Retry", Get(ReliefText.Retry), 371, 228, 154, 38, Retry, primary: true);
        var retryRect = (RectTransform)retry.transform;
        retryRect.anchorMin = retryRect.anchorMax = retryRect.pivot = new Vector2(.5f, .5f);
        retryRect.anchoredPosition = Vector2.zero;
        retry.gameObject.SetActive(false);
        BuildPlaceResults();

        Label(Place(selectionControls, "MapHelp", 22, 110, MapWidth, 25), Get(ReliefText.MapHelp), 15);
        var topographicCredits = Place(selectionControls, "TopographicCredits", 525, WizardFooterTop + 6, 393, 24);
        ButtonAt(topographicCredits, "SearchCredit", "Photon · OSM ↗", 0, 0, 136, 24,
            () => Application.OpenURL("https://photon.komoot.io/"));
        ButtonAt(topographicCredits, "TopoCredit", "© Esri · HERE, Garmin, USGS ↗", 140, 0, 253, 24,
            () => Application.OpenURL("https://www.arcgis.com/home/item.html?id=6e850093c837475e8c23d905ac43b7d0"));
        sizeText = Label(Place(selectionControls, "Dimensions", 22, WizardFooterTop + 6, 490, 24), "", 17);
        openPreview = NavigationButton(selectionControls, "Preview", Get(ReliefText.Next) + "  ›", OpenSelectionPreview, forward: true);
        NavigationButton(selectionControls, "Cancel", Get(ReliefText.Cancel), Close, forward: false);
        var initial = EditorReliefPlugin.EditorPackage(Editor);
        mapSize = MapData.ResolveMapSize(initial.mapSize, initial.regionStyle);
        useAutomaticMapSize = newDraft && !EditorReliefContours.TryReadExtent(initial.description, out _);
        BuildMapSizeChoices();
        contourLevels = HeightMap.NormalizeContourLevels(initial.contourLevels);
        showDifficulty = Option(previewControls, "FallLineDifficulty", ReliefText.FallLineDifficulty, 653, false, 57);
        showDifficulty.onValueChanged.AddListener(_ => redrawPreview = true);
        Label(Place(previewControls, "ContourLabel", 22, 51, 211, 24), Get(ReliefText.ContourCount), 16, true);
        contours = MakeSlider(Place(previewControls, "Contours", 22, 73, 150, 29), 1, HeightMap.MaxContourLevels / 20, contourLevels / 20);
        contourCountValue = Label(Place(previewControls, "ContourCountValue", 180, 73, 43, 29), "", 16, true);
        contours.onValueChanged.AddListener(value =>
        {
            contourLevels = 20 * Mathf.RoundToInt(value);
            ContoursChanged();
        });
        Label(Place(previewControls, "ContourSpacingLabel", 259, 51, 270, 24), Get(ReliefText.ContourSpacing), 16, true);
        contourSpacing = MakeSlider(Place(previewControls, "ContourSpacing", 259, 73, 205, 29), 1, MaxContourSpacing, 1);
        contourValue = Label(Place(previewControls, "ContourInterval", 472, 73, 72, 29), "", 16, true);
        Label(Place(previewControls, "ContourSpacingHelp", 553, 75, 365, 29), Get(ReliefText.ContourSpacingHelp), 14);
        contourSpacing.onValueChanged.AddListener(ChangeContourSpacing);
        var rangeRow = Place(previewControls, "AltitudeRange", 22, PreviewMapTop, MapWidth, AltitudeRowHeight);
        minimumAltitude = AltitudeField(rangeRow, "Minimum", ReliefText.MinimumAltitude, 0);
        maximumAltitude = AltitudeField(rangeRow, "Maximum", ReliefText.MaximumAltitude, 237);
        altitudeSummary = Label(Place(rangeRow, "Span", 476, 0, 295, 32), "", 16, true);
        resetAltitude = ButtonAt(rangeRow, "ResetAltitude", Get(ReliefText.AutoSnowline), 783, 0, 113, 32, () =>
        {
            if (selectedHeights != null) SetAltitude(extractedAltitude);
        });
        var previewFooter = Place(previewControls, "PreviewFooter", 0, WizardFooterTop, 940, WizardFooterHeight);
        ButtonAt(previewFooter, "MapCredit", Get(ReliefText.MapCredit), 763, 6, 155, 24,
            () => Application.OpenURL(EditorReliefContours.AttributionUrl));
        previewSizeText = Label(Place(previewFooter, "Dimensions", 22, 6, 260, 23), "", 15);
        BuildPalettePicker(previewFooter);
        hasCustomSnow = !EditorReliefContours.CanGenerateSnow(initial.description, initial.snowMask);
        automaticSnow = Option(previewFooter, "AutomaticSnow",
            hasCustomSnow ? ReliefText.ReplaceSnow : ReliefText.AutomaticSnow, 22,
            !hasCustomSnow && !EditorReliefContours.SnowDisabled(initial.description));
        snowline = EditorReliefContours.ReadSnowline(initial.description);
        Label(Place(previewFooter, "SnowlineLabel", 22, 129, 160, 31), Get(ReliefText.Snowline), 16, true);
        snowAltitude = MakeSlider(Place(previewFooter, "Snowline", 183, 128, 197, 32), 0, 1, 0);
        snowValue = Label(Place(previewFooter, "SnowlineValue", 386, 129, 90, 31), "", 16, true);
        snowAltitude.onValueChanged.AddListener(value =>
        {
            snowline = value == snowAltitude.minValue ? null : Mathf.RoundToInt(value);
            redrawPreview = true;
        });
        automaticSnow.onValueChanged.AddListener(_ => redrawPreview = true);
        mappedForest = Option(previewFooter, "MappedForest", ReliefText.MappedForest, 304, false);
        Label(Place(previewFooter, "DensityLabel", 482, 129, 171, 31), Get(ReliefText.TreeDensity), 16, true);
        forestDensity = MakeSlider(Place(previewFooter, "Density", 652, 128, 200, 32), 0, 200, 100);
        densityValue = Label(Place(previewFooter, "DensityValue", 862, 129, 56, 31), "100 %", 16, true);
        forestDensity.onValueChanged.AddListener(value =>
        {
            densityValue.text = Mathf.RoundToInt(value) + " %";
            redrawPreview = true;
        });
        mappedForest.onValueChanged.AddListener(_ => { CancelCover(); coverFailed = false; redrawPreview = true; });
        ButtonAt(previewFooter, "ForestCredit", "Sentinel-2 ↗", 780, 96, 138, 24,
            () => Application.OpenURL(EditorReliefForest.Source));
        NavigationButton(previewFooter, "ChangeSelection", "‹  " + Get(ReliefText.Previous), BackToMap, forward: false, footer: true);
        import = NavigationButton(previewFooter, "Import", Get(ReliefText.Next) + "  ›", OpenPois, forward: true, footer: true);
        rotationControls = Place(panel, "RotationControls", 22, WizardFooterTop + 38, 416, 43);
        Label(Place(rotationControls, "Label", 0, 5, 105, 34), Get(ReliefText.Rotation), 17, true);
        rotation = MakeSlider(Place(rotationControls, "Angle", 107, 5, 175, 34), -180, 180, 0);
        rotationValue = Label(Place(rotationControls, "Value", 283, 5, 61, 34), "0°", 17, true);
        rotationValue.alignment = TextAlignmentOptions.MidlineRight;
        resetRotation = ButtonAt(rotationControls, "North", Get(ReliefText.ResetNorth), 348, 5, 68, 34, () => Rotate(0));
        resetRotation.interactable = false;
        Label(Place(rotationControls, "MouseHelp", 0, 41, 416, 20), Get(ReliefText.FreeRotationHelp), 14);
        rotation.onValueChanged.AddListener(value => Rotate(value));
        statusText = Label(Place(panel, "Status", 22, WizardStatusTop, 890, 25), "", 16);
        terrainSpinner = CreateSpinner(panel, "TerrainSpinner", 23, WizardStatusTop + 4);
        previewControls.gameObject.SetActive(false);
        BuildPoiStage();
        var navigationDivider = Fill(panel, "NavigationDivider", Line).rectTransform;
        navigationDivider.anchorMin = navigationDivider.anchorMax = navigationDivider.pivot = new Vector2(0, 1);
        navigationDivider.anchoredPosition = new Vector2(22, -WizardNavigationTop + 8);
        navigationDivider.sizeDelta = new Vector2(MapWidth, 1);
        if (!newDraft && EditorReliefContours.TryReadExtent(initial.description, out var saved))
        {
            selection = saved;
            altitudeExtent = saved;
            selectedAltitude = new ReliefAltitudeRange(initial.minAltitudeMeters, initial.maxAltitudeMeters);
            double width = Math.Max(EditorReliefTiles.MinimumBasemapWidth, saved.Width * 1.2);
            view = ReliefExtent.Centered(saved.Latitude, saved.Longitude, width, MapAspect, saved.Angle);
            rotation.SetValueWithoutNotify((float)saved.Angle);
            rotationValue.text = saved.Angle.ToString("0.#", Culture) + "°";
            resetRotation.interactable = saved.Angle != 0;
        }
        ContoursChanged();
        UpdateCoordinates();
        UpdateSelection();
        SkiLocalization.LocaleChanged += UpdateSizeLabel;
        UpdateSizeLabel();
        PauseEditorInputs();
    }

    private void Update()
    {
        if (closing) return;
        if (Keyboard.current?.escapeKey.wasPressedThisFrame == true)
        {
            if (palettePopup.gameObject.activeSelf) ClosePalettePicker();
            else if (placeResults.gameObject.activeSelf) DismissPlaces();
            else if (placeQuery.isFocused || coordinates.isFocused || minimumAltitude.isFocused || maximumAltitude.isFocused) return;
            else if (reviewStage) BackFromReview();
            else if (poiStage) BackFromPois();
            else if (showingPreview) BackToMap();
            else Close();
            return;
        }
        if (poiStage) return;
        if (!applying && showingPreview && redrawPreview && preview != null) DrawPreview();
        if (refreshAt < 0 || Time.unscaledTime < refreshAt) return;
        refreshAt = -1;
        if (showingPreview) LoadSelection();
        else StartCoroutine(LoadMap(view, revision));
    }

    private IEnumerator LoadMap(ReliefExtent extent, int request) => tiles.ReadTopographic(extent,
        () => closing || request != revision,
        coverage => DrawMap(coverage.BuildAtlas(), coverage.Width, coverage.Height, coverage.Extent),
        _ => RequestFailed(Get(ReliefText.BasemapUnavailable)));

    private void QueueMap()
    {
        if (showingPreview || closing) return;
        revision++;
        refreshAt = Time.unscaledTime + .15f;
        mapReady = false;
        retry.gameObject.SetActive(false);
        SetTerrainStatus(Get(ReliefText.MapLoading), busy: true);
        UpdateCoordinates();
        UpdateSelection();
    }

    private void Retry()
    {
        if (showingPreview && coverFailed) { coverFailed = false; DrawPreview(); return; }
        if (showingPreview) LoadSelection();
        else QueueMap();
    }

    private void RequestFailed(string error)
    {
        SetTerrainStatus(error);
        retry.gameObject.SetActive(true);
    }

    private void DrawMap(Color32[] pixels, int width, int height, ReliefExtent coverage)
    {
        PresentTexture(ref mapTexture, pixels, width, height);
        mapCoverage = coverage;
        mappedViewWidth = view.Width;
        ShowMap(view);
        mapReady = true;
        SetTerrainStatus("");
        UpdateSelection();
    }

    private void PresentTexture(ref Texture2D texture, Color32[] pixels, int width, int height)
    {
        if (texture == null || texture.width != width || texture.height != height)
        {
            if (texture != null) Destroy(texture);
            texture = new Texture2D(width, height, TextureFormat.RGBA32, false) { wrapMode = TextureWrapMode.Clamp };
        }
        texture.SetPixels32(pixels);
        texture.Apply();
        ShowTexture(texture);
    }

    private void ShowTexture(Texture2D texture)
    {
        bool showGrades = texture != null && texture == previewTexture && showingPreview && !poiStage && showDifficulty.isOn;
        difficultyLayer.gameObject.SetActive(showGrades);
        difficultyLayer.ClearProjection();
        image.texture = texture;
        image.ClearProjection();
        image.uvRect = new Rect(0, 0, 1, 1);
        image.color = texture == null ? Pale : Color.white;
    }

    private void ShowMap(ReliefExtent extent)
    {
        ShowTexture(mapTexture);
        if (mapTexture == null) return;
        if (extent.Angle == 0) image.uvRect = mapCoverage.Crop(extent);
        else image.SetProjection(mapCoverage, extent);
    }

    internal void BeginSelectionDrag(Vector2 from)
    {
        dragSelection = selection;
        var point = view.World(from.x, from.y);
        var local = selection.Width > 0 ? selection.Local(point.X, point.Y) : (-1d, -1d);
        moveSelection = HasSelection && local.Item1 >= 0 && local.Item1 <= 1 && local.Item2 >= 0 && local.Item2 <= 1;
    }

    internal void Select(Vector2 from, Vector2 to)
    {
        if (showingPreview || !mapReady) return;
        DiscardPreview();
        if (moveSelection)
        {
            var start = view.World(from.x, from.y);
            var end = view.World(to.x, to.y);
            selection = new ReliefExtent(dragSelection.X + end.X - start.X, dragSelection.Y + end.Y - start.Y,
                dragSelection.Width, dragSelection.Height, dragSelection.Angle);
        }
        else selection = view.Select(from, to);
        UpdateSelection();
    }

    internal void PanPreview(Vector2 from, Vector2 to)
    {
        if (showingPreview || !mapReady) return;
        ShowMap(view.Pan(from, to));
        outline.gameObject.SetActive(false);
    }

    internal void Pan(Vector2 from, Vector2 to)
    {
        if (showingPreview) return;
        view = view.Pan(from, to);
        if (!TryShowCachedView()) QueueMap();
    }

    private bool TryShowCachedView()
    {
        ShowMap(view);
        if (mapTexture == null || mappedViewWidth != view.Width || !mapCoverage.Contains(view.Bounds())) return false;
        revision++;
        refreshAt = -1;
        mapReady = true;
        retry.gameObject.SetActive(false);
        SetTerrainStatus("");
        UpdateCoordinates();
        UpdateSelection();
        return true;
    }

    internal bool BeginMouseRotation()
    {
        if (applying || closing || rotatingWithMouse || (showingPreview ? preview == null : !mapReady)) return false;
        rotatingWithMouse = true;
        rotationChanged = false;
        return true;
    }

    internal void DragRotation(float delta)
    {
        if (rotatingWithMouse) Rotate(view.Angle + delta);
    }

    internal void EndMouseRotation()
    {
        if (!rotatingWithMouse) return;
        rotatingWithMouse = false;
        if (rotationChanged) RefreshRotation();
    }

    private void Rotate(double angle)
    {
        angle %= 360;
        if (angle > 180) angle -= 360;
        if (angle < -180) angle += 360;
        if (applying || Math.Abs(angle - view.Angle) < .0001) return;
        rotation.SetValueWithoutNotify((float)angle);
        rotationValue.text = angle.ToString("0.#", Culture) + "°";
        resetRotation.interactable = angle != 0;
        view = view.WithAngle(angle);
        if (HasFrame) selection = selection.WithAngle(angle);
        DiscardPreview();
        if (!rotatingWithMouse)
        {
            RefreshRotation();
            return;
        }

        rotationChanged = true;
        if (showingPreview)
        {
            SetPreviewReady(false);
            image.SetProjection(renderedPreviewExtent, selection);
            difficultyLayer.SetProjection(renderedPreviewExtent, selection);
        }
        else
        {
            ShowMap(view);
            UpdateCoordinates();
            UpdateSelection();
        }
    }

    private void RefreshRotation()
    {
        if (showingPreview)
        {
            revision++;
            refreshAt = Time.unscaledTime + .2f;
            BeginExtraction(keepPreviewImage: rotationChanged);
        }
        else
        {
            rotationChanged = false;
            if (!TryShowCachedView()) QueueMap();
        }
    }

    private void DiscardPreview()
    {
        CancelCover();
        coverFailed = false;
        selectedHeights = sourceMeters = mapMeters = null;
        preview = null;
    }

    internal void Zoom(Vector2 point, double factor)
    {
        if (showingPreview) return;
        view = view.Zoom(point, factor);
        QueueMap();
    }

    private void CenterOnCoordinates()
    {
        if (showingPreview) return;
        DismissPlaces();
        if (!EditorReliefPlaces.TryCoordinates(coordinates.text, out double latitude, out double longitude))
        {
            SetTerrainStatus(Get(ReliefText.InvalidCoordinates));
            return;
        }
        CenterOn(latitude, longitude);
    }

    private void CenterOn(double latitude, double longitude)
    {
        view = ReliefExtent.Centered(latitude, longitude, DefaultMapWidth / 2, MapAspect, view.Angle);
        selection = default;
        DiscardPreview();
        outline.gameObject.SetActive(false);
        QueueMap();
    }

    private void BuildPlaceResults()
    {
        placeResults = Place(map, "PlaceResults", 0, 0, 460, 42);
        placeResults.gameObject.AddComponent<Image>().color = Paper;
        placeStatus = Label(Place(placeResults, "SearchStatus", 12, 1, 436, 40), "", 15);
        placeStatus.textWrappingMode = TextWrappingModes.Normal;
        searchSpinner = CreateSpinner(placeResults, "SearchSpinner", 12, 13);
        for (int i = 0; i < placeRows.Length; i++)
        {
            int index = i;
            var row = Place(placeResults, "Place" + i, 4, 4 + i * 48, 452, 45);
            var graphic = row.gameObject.AddComponent<Image>();
            graphic.color = Pale;
            var button = row.gameObject.AddComponent<Button>();
            button.targetGraphic = graphic;
            StyleButton(button, false, null);
            button.onClick.AddListener(() => ChoosePlace(index));
            placeRows[i] = button;
            placeNames[i] = Label(Place(row, "Name", 10, 2, 432, 22), "", 16, true);
            placeDetails[i] = Label(Place(row, "Context", 10, 22, 432, 19), "", 13);
        }
        placeResults.gameObject.SetActive(false);
    }

    private void SearchPlaces()
    {
        if (closing || showingPreview || placeRequest != null) return;
        string query = placeQuery.text.Trim();
        if (EditorReliefPlaces.TryCoordinates(query, out double latitude, out double longitude))
        {
            DismissPlaces();
            CenterOn(latitude, longitude);
            return;
        }
        if (query.Length == 0)
        {
            ShowPlaceStatus(ReliefText.NameRequired);
            return;
        }
        var key = (SkiLocalization.CurrentLocaleCode, query);
        if (placeCache.TryGetValue(key, out var cached))
        {
            ShowPlaces(cached);
            return;
        }
        placeRequest = EditorReliefPlaces.Request(query, key.Item1);
        findPlaces.interactable = false;
        ShowPlaceStatus(ReliefText.SearchLoading);
        StartCoroutine(FetchPlaces(placeRequest, key));
    }

    private IEnumerator FetchPlaces(UnityWebRequest request, (string locale, string query) key)
    {
        yield return request.SendWebRequest();
        if (!ReferenceEquals(request, placeRequest)) yield break;
        try
        {
            if (request.result != UnityWebRequest.Result.Success)
            {
                ShowPlaceStatus(ReliefText.SearchUnavailable);
                yield break;
            }
            var results = EditorReliefPlaces.Parse(request.downloadHandler.text);
            if (placeCache.Count >= 32) placeCache.Clear();
            placeCache[key] = results;
            ShowPlaces(results);
        }
        catch (Exception error)
        {
            Debug.LogWarning($"EditorRelief: {error.GetType().Name} while reading place results.");
            ShowPlaceStatus(ReliefText.SearchUnavailable);
        }
        finally
        {
            placeRequest = null;
            findPlaces.interactable = true;
            request.Dispose();
        }
    }

    private void ShowPlaceStatus(ReliefText text)
    {
        places = null;
        foreach (var row in placeRows) row.gameObject.SetActive(false);
        placeResults.sizeDelta = new Vector2(460, 44);
        placeStatus.text = Get(text);
        bool searching = text == ReliefText.SearchLoading;
        searchSpinner.gameObject.SetActive(searching);
        placeStatus.rectTransform.anchoredPosition = new Vector2(searching ? 40 : 12, -1);
        placeStatus.rectTransform.sizeDelta = new Vector2(searching ? 408 : 436, 40);
        placeStatus.gameObject.SetActive(true);
        placeResults.gameObject.SetActive(true);
    }

    private void ShowPlaces(EditorReliefPlaces.Result[] results)
    {
        if (results.Length == 0)
        {
            ShowPlaceStatus(ReliefText.NoPlaces);
            return;
        }
        places = results;
        placeStatus.gameObject.SetActive(false);
        searchSpinner.gameObject.SetActive(false);
        placeResults.sizeDelta = new Vector2(460, 4 + results.Length * 48);
        for (int i = 0; i < placeRows.Length; i++)
        {
            bool visible = i < results.Length;
            placeRows[i].gameObject.SetActive(visible);
            if (!visible) continue;
            placeNames[i].text = results[i].Name;
            placeDetails[i].text = results[i].Context;
        }
        placeResults.gameObject.SetActive(true);
    }

    private void ChoosePlace(int index)
    {
        if (places == null || index >= places.Length) return;
        var place = places[index];
        placeQuery.SetTextWithoutNotify(place.Name);
        DismissPlaces();
        CenterOn(place.Latitude, place.Longitude);
    }

    internal void DismissPlaces()
    {
        var request = placeRequest;
        placeRequest = null;
        if (request != null)
        {
            request.Abort();
            request.Dispose();
        }
        if (findPlaces != null) findPlaces.interactable = true;
        if (placeResults != null) placeResults.gameObject.SetActive(false);
        places = null;
    }

    private void UpdateCoordinates() => coordinates.SetTextWithoutNotify(
        FormattableString.Invariant($"{view.Latitude:F4} {view.Longitude:F4}"));

    private bool HasFrame => selection.Width > 0 && selection.Height > 0;
    private bool HasSelection => HasFrame
        && selection.WidthMeters >= 50 && selection.HeightMeters >= 50;
    private TMP_InputField AltitudeField(Transform row, string name, ReliefText label, float x)
    {
        Label(Place(row, name + "Label", x, 0, 139, 32), Get(label), 16, true);
        var field = InputField(Place(row, name, x + 143, 0, 84, 32), "", 5, null);
        field.contentType = TMP_InputField.ContentType.IntegerNumber;
        field.onEndEdit.AddListener(_ => CommitAltitude());
        return field;
    }

    private bool TryAltitude(out ReliefAltitudeRange range)
    {
        range = default;
        if (!int.TryParse(minimumAltitude.text, out int min) || !int.TryParse(maximumAltitude.text, out int max)
            || min < 0 || max > 10000 || min >= max) return false;
        range = new ReliefAltitudeRange(min, max);
        return true;
    }

    private void CommitAltitude()
    {
        if (selectedHeights == null || closing || !showingPreview || poiStage) return;
        if (TryAltitude(out var range))
        {
            SetAltitude(range);
            return;
        }
        altitudeSummary.text = Get(ReliefText.InvalidBounds);
        import.interactable = false;
    }

    private void ChangeContourSpacing(float metres)
    {
        if (selectedHeights == null) return;
        int span = Mathf.RoundToInt(metres) * contourLevels;
        int minimum = Mathf.Clamp(Mathf.RoundToInt(altitudeCenter - span * .5f), 0, MapData.MaxAllowedAltitudeMeters - span);
        SetAltitude(new ReliefAltitudeRange(minimum, minimum + span), preserveCenter: true);
    }

    private void SetAltitude(ReliefAltitudeRange range, bool preserveCenter = false)
    {
        if (!preserveCenter) altitudeCenter = (range.Minimum + range.Maximum) * .5f;
        selectedAltitude = range;
        altitudeExtent = selection;
        minimumAltitude.SetTextWithoutNotify(range.Minimum.ToString("0", Culture));
        maximumAltitude.SetTextWithoutNotify(range.Maximum.ToString("0", Culture));
        altitudeSummary.text = Format(ReliefText.ElevationSpan, range.Span);
        mapMeters = Array.ConvertAll(selectedHeights, h => Mathf.Lerp(range.Minimum, range.Maximum, h));
        int lowest = (int)range.Minimum, highest = (int)range.Maximum;
        if (snowline.HasValue) snowline = Mathf.Clamp(snowline.Value, lowest, highest);
        // Changing either slider bound can itself fire onValueChanged. Restore the requested threshold afterwards.
        int? threshold = snowline;
        snowAltitude.minValue = lowest - 1;
        snowAltitude.maxValue = highest;
        snowline = threshold;
        snowAltitude.SetValueWithoutNotify(threshold ?? lowest - 1);
        ContoursChanged();
    }

    private void UpdateSelection()
    {
        var frame = view.Crop(selection);
        bool visible = HasFrame && frame.Overlaps(new Rect(0, 0, 1, 1));
        outline.gameObject.SetActive(!showingPreview && mapTexture != null && visible);
        if (visible)
        {
            outline.anchorMin = Vector2.Max(Vector2.zero, frame.min);
            outline.anchorMax = Vector2.Min(Vector2.one, frame.max);
            outline.offsetMin = outline.offsetMax = Vector2.zero;
        }
        sizeText.text = selection.Width > 0 && !HasSelection ? Get(ReliefText.AreaTooSmall)
            : HasSelection ? string.Format(Culture, "{0:0.##} × {1:0.##} km",
                selection.WidthMeters / 1000, selection.HeightMeters / 1000) : "";
        previewSizeText.text = sizeText.text;
        UpdateMapSizeRecommendation();
        openPreview.interactable = HasSelection && visible && mapReady && !rotatingWithMouse;
    }

    private void OpenSelectionPreview()
    {
        if (showingPreview || !openPreview.interactable) return;
        SetStage(true);
        UpdateSelection();
        if (selectedHeights == null) LoadSelection();
        else DrawPreview();
    }

    private void LoadSelection()
    {
        refreshAt = -1;
        int request = ++revision;
        BeginExtraction(keepPreviewImage: rotationChanged);
        StartCoroutine(tiles.Read(selection, ReliefMath.NativeSize, ReliefMath.NativeSize,
            () => closing || request != revision, PrepareSelectionPreview, RequestFailed));
    }

    private void BeginExtraction(bool keepPreviewImage)
    {
        retry.gameObject.SetActive(false);
        SetPreviewReady(false);
        if (!keepPreviewImage) ShowTexture(null);
        SetTerrainStatus(Get(ReliefText.Extracting), busy: true);
    }

    private void PrepareSelectionPreview(float[] meters)
    {
        try
        {
            if (meters.Max() - meters.Min() < 1) throw new ReliefImportException(ReliefText.FlatArea);
            meters = ReliefMath.SmoothElevations(meters);
            float min = meters.Min(), max = meters.Max();
            sourceMeters = meters;
            int nativeMin = Mathf.Clamp(Mathf.FloorToInt(min), 0, 9999);
            int nativeMax = Mathf.Clamp(Mathf.CeilToInt(max), nativeMin + 1, 10000);
            extractedAltitude = new ReliefAltitudeRange(nativeMin, nativeMax);
            selectedHeights = Array.ConvertAll(meters, z => Mathf.InverseLerp(nativeMin, nativeMax, z));
            preview ??= new EditorReliefPreview();
            SetAltitude(altitudeExtent.Equals(selection) && selectedAltitude.IsValid && selectedAltitude.Minimum >= 0
                && selectedAltitude.Maximum <= 10000 ? selectedAltitude : extractedAltitude);
            SelectPalette(selectedRegion ?? palettes.First());
            DrawPreview();
        }
        catch (ReliefImportException error)
        {
            SetTerrainStatus(error.Message);
        }
    }

    private int MaxContourSpacing => MapData.MaxAllowedAltitudeMeters / contourLevels;

    private void ContoursChanged()
    {
        contourCountValue.text = contourLevels.ToString(Culture);
        if (selectedHeights != null)
        {
            float spacing = selectedAltitude.Span / contourLevels;
            // Updating the slider bounds must not edit a range restored from the draft or entered by hand.
            if (contourSpacing.maxValue != MaxContourSpacing)
            {
                contourSpacing.SetValueWithoutNotify(contourSpacing.minValue);
                contourSpacing.maxValue = MaxContourSpacing;
            }
            contourSpacing.SetValueWithoutNotify(Mathf.RoundToInt(spacing));
            contourValue.text = Format(ReliefText.SpacingMetres, spacing);
        }
        redrawPreview = true;
    }

    private void DrawPreview()
    {
        var pixels = preview.Draw(selectedHeights, selectedRegion.terrainPalette, contourLevels);
        if (usingSavedTerrain) previewSnow = EditorReliefPlugin.EditorPackage(Editor).snowMask;
        else UpdateSnowPreview();
        EditorReliefSnow.Draw(pixels, previewSnow);
        bool needsCover = mappedForest.isOn && (mappedCover == null || !selection.Equals(coverExtent));
        if (needsCover && coverRequest == null && !coverFailed) StartCoroutine(LoadForestPreview(selection));
        var source = mappedForest.isOn ? (needsCover ? null : mappedCover) : EditorReliefPlugin.EditorPackage(Editor).forestDensityMask;
        previewForest = EditorReliefForest.Adjust(source, Mathf.RoundToInt(forestDensity.value));
        EditorReliefForest.Draw(pixels, previewForest, selectedRegion.style, mapSize);
        if (!poiStage && showDifficulty.isOn)
        {
            difficultyLayer.texture = difficulty.Draw(selectedHeights, MapData.WorldSizeFor(mapSize, selectedRegion.style), contourLevels);
            for (int i = 0; i < gradeSwatches.Length; i++)
                gradeSwatches[i].color = SkiSlopeColors.Alpine(EditorReliefDifficulty.Grades[i]);
        }
        PresentTexture(ref previewTexture, pixels, EditorReliefPreview.Width, EditorReliefPreview.Height);
        renderedPreviewExtent = selection;
        rotationChanged = false;
        redrawPreview = false;
        SetPreviewReady(true);
        forestDensity.interactable = source != null && source.Any(cell => cell != ForestDensityLevel.None);
        import.interactable = !needsCover && TryAltitude(out _);
        retry.gameObject.SetActive(needsCover && coverFailed);
        SetTerrainStatus(needsCover ? Get(coverFailed ? ReliefText.ForestUnavailable : ReliefText.ForestLoading)
            : Format(ReliefText.SnowCoverage, previewSnow == null || previewSnow.Length == 0 ? 0 : Mathf.RoundToInt(100f * previewSnow.Count(cell => cell) / previewSnow.Length)), needsCover && !coverFailed);
    }

    private void UpdateSnowPreview()
    {
        var package = EditorReliefPlugin.EditorPackage(Editor);
        snowValue.text = PreserveSnow ? Get(ReliefText.AuthoredSnow)
            : snowline.HasValue ? Format(ReliefText.ContourValue, snowline.Value) : Get(ReliefText.AutoSnowline);
        if (PreserveSnow) previewSnow = package.snowMask;
        else if (!automaticSnow.isOn) previewSnow = null;
        else if (snowline.HasValue) previewSnow = EditorReliefSnow.AtAltitude(mapMeters, snowline.Value);
        else
        {
            if (automaticHeights != selectedHeights || automaticRegion != selectedRegion || automaticMapSize != mapSize)
            {
                automaticMask = EditorReliefSnow.Bake(selectedHeights, selectedRegion, mapSize);
                automaticMapSize = mapSize;
                automaticHeights = selectedHeights;
                automaticRegion = selectedRegion;
            }
            previewSnow = automaticMask;
        }
    }

    private IEnumerator LoadForestPreview(ReliefExtent extent)
    {
        using var request = EditorReliefForest.Request(extent);
        coverRequest = request;
        yield return request.SendWebRequest();
        if (request != coverRequest || closing) yield break;
        coverRequest = null;
        try
        {
            if (request.result != UnityWebRequest.Result.Success) throw new ReliefImportException(ReliefText.ForestUnavailable);
            mappedCover = EditorReliefForest.Read(request.downloadHandler.data, extent, EditorReliefPlugin.EditorPackage(Editor).forestDensityMask);
            coverExtent = extent;
        }
        catch (Exception error)
        {
            Debug.LogWarning("EditorRelief forest: " + error.Message);
            coverFailed = true;
        }
        redrawPreview = true;
    }

    private void CancelCover()
    {
        coverRequest?.Abort();
        coverRequest = null;
    }

    private void SetPreviewReady(bool ready)
    {
        automaticSnow.interactable = ready;
        snowAltitude.interactable = ready && automaticSnow.isOn;
        mappedForest.interactable = ready;
        forestDensity.interactable = ready;
        sizeButton.interactable = ready;
        automaticSizeButton.interactable = ready && HasSelection && !useAutomaticMapSize;
        showDifficulty.interactable = ready;
        contours.interactable = contourSpacing.interactable = ready;
        minimumAltitude.interactable = maximumAltitude.interactable = resetAltitude.interactable = ready;
        import.interactable = ready;
        paletteButton.interactable = ready;
    }

    private void BuildPalettePicker(RectTransform footer)
    {
        palettes = WorkshopLevelLibrary.RegisteredRegions().Where(region => region != null && region.terrainPalette != null).ToArray();
        var package = EditorReliefPlugin.EditorPackage(Editor);
        selectedRegion = palettes.FirstOrDefault(region => region.style == package.regionStyle && region.terrainPalette.name == package.paletteKey);
        Label(Place(footer, "PaletteLabel", 294, 6, 183, 24), Get(ReliefText.Palette), 15, true);
        paletteButton = ButtonAt(footer, "Palette", "", 478, 6, 274, 24, OpenPalettePicker);
        var caption = paletteButton.GetComponentInChildren<TextMeshProUGUI>();
        caption.rectTransform.offsetMax = new Vector2(-24, 0);
        for (int side = 0; side < 2; side++)
        {
            var stroke = Place(paletteButton.transform, "Chevron", 258 + side * 5, 12, 8, 1.5f);
            stroke.pivot = new Vector2(.5f, .5f);
            stroke.localRotation = Quaternion.Euler(0, 0, side == 0 ? -45 : 45);
            var graphic = stroke.gameObject.AddComponent<Image>();
            graphic.color = Blue;
            graphic.raycastTarget = false;
        }

        palettePopup = Fill(transform, "PalettePicker", new Color32(12, 35, 64, 135), true).rectTransform;
        Stretch(palettePopup, Vector2.zero, Vector2.zero);
        var dismiss = palettePopup.gameObject.AddComponent<Button>();
        dismiss.navigation = new Navigation { mode = Navigation.Mode.None };
        dismiss.onClick.AddListener(ClosePalettePicker);
        const int columns = 3, rowHeight = 40, width = 820;
        var options = Fill(palettePopup, "PaletteOptions", Paper, true).rectTransform;
        options.anchorMin = options.anchorMax = options.pivot = new Vector2(.5f, .5f);
        options.sizeDelta = new Vector2(width, 24 + (palettes.Length + columns - 1) / columns * rowHeight);
        for (int i = 0; i < palettes.Length; i++)
        {
            var region = palettes[i];
            var option = ButtonAt(options, "PaletteOption_" + i, PaletteName(region),
                12 + i % columns * 268, 12 + i / columns * rowHeight, 260, 34, () =>
                {
                    SelectPalette(region);
                    ClosePalettePicker();
                });
            var label = option.GetComponentInChildren<TextMeshProUGUI>();
            label.alignment = TextAlignmentOptions.MidlineLeft;
            label.rectTransform.offsetMin = new Vector2(9, 0);
            label.rectTransform.offsetMax = new Vector2(-64, 0);
            for (int band = 0; band < 4; band++)
            {
                var swatch = Place(option.transform, "Swatch", 198 + band * 13, 8, 13, 18).gameObject.AddComponent<Image>();
                swatch.color = TerrainPalette.GetTerrainColor(region.terrainPalette, band / 3f);
                swatch.raycastTarget = false;
            }
        }
        palettePopup.gameObject.SetActive(false);
    }

    private static string PaletteName(MountainRegion region) => string.IsNullOrWhiteSpace(region.regionName)
        ? region.style.ToString() : region.regionName;

    private void SelectPalette(MountainRegion region)
    {
        redrawPreview |= selectedRegion?.terrainPalette != region.terrainPalette;
        selectedRegion = region;
        paletteButton.GetComponentInChildren<TextMeshProUGUI>().text = PaletteName(region);
    }

    private void OpenPalettePicker()
    {
        panelInputs.interactable = false;
        palettePopup.gameObject.SetActive(true);
        var options = palettePopup.GetChild(0);
        EventSystem.current?.SetSelectedGameObject(options.GetChild(Array.IndexOf(palettes, selectedRegion)).gameObject);
    }

    private void ClosePalettePicker()
    {
        palettePopup.gameObject.SetActive(false);
        panelInputs.interactable = true;
        EventSystem.current?.SetSelectedGameObject(paletteButton.gameObject);
    }

    private void BackToMap()
    {
        if (applying) return;
        CancelCover();
        coverFailed = false;
        rotatingWithMouse = rotationChanged = false;
        ++revision;
        refreshAt = -1;
        retry.gameObject.SetActive(false);
        SetStage(false);
        if (!TryShowCachedView()) QueueMap();
        EventSystem.current?.SetSelectedGameObject(openPreview.gameObject);
    }

    private void SetStage(bool previewStage)
    {
        showingPreview = previewStage;
        if (!previewStage) difficultyLayer.gameObject.SetActive(false);
        heading.text = Get(previewStage ? ReliefText.PreviewTitle : ReliefText.SelectTitle);
        DismissPlaces();
        selectionControls.gameObject.SetActive(!previewStage);
        navigation.gameObject.SetActive(!previewStage);
        previewControls.gameObject.SetActive(previewStage);
        EventSystem.current?.SetSelectedGameObject(null);
    }

    private void ApplySelection()
    {
        if (applying || !reviewStage || selectedHeights == null) return;
        CancelPoiRequest();
        applying = true;
        UpdatePoiButtons();
        rotation.interactable = resetRotation.interactable = false;
        SetPreviewReady(false);
        SetTerrainStatus(Get(ReliefText.Importing), busy: true);
        StartCoroutine(ApplyAfterFeedback());
    }

    private IEnumerator ApplyAfterFeedback()
    {
        yield return null;
        yield return null;
        try
        {
            var forest = mappedForest.isOn || forestDensity.value != 100 ? previewForest : null;
            if (usingSavedTerrain) EditorReliefPlugin.ApplyPoints(Editor, stagedPois, hasOsmAdditions, sceneryAdditions);
            else apply(selectedHeights, selectedRegion, selectedAltitude, selection, mapSize, contourLevels, previewSnow, PreserveSnow,
                automaticSnow.isOn ? snowline : null, forest, mappedForest.isOn, stagedPois, hasOsmAdditions, sceneryAdditions);
            applying = false;
            Close();
        }
        catch (Exception error)
        {
            Debug.LogException(error);
            var cause = error.InnerException ?? error;
            applying = false;
            UpdatePoiButtons();
            SetPreviewReady(true);
            rotation.interactable = true;
            resetRotation.interactable = view.Angle != 0;
            SetTerrainStatus(cause is ReliefImportException ? cause.Message : Get(ReliefText.ImportFailed));
        }
    }

    private void SetTerrainStatus(string message, bool busy = false)
    {
        float top = WizardStatusTop;
        terrainSpinner.anchoredPosition = new Vector2(23, -top - 4);
        terrainSpinner.gameObject.SetActive(busy);
        statusText.rectTransform.anchoredPosition = new Vector2(busy ? 51 : 22, -top);
        float right = 912;
        statusText.rectTransform.sizeDelta = new Vector2(right - (busy ? 51 : 22), 25);
        statusText.text = message;
    }

    private static RectTransform CreateSpinner(Transform parent, string name, float x, float top)
    {
        var rect = Place(parent, name, x, top, 18, 18);
        var icon = rect.gameObject.AddComponent<Image>();
        icon.color = Blue;
        icon.raycastTarget = false;
        ButtonLoadingSpinner.Show(icon);
        rect.gameObject.SetActive(false);
        return rect;
    }

    private void Close()
    {
        if (applying) return;
        closing = true;
        Destroy(gameObject);
    }

    private void OnDestroy()
    {
        closing = true;
        SkiLocalization.LocaleChanged -= UpdateSizeLabel;
        RestoreEditorInputs();
        DismissPlaces();
        CancelCover();
        CancelSceneryRequest();
        CancelPoiRequest();
        if (poiTexture != null) Destroy(poiTexture);
        tiles.Dispose();
        difficulty.Dispose();
        if (mapTexture != null) Destroy(mapTexture);
        if (previewTexture != null) Destroy(previewTexture);
        if (Current == this) Current = null;
    }

    private TMP_InputField InputField(RectTransform rect, string placeholder, int maxLength, Action submit)
    {
        rect.gameObject.AddComponent<Image>().color = Color.white;
        var viewport = Rect("TextViewport", rect);
        Stretch(viewport, new Vector2(8, 0), new Vector2(-8, 0));
        viewport.gameObject.AddComponent<RectMask2D>();
        var text = Label(Rect("Value", viewport), "", 16);
        Stretch(text.rectTransform, Vector2.zero, Vector2.zero);
        text.enableAutoSizing = false;
        text.overflowMode = TextOverflowModes.Overflow;
        var hint = Label(Rect("Placeholder", viewport), placeholder, 16);
        Stretch(hint.rectTransform, Vector2.zero, Vector2.zero);
        hint.color = new Color32(71, 89, 112, 255);
        var field = rect.gameObject.AddComponent<TMP_InputField>();
        field.textViewport = viewport;
        field.textComponent = text;
        field.placeholder = hint;
        field.characterLimit = maxLength;
        if (submit != null) field.onSubmit.AddListener(_ => submit());
        return field;
    }

    private Slider MakeSlider(RectTransform rect, int minimum, int maximum, int value)
    {
        var track = Fill(rect, "Track", Line).rectTransform;
        track.anchorMin = new Vector2(0, .5f);
        track.anchorMax = new Vector2(1, .5f);
        track.sizeDelta = new Vector2(-20, 5);
        var progress = Fill(track, "Progress", Blue).rectTransform;
        Stretch(progress, Vector2.zero, Vector2.zero);
        var handleArea = Rect("HandleArea", rect);
        Stretch(handleArea, new Vector2(10, 0), new Vector2(-10, 0));
        var handle = Fill(handleArea, "Handle", Blue, true);
        handle.rectTransform.sizeDelta = new Vector2(18, -12);
        var slider = rect.gameObject.AddComponent<Slider>();
        slider.fillRect = progress;
        slider.handleRect = handle.rectTransform;
        slider.targetGraphic = handle;
        slider.minValue = minimum;
        slider.maxValue = maximum;
        slider.wholeNumbers = true;
        slider.value = value;
        var hit = rect.gameObject.AddComponent<Image>();
        hit.color = Color.clear;
        return slider;
    }

    private Toggle Option(Transform footer, string name, ReliefText title, float x, bool initial, float top = 96)
    {
        var rect = Place(footer, name, x, top, 265, 25);
        var hit = rect.gameObject.AddComponent<Image>();
        hit.color = Paper;
        var box = Place(rect, "Box", 0, 3, 19, 19).gameObject.AddComponent<Image>();
        box.color = Line;
        var mark = Fill(box.transform, "Selected", Blue);
        Stretch(mark.rectTransform, new Vector2(4, 4), new Vector2(-4, -4));
        Label(Place(rect, "Label", 27, 0, 237, 25), Get(title), 16, true);
        var toggle = rect.gameObject.AddComponent<Toggle>();
        toggle.targetGraphic = box;
        toggle.graphic = mark;
        toggle.isOn = initial;
        return toggle;
    }

    private Button ButtonAt(Transform parent, string name, string title, float x, float top, float width, float height,
        Action click, bool primary = false)
    {
        var rect = Place(parent, name, x, top, width, height);
        var graphic = rect.gameObject.AddComponent<Image>();
        graphic.color = primary ? Blue : Pale;
        var button = rect.gameObject.AddComponent<Button>();
        button.targetGraphic = graphic;
        button.onClick.AddListener(() => click());
        var label = Label(Rect("Label", rect), title, height <= 25 ? 17 : 22, true);
        Stretch(label.rectTransform, new Vector2(6, 0), new Vector2(-6, 0));
        label.alignment = TextAlignmentOptions.Center;
        label.color = primary ? Paper : Blue;
        StyleButton(button, primary, label);
        return button;
    }

    private void StyleButton(Button button, bool primary, TextMeshProUGUI label)
    {
        var template = primary ? nativePrimary : nativeSecondary;
        if (template == null || template.targetGraphic is not Image source) return;
        var image = (Image)button.targetGraphic;
        image.sprite = source.sprite;
        image.type = source.type;
        image.pixelsPerUnitMultiplier = source.pixelsPerUnitMultiplier;
        image.material = source.material;
        image.color = source.color;
        button.colors = template.colors;
        button.spriteState = template.spriteState;
        button.transition = template.transition;
        if (label == null) return;
        var caption = template.GetComponentInChildren<TextMeshProUGUI>(true);
        if (caption == null) return;
        label.font = caption.font;
        label.fontSharedMaterial = caption.fontSharedMaterial;
        label.fontStyle = caption.fontStyle;
        label.color = caption.color;
    }

    private TextMeshProUGUI Label(RectTransform rect, string text, int size, bool bold = false)
    {
        var label = rect.gameObject.AddComponent<TextMeshProUGUI>();
        if (font != null) label.font = font;
        label.text = text;
        label.fontSize = size;
        label.enableAutoSizing = true;
        label.fontSizeMin = Mathf.Max(11, size - 5);
        label.fontSizeMax = size;
        label.color = Blue;
        label.fontStyle = bold ? FontStyles.Bold : FontStyles.Normal;
        label.alignment = TextAlignmentOptions.MidlineLeft;
        label.textWrappingMode = TextWrappingModes.NoWrap;
        label.overflowMode = TextOverflowModes.Ellipsis;
        label.richText = false;
        label.raycastTarget = false;
        return label;
    }

    private static Image Fill(Transform parent, string name, Color color, bool hit = false)
    {
        var image = Rect(name, parent).gameObject.AddComponent<Image>();
        image.color = color;
        image.raycastTarget = hit;
        return image;
    }

    private static RectTransform Rect(string name, Transform parent)
    {
        var rect = new GameObject(name, typeof(RectTransform)).GetComponent<RectTransform>();
        rect.SetParent(parent, false);
        return rect;
    }

    private static RectTransform Place(Transform parent, string name, float x, float top, float width, float height)
    {
        var rect = Rect(name, parent);
        rect.anchorMin = rect.anchorMax = rect.pivot = new Vector2(0, 1);
        rect.anchoredPosition = new Vector2(x, -top);
        rect.sizeDelta = new Vector2(width, height);
        return rect;
    }

    private static void Stretch(RectTransform rect, Vector2 min, Vector2 max)
    {
        rect.anchorMin = Vector2.zero;
        rect.anchorMax = Vector2.one;
        rect.offsetMin = min;
        rect.offsetMax = max;
    }
}

// Rotate the sampled geography inside the fixed viewport, leaving controls and pointer coordinates in screen space.
internal sealed class EditorReliefMapImage : RawImage
{
    private Vector2 origin, east, north;
    private bool projected;
    private readonly List<UIVertex> polygon = new(8);
    private readonly List<UIVertex> clipped = new(8);

    internal void SetProjection(ReliefExtent coverage, ReliefExtent extent)
    {
        origin = Uv(0, 1);
        east = Uv(1, 1) - origin;
        north = Uv(0, 0) - origin;
        projected = true;
        SetVerticesDirty();

        Vector2 Uv(double u, double v)
        {
            var (x, y) = extent.World(u, v);
            var (tileU, tileV) = coverage.Local(x, y);
            return new Vector2((float)tileU, (float)(1 - tileV));
        }
    }

    internal void ClearProjection()
    {
        if (!projected) return;
        projected = false;
        SetVerticesDirty();
    }

    protected override void OnPopulateMesh(VertexHelper vertices)
    {
        base.OnPopulateMesh(vertices);
        if (!projected) return;
        var bounds = GetPixelAdjustedRect();
        var vertex = default(UIVertex);
        polygon.Clear();
        for (int i = 0; i < vertices.currentVertCount; i++)
        {
            vertices.PopulateUIVertex(ref vertex, i);
            float u = (vertex.position.x - bounds.xMin) / bounds.width;
            float v = (vertex.position.y - bounds.yMin) / bounds.height;
            vertex.uv0 = origin + u * east + v * north;
            polygon.Add(vertex);
        }
        // Clip to the loaded pixels during a drag so the outer edges do not stretch.
        ClipProjection(0, 0, keepAbove: true);
        ClipProjection(0, 1, keepAbove: false);
        ClipProjection(1, 0, keepAbove: true);
        ClipProjection(1, 1, keepAbove: false);
        vertices.Clear();
        foreach (var point in polygon) vertices.AddVert(point);
        for (int i = 1; i + 1 < polygon.Count; i++) vertices.AddTriangle(0, i, i + 1);
    }

    private void ClipProjection(int axis, float edge, bool keepAbove)
    {
        if (polygon.Count == 0) return;
        clipped.Clear();
        var from = polygon[polygon.Count - 1];
        bool fromInside = keepAbove ? from.uv0[axis] >= edge : from.uv0[axis] <= edge;
        foreach (var to in polygon)
        {
            bool toInside = keepAbove ? to.uv0[axis] >= edge : to.uv0[axis] <= edge;
            if (fromInside != toInside)
            {
                float t = (edge - from.uv0[axis]) / (to.uv0[axis] - from.uv0[axis]);
                var point = from;
                point.position = Vector3.LerpUnclamped(from.position, to.position, t);
                point.uv0 = Vector4.LerpUnclamped(from.uv0, to.uv0, t);
                clipped.Add(point);
            }
            if (toInside) clipped.Add(to);
            from = to;
            fromInside = toInside;
        }
        polygon.Clear();
        polygon.AddRange(clipped);
    }
}

internal sealed class EditorReliefMapInput : MonoBehaviour, IPointerDownHandler, IBeginDragHandler, IDragHandler, IEndDragHandler, IScrollHandler
{
    internal EditorReliefWindow Window { private get; set; }
    private Vector2 from;
    private bool rotateGesture;
    private float? previousAngle;

    public void OnPointerDown(PointerEventData data) => Window.DismissPlaces();

    public void OnBeginDrag(PointerEventData data)
    {
        rotateGesture = data.button == PointerEventData.InputButton.Left && Keyboard.current?.altKey.isPressed == true;
        if (rotateGesture)
        {
            previousAngle = Window.BeginMouseRotation() ? PointerAngle(data.pressPosition, data.pressEventCamera) : null;
            return;
        }
        from = Point(data.pressPosition, data.pressEventCamera);
        if (data.button == PointerEventData.InputButton.Left) Window.BeginSelectionDrag(from);
    }

    public void OnDrag(PointerEventData data)
    {
        if (rotateGesture)
        {
            float? angle = PointerAngle(data.position, data.pressEventCamera);
            if (angle.HasValue && previousAngle.HasValue)
                Window.DragRotation(Mathf.DeltaAngle(previousAngle.Value, angle.Value));
            previousAngle = angle;
            return;
        }
        var to = Point(data.position, data.pressEventCamera);
        if (data.button == PointerEventData.InputButton.Left) Window.Select(from, to);
        if (data.button == PointerEventData.InputButton.Right) Window.PanPreview(from, to);
    }

    public void OnEndDrag(PointerEventData data)
    {
        if (rotateGesture)
        {
            OnDrag(data);
            Window.EndMouseRotation();
            rotateGesture = false;
            return;
        }
        var to = Point(data.position, data.pressEventCamera);
        if (data.button == PointerEventData.InputButton.Left) Window.Select(from, to);
        if (data.button == PointerEventData.InputButton.Right) Window.Pan(from, to);
    }

    public void OnScroll(PointerEventData data)
    {
        if (!rotateGesture && data.scrollDelta.y != 0)
            Window.Zoom(Point(data.position, data.enterEventCamera), data.scrollDelta.y > 0 ? .5 : 2);
    }

    private float? PointerAngle(Vector2 screen, Camera camera)
    {
        var rect = (RectTransform)transform;
        if (!RectTransformUtility.ScreenPointToLocalPointInRectangle(rect, screen, camera, out Vector2 local)) return null;
        var fromPivot = local - rect.rect.center;
        return fromPivot.sqrMagnitude >= 144 ? Mathf.Atan2(fromPivot.y, fromPivot.x) * Mathf.Rad2Deg : null;
    }

    private Vector2 Point(Vector2 screen, Camera camera)
    {
        var rect = (RectTransform)transform;
        RectTransformUtility.ScreenPointToLocalPointInRectangle(rect, screen, camera, out Vector2 local);
        return new Vector2(Mathf.Clamp01((local.x - rect.rect.xMin) / rect.rect.width),
            Mathf.Clamp01((rect.rect.yMax - local.y) / rect.rect.height));
    }
}
