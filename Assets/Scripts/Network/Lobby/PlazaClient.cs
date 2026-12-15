using System;
using System.Collections.Generic;
using System.IO;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.EventSystems;
using static PlazaConnection;

public sealed class PlazaClient : MonoBehaviour
{
    [SerializeField] SkycourtUI ui;
    [SerializeField] Camera plazaCamera;
    readonly Dictionary<string, PlazaArt> avatars = new();
    readonly HashSet<string> visible = new();
    readonly List<string> removed = new();
    const ushort LoginRequest = 201, LoginResponse = 202;
    const ushort RegisterRequest = 203, RegisterResponse = 204;
    PlazaConnection link;
    AccountDialog form;
    float accountDeadline, roomDeadline;
    VolleyballMatch matchView;
    bool loadingCourt;
    string requestedMatch;
    VolleyballState initialState;
    ChatPanel chat;
    string myId, opponent, currentMatch;
    bool inPlaza, waiting, hasAssignment, browsing, requestPending, listFailed;
    bool hostingRoom;
    byte[] lastList;
    int side;
    uint volleySequence;
    Vector2Int lastDirection;
    const float PlazaTickSeconds = 0.05f; // Plaza::Tick updates positions every 50 ms.
    float refreshAt, nextListRefresh, earliestStop;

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
        ui.onlinePlay.onClick.AddListener(() => OpenAccount(ui.loginDialog));
        ui.signUp.onClick.AddListener(() => OpenAccount(ui.registration));
        ui.loginDialog.switchMode.onClick.AddListener(() => OpenAccount(ui.registration));
        ui.registration.switchMode.onClick.AddListener(() => OpenAccount(ui.loginDialog));
        ui.loginDialog.Bind(SubmitAccount, BackToTitle);
        ui.registration.Bind(SubmitAccount, BackToTitle);
        ui.howTo.onClick.AddListener(() => ui.guide.SetActive(true));
        ui.closeGuide.onClick.AddListener(() => ui.guide.SetActive(false));
        ui.practice.onClick.AddListener(OpenPractice);
        ui.quit.onClick.AddListener(() => ShowQuit(true));
        ui.cancelQuit.onClick.AddListener(() => ShowQuit(false));
        ui.confirmQuit.onClick.AddListener(ConfirmQuit);
        ui.match.onClick.AddListener(ToggleQueue);
        ui.browse.onClick.AddListener(OpenList);
        ui.closeList.onClick.AddListener(CloseList);
        ui.create.onClick.AddListener(OpenCreate);
        ui.newRoom.onClick.AddListener(OpenCreate);
        ui.roomDialog.Bind(ConfirmRoom, CloseRoomDialog);
        ui.minimizeRoom.onClick.AddListener(() => ShowWaitingRoom(false));
        ui.restoreRoom.onClick.AddListener(() => ShowWaitingRoom(true));
        ui.cancelRoom.onClick.AddListener(() =>
        {
            ui.minimizeRoom.interactable = ui.cancelRoom.interactable = false;
            Send(215);
        });
        ui.logout.onClick.AddListener(() => Disconnect(""));
        ui.leave.onClick.AddListener(() => Send(215));
    }

    void ShowQuit(bool show)
    {
        if (!ui.title.activeSelf || form || ui.guide.activeSelf || link != null) return;
        ui.quitDialog.SetActive(show);
        if (EventSystem.current)
            EventSystem.current.SetSelectedGameObject(show ? ui.cancelQuit.gameObject : null);
    }

    void ConfirmQuit()
    {
        if (!ui.quitDialog.activeInHierarchy) return;
#if UNITY_EDITOR
        UnityEditor.EditorApplication.isPlaying = false;
#else
        Application.Quit();
#endif
    }

    void OpenAccount(AccountDialog next)
    {
        if (link != null) return;
        CloseAccount();
        form = next;
        form.Show();
    }

    void CloseAccount()
    {
        if (!form) return;
        var other = form == ui.loginDialog ? ui.registration : ui.loginDialog;
        other.address.text = form.address.text;
        other.account.text = form.account.text.Trim();
        form.ClearSecrets();
        form.gameObject.SetActive(false);
        form = null;
    }

    void BackToTitle()
    {
        if (link != null) return;
        CloseAccount();
        ui.title.SetActive(true);
    }

    async void SubmitAccount()
    {
        if (link != null || !form || !form.TryRead(out var host, out var port, out var id, out var body)) return;
        myId = id;
        bool registering = form == ui.registration;
        var connection = link = new PlazaConnection();
        accountDeadline = Time.unscaledTime + 12f;
        // TMP only releases the IME while the submitted field is still interactable.
        if (EventSystem.current) EventSystem.current.SetSelectedGameObject(null);
        form.Busy(true, registering ? "가입 중…" : "접속 중…");
        form.ClearSecrets();
        try
        {
            await connection.Connect(host, port);
            if (connection == link) Send(registering ? RegisterRequest : LoginRequest, body);
        }
        catch (Exception)
        {
            if (connection == link) Disconnect("서버 주소와 실행 상태를 확인해 주세요.");
        }
        finally { Array.Clear(body, 0, body.Length); }
    }

    void AccountResponse(ushort code)
    {
        if (code != 0)
        {
            Disconnect(code switch
            {
                31 => "이미 접속 중인 계정입니다.",
                33 => "아이디와 비밀번호를 확인해 주세요.",
                34 => "이미 사용 중인 아이디입니다. 다른 아이디를 입력해 주세요.",
                35 => "사용할 수 없는 아이디 또는 비밀번호입니다.",
                _ => "계정 정보를 처리하지 못했어요. 서버 상태를 확인해 주세요."
            });
            return;
        }
        // A successful registration is already an authenticated session.
        bool registered = form == ui.registration;
        CloseAccount();
        ui.title.SetActive(false);
        ui.me.text = myId;
        ui.Notice(registered ? "회원가입 완료! 광장에 오신 걸 환영해요." : "");
        Send(240);
        Send(230);
    }

    void Send(ushort id, params byte[] data)
    {
        try { link?.Send(id, data); }
        catch (IOException) { Disconnect("서버 연결이 끊겼습니다."); }
    }

    // Hiding the window keeps the host's seat, avatar and plaza chat.
    void ShowWaitingRoom(bool expanded)
    {
        if (!hostingRoom || !ui.cancelRoom.interactable) return;
        if (expanded)
        {
            chat.EndTyping();
            Move(Vector2Int.zero);
        }
        ui.ShowHosting(true, expanded);
        ResetPlazaInput();
    }

    void EndHosting()
    {
        hostingRoom = false;
        ui.ShowHosting(false, false);
    }

    void ToggleQueue()
    {
        if (!inPlaza || hostingRoom || requestPending || browsing) return;
        SetPending(true);
        Send((ushort)(waiting ? 245 : 244));
    }

    void SetPending(bool pending)
    {
        requestPending = pending;
        if (!pending) roomDeadline = 0;
        ui.match.interactable = !pending;
        ui.create.interactable = !waiting && !pending;
        ui.browse.interactable = !waiting && !pending;
        ui.newRoom.interactable = !pending;
        ui.closeList.interactable = !pending;
        ui.roomActions.interactable = !pending;
    }

    void OpenList()
    {
        if (!inPlaza || hostingRoom || waiting || requestPending) return;
        chat.EndTyping();
        browsing = true;
        ui.directory.SetActive(true);
        listFailed = false;
        ui.listMessage.color = new Color32(23, 100, 95, 255);
        ui.listMessage.text = "방 목록을 불러오는 중…";
        RefreshList();
    }

    void RefreshList()
    {
        nextListRefresh = Time.unscaledTime + 1.5f;
        Send(RoomProtocol.List);
    }

    void CloseList()
    {
        browsing = false;
        ui.directory.SetActive(false);
        ui.ClearRooms();
        lastList = null;
    }

    void OpenCreate()
    {
        if (!inPlaza || hostingRoom || waiting || requestPending || ui.roomDialog.Visible) return;
        chat.EndTyping();
        Move(Vector2Int.zero);
        if (browsing) ui.directory.SetActive(false);
        ui.roomDialog.ShowCreate(myId);
    }

    void JoinRoom(RoomProtocol.Row row)
    {
        if (!browsing || hostingRoom || requestPending || waiting || ui.roomDialog.Visible) return;
        if (row.Locked)
        {
            ui.directory.SetActive(false);
            ui.roomDialog.ShowJoin(row);
        }
        else SubmitRoom(RoomProtocol.Join, RoomProtocol.JoinBody(row.Id, ""));
    }

    void ConfirmRoom()
    {
        if (!inPlaza || hostingRoom || waiting || requestPending || !ui.roomDialog.TrySubmit(out var body)) return;
        SubmitRoom(ui.roomDialog.Creating ? RoomProtocol.Create : RoomProtocol.Join, body);
    }

    void SubmitRoom(ushort action, byte[] body)
    {
        SetPending(true);
        roomDeadline = Time.unscaledTime + 10f;
        try { Send(action, body); }
        finally { Array.Clear(body, 0, body.Length); }
    }

    void CloseRoomDialog()
    {
        if (requestPending) return;
        ui.roomDialog.Hide();
        if (browsing)
        {
            ui.directory.SetActive(true);
            RefreshList();
        }
        else ResetPlazaInput();
    }

    void CancelMatch(byte[] body)
    {
        if (currentMatch == null || ReadString(body, 0, 37) != currentMatch) return;
        // The server already released both seats. Never echo a second leave request.
        hasAssignment = false;
        currentMatch = null;
        chat.Close();
        CloseCourt();
        ui.arena.SetActive(false);
        ui.Notice(body[37] switch
        {
            1 => "상대가 나가서 광장으로 돌아왔어요. 전적은 그대로예요.",
            2 => "준비 시간이 지나 광장으로 돌아왔어요.",
            _ => "경기에서 나왔어요. 전적은 그대로예요."
        });
    }

    void RoomError(ushort code)
    {
        SetPending(false);
        string reason = code switch
        {
            64 => "방 제목과 비밀번호를 확인해 주세요.",
            65 => "비밀번호가 일치하지 않아요. 다시 입력해 주세요.",
            41 => "모든 방이 사용 중입니다. 잠시 후 다시 시도해 주세요.",
            62 => "이미 시작했거나 닫힌 방입니다. 다른 방을 선택해 주세요.",
            52 => "광장에서 매칭을 취소한 뒤 시도해 주세요.",
            _ => "방에 들어갈 수 없습니다. 다시 시도해 주세요."
        };
        if (ui.roomDialog.Visible)
        {
            if (code != 62)
            {
                ui.roomDialog.Retry(reason);
                return;
            }
            ui.roomDialog.Hide();
        }
        if (!browsing) { ui.Notice(reason); return; }
        ui.directory.SetActive(true);
        ui.listMessage.text = reason;
        listFailed = true;
        ui.listMessage.color = new Color32(154, 53, 41, 255);
        RefreshList();
    }

    void ShowRooms(byte[] body)
    {
        if (body.Length < 3 || body.Length != 3 + body[2] * RoomProtocol.RowSize ||
            BitConverter.ToUInt16(body, 0) != 0)
        {
            CloseList();
            ui.Notice("방 목록을 불러오지 못했어요. 서버 버전을 확인해 주세요.");
            return;
        }
        if (lastList != null && body.AsSpan().SequenceEqual(lastList)) return;
        lastList = body;
        ui.ClearRooms();
        ui.emptyList.SetActive(body[2] == 0);
        if (!listFailed)
            ui.listMessage.text = body[2] == 0 ? "방을 만들어 상대를 기다려 보세요." :
                "잠금 표시가 있는 방은 비밀번호가 필요해요.";
        for (int offset = 3; offset < body.Length; offset += RoomProtocol.RowSize)
        {
            var row = new RoomProtocol.Row(body, offset);
            ui.AddRoom(row, () => JoinRoom(row));
        }
    }

    void Update()
    {
        if (!loadingCourt && matchView == null && Input.GetKeyDown(KeyCode.Escape))
        {
            if (ui.guide.activeSelf) ui.guide.SetActive(false);
            else if (form) BackToTitle();
            else if (ui.roomDialog.Visible) CloseRoomDialog();
            else if (browsing && !requestPending) CloseList();
            else if (ui.hosting.activeSelf) ShowWaitingRoom(false);
            else if (inPlaza) chat.HandleEscape();
            else if (ui.title.activeSelf) ShowQuit(!ui.quitDialog.activeSelf);
        }
        if (form && link == null && Input.GetKeyDown(KeyCode.Tab)) form.NextField();
        if (link == null) return;
        if (roomDeadline > 0f && Time.unscaledTime >= roomDeadline)
        {
            Disconnect("방 요청이 지연돼요. 서버 버전을 확인한 뒤 다시 접속해 주세요.");
            return;
        }
        if (accountDeadline > 0f && Time.unscaledTime >= accountDeadline)
        {
            Disconnect(form == ui.registration ? "가입 응답이 늦어지고 있어요. 로그인으로 가입 여부를 확인해 주세요." :
                "접속 시간이 초과되었습니다. 서버 상태를 확인해 주세요.");
            return;
        }
        try { link.Poll(Receive); }
        catch (Exception e) when (e is IOException || e is System.Net.Sockets.SocketException || e is InvalidDataException)
        {
            Disconnect("서버 연결이 끊겼습니다.");
            return;
        }
        if (!inPlaza || matchView || loadingCourt || ui.hosting.activeSelf) return;
        if (ui.roomDialog.Visible)
        {
            if (Input.GetKeyDown(KeyCode.Tab) && ui.roomDialog.Private && ui.roomDialog.Creating && !requestPending)
            {
                var dialog = ui.roomDialog;
                (dialog.title.isFocused ? dialog.password : dialog.title).ActivateInputField();
            }
            return;
        }
        if (browsing && !requestPending && Time.unscaledTime >= nextListRefresh) RefreshList();
        
        ReadPlazaInput();
    }

    static bool Pressed(KeyCode key) => Input.GetKey(key) || Input.GetKeyDown(key);

    void ReadPlazaInput()
    {
        if (!Application.isFocused || browsing || chat.Typing)
        {
            Move(Vector2Int.zero);
            return;
        }

        // A Korean IME can consume letter keys after login. TMP enables it again on text focus.
        if (Input.imeCompositionMode != IMECompositionMode.Off)
            Input.imeCompositionMode = IMECompositionMode.Off;

        Vector2Int direction = Vector2Int.zero;
        if (Pressed(KeyCode.LeftArrow) || Pressed(KeyCode.A)) direction.x--;
        if (Pressed(KeyCode.RightArrow) || Pressed(KeyCode.D)) direction.x++;
        if (Pressed(KeyCode.UpArrow) || Pressed(KeyCode.W)) direction.y++;
        if (Pressed(KeyCode.DownArrow) || Pressed(KeyCode.S)) direction.y--;

        // A tap and its release can reach the server before its next position update.
        if (direction != Vector2Int.zero && direction != lastDirection)
            earliestStop = Time.unscaledTime + PlazaTickSeconds;
        if (direction == Vector2Int.zero && Time.unscaledTime < earliestStop) return;
        Move(direction);
    }

    void OnApplicationFocus(bool focused)
    {
        if (!inPlaza || matchView || loadingCourt) return;
        UpdateMoveHint(focused);
        if (ui.roomDialog.Visible) return;
        if (!focused)
        {
            ReleaseMovementIme();
            Move(Vector2Int.zero);
        }
        else ResetPlazaInput();
    }

    static void ReleaseMovementIme()
    {
        if (Input.imeCompositionMode == IMECompositionMode.Off)
            Input.imeCompositionMode = IMECompositionMode.Auto;
    }

    void UpdateMoveHint(bool focused)
    {
        ui.moveHint.text = focused ? "WASD  /  방향키 이동" : "게임 화면을 클릭하세요";
    }

    void ResetPlazaInput()
    {
        lastDirection = Vector2Int.zero;
        refreshAt = earliestStop = 0f;
        if (!chat.Typing && EventSystem.current)
            EventSystem.current.SetSelectedGameObject(null);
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
            case LoginResponse when length == 2 && form == ui.loginDialog:
            case RegisterResponse when length == 2 && form == ui.registration:
                AccountResponse(BitConverter.ToUInt16(body, 0));
                break;
            case 231 when length == 10:
                ui.stats.text = BitConverter.ToUInt16(body, 0) == 0
                    ? $"{BitConverter.ToUInt32(body, 2)}승  {BitConverter.ToUInt32(body, 6)}패" : "전적 조회 실패";
                break;
            case 216 when length == 2:
                if (BitConverter.ToUInt16(body, 0) != 0 && hostingRoom)
                    ui.minimizeRoom.interactable = ui.cancelRoom.interactable = true;
                break;
            case 241 when length == 2:
                if (BitConverter.ToUInt16(body, 0) != 0) { Disconnect("광장에 입장할 수 없습니다."); return; }
                if (inPlaza)
                {
                    if (hostingRoom)
                    {
                        EndHosting();
                        ResetPlazaInput();
                        ui.Notice("방을 닫았어요.");
                    }
                    return;
                }
                // A partner left or the vote expired. Keep the result until dismissed.
                bool readingResult = matchView && matchView.ShowingResult;
                if (readingResult) matchView.EndRematch();
                else CloseCourt();
                currentMatch = null;
                hasAssignment = false;
                lastDirection = Vector2Int.zero;
                inPlaza = true;
                ui.title.SetActive(false);
                accountDeadline = 0f;
                ui.arena.SetActive(false);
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
                // Both players voted. Reuse the loaded Game scene for the new match.
                if (!matchView || !matchView.ShowingResult) CloseCourt();
                currentMatch = matchId;
                ClearField();
                ui.Notice("");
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
            case VolleyballProtocol.RematchStatus when length == 39 && matchView && !inPlaza:
                if (VolleyballProtocol.Matches(body, currentMatch)) matchView.ShowVote(body[38]);
                break;
            case VolleyballProtocol.State:
                ReceiveVolleyball(body);
                break;
            case 248 when length == 38:
                CancelMatch(body);
                break;
            case RoomProtocol.Created when inPlaza && length == 6:
                ushort createResult = BitConverter.ToUInt16(body, 0);
                if (createResult != 0) { RoomError(createResult); return; }
                string kind = ui.roomDialog.Private ? "비밀방" : "공개방";
                ui.pendingTitle.text = ui.roomTitle.text = ui.roomDialog.RoomTitle;
                ui.roomDialog.Hide();
                CloseList();
                SetPending(false);
                ui.Notice("");
                string roomNumber = $"{kind}  {BitConverter.ToInt32(body, 2) + 1:00}";
                ui.hostRoom.text = $"{roomNumber}    ·    1 / 2";
                ui.pendingInfo.text = $"{roomNumber}   ·   대기 중  1 / 2";
                ui.hostName.text = myId + "  ·  방장";
                ui.minimizeRoom.interactable = ui.cancelRoom.interactable = true;
                hostingRoom = true;
                ShowWaitingRoom(true);
                break;
            case RoomProtocol.Listings when browsing && !ui.roomDialog.Visible && !requestPending:
                ShowRooms(body);
                break;
            case RoomProtocol.Rejected when inPlaza && length == 2:
                RoomError(BitConverter.ToUInt16(body, 0));
                break;
            case 233 when length == 72:
                bool saved = BitConverter.ToUInt16(body, 0) == 0;
                if (ReadString(body, 2, 37) == requestedMatch && matchView)
                    matchView.SetResultStatus(saved ? "경기 결과가 전적에 반영됐어요." :
                        "전적 저장 실패 · 서버에서 재시도할 수 있어요.");
                // A retry from a previous match should only update the record.
                if (saved) Send(230);
                break;
        }
    }

    void ShowPlaza()
    {
        ui.plaza.SetActive(true);
        chat.Open(myId, inRoom: false);
        ResetPlazaInput();
        UpdateMoveHint(Application.isFocused);
    }

    void OpenPractice()
    {
        if (link != null || matchView || loadingCourt) return;
        ui.title.SetActive(false);
        LoadCourt(null, default);
    }

    void ReceiveVolleyball(byte[] body)
    {
        if (!hasAssignment || !Guid.TryParseExact(currentMatch, "D", out _)) return;
        if (body.Length > 0 && body[0] != VolleyballProtocol.Version)
        {
            Disconnect("게임 버전이 달라요. 서버와 클라이언트를 모두 업데이트해 주세요.");
            return;
        }
        if (!VolleyballProtocol.TryReadState(body, currentMatch, out var state)) return;
        if (state.Phase == VolleyballPhase.Waiting && matchView && matchView.ShowingResult && requestedMatch != currentMatch)
        {
            requestedMatch = currentMatch;
            ui.arena.SetActive(false);
            StartOnlineCourt(matchView, state);
        }
        else if (matchView) matchView.Receive(state);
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

        StartOnlineCourt(court, initialState);
    }

    void StartOnlineCourt(VolleyballMatch court, VolleyballState first)
    {
        volleySequence = 0;
        string matchId = currentMatch;
        string left = side == 0 ? myId : opponent;
        string right = side == 0 ? opponent : myId;
        court.Open(LeaveOnlineCourt, side, left, right, first,
            input => Send(VolleyballProtocol.Input, VolleyballProtocol.MakeInput(matchId, ++volleySequence, input)), chat,
            () => Send(VolleyballProtocol.Rematch, VolleyballProtocol.MakeRequest(matchId)));
        Send(VolleyballProtocol.Ready, VolleyballProtocol.MakeRequest(matchId));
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
        roomDeadline = 0;
        EndHosting();
        ui.roomDialog.Hide();
        chat.Close();
        if (inPlaza) ReleaseMovementIme();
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
        accountDeadline = 0f;
        if (message.Length == 0) BackToTitle();
        else
        {
            ui.title.SetActive(true);
            if (!form) form = ui.loginDialog;
            form.Show(message);
        }
    }

    void OnDestroy()
    {
        if (inPlaza) ReleaseMovementIme();
        link?.Dispose();
        link = null;
    }
}
