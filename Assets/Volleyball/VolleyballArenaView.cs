using System;
using System.Collections.Generic;
using UnityEngine;
using Object = UnityEngine.Object;

internal sealed class VolleyballArenaView : IDisposable
{
    static readonly Color32 Ink = new(18, 30, 48, 255);
    static readonly Color32 Chalk = new(230, 244, 236, 255);
    static readonly Color32 Mint = new(98, 235, 200, 255);
    static readonly Color32 Amber = new(255, 183, 92, 255);

    readonly Transform stage, ball, shadow;
    readonly Camera camera;
    readonly TrailRenderer trail;
    readonly PlayerView[] players = new PlayerView[2];
    readonly Dictionary<Color32, Material> materials = new();
    readonly Material surface;
    bool cameraPlaced;
    ushort lastRally, lastHit;
    float spikeEffectUntil;

    public VolleyballArenaView(Transform parent)
    {
        stage = Group("Skycourt Arena", parent, new Vector3(0f, -32f, 0f));
        surface = Resources.Load<Material>("VolleyballSurface");
        BuildCourt();
        players[0] = new PlayerView(this, 0, Mint);
        players[1] = new PlayerView(this, 1, Amber);
        ball = Shape("Ball", PrimitiveType.Sphere, stage, Vector3.zero, Vector3.one * (VolleyballCourt.BallRadius * 2), Chalk);
        Transform band = Shape("Ball band", PrimitiveType.Sphere, ball, Vector3.zero, new Vector3(1.036f, .29f, 1.036f), Amber);
        ball.GetComponent<MeshRenderer>().shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
        band.GetComponent<MeshRenderer>().shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
        shadow = Shape("Ball landing marker", PrimitiveType.Cylinder, stage, Vector3.zero, new Vector3(.64f, .006f, .64f), Ink);
        trail = ball.gameObject.AddComponent<TrailRenderer>();
        trail.sharedMaterial = MaterialFor(Amber);
        trail.time = .13f;
        trail.startWidth = .20f;
        trail.endWidth = .015f;
        trail.emitting = false;
        trail.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;

        camera = Group("Third Person Camera", stage, Vector3.zero).gameObject.AddComponent<Camera>();
        camera.depth = 10;
        camera.clearFlags = CameraClearFlags.SolidColor;
        camera.backgroundColor = new Color32(30, 49, 73, 255);
        camera.fieldOfView = 63f;
        camera.nearClipPlane = .15f;
        camera.farClipPlane = 95f;

        Light sun = Group("Key Light", stage, new Vector3(-5f, 10f, -2f)).gameObject.AddComponent<Light>();
        sun.type = LightType.Directional;
        sun.intensity = 1.35f;
        sun.color = new Color32(255, 244, 226, 255);
        sun.transform.localRotation = Quaternion.Euler(54f, -32f, 0f);
        sun.shadows = LightShadows.Soft;
        Light fill = Group("Fill Light", stage, Vector3.zero).gameObject.AddComponent<Light>();
        fill.type = LightType.Directional;
        fill.intensity = .54f;
        fill.color = new Color32(174, 213, 251, 255);
        fill.transform.localRotation = Quaternion.Euler(29f, 146f, 0f);
    }

    public void Render(VolleyballState state, int side, float dt)
    {
        bool reset = state.Rally != lastRally;
        if (reset)
        {
            lastRally = state.Rally;
            trail.Clear();
            spikeEffectUntil = 0f;
        }
        if (state.HitNumber != lastHit)
        {
            lastHit = state.HitNumber;
            if (state.Hit == VolleyballHit.Spike)
            {
                spikeEffectUntil = Time.unscaledTime + .24f;
                players[state.HitterSide].Swing();
            }
        }
        trail.emitting = state.Phase == VolleyballPhase.Rally && Time.unscaledTime < spikeEffectUntil;

        players[0].Place(state.Left, reset, dt);
        players[1].Place(state.Right, reset, dt);
        ball.localPosition = state.Ball;
        ball.Rotate(state.BallVelocity.z * 42f * dt, 0f, -state.BallVelocity.x * 42f * dt, Space.World);
        shadow.localPosition = new Vector3(state.Ball.x, .023f, state.Ball.z);
        float shadowSize = Mathf.Lerp(.64f, .39f, Mathf.InverseLerp(.25f, 5f, state.Ball.y));
        shadow.localScale = new Vector3(shadowSize, .006f, shadowSize);
        Follow(state.Player(side), VolleyballCourt.Forward(side), state.Ball, !cameraPlaced || reset, dt);
        cameraPlaced = true;
    }

