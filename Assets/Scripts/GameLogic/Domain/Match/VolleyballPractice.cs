using UnityEngine;

internal static class VolleyballCourt
{
    public const float HalfLength = 8f, HalfWidth = 4.5f;
    public const float NetHeight = 1.65f, NetHalfThickness = .075f;
    public const float BallRadius = .26f, PlayerRadius = .43f;
    public const int PointsPerSet = 3, SetsToWin = 2;

    public static Vector3 Forward(int side) => side == 0 ? Vector3.right : Vector3.left;
    public static Vector3 Spawn(int side) => new Vector3(-4.1f * Forward(side).x, 0f, 0f);
}

// The offline practice simulation owns the state just as the online server will.
internal sealed class VolleyballPractice
{
    const float Step = 1f / VolleyballProtocol.TickRate;
    const float Gravity = 12.5f, RunSpeed = 5.8f, JumpSpeed = 6.2f;
    const float HitYawRange = 15f;
    const int Substeps = 3;
    const int CountdownTicks = 120, PointPauseTicks = 75, SetPauseTicks = 150;

    readonly Vector3[] position = new Vector3[2];
    readonly float[] verticalSpeed = new float[2];
    readonly int[] spikeWindow = new int[2];
    readonly int[] hitCooldown = new int[2];
    VolleyballState state;
    int phaseTicks;

    public VolleyballState Snapshot => state;

    public VolleyballPractice() => BeginRally();

    public void Advance(VolleyballInput input)
    {
        state.Tick++;
        switch (state.Phase)
        {
            case VolleyballPhase.Countdown:
                AdvancePlayer(0, input);
                AdvancePlayer(1, default);
                if (--phaseTicks == 0) Serve();
                break;
            case VolleyballPhase.Rally:
                AdvancePlayer(0, input);
                AdvancePlayer(1, GetBotInput());
                for (int i = 0; i < Substeps && state.Phase == VolleyballPhase.Rally; i++)
                    AdvanceBall();
                break;
            case VolleyballPhase.PointPause:
                if (--phaseTicks == 0) BeginRally();
                break;
        }
        Publish();
    }

    void BeginRally()
    {
        if (state.SetComplete) state.LeftScore = state.RightScore = 0;
        state.Rally++;
        state.Phase = VolleyballPhase.Countdown;
        state.Hit = VolleyballHit.None;
        phaseTicks = CountdownTicks;
        for (int side = 0; side < 2; side++)
        {
            position[side] = VolleyballCourt.Spawn(side);
            verticalSpeed[side] = 0f;
            spikeWindow[side] = 0;
            hitCooldown[side] = 0;
        }
        state.BallVelocity = Vector3.zero;
        state.Ball = position[state.ServerSide] + Vector3.up * 2.45f;
        Publish();
    }

    void Serve()
    {
        state.Phase = VolleyballPhase.Rally;
        state.BallVelocity = VolleyballCourt.Forward(state.ServerSide) * 6.5f + Vector3.up * 4.7f;
    }

    void AdvancePlayer(int side, VolleyballInput input)
    {
        Vector3 forward = VolleyballCourt.Forward(side);
        Vector3 right = Vector3.Cross(Vector3.up, forward);
        Vector3 player = position[side];
        Vector3 direction = Vector3.ClampMagnitude(forward * input.Forward + right * input.Horizontal, 1f);
        player += direction * (RunSpeed * Step);
        player.x = -forward.x * Mathf.Clamp(-forward.x * player.x,
            VolleyballCourt.NetHalfThickness + VolleyballCourt.PlayerRadius, VolleyballCourt.HalfLength - VolleyballCourt.PlayerRadius);
        player.z = Mathf.Clamp(player.z, -VolleyballCourt.HalfWidth + VolleyballCourt.PlayerRadius,
            VolleyballCourt.HalfWidth - VolleyballCourt.PlayerRadius);

        if (player.y == 0f && (input.Actions & VolleyballAction.Jump) != 0)
            verticalSpeed[side] = JumpSpeed;
        verticalSpeed[side] -= Gravity * Step;
        player.y += verticalSpeed[side] * Step;
        if (player.y <= 0f)
        {
            player.y = 0f;
            verticalSpeed[side] = 0f;
        }

        spikeWindow[side] = Mathf.Max(0, spikeWindow[side] - 1);
        hitCooldown[side] = Mathf.Max(0, hitCooldown[side] - 1);
        if (state.Phase == VolleyballPhase.Rally && hitCooldown[side] == 0 && (input.Actions & VolleyballAction.Spike) != 0)
            spikeWindow[side] = 10;
        position[side] = player;
    }

