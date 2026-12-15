using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using UnityEngine;
using UnityEngine.UIElements;
using static PlazaConnection;

[RequireComponent(typeof(UIDocument))]
public sealed class PlazaClient : MonoBehaviour
{
    VisualElement root, plazaScreen, login, hud, arena, players, directory, hosting;
    Button connect, match, practice, browse, create, newRoom, cancelRoom, closeList;
    ScrollView roomList;
    Label listMessage;
    byte[] lastList;
    bool browsing, requestPending;
    float nextListRefresh;
    TextField address, account, password;
    readonly Dictionary<string, PlazaAvatar> avatars = new();
    readonly HashSet<string> visible = new();
    readonly List<string> removed = new();
    PlazaConnection link;
    [SerializeField] Camera plazaCamera;
    VolleyballMatch matchView;
    RoomChat roomChat;
    string myId, opponent, currentMatch;
    bool inPlaza, waiting, hasAssignment;
    int side;
    uint volleySequence;
    Vector2Int lastDirection;
    float refreshAt;
    Font font;

    void Start()
    {
        root = GetComponent<UIDocument>().rootVisualElement;
        plazaScreen = root.Q("screen");
        font = Font.CreateDynamicFontFromOSFont(new[] { "Malgun Gothic", "Apple SD Gothic Neo", "Arial" }, 24);
        root.style.unityFontDefinition = FontDefinition.FromFont(font);
        root.Q<Label>("me").enableRichText = false;
        root.Q<Label>("roster").enableRichText = false;
        login = root.Q("login");
        hud = root.Q("hud");
        arena = root.Q("arena");
        players = root.Q("players");
        address = root.Q<TextField>("address");
        account = root.Q<TextField>("account");
        password = root.Q<TextField>("password");
        password.isPasswordField = true;
        connect = root.Q<Button>("connect");
        connect.clicked += Login;
        practice = root.Q<Button>("practice");
        practice.clicked += OpenPractice;
        match = root.Q<Button>("match");
        match.clicked += ToggleQueue;
        directory = root.Q("directory");
        hosting = root.Q("hosting");
        roomList = root.Q<ScrollView>("roomList");
        listMessage = root.Q<Label>("listMessage");
        root.Q<Label>("hostName").enableRichText = false;
        browse = root.Q<Button>("browse");
        browse.clicked += OpenList;
        closeList = root.Q<Button>("closeList");
        closeList.clicked += CloseList;
        create = root.Q<Button>("create");
        newRoom = root.Q<Button>("newRoom");
        create.clicked += CreateRoom;
        newRoom.clicked += CreateRoom;
        cancelRoom = root.Q<Button>("cancelRoom");
        cancelRoom.clicked += () => { cancelRoom.SetEnabled(false); Send(215); };
        root.Q<Button>("logout").clicked += () => Disconnect("");
        root.Q<Button>("leave").clicked += () => Send(215);
        root.Q("field").generateVisualContent += PlazaArt.DrawCourt;
        account.Focus();
    }

    void Label(string name, string message) => root.Q<Label>(name).text = message;

    async void Login()
    {
        if (link != null) return;
        string[] endpoint = address.value.Trim().Split(':');
        int port = 11021;
        if (endpoint[0].Length == 0 || endpoint.Length > 2 ||
            (endpoint.Length == 2 && (!int.TryParse(endpoint[1], out port) || port < 1 || port > 65535)))
        {
            Label("error", "서버 주소와 포트를 확인해 주세요.");
            return;
        }
        myId = account.value.Trim();
        byte[] id = Encoding.UTF8.GetBytes(myId);
        byte[] pw = Encoding.UTF8.GetBytes(password.value);
        if (id.Length == 0 || id.Length > 32 || pw.Length > 32 || pw.Length == 0)
        {
            Label("error", "아이디와 비밀번호는 각각 1~32바이트입니다.");
            return;
        }
        var body = new byte[66];
        id.CopyTo(body, 0);
        pw.CopyTo(body, 33);
        connect.SetEnabled(false);
        practice.SetEnabled(false);
        Label("error", "접속 중…");
        var connection = link = new PlazaConnection();
        try
        {
            await connection.Connect(endpoint[0], port);
            if (connection == link) Send(201, body);
        }
        catch (Exception)
        {
            if (connection == link) Disconnect("서버 주소와 실행 상태를 확인해 주세요.");
        }
    }

    void Send(ushort id, params byte[] data)
    {
        try { link?.Send(id, data); }
        catch (IOException) { Disconnect("서버 연결이 끊겼습니다."); }
    }