    void Follow(Vector3 player, Vector3 forward, Vector3 currentBall, bool snap, float dt)
    {
        Vector3 right = Vector3.Cross(Vector3.up, forward);
        Vector3 anchor = new Vector3(player.x, player.y * .31f, player.z * .79f);
        Vector3 follow = anchor - forward * 5.8f + Vector3.up * 3.18f + right * .63f;
        float height = 1.34f + Mathf.Clamp((currentBall.y - 2f) * .26f, 0f, .8f);
        Vector3 look = anchor + forward * 3.38f + Vector3.up * height;
        Quaternion angle = Quaternion.LookRotation(look - follow);
        float t = snap ? 1f : 1f - Mathf.Exp(-10f * dt);
        Transform rig = camera.transform;
        rig.localPosition = Vector3.Lerp(rig.localPosition, follow, t);
        rig.localRotation = Quaternion.Slerp(rig.localRotation, angle, t);
    }

    void BuildCourt()
    {
        const float length = VolleyballCourt.HalfLength;
        const float width = VolleyballCourt.HalfWidth;
        Box("Arena deck", stage, new Vector3(0, -.29f, 0), new Vector3(31, .5f, 15), Ink);
        Box("Home court", stage, new Vector3(-length / 2, -.06f, 0), new Vector3(length, .12f, width * 2),
            new Color32(39, 112, 122, 255));
        Box("Away court", stage, new Vector3(length / 2, -.06f, 0), new Vector3(length, .12f, width * 2),
            new Color32(134, 89, 66, 255));

        for (int side = -1; side <= 1; side += 2)
        {
            Color32 team = side < 0 ? Mint : Amber;
            Box("Baseline", stage, new Vector3(side * length, .012f, 0), new Vector3(.10f, .018f, width * 2 + .10f), Chalk);
            Box("Sideline", stage, new Vector3(0, .012f, side * width), new Vector3(length * 2, .018f, .10f), Chalk);
            Box("Attack line", stage, new Vector3(side * 2.7f, .013f, 0), new Vector3(.055f, .018f, width * 2), team);
            Box("Back rail", stage, new Vector3(side * (length + .43f), .15f, 0), new Vector3(.22f, .30f, 9.8f), Ink);
            Box("Rail accent", stage, new Vector3(side * (length + .42f), .31f, 0), new Vector3(.24f, .025f, 9.8f), team);
            Box("Side rail", stage, new Vector3(0, .15f, side * (width + .43f)), new Vector3(16.9f, .30f, .22f), Ink);
            Box("Edge trim", stage, new Vector3(0, .31f, side * (width + .43f)), new Vector3(16.9f, .025f, .22f), Chalk);
            Box("Net post", stage, new Vector3(0, .92f, side * (width + .10f)), new Vector3(.19f, 1.84f, .19f), Ink);
            Box("Post cap", stage, new Vector3(0, 1.86f, side * (width + .10f)), new Vector3(.24f, .09f, .24f), team);
            Box("End stand", stage, new Vector3(side * 14.6f, .37f, 0), new Vector3(.7f, 1.0f, 14.8f),
                new Color32(36, 54, 76, 255));
            Box("End stand trim", stage, new Vector3(side * 14.6f, .89f, 0), new Vector3(.75f, .04f, 14.8f), team);

            for (int tier = 0; tier < 3; tier++)
            {
                float deck = tier * .34f;
                Box("Stand row", stage, new Vector3(0, -.03f + deck / 2, (5.82f + tier * .56f) * side),
                    new Vector3(21, .25f + deck, .54f), new Color32(36, 54, 76, 255));
                Box("Stand trim", stage, new Vector3(0, .10f + deck, (5.60f + tier * .56f) * side),
                    new Vector3(21, .035f, .037f), tier == 1 ? team : Ink);
            }
        }

        Box("Center line", stage, new Vector3(0, .014f, 0), new Vector3(.09f, .019f, width * 2), Chalk);
        Box("Net top tape", stage, new Vector3(0, VolleyballCourt.NetHeight - .04f, 0), new Vector3(.16f, .08f, width * 2 + .21f), Chalk);
        Box("Net bottom tape", stage, new Vector3(0, .16f, 0), new Vector3(.12f, .055f, width * 2 + .15f), Ink);
        Color32 mesh = new(94, 126, 142, 255);
        for (int column = -14; column <= 14; column++)
            Box("Net cord", stage, new Vector3(0, .89f, column * .32f), new Vector3(.024f, 1.46f, .019f), mesh);
        for (int row = 1; row < 5; row++)
            Box("Net strand", stage, new Vector3(0, .16f + row * .29f, 0), new Vector3(.024f, .02f, width * 2), mesh);
    }

