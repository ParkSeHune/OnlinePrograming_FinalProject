using System;
using System.Text;
using UnityEngine;
using UnityEngine.UIElements;

internal sealed class RoomChat
{
    const int HistoryLimit = 30;

    readonly VisualElement container, panel;
    readonly ScrollView history;
    readonly TextField entry;
    readonly Label status;
    readonly Button toggle;
    readonly Action<byte[]> send;
    bool expanded;
    int escapeFrame = -1;

    public RoomChat(VisualElement root, Action<byte[]> send)
    {
        this.send = send;
        container = new VisualElement { pickingMode = PickingMode.Ignore };
        container.AddToClassList("room-chat");
        container.styleSheets.Add(Resources.Load<StyleSheet>("VolleyballHud"));
        root.Add(container);

        panel = new VisualElement();
        panel.AddToClassList("room-chat-panel");
        panel.Add(new Label("경기 채팅") { name = "room-chat-title" });
        container.Add(panel);

        history = new ScrollView(ScrollViewMode.Vertical) { name = "room-chat-history" };
        history.horizontalScrollerVisibility = ScrollerVisibility.Hidden;
        panel.Add(history);
        status = new Label { name = "room-chat-status" };
        panel.Add(status);

        var composer = new VisualElement { name = "room-chat-composer" };
        panel.Add(composer);
        entry = new TextField { name = "room-chat-entry", maxLength = RoomChatProtocol.MaxMessageBytes };
        entry.RegisterCallback<KeyDownEvent>(OnEntryKeyDown, TrickleDown.TrickleDown);
        composer.Add(entry);
        composer.Add(new Button(Submit) { name = "room-chat-send", text = "보내기", focusable = false });
        toggle = new Button(() => SetExpanded(!expanded)) { name = "room-chat-toggle", focusable = false };
        container.Add(toggle);
        SetExpanded(false);
    }

    public bool IsTyping => entry.focusController?.focusedElement is VisualElement focused &&
        (focused == entry || entry.Contains(focused));

    public bool HandleEscape()
    {
        if (escapeFrame == Time.frameCount) return true;
        if (!IsTyping) return false;
        escapeFrame = Time.frameCount;
        Blur();
        return true;
    }

    public void Remove() => container.RemoveFromHierarchy();

    public void ReportSendFailure() => status.text = "메시지를 보내지 못했어요.";

    public void AddMessage(string sender, string message)
    {
        var line = new Label($"{sender}  {message}") { enableRichText = false };
        line.AddToClassList("room-chat-line");
        history.Add(line);
        if (history.childCount > HistoryLimit) history.RemoveAt(0);
        if (expanded) ScrollToLatest();
        else toggle.text = "채팅 · 새 메시지";
    }

    void SetExpanded(bool open)
    {
        expanded = open;
        panel.style.display = open ? DisplayStyle.Flex : DisplayStyle.None;
        toggle.text = open ? "채팅 접기" : "채팅";
        if (open)
        {
            entry.Focus();
            ScrollToLatest();
        }
        else if (IsTyping) Blur();
    }

    void ScrollToLatest() =>
        history.schedule.Execute(() => history.scrollOffset = new Vector2(0f, history.verticalScroller.highValue));

    void OnEntryKeyDown(KeyDownEvent evt)
    {
        if (evt.keyCode == KeyCode.Escape)
        {
            evt.StopImmediatePropagation();
            HandleEscape();
            return;
        }
        if (evt.keyCode != KeyCode.Return && evt.keyCode != KeyCode.KeypadEnter) return;
        evt.StopImmediatePropagation();
        Submit();
    }

    void Submit()
    {
        string message = entry.value?.Trim() ?? "";
        if (message.Length == 0) return;
        if (!RoomChatProtocol.TryEncode(message, out byte[] body))
        {
            status.text = "최대 256바이트까지 보낼 수 있어요.";
            return;
        }
        status.text = "";
        entry.value = "";
        send(body);
    }

    void Blur() => entry.focusController?.focusedElement?.Blur();
}

internal static class RoomChatProtocol
{
    public const ushort Request = 221, Response = 222, Notify = 223;
    public const int MaxMessageBytes = 256;
    const int UserIdSize = 33;
    const int MessageSize = MaxMessageBytes + 1;

    public static bool TryEncode(string message, out byte[] body)
    {
        body = null;
        if (string.IsNullOrWhiteSpace(message) || message.IndexOf('\0') >= 0 ||
            Encoding.UTF8.GetByteCount(message) > MaxMessageBytes) return false;
        body = new byte[MessageSize];
        Encoding.UTF8.GetBytes(message, 0, message.Length, body, 0);
        return true;
    }

    public static bool TryDecode(byte[] body, out string sender, out string message)
    {
        sender = message = null;
        if (body.Length != UserIdSize + MessageSize) return false;
        int senderEnd = Array.IndexOf(body, (byte)0, 0, UserIdSize);
        int messageEnd = Array.IndexOf(body, (byte)0, UserIdSize, MessageSize);
        if (senderEnd <= 0 || messageEnd <= UserIdSize) return false;
        sender = Encoding.UTF8.GetString(body, 0, senderEnd);
        message = Encoding.UTF8.GetString(body, UserIdSize, messageEnd - UserIdSize);
        return true;
    }
}
