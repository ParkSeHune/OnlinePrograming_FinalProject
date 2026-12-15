using System;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

// The references live on SkycourtCanvas.prefab. Renaming a child in the editor is safe.
public sealed class SkycourtUI : MonoBehaviour
{
    [Header("Title and login")]
    public GameObject title, guide, quitDialog;
    public Button quit, cancelQuit, confirmQuit;
    public TMP_Text moveHint;
    public Button onlinePlay, signUp, practice, howTo, closeGuide;
    public AccountDialog loginDialog, registration;

    [Header("Plaza")]
    public GameObject plaza, notice;
    public TMP_Text online, me, stats, status, matchLabel;
    public Button match, browse, create, logout;
    public Sprite findSprite, cancelSprite;
    public RectTransform players;
    public PlazaArt avatarPrefab;
    public ChatPanel chat;

    [Header("Rooms")]
    public RoomDialog roomDialog;
    public TMP_Text roomTitle;
    public GameObject directory, hosting, emptyList;
    public Button newRoom, closeList, cancelRoom, minimizeRoom, restoreRoom;
    public TMP_Text pendingTitle, pendingInfo;
    public TMP_Text listMessage, hostRoom, hostName;
    public ScrollRect roomList;
    public CanvasGroup roomActions;
    public RoomListing rowPrefab;

    [Header("Court")]
    public GameObject arena;
    public Button leave;
    public TMP_Text room, roster, matchId, result;

    public void Notice(string message)
    {
        status.text = message;
        notice.SetActive(!string.IsNullOrEmpty(message));
    }

    public void Queue(bool waiting)
    {
        matchLabel.text = waiting ? "매칭 취소" : "자동 매칭";
        match.image.sprite = waiting ? cancelSprite : findSprite;
        matchLabel.color = waiting ? Color.white : new Color32(66, 43, 26, 255);
    }

    public void ShowHosting(bool active, bool expanded)
    {
        hosting.SetActive(active && expanded);
        restoreRoom.gameObject.SetActive(active && !expanded);
        match.gameObject.SetActive(!active);
        browse.gameObject.SetActive(!active);
        create.gameObject.SetActive(!active);
    }

    public void ClearRooms()
    {
        foreach (Transform child in roomList.content)
        {
            child.gameObject.SetActive(false);
            Destroy(child.gameObject);
        }
        emptyList.SetActive(false);
    }

    internal void AddRoom(RoomProtocol.Row row, Action onJoin)
    {
        var item = Instantiate(rowPrefab, roomList.content);
        item.number.text = $"방 {row.Number:00}";
        item.host.text = "방장  " + row.Host;
        item.title.text = row.Title;
        item.lockIcon.SetActive(row.Locked);
        item.join.onClick.AddListener(() => onJoin());
    }
}