    VolleyballInput GetBotInput()
    {
        Vector3 bot = position[1];
        Vector3 ball = state.Ball;
        Vector3 speed = state.BallVelocity;
        Vector3 target = VolleyballCourt.Spawn(1);
        if (ball.x > 0f || speed.x > 0.5f)
        {
            float landingTime = (speed.y + Mathf.Sqrt(speed.y * speed.y + 2f * Gravity * ball.y)) / Gravity;
            target = ball + speed * Mathf.Min(landingTime, .52f);
            if (ball.x > 0f && ball.y < 2.75f)
                target = ball + speed * .09f;
            target.x = Mathf.Clamp(target.x, .62f, VolleyballCourt.HalfLength - .55f);
            target.z = Mathf.Clamp(target.z, -VolleyballCourt.HalfWidth + .55f, VolleyballCourt.HalfWidth - .55f);
        }
        Vector3 delta = target - bot;
        float horizontalDistance = Vector2.Distance(new Vector2(ball.x, ball.z), new Vector2(bot.x, bot.z));
        VolleyballAction actions = VolleyballAction.None;
        if (horizontalDistance < 1.05f && ball.x > 0f && ball.y > 1.65f && ball.y < 3.2f && speed.y < .7f)
            actions |= VolleyballAction.Jump;
        if (horizontalDistance < .8f && ball.x > 0f && ball.y - bot.y > .75f && ball.y - bot.y < 2.05f)
            actions |= VolleyballAction.Spike;
        return new VolleyballInput { Horizontal = Axis(delta.z), Forward = Axis(-delta.x), Actions = actions };
    }

    static sbyte Axis(float delta) => Mathf.Abs(delta) < .16f ? (sbyte)0 : (sbyte)Mathf.Sign(delta);

    void AdvanceBall()
    {
        const float dt = Step / Substeps;
        Vector3 previous = state.Ball;
        state.BallVelocity.y -= Gravity * dt;
        state.Ball += state.BallVelocity * dt;
        ReflectWall(ref state.Ball.x, ref state.BallVelocity.x, VolleyballCourt.HalfLength);
        ReflectWall(ref state.Ball.z, ref state.BallVelocity.z, VolleyballCourt.HalfWidth);
        CollideWithNet(previous);
        CollideWithPlayer(state.Ball.x <= 0f ? 0 : 1);

        if (state.Ball.y > VolleyballCourt.BallRadius) return;
        state.Ball.y = VolleyballCourt.BallRadius;
        state.BallVelocity = Vector3.zero;
        state.ServerSide = (byte)(state.Ball.x <= 0f ? 0 : 1);
        if (state.ServerSide == 0) state.RightScore++;
        else state.LeftScore++;
        if (state.SetComplete)
        {
            if (state.LeftScore == VolleyballCourt.PointsPerSet) state.LeftSets++;
            else state.RightSets++;
        }
        bool finished = state.LeftSets == VolleyballCourt.SetsToWin || state.RightSets == VolleyballCourt.SetsToWin;
        state.Phase = finished ? VolleyballPhase.Finished : VolleyballPhase.PointPause;
        phaseTicks = finished ? 0 : state.SetComplete ? SetPauseTicks : PointPauseTicks;
    }

