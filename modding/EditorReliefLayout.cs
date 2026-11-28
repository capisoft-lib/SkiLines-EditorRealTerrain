using System;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;

namespace SkiLinesModding;

internal sealed partial class EditorReliefWindow
{
    private CanvasGroup editorInputs;
    private bool addedEditorInputs, editorWasInteractable;
    private GameObject previousFocus;

    private void PauseEditorInputs()
    {
        previousFocus = EventSystem.current?.currentSelectedGameObject;
        editorInputs = Editor.GetComponent<CanvasGroup>();
        addedEditorInputs = editorInputs == null;
        if (addedEditorInputs) editorInputs = Editor.gameObject.AddComponent<CanvasGroup>();
        editorWasInteractable = editorInputs.interactable;
        editorInputs.interactable = false;
        EventSystem.current?.SetSelectedGameObject(placeQuery.gameObject);
    }

    private void RestoreEditorInputs()
    {
        if (editorInputs != null)
        {
            editorInputs.interactable = editorWasInteractable;
            if (addedEditorInputs) Destroy(editorInputs);
        }
        var events = EventSystem.current;
        if (events == null) return;
        var selected = events.currentSelectedGameObject;
        if (selected != null && !selected.transform.IsChildOf(transform)) return;
        events.SetSelectedGameObject(previousFocus != null && previousFocus.activeInHierarchy ? previousFocus : null);
    }

    private Button NavigationButton(Transform parent, string name, string title, Action click, bool forward, bool footer = false)
    {
        return ButtonAt(parent, name, title,
            forward ? 628 : 22, WizardNavigationTop - (footer ? WizardFooterTop : 0), 290, 46,
            click, primary: forward);
    }
}
