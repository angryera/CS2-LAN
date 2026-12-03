using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;

/// <summary>Keeps keyboard selected controls visible inside a settings list.</summary>
[DisallowMultipleComponent]
public sealed class Cs2ScrollSelectionFollower : MonoBehaviour
{
    private ScrollRect scroll;
    private GameObject lastSelection;

    public void Initialize(ScrollRect owner)
    {
        scroll = owner;
    }

    private void LateUpdate()
    {
        if (scroll == null || scroll.content == null || scroll.viewport == null ||
            EventSystem.current == null)
            return;

        GameObject selected = EventSystem.current.currentSelectedGameObject;
        if (selected == lastSelection) return;
        lastSelection = selected;
        if (selected == null || !selected.transform.IsChildOf(scroll.content))
            return;

        RectTransform target = selected.GetComponent<RectTransform>();
        if (target == null) return;
        Canvas.ForceUpdateCanvases();

        Bounds bounds = RectTransformUtility.CalculateRelativeRectTransformBounds(
            scroll.viewport, target);
        Rect visible = scroll.viewport.rect;
        const float margin = 8f;
        float displacement = 0f;
        if (bounds.min.y < visible.yMin + margin)
            displacement = visible.yMin + margin - bounds.min.y;
        else if (bounds.max.y > visible.yMax - margin)
            displacement = visible.yMax - margin - bounds.max.y;

        float scrollable = scroll.content.rect.height - scroll.viewport.rect.height;
        if (Mathf.Abs(displacement) < 0.5f || scrollable <= 0f) return;
        scroll.StopMovement();
        scroll.verticalNormalizedPosition = Mathf.Clamp01(
            scroll.verticalNormalizedPosition - displacement / scrollable);
    }
}
