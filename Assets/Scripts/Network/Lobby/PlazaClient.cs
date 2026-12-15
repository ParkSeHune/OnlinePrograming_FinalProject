using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using UnityEngine;
using UnityEngine.SceneManagement;
using static PlazaConnection;

public sealed class PlazaClient : MonoBehaviour
{
    [SerializeField] SkycourtUI ui;
    [SerializeField] Camera plazaCamera;
    readonly Dictionary<string, PlazaArt> avatars = new();
    readonly HashSet<string> visible = new();
    readonly List<string> removed = new();
    PlazaConnection link;
    VolleyballMatch matchView;
    bool loadingCourt;
    string requestedMatch;
    VolleyballState initialState;
    ChatPanel chat;
    string myId, opponent, currentMatch;
    bool inPlaza, waiting, hasAssignment, browsing, requestPending, listFailed;
    byte[] lastList;
    int side;
    uint volleySequence;
    Vector2Int lastDirection;
    float refreshAt, nextListRefresh;

    void Start()
    {
        if (!ui || !plazaCamera)
        {
            Debug.LogError("Plaza requires SkycourtCanvas and the plaza camera.", this);
            enabled = false;
            return;
        }
        chat = ui.chat;
        chat.Bind(Send);
        ui.onlinePlay.onClick.AddListener(() => ShowLogin(""));
        ui.closeLogin.onClick.AddListener(BackToTitle);
        ui.howTo.onClick.AddListener(() => ui.guide.SetActive(true));
        ui.closeGuide.onClick.AddListener(() => ui.guide.SetActive(false));
        ui.connect.onClick.AddListener(Login);
        ui.password.onSubmit.AddListener(_ => { if (!ui.password.wasCanceled) Login(); });
        ui.account.onSubmit.AddListener(_ => { if (!ui.account.wasCanceled) ui.password.ActivateInputField(); });
        ui.practice.onClick.AddListener(OpenPractice);
        ui.match.onClick.AddListener(ToggleQueue);
        ui.browse.onClick.AddListener(OpenList);
        ui.closeList.onClick.AddListener(CloseList);
        ui.create.onClick.AddListener(CreateRoom);
        ui.newRoom.onClick.AddListener(CreateRoom);
        ui.cancelRoom.onClick.AddListener(() => { ui.cancelRoom.interactable = false; Send(215); });
        ui.logout.onClick.AddListener(() => Disconnect(""));
        ui.leave.onClick.AddListener(() => Send(215));
    }

    void ShowLogin(string message)
    {
        ui.title.SetActive(true);
        ui.login.SetActive(true);
        ui.error.text = message;
        ui.account.ActivateInputField();
    }

    void BackToTitle()
    {
        if (link != null) return;
        ui.password.text = "";
        ui.login.SetActive(false);
        ui.title.SetActive(true);
    }

    void ConnectionButtons(bool enabled)
    {
        ui.connect.interactable = ui.closeLogin.interactable = enabled;
        ui.account.interactable = ui.password.interactable = ui.address.interactable = enabled;
    }

    async void Login()
    {
        if (link != null) return;
        string[] endpoint = ui.address.text.Trim().Split(':');
        int port = 11021;
        if (endpoint[0].Length == 0 || endpoint.Length > 2 ||
            (endpoint.Length == 2 && (!int.TryParse(endpoint[1], out port) || port < 1 || port > 65535)))
        {
            ui.error.text = "서버 주소와 포트를 확인해 주세요.";
            return;
        }
        myId = ui.account.text.Trim();
        byte[] id = Encoding.UTF8.GetBytes(myId);
        byte[] pw = Encoding.UTF8.GetBytes(ui.password.text);
        if (id.Length == 0 || id.Length > 32 || pw.Length > 32 || pw.Length == 0)
        {
            ui.error.text = "아이디와 비밀번호는 각각 1~32바이트입니다.";
            return;
        }
        var body = new byte[66];
        id.CopyTo(body, 0);
        pw.CopyTo(body, 33);
        ConnectionButtons(false);
        ui.error.text = "접속 중…";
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
        ui.match.interactable = !pending;
        ui.create.interactable = !waiting && !pending;
        ui.browse.interactable = !waiting && !pending;
        ui.newRoom.interactable = !pending;
        ui.closeList.interactable = !pending;
        ui.roomActions.interactable = !pending;
    }

