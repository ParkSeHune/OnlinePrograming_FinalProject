using System;
using System.Text;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

public sealed class RoomDialog : MonoBehaviour
{
    public Button open, locked, close, submit;
    public GameObject modes, target;
    public TMP_InputField title, password;
    public TMP_Text heading, openLabel, lockedLabel, submitLabel, hint, error, host;
    public Sprite selected, normal;

    internal bool Creating { get; private set; }
    internal bool Private { get; private set; }
    internal uint ListingId { get; private set; }
    internal string RoomTitle => title.text.Trim();
    internal bool Visible => gameObject.activeSelf;

    internal void Bind(Action confirm, Action cancel)
    {
        open.onClick.AddListener(() => SelectMode(false));
        locked.onClick.AddListener(() => SelectMode(true));
        close.onClick.AddListener(() => cancel());
        submit.onClick.AddListener(() => confirm());
        title.onSubmit.AddListener(_ =>
        {
            if (title.wasCanceled || !submit.interactable) return;
            if (Private) password.ActivateInputField();
            else confirm();
        });
        password.onSubmit.AddListener(_ => { if (!password.wasCanceled && submit.interactable) confirm(); });
    }

    internal void ShowCreate(string player)
    {
        Creating = true;
        ListingId = 0;
        heading.text = "방 만들기";
        submitLabel.text = "방 만들기";
        title.text = player + "의 방";
        modes.SetActive(true);
        target.SetActive(false);
        gameObject.SetActive(true);
        SelectMode(false);
        title.ActivateInputField();
    }

    internal void ShowJoin(RoomProtocol.Row row)
    {
        Creating = false;
        ListingId = row.Id;
        heading.text = "비밀방 입장";
        submitLabel.text = "입장하기";
        title.text = row.Title;
        host.text = $"방 {row.Number:00}    ·    방장  {row.Host}";
        modes.SetActive(false);
        target.SetActive(true);
        gameObject.SetActive(true);
        SelectMode(true);
        password.ActivateInputField();
    }

    void SelectMode(bool usePassword)
    {
        Private = usePassword;
        if (!usePassword) password.text = "";
        Style(open, openLabel, !Private);
        Style(locked, lockedLabel, Private);
        ((TMP_Text)password.placeholder).text = !Creating ? "방 비밀번호 입력" :
            Private ? "비밀번호 설정" : "비밀방에서만 사용해요";
        hint.text = !Creating ? "방장이 설정한 비밀번호를 입력해 주세요." :
            Private ? "비밀번호를 아는 사람만 입장할 수 있어요." :
            "누구나 목록이나 자동 매칭으로 입장할 수 있어요.";
        Busy(false);
    }

    void Style(Button button, TMP_Text caption, bool active)
    {
        button.image.sprite = active ? selected : normal;
        caption.color = active ? Color.white : new Color32(23, 60, 70, 255);
    }

    internal void Busy(bool pending, string message = "")
    {
        error.text = message;
        close.interactable = submit.interactable = open.interactable = locked.interactable = !pending;
        title.interactable = !pending && Creating;
        password.interactable = !pending && Private;
    }

    internal void Retry(string message)
    {
        Busy(false, message);
        if (Private) password.ActivateInputField();
        else title.ActivateInputField();
    }

    internal void Hide()
    {
        password.text = "";
        title.text = "";
        gameObject.SetActive(false);
    }

    internal bool TrySubmit(out byte[] body)
    {
        body = null;
        if (!Visible || !submit.interactable) return false;
        string name = RoomTitle;
        string key = Private ? password.text : "";
        if (Creating && (name.Length == 0 || HasControl(name) || Encoding.UTF8.GetByteCount(name) > RoomProtocol.TitleBytes))
        {
            error.text = "방 제목은 1~60바이트로 입력해 주세요.";
            title.ActivateInputField();
            return false;
        }
        if (Private && (key.Length == 0 || key.Trim() != key || HasControl(key) ||
                        Encoding.UTF8.GetByteCount(key) > RoomProtocol.PasswordBytes))
        {
            error.text = "비밀번호는 앞뒤 공백 없이 1~32바이트로 입력해 주세요.";
            password.ActivateInputField();
            return false;
        }
        body = Creating ? RoomProtocol.CreateBody(name, Private, key) : RoomProtocol.JoinBody(ListingId, key);
        password.text = "";
        Busy(true);
        return true;
    }

    static bool HasControl(string value)
    {
        foreach (char c in value) if (char.IsControl(c)) return true;
        return false;
    }
}