    void ToggleQueue()
    {
        if (!inPlaza || requestPending || browsing) return;
        SetPending(true);
        Send((ushort)(waiting ? 245 : 244));
    }

    void SetPending(bool pending)
    {
        requestPending = pending;
        match.SetEnabled(!pending);
        create.SetEnabled(!waiting && !pending);
        browse.SetEnabled(!waiting && !pending);
        newRoom.SetEnabled(!pending);
        closeList.SetEnabled(!pending);
        roomList.SetEnabled(!pending);
    }

    void OpenList()
    {
        if (!inPlaza || waiting || requestPending) return;
        browsing = true;
        directory.style.display = DisplayStyle.Flex;
        listMessage.RemoveFromClassList("failed");
        listMessage.text = "공개방을 불러오는 중…";
        RefreshList();
    }

    void RefreshList()
    {
        nextListRefresh = Time.unscaledTime + 1.5f;
        Send(252);
    }

    void CloseList()
    {
        browsing = false;
        directory.style.display = DisplayStyle.None;
        roomList.Clear();
        lastList = null;
    }

    void CreateRoom()
    {
        if (!inPlaza || waiting || requestPending) return;
        SetPending(true);
        Send(250);
    }

    void JoinRoom(uint listingId)
    {
        if (!browsing || requestPending || waiting) return;
        SetPending(true);
        Send(254, BitConverter.GetBytes(listingId));
    }

    void RoomError(ushort code)
    {
        SetPending(false);
        string reason = code switch
        {
            41 => "모든 방이 사용 중입니다. 잠시 후 다시 시도해 주세요.",
            62 => "이미 시작했거나 닫힌 방입니다. 다른 방을 선택해 주세요.",
            52 => "광장에서 매칭을 취소한 뒤 시도해 주세요.",
            _ => "방에 들어갈 수 없습니다. 다시 시도해 주세요."
        };
        if (!browsing) { Label("status", reason); return; }
        listMessage.text = reason;
        listMessage.AddToClassList("failed");
        RefreshList();
    }

    void ShowRooms(byte[] body)
    {
        if (BitConverter.ToUInt16(body, 0) != 0)
        {
            CloseList();
            Label("status", "방 목록을 확인할 수 없습니다.");
            return;
        }
        if (lastList != null && body.AsSpan().SequenceEqual(lastList)) return;
        lastList = body;
        roomList.Clear();
        if (!listMessage.ClassListContains("failed"))
            listMessage.text = body[2] == 0 ? "기다리는 방이 없어요. 첫 번째 방을 만들어 보세요." :
                "방장을 포함해 2명이 모이면 바로 경기가 시작됩니다.";
        for (int offset = 3; offset < body.Length; offset += 41)
        {
            uint listingId = BitConverter.ToUInt32(body, offset);
            int number = BitConverter.ToInt32(body, offset + 4) + 1;
            var row = new VisualElement();
            row.AddToClassList("room-row");
            var roomNumber = new Label($"방 {number:00}");
            roomNumber.AddToClassList("room-number");
            roomNumber.AddToClassList("bold");
            var host = new Label(ReadString(body, offset + 8)) { enableRichText = false };
            host.AddToClassList("host-id");
            var count = new Label("1 / 2");
            count.AddToClassList("capacity");
            row.Add(roomNumber);
            row.Add(host);
            row.Add(count);
            row.Add(new Button(() => JoinRoom(listingId)) { text = "참가" });
            roomList.Add(row);
        }
    }

    void Update()
    {
        if (link == null) return;
        try { link.Poll(Receive); }
        catch (Exception e) when (e is IOException || e is System.Net.Sockets.SocketException || e is InvalidDataException)
        {
            Disconnect("서버 연결이 끊겼습니다.");
            return;
        }
        if (!inPlaza) return;
        if (browsing && !requestPending && Time.unscaledTime >= nextListRefresh) RefreshList();
        foreach (var avatar in avatars.Values) avatar.Advance();
        Vector2Int direction = Vector2Int.zero;
        if (Application.isFocused && !browsing)
        {
            if (Input.GetKey(KeyCode.LeftArrow) || Input.GetKey(KeyCode.A)) direction.x--;
            if (Input.GetKey(KeyCode.RightArrow) || Input.GetKey(KeyCode.D)) direction.x++;
            if (Input.GetKey(KeyCode.UpArrow) || Input.GetKey(KeyCode.W)) direction.y++;
            if (Input.GetKey(KeyCode.DownArrow) || Input.GetKey(KeyCode.S)) direction.y--;
        }
        Move(direction);
    }

