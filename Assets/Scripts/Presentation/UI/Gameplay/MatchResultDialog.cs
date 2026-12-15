using TMPro;
using UnityEngine;
using UnityEngine.UI;

public sealed class MatchResultDialog : MonoBehaviour
{
    public TMP_Text mode, outcome, leftName, rightName, leftRole, rightRole;
    public TMP_Text leftScore, rightScore, status, returnLabel;
    public GameObject leftTrophy, rightTrophy;
    public Button back, replay;

    internal void Show(VolleyballState final, int side, string left, string right, bool practice)
    {
        bool won = final.Points(side) > final.Points(1 - side);
        mode.text = practice ? "연습 경기 결과" : "온라인 경기 결과";
        outcome.text = won ? "승리!" : "패배";
        outcome.color = won ? new Color32(0, 114, 93, 255) : new Color32(164, 62, 47, 255);
        leftName.text = left;
        rightName.text = right;
        leftRole.text = side == 0 ? "나" : "상대";
        rightRole.text = side == 1 ? "나" : "상대";
        leftScore.text = final.LeftScore.ToString();
        rightScore.text = final.RightScore.ToString();
        leftTrophy.SetActive(final.LeftScore > final.RightScore);
        rightTrophy.SetActive(final.RightScore > final.LeftScore);
        replay.gameObject.SetActive(practice);
        returnLabel.text = practice ? "메인 메뉴로" : "광장으로";
        SetStatus(practice ? "연습 경기는 전적에 반영되지 않아요." : "전적을 저장하고 있어요…", practice);
        gameObject.SetActive(true);
    }

    internal void SetStatus(string message, bool canReturn)
    {
        status.text = message;
        back.interactable = canReturn;
    }
}
