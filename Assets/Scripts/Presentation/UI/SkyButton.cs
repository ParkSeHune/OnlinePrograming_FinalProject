using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;

[RequireComponent(typeof(Button))]
public sealed class SkyButton : MonoBehaviour, IPointerEnterHandler, IPointerExitHandler,
    IPointerDownHandler, IPointerUpHandler
{
    public Sprite off;
    Button button;
    bool hover, pressed, disabled;

    void Awake() => button = GetComponent<Button>();
    void OnDisable()
    {
        pressed = hover = false;
        transform.localScale = Vector3.one;
    }

    void Update()
    {
        bool unavailable = !button.IsInteractable();
        if (unavailable != disabled)
        {
            disabled = unavailable;
            button.image.overrideSprite = disabled ? off : null;
        }
        float scale = disabled ? 1 : pressed ? .965f : hover ? 1.035f : 1;
        if (transform.localScale.x != scale)
            transform.localScale = Vector3.MoveTowards(transform.localScale, Vector3.one * scale, Time.unscaledDeltaTime * 2);
    }

    public void OnPointerEnter(PointerEventData e) => hover = true;
    public void OnPointerExit(PointerEventData e) => hover = false;
    public void OnPointerDown(PointerEventData e) => pressed = true;
    public void OnPointerUp(PointerEventData e) => pressed = false;
}
