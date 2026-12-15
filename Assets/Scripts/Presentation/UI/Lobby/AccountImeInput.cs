using UnityEngine;
using UnityEngine.EventSystems;

// TMP uses the input module's composition both for rendering and for the commit on deselect.
// Keep a composition that predates focus out of both paths, without changing the field's text.
[DisallowMultipleComponent]
public sealed class AccountImeInput : BaseInput
{
    BaseInputModule module;
    BaseInput previous;
    string inherited;

    string RawComposition => previous ? previous.compositionString : base.compositionString;

    protected override void OnEnable()
    {
        base.OnEnable();
        module = EventSystem.current?.currentInputModule;
        if (!module) return;
        previous = module.inputOverride;
        module.inputOverride = this;
        BeginFocus();
        if (!string.IsNullOrEmpty(inherited)) imeCompositionMode = IMECompositionMode.Off;
    }

    protected override void OnDisable()
    {
        if (module && module.inputOverride == this) module.inputOverride = previous;
        module = null;
        previous = null;
        inherited = null;
        base.OnDisable();
    }

    public void BeginFocus() => inherited = RawComposition;

    public override IMECompositionMode imeCompositionMode
    {
        get => previous ? previous.imeCompositionMode : base.imeCompositionMode;
        set
        {
            if (previous) previous.imeCompositionMode = value;
            else base.imeCompositionMode = value;
            // Windows can present the old composition again when TMP re-enables the IME.
            if (value == IMECompositionMode.On) BeginFocus();
        }
    }

    public override string compositionString
    {
        get
        {
            string current = RawComposition;
            if (current == inherited) return string.Empty;
            inherited = null;
            return current;
        }
    }

    void Update()
    {
        // Notice an empty interval even when TMP doesn't redraw between two equal syllables.
        if (!string.IsNullOrEmpty(inherited) && RawComposition != inherited) inherited = null;
    }
}
