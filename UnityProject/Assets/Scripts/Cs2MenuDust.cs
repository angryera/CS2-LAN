using UnityEngine;
using UnityEngine.UI;

/// <summary>Sparse soft dust and warm light, drawn in one small UI mesh.</summary>
public sealed class Cs2MenuDust : MaskableGraphic
{
    private const int Count = 28;
    private static readonly Vector2[] Ring =
    {
        new Vector2(1, 0), new Vector2(.7071068f, .7071068f), new Vector2(0, 1),
        new Vector2(-.7071068f, .7071068f), new Vector2(-1, 0),
        new Vector2(-.7071068f, -.7071068f), new Vector2(0, -1), new Vector2(.7071068f, -.7071068f)
    };
    private float elapsed;

    public int ParticleCount => Count;
    public float Elapsed => elapsed;

    public void SetTime(float value)
    {
        if (Mathf.Approximately(value, elapsed)) return;
        elapsed = value;
        SetVerticesDirty();
    }

    protected override void OnPopulateMesh(VertexHelper vertices)
    {
        vertices.Clear();
        Rect rect = GetPixelAdjustedRect();
        Vector2 light = new Vector2(rect.xMin + rect.width * (.72f + Mathf.Sin(elapsed * .045f) * .045f),
            rect.yMin + rect.height * (.72f + Mathf.Cos(elapsed * .035f) * .035f));
        AddDisc(vertices, light, new Vector2(rect.width * .26f, rect.height * .30f),
            new Color(1f, .83f, .56f, .045f));
        for (int i = 0; i < Count; i++)
        {
            // A fixed sequence avoids changing gameplay's UnityEngine.Random state.
            float seed = i + 1;
            float x = Mathf.Repeat(seed * .618034f + elapsed * (.0015f + (i % 4) * .00035f), 1f);
            float y = Mathf.Repeat(seed * .414214f + elapsed * (.003f + (i % 5) * .0005f), 1f);
            float edge = Mathf.Clamp01(Mathf.Min(Mathf.Min(x, 1f - x), Mathf.Min(y, 1f - y)) * 12f);
            float shimmer = .7f + Mathf.Sin(elapsed * .65f + seed * 2.4f) * .3f;
            float radius = 1.5f + (i % 4) * .65f;
            Vector2 position = new Vector2(rect.xMin + x * rect.width + Mathf.Sin(elapsed * .23f + seed) * 5f,
                rect.yMin + y * rect.height);
            AddDisc(vertices, position, new Vector2(radius, radius),
                new Color(1f, .9f, .72f, edge * shimmer * .36f));
        }
    }

    private static void AddDisc(VertexHelper vertices, Vector2 position, Vector2 radius, Color tint)
    {
        int start = vertices.currentVertCount;
        vertices.AddVert(position, tint, Vector2.zero);
        Color transparent = new Color(tint.r, tint.g, tint.b, 0f);
        for (int i = 0; i < Ring.Length; i++)
            vertices.AddVert(position + Vector2.Scale(Ring[i], radius), transparent, Vector2.zero);
        for (int i = 0; i < Ring.Length; i++)
            vertices.AddTriangle(start, start + 1 + i, start + 1 + (i + 1) % Ring.Length);
    }
}