    static void ReflectWall(ref float coordinate, ref float speed, float halfExtent)
    {
        float limit = halfExtent - VolleyballCourt.BallRadius;
        if (Mathf.Abs(coordinate) <= limit) return;
        float direction = Mathf.Sign(coordinate);
        coordinate = direction * limit;
        speed = -direction * Mathf.Abs(speed) * .84f;
    }

    void CollideWithNet(Vector3 previous)
    {
        if (Mathf.Abs(state.Ball.x) >= VolleyballCourt.NetHalfThickness + VolleyballCourt.BallRadius ||
            state.Ball.y >= VolleyballCourt.NetHeight + VolleyballCourt.BallRadius)
            return;
        Vector3 closest = state.Ball;
        closest.x = Mathf.Clamp(closest.x, -VolleyballCourt.NetHalfThickness, VolleyballCourt.NetHalfThickness);
        closest.y = Mathf.Clamp(closest.y, 0f, VolleyballCourt.NetHeight);
        Vector3 offset = state.Ball - closest;
        if (offset.sqrMagnitude >= VolleyballCourt.BallRadius * VolleyballCourt.BallRadius) return;
        Vector3 normal = offset.normalized;
        if (normal == Vector3.zero)
        {
            normal = previous.y > VolleyballCourt.NetHeight ? Vector3.up : Vector3.right * Mathf.Sign(previous.x);
            if (normal.y > 0f) closest.y = VolleyballCourt.NetHeight;
            else closest.x = normal.x * VolleyballCourt.NetHalfThickness;
        }
        state.Ball = closest + normal * (VolleyballCourt.BallRadius + .002f);
        if (Vector3.Dot(state.BallVelocity, normal) < 0f)
            state.BallVelocity = Vector3.Reflect(state.BallVelocity, normal) * .76f;
    }

    void CollideWithPlayer(int side)
    {
        // Let the last shot clear its hitter before checking contact again.
        if (hitCooldown[side] > 0) return;
        Vector3 foot = position[side];
        Vector3 forward = VolleyballCourt.Forward(side);
        Vector3 strikeCenter = foot + Vector3.up * 1.46f + forward * .22f;
        if (spikeWindow[side] > 0 && (state.Ball - strikeCenter).sqrMagnitude <= .92f * .92f)
        {
            LaunchHit(side, VolleyballHit.Spike);
            return;
        }

        Vector3 closest = foot;
        closest.y = Mathf.Clamp(state.Ball.y, foot.y + .43f, foot.y + 1.25f);
        Vector3 offset = state.Ball - closest;
        float radius = VolleyballCourt.BallRadius + VolleyballCourt.PlayerRadius;
        if (offset.sqrMagnitude >= radius * radius) return;
        Vector3 normal = offset.sqrMagnitude > .00001f ? offset.normalized : forward;
        state.Ball = closest + normal * (radius + .005f);
        if (Vector3.Dot(state.BallVelocity, normal) >= 0f) return;
        LaunchHit(side, VolleyballHit.Bump);
    }

    void LaunchHit(int side, VolleyballHit hit)
    {
        // Pick the horizontal angle once per contact, relative to the hitter's net direction.
        float yaw = Random.Range(-HitYawRange, HitYawRange);
        Vector3 direction = Quaternion.AngleAxis(yaw, Vector3.up) * VolleyballCourt.Forward(side);
        bool spike = hit == VolleyballHit.Spike;
        float forwardSpeed = spike ? 14.4f : 8.8f;
        float upwardSpeed = spike ? 4.7f : 6.4f;
        state.BallVelocity = direction * forwardSpeed + Vector3.up * upwardSpeed;
        state.Ball.y = Mathf.Max(state.Ball.y, VolleyballCourt.BallRadius + .002f);
        spikeWindow[side] = 0;
        hitCooldown[side] = spike ? 12 : 8;
        state.HitNumber++;
        state.Hit = hit;
        state.HitterSide = (byte)side;
    }

    void Publish()
    {
        state.PhaseMilliseconds = (ushort)Mathf.Max(0, Mathf.CeilToInt(phaseTicks * Step * 1000f));
        state.Left = position[0];
        state.Right = position[1];
    }
}
