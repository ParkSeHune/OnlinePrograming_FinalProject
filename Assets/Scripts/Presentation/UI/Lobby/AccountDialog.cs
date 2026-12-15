using System;
using System.Text;
using TMPro;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;

public sealed class AccountDialog : MonoBehaviour
{
    public TMP_InputField address, account, password, confirmation;
    public TMP_Text message;
    public Button submit, close, switchMode;

    AccountImeInput ime;

    public void Bind(Action send, Action cancel)
    {
        ime = gameObject.AddComponent<AccountImeInput>();
        BindInput(address);
        BindInput(account);
        BindInput(password);
        if (confirmation) BindInput(confirmation);

        submit.onClick.AddListener(() => send());
        close.onClick.AddListener(() => cancel());
        address.onSubmit.AddListener(_ => { if (!address.wasCanceled) account.ActivateInputField(); });
        account.onSubmit.AddListener(_ => { if (!account.wasCanceled) password.ActivateInputField(); });
        password.onSubmit.AddListener(_ =>
        {
            if (password.wasCanceled) return;
            if (confirmation) confirmation.ActivateInputField();
            else send();
        });
        if (confirmation)
            confirmation.onSubmit.AddListener(_ => { if (!confirmation.wasCanceled) send(); });
    }

    // TMP reads the same IME composition string for every writable field, even without focus.
    void BindInput(TMP_InputField field)
    {
        field.readOnly = true;
        field.onSelect.AddListener(_ =>
        {
            ime.BeginFocus();
            field.readOnly = false;
        });
        field.onDeselect.AddListener(_ =>
        {
            field.readOnly = true;
            field.ForceLabelUpdate();
        });
    }

    public void Show(string text = "")
    {
        var events = EventSystem.current;
        if (events) events.SetSelectedGameObject(null);
        address.readOnly = account.readOnly = password.readOnly = true;
        if (confirmation) confirmation.readOnly = true;
        ClearSecrets();
        gameObject.SetActive(true);
        Busy(false, text);
        account.ActivateInputField();
    }

    public void ClearSecrets()
    {
        password.text = "";
        if (confirmation) confirmation.text = "";
    }

    public void Busy(bool busy, string text)
    {
        submit.interactable = close.interactable = switchMode.interactable = !busy;
        address.interactable = account.interactable = password.interactable = !busy;
        if (confirmation) confirmation.interactable = !busy;
        message.color = busy ? new Color32(10, 99, 87, 255) : new Color32(154, 53, 41, 255);
        message.text = text;
    }

    public void NextField()
    {
        var next = address.isFocused ? account : account.isFocused ? password :
            password.isFocused && confirmation ? confirmation : address;
        next.ActivateInputField();
    }

    public bool TryRead(out string host, out int port, out string id, out byte[] body)
    {
        string[] endpoint = address.text.Trim().Split(':');
        host = endpoint[0];
        port = 11021;
        id = account.text.Trim();
        body = null;
        if (host.Length == 0 || endpoint.Length > 2 ||
            (endpoint.Length == 2 && (!int.TryParse(endpoint[1], out port) || port < 1 || port > 65535)))
            return Invalid("서버 주소와 포트를 확인해 주세요.");
        string pw = password.text;
        if (id.Length == 0 || pw.Length == 0 || (confirmation && string.IsNullOrWhiteSpace(pw)))
            return Invalid("아이디와 비밀번호를 입력해 주세요.");
        if (id.StartsWith("volley:", StringComparison.Ordinal) ||
            HasControl(id) || HasControl(pw))
            return Invalid("사용할 수 없는 아이디 또는 비밀번호입니다.");
        if (Encoding.UTF8.GetByteCount(id) > 32 || Encoding.UTF8.GetByteCount(pw) > 32)
            return Invalid("아이디와 비밀번호는 각각 32바이트까지 입력할 수 있어요.");
        if (confirmation && pw != confirmation.text)
            return Invalid("비밀번호가 일치하지 않아요. 다시 확인해 주세요.");

        body = new byte[66];
        Encoding.UTF8.GetBytes(id, 0, id.Length, body, 0);
        Encoding.UTF8.GetBytes(pw, 0, pw.Length, body, 33);
        return true;
    }

    static bool HasControl(string text)
    {
        foreach (char ch in text) if (char.IsControl(ch)) return true;
        return false;
    }

    bool Invalid(string reason)
    {
        message.text = reason;
        return false;
    }
}
