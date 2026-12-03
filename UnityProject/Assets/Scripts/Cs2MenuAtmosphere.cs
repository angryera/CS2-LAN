using UnityEngine;

/// <summary>Gentle, scene-local motion for the home menu's existing artwork.</summary>
[DisallowMultipleComponent]
public sealed class Cs2MenuAtmosphere : MonoBehaviour
{
    public RectTransform Background;
    public Cs2MenuDust Dust;
    public bool MotionEnabled = true;
    public bool AlignBackgroundRight;

    private RectTransform viewport;
    private Vector2 pointer;

    public float Elapsed { get; private set; }
    public Vector2 BackgroundOffset { get; private set; }
    public float BackgroundScale { get; private set; } = 1.055f;
    public bool IsAnimating => isActiveAndEnabled && MotionEnabled;
    public int DustCount => Dust != null ? Dust.ParticleCount : 0;

    private void Awake()
    {
        viewport = transform as RectTransform;
    }

    private void LateUpdate()
    {
        float delta = Mathf.Min(Time.unscaledDeltaTime, .05f);
        if (MotionEnabled) Elapsed += delta;
        Vector2 targetPointer = Vector2.zero;
        if (MotionEnabled && Application.isFocused && Input.mousePresent && Screen.width > 0 && Screen.height > 0)
        {
            Vector3 mouse = Input.mousePosition;
            targetPointer = new Vector2(Mathf.Clamp(mouse.x / Screen.width * 2f - 1f, -1f, 1f),
                Mathf.Clamp(mouse.y / Screen.height * 2f - 1f, -1f, 1f));
        }
        pointer = Vector2.Lerp(pointer, targetPointer, 1f - Mathf.Exp(-delta * 2.7f));
        BackgroundScale = MotionEnabled ? 1.055f + Mathf.Sin(Elapsed * .06f) * .01f : 1.055f;
        Vector2 offset = MotionEnabled
            ? new Vector2(Mathf.Sin(Elapsed * .09f) * 8f, Mathf.Sin(Elapsed * .065f) * 5f) +
                Vector2.Scale(pointer, new Vector2(10f, 6f))
            : Vector2.zero;

        if (Background != null && viewport != null)
        {
            // EnvelopeParent still handles aspect ratio. Clamp translation to
            // the actual overscan after layout, including unusual display sizes.
            Rect image = Background.rect;
            Rect screen = viewport.rect;
            float marginX = Mathf.Max(0f, (image.width * BackgroundScale - screen.width) * .5f - 2f);
            float marginY = Mathf.Max(0f, (image.height * BackgroundScale - screen.height) * .5f - 2f);
            BackgroundOffset = new Vector2(Mathf.Clamp(offset.x, -marginX, marginX),
                Mathf.Clamp(offset.y, -marginY, marginY));
            Background.localScale = new Vector3(BackgroundScale, BackgroundScale, 1f);
            // Key art is much wider than the viewport. Keep its right edge in
            // frame so both operators remain visible rather than cropping one.
            float rightAlignedX = AlignBackgroundRight
                ? -Mathf.Max(0f, (image.width * BackgroundScale - screen.width) * .5f - 24f)
                : 0f;
            Background.anchoredPosition = BackgroundOffset + new Vector2(rightAlignedX, 0f);
        }
        if (Dust != null) Dust.SetTime(Elapsed);
    }
}