    void OpenList()
    {
        if (!inPlaza || waiting || requestPending) return;
        chat.EndTyping();
        browsing = true;
        ui.directory.SetActive(true);
        listFailed = false;
        ui.listMessage.color = new Color32(23, 100, 95, 255);
        ui.listMessage.text = "공개방을 불러오는 중…";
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
        ui.directory.SetActive(false);
        ui.ClearRooms();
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
        if (!browsing) { ui.Notice(reason); return; }
        ui.listMessage.text = reason;
        listFailed = true;
        ui.listMessage.color = new Color32(154, 53, 41, 255);
        RefreshList();
    }

    void ShowRooms(byte[] body)
    {
        if (BitConverter.ToUInt16(body, 0) != 0)
        {
            CloseList();
            ui.Notice("방 목록을 확인할 수 없습니다.");
            return;
        }
        if (lastList != null && body.AsSpan().SequenceEqual(lastList)) return;
        lastList = body;
        ui.ClearRooms();
        ui.emptyList.SetActive(body[2] == 0);
        if (!listFailed)
            ui.listMessage.text = body[2] == 0 ? "공개방을 만들어 상대를 기다려 보세요." :
                "방장을 포함해 2명이 모이면 바로 경기가 시작됩니다.";
        for (int offset = 3; offset < body.Length; offset += 41)
        {
            uint listingId = BitConverter.ToUInt32(body, offset);
            int number = BitConverter.ToInt32(body, offset + 4) + 1;
            ui.AddRoom(number, ReadString(body, offset + 8), () => JoinRoom(listingId));
        }
    }