    void Move(Vector2Int direction)
    {
        if (!inPlaza || (direction == lastDirection && (direction == Vector2Int.zero || Time.unscaledTime < refreshAt))) return;
        lastDirection = direction;
        refreshAt = Time.unscaledTime + 0.1f;
        Send(242, unchecked((byte)direction.x), unchecked((byte)direction.y));
    }

    void Receive(ushort id, byte[] body)
    {
        int length = body.Length;
        switch (id)
        {
            case 202 when length == 2:
                ushort code = BitConverter.ToUInt16(body, 0);
                if (code != 0)
                {
                    Disconnect(code == 31 ? "이미 접속 중인 계정입니다." : code == 33 ?
                        "아이디와 비밀번호를 확인해 주세요." : "로그인 서버에 연결할 수 없습니다.");
                    return;
                }
                password.value = "";
                Label("me", myId);
                Label("status", "");
                Send(240);
                Send(230);
                break;
            case 231 when length == 10:
                Label("stats", BitConverter.ToUInt16(body, 0) == 0
                    ? $"{BitConverter.ToUInt32(body, 2)}승  {BitConverter.ToUInt32(body, 6)}패" : "전적 조회 실패");
                break;
            case 216 when length == 2:
                if (BitConverter.ToUInt16(body, 0) != 0) cancelRoom.SetEnabled(true);
                break;
            case 241 when length == 2:
                if (BitConverter.ToUInt16(body, 0) != 0) { Disconnect("광장에 입장할 수 없습니다."); return; }
                if (inPlaza) return;
                CloseCourt();
                CloseChat();
                currentMatch = null;
                hasAssignment = false;
                lastDirection = Vector2Int.zero;
                inPlaza = true;
                login.style.display = arena.style.display = hosting.style.display = DisplayStyle.None;
                hud.style.display = DisplayStyle.Flex;
                SetWaiting(false);
                break;
            case 243 when inPlaza && length >= 1 && length == 1 + 38 * body[0]:
                Snapshot(body);
                break;
            case 246 when inPlaza && length == 3:
                SetWaiting(body[2] != 0);
                Label("status", BitConverter.ToUInt16(body, 0) != 0 ? "매칭 신청을 확인해 주세요." :
                    waiting ? "상대를 찾고 있어요…" : "매칭을 취소했어요.");
                break;
            case 247 when length == 38 && body[4] <= 1:
                side = body[4];
                opponent = ReadString(body, 5);
                hasAssignment = true;
                Label("room", $"경기장 {BitConverter.ToInt32(body, 0) + 1}    /    내 위치  {(side == 0 ? "왼쪽" : "오른쪽")}");
                break;
            case 232 when length == 37:
                string matchId = ReadString(body, 0, 37);
                if (matchId == currentMatch) break;
                CloseCourt();
                CloseChat();
                currentMatch = matchId;
                ClearField();
                hosting.style.display = DisplayStyle.None;
                arena.style.display = DisplayStyle.Flex;
                Label("roster", side == 0 ? $"{myId}   vs   {opponent}" : $"{opponent}   vs   {myId}");
                Label("matchId", currentMatch);
                Label("result", "경기장 배정 완료 · 서버 상태를 기다리는 중");
                roomChat = new RoomChat(root, chatBody => Send(RoomChatProtocol.Request, chatBody));
                break;
            case RoomChatProtocol.Response when roomChat != null && length == 2:
                if (BitConverter.ToInt16(body, 0) != 0) roomChat.ReportSendFailure();
                break;
            case RoomChatProtocol.Notify when roomChat != null:
                if (RoomChatProtocol.TryDecode(body, out string sender, out string message))
                    roomChat.AddMessage(sender, message);
                break;
            case VolleyballProtocol.State:
                ReceiveVolleyball(body);
                break;
            case 248 when length == 37:
                if (ReadString(body, 0, 37) == currentMatch) Label("status", "경기 취소 · 전적 변동 없음");
                break;
            case 251 when inPlaza && length == 6:
                ushort createResult = BitConverter.ToUInt16(body, 0);
                if (createResult != 0) { RoomError(createResult); return; }
                ClearField();
                Label("status", "");
                Label("hostRoom", $"공개방 {BitConverter.ToInt32(body, 2) + 1:00}    /    1명 참여 중 · 정원 2명");
                Label("hostName", myId + "  ·  방장");
                cancelRoom.SetEnabled(true);
                hosting.style.display = DisplayStyle.Flex;
                break;
            case 253 when browsing && length >= 3 && length == 3 + body[2] * 41:
                ShowRooms(body);
                break;
            case 255 when inPlaza && length == 2:
                RoomError(BitConverter.ToUInt16(body, 0));
                break;
            case 233 when length == 72:
                if (BitConverter.ToUInt16(body, 0) == 0)
                {
                    if (ReadString(body, 2, 37) == currentMatch)
                    {
                        string result = ReadString(body, 39) == myId ? "승리!" : "패배";
                        string finalScore = matchView?.FinalScore;
                        Label("status", finalScore == null ? result : $"{result}  ·  {finalScore}");
                    }
                    Send(230);
                }
                else if (ReadString(body, 2, 37) == currentMatch)
                {
                    CloseCourt();
                    Label("result", "전적 저장 실패 · 서버 재시도를 기다리고 있어요.");
                }
                break;
        }
    }

