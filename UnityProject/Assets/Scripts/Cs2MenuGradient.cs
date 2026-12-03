using UnityEngine;
using UnityEngine.UI;

/// <summary>A UI color gradient that shades the menu art without altering it.</summary>
[AddComponentMenu("CS2/Menu Gradient")]
public sealed class Cs2MenuGradient : MaskableGraphic
{
    public Color StartColor = Color.black;
    public Color EndColor = Color.clear;
    public bool Vertical;

    protected override void OnPopulateMesh(VertexHelper vertices)
    {
        vertices.Clear();
        Rect rect = GetPixelAdjustedRect();
        // Start is the left edge horizontally, or the bottom edge vertically.
        vertices.AddVert(new Vector3(rect.xMin, rect.yMin), StartColor, Vector2.zero);
        vertices.AddVert(new Vector3(rect.xMax, rect.yMin), Vertical ? StartColor : EndColor, Vector2.right);
        vertices.AddVert(new Vector3(rect.xMax, rect.yMax), EndColor, Vector2.one);
        vertices.AddVert(new Vector3(rect.xMin, rect.yMax), Vertical ? EndColor : StartColor, Vector2.up);
        vertices.AddTriangle(0, 1, 2);
        vertices.AddTriangle(2, 3, 0);
    }
}
