using TMPro;
using UnityEngine;
using UnityEngine.UI;

// Bound on the player prefab. The plaza's origin is the centre of its 1280 x 720 map.
public sealed class PlazaArt : MonoBehaviour
{
    public Image player, plate;
    public TMP_Text label;
    public Sprite localPlayer, visitor, localTag, visitorTag;
    string playerId;
    Vector2 target, current;
    bool queued;

    public void Place(string id, bool mine, Vector2 start)
    {
        playerId = id;
        label.text = id;
        player.sprite = mine ? localPlayer : visitor;
        plate.sprite = mine ? localTag : visitorTag;
        current = target = start;
        ((RectTransform)transform).anchoredPosition = current;
    }

    public void SetTarget(Vector2 position, bool waiting)
    {
        target = position;
        if (queued == waiting) return;
        queued = waiting;
        label.text = queued ? playerId + " · 대기" : playerId;
    }

    void Update()
    {
        if (current == target) return;
        var delta = target - current;
        current = Vector2.MoveTowards(current, target, 245f * Time.unscaledDeltaTime);
        ((RectTransform)transform).anchoredPosition = current;
        var art = player.rectTransform;
        float stride = current == target ? 0 : Mathf.Sin(Time.unscaledTime * 18);
        art.anchoredPosition = new Vector2(0, Mathf.Abs(stride) * 5);
        art.localRotation = Quaternion.Euler(0, 0, stride * 5);
        if (Mathf.Abs(delta.x) > .1f) art.localScale = new Vector3(Mathf.Sign(delta.x), 1, 1);
    }
}