    void OpenPractice()
    {
        if (link != null || matchView != null) return;
        matchView = VolleyballMatch.Open(transform, root, CloseCourt);
        ShowCourt();
    }

    void ReceiveVolleyball(byte[] body)
    {
        if (!hasAssignment || !Guid.TryParseExact(currentMatch, "D", out _) ||
            !VolleyballProtocol.TryReadState(body, currentMatch, out var state)) return;
        if (matchView != null)
        {
            matchView.Receive(state);
            return;
        }
        if (state.Phase != VolleyballPhase.Waiting) return;
        volleySequence = 0;
        string matchId = currentMatch;
        string left = side == 0 ? myId : opponent;
        string right = side == 0 ? opponent : myId;
        matchView = VolleyballMatch.Open(transform, root, () => Send(215), side, left, right,
            input => Send(VolleyballProtocol.Input, VolleyballProtocol.MakeInput(matchId, ++volleySequence, input)), state, roomChat);
        ShowCourt();
        Send(VolleyballProtocol.Ready, VolleyballProtocol.MakeReady(matchId));
    }

    void CloseChat()
    {
        roomChat?.Remove();
        roomChat = null;
    }

    void ShowCourt()
    {
        plazaScreen.style.display = DisplayStyle.None;
        if (plazaCamera) plazaCamera.enabled = false;
    }

    void CloseCourt()
    {
        if (matchView == null) return;
        matchView.gameObject.SetActive(false);
        Destroy(matchView.gameObject);
        matchView = null;
        plazaScreen.style.display = DisplayStyle.Flex;
        if (plazaCamera) plazaCamera.enabled = true;
    }

    void Snapshot(byte[] body)
    {
        visible.Clear();
        for (int offset = 1; offset < body.Length; offset += 38)
        {
            string id = ReadString(body, offset);
            visible.Add(id);
            var position = new Vector2(640 + BitConverter.ToInt16(body, offset + 33),
                382 - BitConverter.ToInt16(body, offset + 35) * 0.88f);
            if (!avatars.TryGetValue(id, out var avatar))
            {
                avatar = new PlazaAvatar(id, id == myId, position);
                avatars.Add(id, avatar);
                players.Add(avatar);
            }
            avatar.SetTarget(position, body[offset + 37] != 0);
        }
        removed.Clear();
        foreach (string id in avatars.Keys)
            if (!visible.Contains(id)) removed.Add(id);
        foreach (string id in removed)
        {
            avatars[id].RemoveFromHierarchy();
            avatars.Remove(id);
        }
        Label("online", $"접속  {avatars.Count}명");
    }

    void SetWaiting(bool value)
    {
        waiting = value;
        match.text = waiting ? "매칭 취소" : "자동 매칭";
        SetPending(false);
    }

    void ClearField()
    {
        CloseList();
        inPlaza = false;
        players.Clear();
        avatars.Clear();
        hud.style.display = DisplayStyle.None;
    }

    void Disconnect(string message)
    {
        link?.Dispose();
        link = null;
        CloseCourt();
        CloseChat();
        currentMatch = null;
        hasAssignment = false;
        ClearField();
        arena.style.display = hosting.style.display = DisplayStyle.None;
        login.style.display = DisplayStyle.Flex;
        connect.SetEnabled(true);
        practice.SetEnabled(true);
        Label("error", message);
    }

    void OnDestroy()
    {
        link?.Dispose();
        link = null;
        CloseChat();
        if (font) Destroy(font);
    }
}
