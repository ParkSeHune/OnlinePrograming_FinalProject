using System;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

public sealed class MatchHud : MonoBehaviour
{
    public TMP_Text leftName, rightName, leftScore, rightScore, message, exitLabel;
    public TMP_Text myLeft, myRight, setLabel, setScore;
    public GameObject banner, serveLeft, serveRight;
    public Button exit;
    Action onExit;

    void Awake()
    {
        exit.onClick.AddListener(() => onExit?.Invoke());
    }

    public void Open(int side, string left, string right, Action leave, bool practice)
    {
        onExit = leave;
        exitLabel.text = practice ? "메인으로" : "경기 나가기";
        exit.interactable = true;
        leftName.text = left;
        rightName.text = right;
        myLeft.text = side == 0 ? "나" : "상대";
        myRight.text = side == 1 ? "나" : "상대";
        gameObject.SetActive(true);
    }

    internal void Render(VolleyballState state, int side)
    {
        SetScore(leftScore, state.LeftScore);
        SetScore(rightScore, state.RightScore);
        if (setLabel.text.Length == 0 || setLabel.text[0] != '0' + state.SetNumber)
            setLabel.text = $"{state.SetNumber}세트";
        if (setScore.text.Length != 5 || setScore.text[0] != '0' + state.LeftSets || setScore.text[4] != '0' + state.RightSets)
            setScore.text = $"{state.LeftSets} : {state.RightSets}";
        bool serving = state.Phase == VolleyballPhase.Countdown;
        serveLeft.SetActive(serving && state.ServerSide == 0);
        serveRight.SetActive(serving && state.ServerSide == 1);
        string text = state.Phase switch
        {
            VolleyballPhase.Waiting => "상대의 준비를 기다리는 중",
            VolleyballPhase.Countdown => $"{(state.ServerSide == side ? "내 서브" : "상대 서브")}   {Mathf.Max(1, Mathf.CeilToInt(state.PhaseMilliseconds / 1000f))}",
            VolleyballPhase.PointPause when state.SetComplete =>
                $"{state.SetNumber}세트  {(state.ServerSide == side ? "패배" : "승리!")}",
            VolleyballPhase.PointPause => state.ServerSide == side ? "상대 득점" : "내 득점!",
            _ => ""
        };
        if (message.text != text) message.text = text;
        banner.SetActive(text.Length > 0);
    }

    static void SetScore(TMP_Text label, byte points)
    {
        if (label.text.Length != 1 || label.text[0] != '0' + points) label.text = points.ToString();
    }

    public void Close()
    {
        onExit = null;
        gameObject.SetActive(false);
    }
}