    void Update()
    {
        if (!loadingCourt && matchView == null && Input.GetKeyDown(KeyCode.Escape))
        {
            if (ui.guide.activeSelf) ui.guide.SetActive(false);
            else if (ui.login.activeSelf) BackToTitle();
            else if (browsing && !requestPending) CloseList();
            else if (inPlaza) chat.HandleEscape();
        }
        if (ui.login.activeSelf && link == null && Input.GetKeyDown(KeyCode.Tab))
        {
            var next = ui.address.isFocused ? ui.account : ui.account.isFocused ? ui.password : ui.address;
            next.ActivateInputField();
        }
        if (link == null) return;
        try { link.Poll(Receive); }
        catch (Exception e) when (e is IOException || e is System.Net.Sockets.SocketException || e is InvalidDataException)
        {
            Disconnect("서버 연결이 끊겼습니다.");
            return;
        }
        if (!inPlaza || matchView || loadingCourt) return;
        if (browsing && !requestPending && Time.unscaledTime >= nextListRefresh) RefreshList();
        
        Vector2Int direction = Vector2Int.zero;
        if (Application.isFocused && !browsing && !chat.Typing)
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
            case 225:
            case 226:
                chat.Receive(id, body);
                break;
            case 202 when length == 2:
                ushort code = BitConverter.ToUInt16(body, 0);
                if (code != 0)
                {
                    Disconnect(code == 31 ? "이미 접속 중인 계정입니다." : code == 33 ?
                        "아이디와 비밀번호를 확인해 주세요." : "로그인 서버에 연결할 수 없습니다.");
                    return;
                }
                ui.password.text = "";
                ui.me.text = myId;
                ui.Notice("");
                Send(240);
                Send(230);
                break;
            case 231 when length == 10:
                ui.stats.text = BitConverter.ToUInt16(body, 0) == 0
                    ? $"{BitConverter.ToUInt32(body, 2)}승  {BitConverter.ToUInt32(body, 6)}패" : "전적 조회 실패";
                break;
            case 216 when length == 2:
                if (BitConverter.ToUInt16(body, 0) != 0) ui.cancelRoom.interactable = true;
                break;
            case 241 when length == 2:
                if (BitConverter.ToUInt16(body, 0) != 0) { Disconnect("광장에 입장할 수 없습니다."); return; }
                if (inPlaza) return;
                // Keep the final score on screen while the server resumes plaza snapshots.
                bool readingResult = matchView && matchView.ShowingResult;
                if (readingResult) matchView.AllowReturn();
                else CloseCourt();
                currentMatch = null;
                hasAssignment = false;
                lastDirection = Vector2Int.zero;
                inPlaza = true;
                ui.title.SetActive(false);
                ui.login.SetActive(false);
                ui.arena.SetActive(false);
                ui.hosting.SetActive(false);
                if (!readingResult) ShowPlaza();
                SetWaiting(false);
                break;
            case 243 when inPlaza && length >= 1 && length == 1 + 38 * body[0]:
                Snapshot(body);
                break;
            case 246 when inPlaza && length == 3:
                SetWaiting(body[2] != 0);
                ui.Notice(BitConverter.ToUInt16(body, 0) != 0 ? "매칭 신청을 확인해 주세요." :
                    waiting ? "상대를 찾고 있어요…" : "매칭을 취소했어요.");
                break;
            case 247 when length == 38 && body[4] <= 1:
                side = body[4];
                opponent = ReadString(body, 5);
                hasAssignment = true;
                ui.room.text = $"경기장 {BitConverter.ToInt32(body, 0) + 1}    /    내 위치  {(side == 0 ? "왼쪽" : "오른쪽")}";
                break;
            case 232 when length == 37:
                string matchId = ReadString(body, 0, 37);
                if (matchId == currentMatch) break;
                CloseCourt();
                currentMatch = matchId;
                ClearField();
                ui.Notice("");
                ui.hosting.SetActive(false);
                ui.arena.SetActive(true);
                ui.roster.text = side == 0 ? $"{myId}   vs   {opponent}" : $"{opponent}   vs   {myId}";
                ui.matchId.text = currentMatch;
                ui.result.text = "경기장 배정 완료 · 서버 상태를 기다리는 중";
                chat.Open(myId, inRoom: true);
                break;
            case RoomChatProtocol.Response:
            case RoomChatProtocol.Notify:
                chat.Receive(id, body);
                break;
            case VolleyballProtocol.State:
                ReceiveVolleyball(body);
                break;
            case 248 when length == 37:
                if (ReadString(body, 0, 37) == currentMatch) ui.Notice("경기 취소 · 전적 변동 없음");
                break;
            case 251 when inPlaza && length == 6:
                ushort createResult = BitConverter.ToUInt16(body, 0);
                if (createResult != 0) { RoomError(createResult); return; }
                ClearField();
                ui.Notice("");
                ui.hostRoom.text = $"공개방 {BitConverter.ToInt32(body, 2) + 1:00}    /    1명 참여 중 · 정원 2명";
                ui.hostName.text = myId + "  ·  방장";
                ui.cancelRoom.interactable = true;
                ui.hosting.SetActive(true);
                break;
            case 253 when browsing && length >= 3 && length == 3 + body[2] * 41:
                ShowRooms(body);
                break;
            case 255 when inPlaza && length == 2:
                RoomError(BitConverter.ToUInt16(body, 0));
                break;
            case 233 when length == 72:
                bool saved = BitConverter.ToUInt16(body, 0) == 0;
                if (ReadString(body, 2, 37) == requestedMatch && matchView)
                    matchView.SetResultStatus(saved ? "경기 결과가 전적에 반영됐어요." :
                        "전적 저장 실패 · 서버에서 재시도할 수 있어요.", inPlaza || !saved);
                // A retry from a previous match should only update the record.
                if (saved) Send(230);
                break;
        }
    }

    void ShowPlaza()
    {
        ui.plaza.SetActive(true);
        chat.Open(myId, inRoom: false);
    }

    void OpenPractice()
    {
        if (link != null || matchView || loadingCourt) return;
        ui.title.SetActive(false);
        LoadCourt(null, default);
    }

    void ReceiveVolleyball(byte[] body)
    {
        if (!hasAssignment || !Guid.TryParseExact(currentMatch, "D", out _) ||
            !VolleyballProtocol.TryReadState(body, currentMatch, out var state)) return;
        if (matchView) matchView.Receive(state);
        else if (state.Phase == VolleyballPhase.Waiting) LoadCourt(currentMatch, state);
    }

    void LoadCourt(string matchId, VolleyballState state)
    {
        requestedMatch = matchId;
        initialState = state;
        if (loadingCourt) return;
        loadingCourt = true;
        SceneManager.LoadSceneAsync("Game", LoadSceneMode.Additive);
    }

    internal void EnterCourt(VolleyballMatch court)
    {
        // Match cancellation or disconnect can arrive while Game is loading.
        if (!loadingCourt || requestedMatch != currentMatch)
        {
            loadingCourt = false;
            court.gameObject.SetActive(false);
            SceneManager.UnloadSceneAsync(court.gameObject.scene);
            return;
        }

        loadingCourt = false;
        SceneManager.SetActiveScene(court.gameObject.scene);
        matchView = court;
        ui.arena.SetActive(false);
        plazaCamera.enabled = false;
        if (requestedMatch == null)
        {
            court.OpenPractice(CloseCourt);
            return;
        }

        volleySequence = 0;
        string matchId = currentMatch;
        string left = side == 0 ? myId : opponent;
        string right = side == 0 ? opponent : myId;
        court.Open(LeaveOnlineCourt, side, left, right, initialState,
            input => Send(VolleyballProtocol.Input, VolleyballProtocol.MakeInput(matchId, ++volleySequence, input)), chat);
        Send(VolleyballProtocol.Ready, VolleyballProtocol.MakeReady(matchId));
    }

    void LeaveOnlineCourt()
    {
        if (!inPlaza)
        {
            Send(215);
            return;
        }
        CloseCourt();
        ShowPlaza();
    }

    void CloseCourt()
    {
        if (!matchView) return;
        SceneManager.SetActiveScene(gameObject.scene);
        var scene = matchView.gameObject.scene;
        matchView.gameObject.SetActive(false);
        matchView = null;
        SceneManager.UnloadSceneAsync(scene);
        plazaCamera.enabled = true;
        if (link == null) ui.title.SetActive(true);
    }

    void Snapshot(byte[] body)
    {
        visible.Clear();
        for (int offset = 1; offset < body.Length; offset += 38)
        {
            string id = ReadString(body, offset);
            visible.Add(id);
            var position = new Vector2(BitConverter.ToInt16(body, offset + 33),
                BitConverter.ToInt16(body, offset + 35) * .88f - 18);
            if (!avatars.TryGetValue(id, out var avatar))
            {
                avatar = Instantiate(ui.avatarPrefab, ui.players);
                avatar.Place(id, id == myId, position);
                avatars.Add(id, avatar);
            }
            avatar.SetTarget(position, body[offset + 37] != 0);
        }
        removed.Clear();
        foreach (string id in avatars.Keys)
            if (!visible.Contains(id)) removed.Add(id);
        foreach (string id in removed)
        {
            Destroy(avatars[id].gameObject);
            avatars.Remove(id);
        }
        ui.online.text = $"접속  {avatars.Count}명";
    }

    void SetWaiting(bool value)
    {
        waiting = value;
        ui.Queue(waiting);
        SetPending(false);
    }

    void ClearField()
    {
        chat.Close();
        CloseList();
        inPlaza = false;
        foreach (var avatar in avatars.Values) Destroy(avatar.gameObject);
        avatars.Clear();
        ui.plaza.SetActive(false);
    }

    void Disconnect(string message)
    {
        link?.Dispose();
        link = null;
        CloseCourt();
        currentMatch = null;
        hasAssignment = false;
        ClearField();
        ui.arena.SetActive(false);
        ui.hosting.SetActive(false);
        ConnectionButtons(true);
        if (message.Length == 0) BackToTitle();
        else ShowLogin(message);
    }

    void OnDestroy()
    {
        link?.Dispose();
        link = null;
    }
}
