using System;
using UnityEngine;
using UnityEngine.SceneManagement;

public sealed class VolleyballMatch : MonoBehaviour
{
    const float Step = 1f / VolleyballProtocol.TickRate;
    const float InputInterval = 1f / 30f;

    VolleyballPractice practice;
    VolleyballArenaView view;
    Action<VolleyballInput> sendInput;
    Action leave, onRematch;
    ChatPanel chat;
    VolleyballState previous, latest;
    VolleyballInput keys, lastSent;
    int side;
    double blendStarted, nextSend;
    float accumulator, blendDuration;
    bool leaving;

    [SerializeField] MatchHud hud;
    [SerializeField] MatchResultDialog result;
    [SerializeField] Camera courtCamera;
    [SerializeField] GameObject standaloneEvents;

    internal bool ShowingResult => !leaving && result.gameObject.activeSelf;

    void Start()
    {
        result.back.onClick.AddListener(RequestLeave);
        result.replay.onClick.AddListener(Replay);

        var client = FindFirstObjectByType<PlazaClient>();
        if (client)
        {
            client.EnterCourt(this);
            return;
        }

        // Game can also be played directly in the editor without a lobby.
        standaloneEvents.SetActive(true);
        OpenPractice(() => SceneManager.LoadScene("MainMenu"));
    }

    internal void OpenPractice(Action onLeave)
    {
        practice = new VolleyballPractice();
        Open(onLeave, 0, "플레이어", "연습 봇", practice.Snapshot);
    }

    internal void Open(Action onLeave, int localSide, string leftName, string rightName,
        VolleyballState initial, Action<VolleyballInput> onInput = null, ChatPanel roomChat = null, Action replay = null)
    {
        result.gameObject.SetActive(false);
        onRematch = replay;
        leaving = false;
        keys = lastSent = default;
        nextSend = 0;
        blendDuration = accumulator = 0;
        leave = onLeave;
        sendInput = onInput;
        chat = roomChat;
        side = localSide;
        previous = latest = initial;
        hud.Open(side, leftName, rightName, RequestLeave, practice != null);
        view ??= new VolleyballArenaView(transform, courtCamera);
        view.Render(initial, side, 0f);
        hud.Render(initial, side);
    }

    internal void Receive(VolleyballState next)
    {
        uint elapsedTicks = unchecked(next.Tick - latest.Tick);
        if (leaving || ShowingResult || elapsedTicks == 0 || elapsedTicks > int.MaxValue) return;
        previous = next.Rally == latest.Rally ? DisplayState() : next;
        latest = next;
        blendStarted = Time.unscaledTimeAsDouble;
        blendDuration = Mathf.Clamp(elapsedTicks * Step, .025f, .12f);
        // Show the final before processing any subsequent vote or save responses.
        if (latest.Phase == VolleyballPhase.Finished) ShowResult();
    }

    void ShowResult()
    {
        chat?.Close();
        hud.Close();
        result.Show(latest, side, hud.leftName.text, hud.rightName.text, practice != null);
    }

    internal void EndRematch() => result.SetRematch(false, false);

    internal void ShowVote(byte mask)
    {
        if (ShowingResult) result.SetRematch((mask & (1 << side)) != 0, true);
    }

    internal void SetResultStatus(string message)
    {
        if (ShowingResult) result.status.text = message;
    }

    void Update()
    {
        if (leaving) return;
        if (Input.GetKeyDown(KeyCode.Escape))
        {
            if (chat?.HandleEscape() != true) RequestLeave();
            return;
        }
        if (ShowingResult)
        {
            if (Input.GetKeyDown(KeyCode.R)) Replay();
            return;
        }

        ReadControls();
        if (practice == null) SendOnlineInput();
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
                if (latest.Phase == VolleyballPhase.Finished)
                {
                    ShowResult();
                    return;
                }
            }
        }
        hud.Render(latest, side);
    }

    void LateUpdate() => view.Render(ShowingResult ? latest : DisplayState(), side, Time.unscaledDeltaTime);

    void ReadControls()
    {
        if (!Application.isFocused || chat?.Typing == true ||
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
        if (leaving || (ShowingResult && !result.back.interactable)) return;
        leaving = true;
        result.back.interactable = false;
        hud.exit.interactable = false;
        leave();
    }

    void Replay()
    {
        if (!ShowingResult || !result.replay.interactable) return;
        if (practice != null)
        {
            OpenPractice(leave);
            return;
        }
        result.SetRematch(true, true);
        onRematch?.Invoke();
    }

    void OnDestroy() => view?.Dispose();
}
