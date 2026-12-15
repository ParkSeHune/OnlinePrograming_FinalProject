using System;
using UnityEngine;
using UnityEngine.UIElements;

internal sealed class VolleyballMatch : MonoBehaviour
{
    const float Step = 1f / VolleyballProtocol.TickRate;
    const float InputInterval = 1f / 30f;

    VolleyballPractice practice;
    VolleyballArenaView view;
    Action<VolleyballInput> sendInput;
    Action leave;
    RoomChat chat;
    VolleyballState previous, latest;
    VolleyballInput keys, lastSent;
    int side;
    double blendStarted, nextSend;
    float accumulator, blendDuration;
    bool leaving;

    VisualElement hud;
    Label leftScore, rightScore, status;
    Button replay, back;

    public string FinalScore => latest.Phase == VolleyballPhase.Finished
        ? $"내 점수 {latest.Points(side)} · 상대 점수 {latest.Points(1 - side)}"
        : null;

    public static VolleyballMatch Open(Transform parent, VisualElement root, Action onLeave, int localSide = 0,
        string leftName = "나", string rightName = "연습 봇", Action<VolleyballInput> onInput = null,
        VolleyballState initial = default, RoomChat roomChat = null)
    {
        var obj = new GameObject("Skycourt Match");
        obj.SetActive(false);
        obj.transform.SetParent(parent, false);
        var match = obj.AddComponent<VolleyballMatch>();
        match.leave = onLeave;
        match.sendInput = onInput;
        match.chat = roomChat;
        match.side = localSide;
        if (onInput == null)
        {
            match.practice = new VolleyballPractice();
            initial = match.practice.Snapshot;
        }
        match.previous = match.latest = initial;
        obj.SetActive(true);
        match.BuildHud(root, leftName, rightName);
        match.view = new VolleyballArenaView(obj.transform);
        match.view.Render(initial, localSide, 0f);
        match.RefreshHud(initial);
        return match;
    }

    public void Receive(VolleyballState next)
    {
        uint elapsedTicks = unchecked(next.Tick - latest.Tick);
        if (elapsedTicks == 0 || elapsedTicks > int.MaxValue) return;
        previous = next.Rally == latest.Rally ? DisplayState() : next;
        latest = next;
        blendStarted = Time.unscaledTimeAsDouble;
        blendDuration = Mathf.Clamp(elapsedTicks * Step, .025f, .12f);
    }

    void Update()
    {
        if (Input.GetKeyDown(KeyCode.Escape))
        {
            if (chat?.HandleEscape() != true) RequestLeave();
            return;
        }
        if (leaving) return;
        if (practice != null && latest.Phase == VolleyballPhase.Finished && Input.GetKeyDown(KeyCode.R))
            RestartPractice();

        ReadControls();
        if (practice == null)
        {
            SendOnlineInput();
        }
        else
        {
            accumulator += Mathf.Min(Time.unscaledDeltaTime, .1f);
            while (accumulator >= Step)
            {
                previous = latest;
                practice.Advance(keys);
                latest = practice.Snapshot;
                keys.Actions = VolleyballAction.None;
                accumulator -= Step;
            }
        }
        RefreshHud(latest);
    }

    void LateUpdate() => view.Render(DisplayState(), side, Time.unscaledDeltaTime);

    void ReadControls()
    {
        if (!Application.isFocused || chat?.IsTyping == true ||
            latest.Phase == VolleyballPhase.Waiting || latest.Phase >= VolleyballPhase.PointPause)
        {
            keys = default;
            return;
        }
        keys.Horizontal = (sbyte)((Input.GetKey(KeyCode.D) ? 1 : 0) - (Input.GetKey(KeyCode.A) ? 1 : 0));
        keys.Forward = (sbyte)((Input.GetKey(KeyCode.W) ? 1 : 0) - (Input.GetKey(KeyCode.S) ? 1 : 0));
        if (Input.GetKeyDown(KeyCode.Space)) keys.Actions |= VolleyballAction.Jump;
        if (Input.GetKeyDown(KeyCode.Return) || Input.GetKeyDown(KeyCode.KeypadEnter)) keys.Actions |= VolleyballAction.Spike;
    }

    void SendOnlineInput()
    {
        if (latest.Phase != VolleyballPhase.Countdown && latest.Phase != VolleyballPhase.Rally) return;
        double now = Time.unscaledTimeAsDouble;
        if (now < nextSend && keys.Actions == VolleyballAction.None &&
            keys.Horizontal == lastSent.Horizontal && keys.Forward == lastSent.Forward) return;
        sendInput(keys);
        lastSent = keys;
        keys.Actions = VolleyballAction.None;
        nextSend = now + InputInterval;
    }