    Transform Shape(string name, PrimitiveType shape, Transform parent, Vector3 at, Vector3 size, Color32 color)
    {
        GameObject obj = GameObject.CreatePrimitive(shape);
        obj.name = name;
        obj.transform.SetParent(parent, false);
        obj.transform.localPosition = at;
        obj.transform.localScale = size;
        // Every gameplay collision comes from the practice simulation or an online snapshot.
        obj.GetComponent<Collider>().enabled = false;
        obj.GetComponent<MeshRenderer>().sharedMaterial = MaterialFor(color);
        return obj.transform;
    }

    Transform Box(string name, Transform parent, Vector3 at, Vector3 size, Color32 color) =>
        Shape(name, PrimitiveType.Cube, parent, at, size, color);

    Material MaterialFor(Color32 color)
    {
        if (materials.TryGetValue(color, out Material material)) return material;
        material = new Material(surface) { color = color };
        materials.Add(color, material);
        return material;
    }

    static Transform Group(string name, Transform parent, Vector3 at)
    {
        Transform group = new GameObject(name).transform;
        group.SetParent(parent, false);
        group.localPosition = at;
        return group;
    }

    public void Dispose()
    {
        foreach (Material material in materials.Values) Object.Destroy(material);
    }

    sealed class PlayerView
    {
        readonly Transform root, leftArm, rightArm, leftBoot, rightBoot;
        float stride, swingUntil;

        public PlayerView(VolleyballArenaView arena, int side, Color32 team)
        {
            root = Group(side == 0 ? "Mint player" : "Amber player", arena.stage, VolleyballCourt.Spawn(side));
            root.localRotation = Quaternion.LookRotation(VolleyballCourt.Forward(side));
            arena.Shape("Jersey", PrimitiveType.Capsule, root, new Vector3(0, .91f, 0), new Vector3(.69f, .48f, .52f), team);
            arena.Box("Jersey stripe", root, new Vector3(0, 1.03f, -.232f), new Vector3(.33f, .07f, .048f), Chalk);
            arena.Shape("Helmet", PrimitiveType.Sphere, root, new Vector3(0, 1.45f, 0), new Vector3(.56f, .49f, .53f), Chalk);
            arena.Box("Visor", root, new Vector3(0, 1.48f, .239f), new Vector3(.39f, .11f, .07f), Ink);
            leftArm = Arm(arena, -.39f, team);
            rightArm = Arm(arena, .39f, team);
            leftBoot = arena.Box("Left boot", root, new Vector3(-.18f, .17f, .04f), new Vector3(.23f, .34f, .34f), Ink);
            rightBoot = arena.Box("Right boot", root, new Vector3(.18f, .17f, .04f), new Vector3(.23f, .34f, .34f), Ink);
        }

        Transform Arm(VolleyballArenaView arena, float x, Color32 team)
        {
            Transform shoulder = Group("Shoulder", root, new Vector3(x, 1.12f, 0));
            arena.Shape("Sleeve", PrimitiveType.Capsule, shoulder, new Vector3(0, -.18f, 0), new Vector3(.18f, .23f, .18f), team);
            arena.Shape("Glove", PrimitiveType.Sphere, shoulder, new Vector3(0, -.40f, 0), Vector3.one * .21f, Chalk);
            return shoulder;
        }

        public void Swing() => swingUntil = Time.unscaledTime + .27f;

        public void Place(Vector3 position, bool reset, float dt)
        {
            Vector3 distance = position - root.localPosition;
            distance.y = 0;
            bool running = !reset && distance.sqrMagnitude > .000015f;
            float amplitude = running && position.y < .06f ? Mathf.Sin(stride += dt * 15f) : 0f;
            if (reset) swingUntil = 0f;
            root.localPosition = position;
            leftBoot.localRotation = Quaternion.Euler(21f * amplitude, 0f, 0f);
            rightBoot.localRotation = Quaternion.Euler(-21f * amplitude, 0f, 0f);
            leftArm.localRotation = Quaternion.Euler(24f * amplitude, 0f, -12f);
            rightArm.localRotation = Time.unscaledTime < swingUntil
                ? Quaternion.Euler(-112f, -12f, 16f) : Quaternion.Euler(-24f * amplitude, 0f, 12f);
        }
    }
}
