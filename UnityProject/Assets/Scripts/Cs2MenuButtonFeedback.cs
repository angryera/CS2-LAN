using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;

/// <summary>Visual and audio feedback independent of a menu button's action.</summary>
[DisallowMultipleComponent]
[RequireComponent(typeof(Button))]
public sealed class Cs2MenuButtonFeedback : MonoBehaviour, IPointerEnterHandler, IPointerExitHandler,
    IPointerDownHandler, IPointerUpHandler, ISelectHandler, IDeselectHandler, ISubmitHandler
{
    public Text Label;
    public Image FocusAccent;
    public AudioSource Audio;
    public AudioClip PressSound;

    private Button button;
    private Image frame;
    private Vector2 labelPosition;
    private Color frameColor;
    private Color labelColor;
    private bool hovered;
    private bool selected;
    private bool pressed;

    public float HighlightAmount { get; private set; }
    public float PressAmount { get; private set; }
    public bool IsHighlighted => hovered || selected;

    private void Awake()
    {
        button = GetComponent<Button>();
        frame = GetComponent<Image>();
        if (frame != null) frameColor = frame.color;
        if (Label != null)
        {
            labelPosition = Label.rectTransform.anchoredPosition;
            labelColor = Label.color;
        }
    }

    private void OnEnable()
    {
        selected = EventSystem.current != null && EventSystem.current.currentSelectedGameObject == gameObject;
    }

    private void OnDisable()
    {
        hovered = selected = pressed = false;
        HighlightAmount = PressAmount = 0f;
        Apply();
    }

    private void Update()
    {
        bool interactable = button != null && button.IsInteractable();
        float delta = Mathf.Min(Time.unscaledDeltaTime, .05f);
        float target = interactable && IsHighlighted ? 1f : 0f;
        HighlightAmount = Mathf.Lerp(HighlightAmount, target, 1f - Mathf.Exp(-delta * 13f));
        PressAmount = Mathf.MoveTowards(PressAmount, interactable && pressed ? 1f : 0f, delta * 9f);
        Apply();
    }

    private void Apply()
    {
        if (frame != null)
            frame.color = Color.Lerp(frameColor, new Color(1f, .95f, .76f), HighlightAmount * .32f + PressAmount * .2f);
        if (Label != null)
        {
            Label.rectTransform.anchoredPosition = labelPosition + new Vector2(HighlightAmount * 8f + PressAmount * 2f, 0f);
            float scale = 1f + HighlightAmount * .012f - PressAmount * .025f;
            Label.rectTransform.localScale = new Vector3(scale, scale, 1f);
            Label.color = Color.Lerp(labelColor, new Color(1f, .94f, .78f), HighlightAmount * .3f);
        }
        if (FocusAccent != null)
        {
            FocusAccent.color = new Color(1f, .84f, .48f, HighlightAmount * .9f);
            FocusAccent.rectTransform.sizeDelta = new Vector2(3f, 18f + HighlightAmount * 18f);
        }
    }

    private void Press()
    {
        if (button == null || !button.IsInteractable()) return;
        PressAmount = 1f;
        // The shared source stays outside HomeView so a click can finish after
        // its action opens another page. Master volume remains on AudioListener.
        if (Audio != null && PressSound != null)
            Audio.PlayOneShot(PressSound, .18f * Cs2AudioSettings.EffectsVolume);
    }

    public void OnPointerEnter(PointerEventData eventData) { hovered = true; }
    public void OnPointerExit(PointerEventData eventData) { hovered = false; pressed = false; }
    public void OnSelect(BaseEventData eventData) { selected = true; }
    public void OnDeselect(BaseEventData eventData) { selected = false; pressed = false; }
    public void OnPointerDown(PointerEventData eventData)
    {
        if (eventData.button != PointerEventData.InputButton.Left) return;
        pressed = true;
        Press();
    }
    public void OnPointerUp(PointerEventData eventData)
    {
        if (eventData.button == PointerEventData.InputButton.Left) pressed = false;
    }
    public void OnSubmit(BaseEventData eventData) { Press(); }
}
