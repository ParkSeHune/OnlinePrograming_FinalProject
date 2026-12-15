using TMPro;
using UnityEngine;
using UnityEngine.UI;

public sealed class MatchResultDialog : MonoBehaviour
{
    public TMP_Text mode, outcome, leftName, rightName, leftRole, rightRole;
    public TMP_Text leftScore, rightScore, status, returnLabel, replayLabel, rematchHint;
    public GameObject leftTrophy, rightTrophy;
    public Button back, replay;

    internal void Show(VolleyballState final, int side, string left, string right, bool practice)
    {
        bool won = final.Sets(side) > final.Sets(1 - side);
        mode.text = practice ? "연습 경기 결과" : "온라인 경기 결과";
        outcome.text = won ? "승리!" : "패배";
        outcome.color = won ? new Color32(0, 114, 93, 255) : new Color32(164, 62, 47, 255);
        leftName.text = left;
        rightName.text = right;
        leftRole.text = side == 0 ? "나" : "상대";
        rightRole.text = side == 1 ? "나" : "상대";
        leftScore.text = final.LeftSets.ToString();
        rightScore.text = final.RightSets.ToString();
        leftTrophy.SetActive(final.LeftSets > final.RightSets);
        rightTrophy.SetActive(final.RightSets > final.LeftSets);
        back.interactable = replay.interactable = true;
        returnLabel.text = practice ? "메인 메뉴로" : "광장으로";
        replayLabel.text = practice ? "다시 연습" : "계속하기";
        rematchHint.text = practice ? "두 세트를 먼저 이기면 승리해요." : "60초 안에 두 사람이 계속하기를 누르면 다시 대전해요.";
        status.text = practice ? "연습 경기는 전적에 반영되지 않아요." : "전적을 저장하고 있어요…";
        gameObject.SetActive(true);
    }

    internal void SetRematch(bool mine, bool available)
    {
        replay.interactable = available && !mine;
        replayLabel.text = !available ? "대전 종료" : mine ? "대기 중" : "계속하기";
        rematchHint.text = !available ? "상대가 나갔거나 다시 대전할 시간이 지났어요." :
            mine ? "상대의 선택을 기다리는 중이에요.  (1/2)" : "상대가 계속하기를 눌렀어요.  (1/2)";
    }
}