    VolleyballState DisplayState()
    {
        float t = practice != null ? accumulator / Step :
            blendDuration == 0f ? 1f : (float)(Time.unscaledTimeAsDouble - blendStarted) / blendDuration;
        return VolleyballState.Interpolate(previous, latest, t);
    }

    void RequestLeave()
    {
        if (leaving) return;
        leaving = true;
        back.SetEnabled(false);
        leave();
    }

    void RestartPractice()
    {
        practice = new VolleyballPractice();
        accumulator = 0f;
        keys = default;
        previous = latest = practice.Snapshot;
        RefreshHud(latest);
    }

    void BuildHud(VisualElement root, string leftName, string rightName)
    {
        hud = new VisualElement { pickingMode = PickingMode.Ignore };
        hud.AddToClassList("volley-hud");
        hud.styleSheets.Add(Resources.Load<StyleSheet>("VolleyballHud"));
        root.Add(hud);
        var header = new VisualElement { pickingMode = PickingMode.Ignore };
        header.AddToClassList("volley-header");
        hud.Add(header);
        header.Add(Text("SKYCOURT", "volley-name"));

        var board = new VisualElement { pickingMode = PickingMode.Ignore };
        board.AddToClassList("volley-scoreboard");
        header.Add(board);
        leftScore = AddTeamScore(board, leftName, 0);
        board.Add(Text($"{VolleyballCourt.WinningScore}점 선승", "volley-goal"));
        rightScore = AddTeamScore(board, rightName, 1);
        back = MakeButton(practice == null ? "경기 나가기" : "광장으로", RequestLeave);
        header.Add(back);

        status = Text("", "volley-status");
        hud.Add(status);
        if (practice != null)
        {
            replay = MakeButton("다시 하기  [R]", RestartPractice);
            replay.AddToClassList("volley-replay");
            hud.Add(replay);
        }
        hud.Add(Text("WASD  이동     Space  점프     Enter  스파이크     Esc  나가기", "volley-controls"));
    }

    Label AddTeamScore(VisualElement board, string playerName, int teamSide)
    {
        var team = new VisualElement { pickingMode = PickingMode.Ignore };
        team.AddToClassList("volley-team");
        team.AddToClassList(teamSide == 0 ? "volley-left" : "volley-right");
        board.Add(team);

        var teamInfo = new VisualElement { pickingMode = PickingMode.Ignore };
        teamInfo.Add(Text(teamSide == side ? "내 점수" : "상대 점수", "volley-role"));
        teamInfo.Add(Text(playerName, "volley-player"));
        team.Add(teamInfo);

        var points = Text("0", "volley-score");
        team.Add(points);
        return points;
    }

    void RefreshHud(VolleyballState state)
    {
        SetScore(leftScore, state.LeftScore);
        SetScore(rightScore, state.RightScore);
        string message = state.Phase switch
        {
            VolleyballPhase.Waiting => "상대의 준비를 기다리는 중",
            VolleyballPhase.Countdown => $"{(state.ServerSide == side ? "내 서브" : "상대 서브")}  ·  {Mathf.Max(1, Mathf.CeilToInt(state.PhaseMilliseconds / 1000f))}",
            VolleyballPhase.PointPause => state.ServerSide == side ? "상대 득점" : "내 득점",
            VolleyballPhase.Finished => state.Points(side) > state.Points(1 - side) ? "승리" : "패배",
            _ => ""
        };
        if (status.text != message)
        {
            status.text = message;
            status.style.display = message.Length == 0 ? DisplayStyle.None : DisplayStyle.Flex;
        }
        if (replay != null)
            replay.style.display = state.Phase == VolleyballPhase.Finished ? DisplayStyle.Flex : DisplayStyle.None;
    }

    static void SetScore(Label label, byte score)
    {
        string points = score.ToString();
        if (label.text != points) label.text = points;
    }

    static Label Text(string text, string css)
    {
        var label = new Label(text) { enableRichText = false, pickingMode = PickingMode.Ignore };
        label.AddToClassList(css);
        return label;
    }

    static Button MakeButton(string text, Action action)
    {
        var button = new Button(action) { text = text, focusable = false };
        button.AddToClassList("volley-button");
        return button;
    }

    void OnDisable() => hud?.RemoveFromHierarchy();

    void OnDestroy() => view?.Dispose();
}
