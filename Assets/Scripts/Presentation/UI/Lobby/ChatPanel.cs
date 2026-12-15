using System;
using TMPro;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;

// The same dock is reused for plaza and match chat. It never retains the previous channel's history.
public sealed class ChatPanel : MonoBehaviour
{
    public Button toggle, sendButton;
    public GameObject panel;
    public TMP_InputField input;
    public TMP_Text title, error, toggleText, linePrefab;
    public ScrollRect history;
    public RectTransform arrow;
    Action<ushort,byte[]> send;
    int unread, lastInputFrame = -1;
    bool room;
    string myId;
    public bool Typing => (input.isActiveAndEnabled && input.isFocused) || lastInputFrame == Time.frameCount;

    public void Bind(Action<ushort,byte[]> transmit)
    {
        send = transmit;
        toggle.onClick.AddListener(() => Expand(!panel.activeSelf));
        sendButton.onClick.AddListener(Submit);
        input.onSubmit.AddListener(_ => { if (!input.wasCanceled) Submit(); });
        input.onEndEdit.AddListener(_ => lastInputFrame = Time.frameCount);
    }

    public void Open(string id, bool inRoom)
    {
        Close();
        room = inRoom;
        myId = id;
        title.text = room ? "경기 채팅" : "광장 채팅";
        gameObject.SetActive(true);
        Expand(false);
    }

    public void Close()
    {
        EndTyping();
        foreach (Transform child in history.content)
        {
            child.gameObject.SetActive(false);
            Destroy(child.gameObject);
        }
        error.text = input.text = "";
        unread = 0;
        gameObject.SetActive(false);
    }

    public void EndTyping()
    {
        if (input.isFocused) input.DeactivateInputField();
        if (EventSystem.current && EventSystem.current.currentSelectedGameObject == input.gameObject)
            EventSystem.current.SetSelectedGameObject(null);
    }

    public bool HandleEscape()
    {
        if (!Typing) return false;
        lastInputFrame = Time.frameCount;
        EndTyping();
        return true;
    }

    void Expand(bool show)
    {
        panel.SetActive(show);
        arrow.localRotation = Quaternion.Euler(0, 0, show ? 0 : 180);
        if (show)
        {
            unread = 0;
            ScrollToLast();
            input.ActivateInputField();
        }
        else EndTyping();
        Caption();
    }

    void Caption() => toggleText.text = unread == 0 ? title.text : $"새 메시지 {unread}";

    void ScrollToLast()
    {
        Canvas.ForceUpdateCanvases();
        history.verticalNormalizedPosition = 0;
    }

    void Submit()
    {
        lastInputFrame = Time.frameCount;
        var message = input.text.Trim();
        if (message.Length == 0) return;
        if (!RoomChatProtocol.TryEncode(message, out var body))
        {
            error.text = "최대 256바이트까지 보낼 수 있어요.";
            return;
        }
        error.text = input.text = "";
        send(room ? RoomChatProtocol.Request : (ushort)224, body);
        if (isActiveAndEnabled) input.ActivateInputField();
    }

    public void Receive(ushort id, byte[] body)
    {
        if (!isActiveAndEnabled || room != (id == RoomChatProtocol.Response || id == RoomChatProtocol.Notify)) return;
        if (id == 225 || id == RoomChatProtocol.Response)
        {
            if (body.Length == 2 && BitConverter.ToUInt16(body, 0) != 0)
                error.text = "메시지를 보내지 못했어요.";
            return;
        }
        if (!RoomChatProtocol.TryDecode(body, out var sender, out var message)) return;
        var line = Instantiate(linePrefab, history.content);
        line.text = sender + "    " + message;
        line.color = sender == myId ? new Color32(132, 246, 211, 255) : Color.white;
        if (history.content.childCount > (room ? 30 : 50))
        {
            var oldest = history.content.GetChild(0);
            oldest.SetParent(null);
            Destroy(oldest.gameObject);
        }
        if (panel.activeSelf) ScrollToLast();
        else { unread++; Caption(); }
    }
}
