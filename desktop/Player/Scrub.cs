using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;

namespace RabbitEars.Desktop;

/// <summary>
/// A seek bar on a Slider: it follows the playhead while it is not held, and seeks where it is let
/// go, or at once for a change by keyboard. A bound Value would pull the thumb back under the pointer.
/// While held, scrubbing hears where it is, and null once it is let go.
/// </summary>
internal sealed class Scrub
{
    private readonly Slider slider;
    private readonly Action<double> seek;
    private readonly Action<double?>? scrubbing;
    private bool held;
    private bool following;

    public Scrub(Slider slider, Action<double> seek, Action<double?>? scrubbing = null)
    {
        (this.slider, this.seek, this.scrubbing) = (slider, seek, scrubbing);
        // The slider handles the pointer itself, so only handled events reach these.
        slider.AddHandler(UIElement.PointerPressedEvent, new PointerEventHandler((_, _) => held = true), true);
        slider.AddHandler(UIElement.PointerReleasedEvent, new PointerEventHandler((_, _) => Let()), true);
        slider.AddHandler(UIElement.PointerCaptureLostEvent, new PointerEventHandler((_, _) => Let()), true);
        slider.ValueChanged += (_, e) =>
        {
            if (following) return;
            if (held) scrubbing?.Invoke(e.NewValue);
            else seek(e.NewValue);
        };
    }

    public bool Held => held;

    /// <summary>The playhead moved, or the length became known; in seconds.</summary>
    public void Follow(double position, double duration)
    {
        if (held) return;
        following = true;
        slider.Maximum = Math.Max(0, duration);
        slider.Value = position;
        following = false;
    }

    private void Let()
    {
        if (!held) return;
        held = false;
        scrubbing?.Invoke(null);
        seek(slider.Value);
    }
}
