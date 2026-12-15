using UnityEngine;
using UnityEngine.UIElements;

// All coordinates use the same 1280 x 720 reference panel as the plaza HUD.
internal static class PlazaArt
{
    static readonly Color Ink = new Color32(24, 58, 72, 255);
    static readonly Color Cream = new Color32(255, 247, 211, 255);
    static readonly Color Gold = new Color32(255, 197, 73, 255);
    static readonly Color Coral = new Color32(238, 102, 75, 255);
    static readonly Color Teal = new Color32(26, 137, 130, 255);
    static readonly Color Shadow = new Color(0.07f, 0.20f, 0.23f, 0.19f);

    static void Box(Painter2D p, float x, float y, float w, float h, Color color)
    {
        p.fillColor = color;
        p.BeginPath();
        p.MoveTo(new Vector2(x, y));
        p.LineTo(new Vector2(x+w, y));
        p.LineTo(new Vector2(x+w, y+h));
        p.LineTo(new Vector2(x, y+h));
        p.ClosePath();
        p.Fill();
    }

    static void Dot(Painter2D p, float x, float y, float radius, Color color)
    {
        p.fillColor = color;
        p.BeginPath();
        p.Arc(new Vector2(x, y), radius, 0, 360);
        p.Fill();
    }

    static void Tree(Painter2D p, float x, float y)
    {
        Dot(p, x + 8, y + 20, 39, Shadow);
        Box(p, x - 7, y, 14, 48, new Color32(129, 89, 61, 255));
        Dot(p, x, y, 43, Teal);
        Dot(p, x - 23, y - 11, 24, Teal);
        Dot(p, x + 19, y - 15, 27, Teal);
        Dot(p, x - 4, y - 12, 35, new Color32(74, 189, 128, 255));
        Dot(p, x - 12, y - 24, 18, new Color32(146, 220, 124, 255));
        Dot(p, x - 20, y + 6, 6, Gold);
        Dot(p, x + 11, y - 14, 7, Coral);
    }

    public static void DrawCourt(MeshGenerationContext ctx)
    {
        var p = ctx.painter2D;
        Box(p, 0, 0, 1280, 720, new Color32(78, 197, 190, 255));
        for (int i = 0; i < 110; ++i)
            Box(p, i * 197 % 1260, i * 67 % 720, 22, 4, new Color32(155, 228, 206, 255));
        Box(p, 88, 85, 1104, 542, Shadow);
        Box(p, 88, 80, 1104, 532, new Color32(208, 141, 75, 255));
        Box(p, 88, 80, 1104, 520, new Color32(255, 223, 153, 255));
        for (int i = 0; i < 100; ++i)
            Box(p, 100 + i * 337 % 1064, 86 + i * 97 % 504, 8, 4, new Color32(244, 200, 124, 255));
        Box(p, 148, 188, 984, 384, Cream);
        Box(p, 154, 194, 972, 372, new Color32(251, 183, 111, 255));
        Box(p, 637, 194, 6, 372, Cream);
        Dot(p, 640, 380, 76, Cream);
        Dot(p, 640, 380, 70, new Color32(251, 183, 111, 255));
        foreach (int x in new[] { 96, 1184 })
            for (int i = 0; i < 5; ++i) Tree(p, x, 131 + i * 109);
        for (int i = 0; i < 12; ++i)
        {
            int x = 196 + i * 80;
            Box(p, x, 79, 10, 54, Shadow);
            Box(p, x, 79, 10, 44, Ink);
            Box(p, x - 21, 80, 52, 31, (i % 2 == 0) ? Coral : Teal);
            Box(p, x - 8, 80, 9, 31, Cream);
            Box(p, x + 10, 80, 9, 31, Cream);
        }
    }

    public static void DrawPlayer(Painter2D p, bool mine, float stride)
    {
        Color shirt = mine ? Gold : Coral;
        Color hair = mine ? Ink : new Color32(125, 64, 52, 255);
        Color skin = new Color32(255, 216, 170, 255);
        Box(p, 17, 60, 40, 8, Shadow);
        Dot(p, 24, 63, 5, Shadow);
        Dot(p, 50, 63, 5, Shadow);
        Dot(p, 29, 60 + stride, 7, Ink);
        Dot(p, 45, 60 - stride, 7, Ink);
        Dot(p, 20, 46 - stride, 7, skin);
        Dot(p, 54, 46 + stride, 7, skin);
        Dot(p, 37, 44, 17, Ink);
        Dot(p, 37, 44, 14, shirt);
        Box(p, 26, 49, 22, 4, Cream);
        Dot(p, 37, 24, 23, hair);
        Dot(p, 37, 26, 19, skin);
        Dot(p, 26, 13, 10, hair);
        Dot(p, 38, 9, 10, hair);
        Dot(p, 50, 13, 9, hair);
        Box(p, 15, 13, 44, 7, shirt);
        Dot(p, 30, 28, 3, Ink);
        Dot(p, 44, 28, 3, Ink);
        Box(p, 34, 35, 6, 2, Ink);
    }
}

internal sealed class PlazaAvatar : VisualElement
{
    readonly Label tag;
    readonly string playerId;
    Vector2 target, current;
    float stride;

    public PlazaAvatar(string id, bool mine, Vector2 start)
    {
        AddToClassList("avatar");
        playerId = id;
        tag = new Label(id) { enableRichText = false };
        tag.AddToClassList("tag");
        if (mine) tag.AddToClassList("mine");
        Add(tag);
        generateVisualContent += ctx => PlazaArt.DrawPlayer(ctx.painter2D, mine, stride);
        current = target = start;
        Place();
    }

    public void SetTarget(Vector2 position, bool queued)
    {
        target = position;
        tag.text = queued ? playerId + " · 대기" : playerId;
    }

    public void Advance()
    {
        if (target == current && stride == 0) return;
        current = Vector2.MoveTowards(current, target, 245f * Time.unscaledDeltaTime);
        stride = target == current ? 0 : 3 * Mathf.Sin(Time.unscaledTime * 18);
        Place();
        MarkDirtyRepaint();
    }

    void Place()
    {
        style.translate = new Translate(current.x - 37, current.y - 64);
    }
}
