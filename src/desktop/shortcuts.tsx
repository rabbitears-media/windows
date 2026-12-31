// The keyboard shortcuts, as the Mac's sheet lists them, in Windows' keys.
import { useRef } from "react";
import { useFocusReturn } from "./ui";

const GROUPS: [string, [string, string][]][] = [
  [
    "Anywhere",
    [
      ["Ctrl+F", "Search"],
      ["Ctrl+R", "Refresh"],
      ["Alt+← or Backspace", "Back"],
      ["Alt+→", "Forward"],
      ["Ctrl+1", "Home"],
      ["Ctrl+2", "Movies"],
      ["Ctrl+3", "TV"],
      ["?", "Keyboard shortcuts"],
    ],
  ],
  [
    "Player",
    [
      ["Space or K", "Play or pause"],
      ["← → or J L", "Skip back or forward"],
      ["↑ ↓", "Volume"],
      ["F", "Full screen"],
      ["M", "Mute"],
      ["C", "Next subtitles"],
      ["S", "Skip Intro or Skip Credits"],
      ["Esc", "Close the player"],
    ],
  ],
];

export function Shortcuts({ close }: { close: () => void }) {
  const done = useRef<HTMLButtonElement>(null);
  useFocusReturn(done);
  return (
    <div className="scrim" onClick={close}>
      <div
        className="card shortcuts"
        role="dialog"
        aria-modal
        aria-label="Keyboard shortcuts"
        onClick={(e) => e.stopPropagation()}
      >
        <h2>Keyboard shortcuts</h2>
        {GROUPS.map(([group, rows]) => (
          <section key={group}>
            <h3>{group}</h3>
            <dl>
              {rows.map(([keys, does]) => (
                <div key={keys}>
                  <dt>{keys}</dt>
                  <dd>{does}</dd>
                </div>
              ))}
            </dl>
          </section>
        ))}
        <div className="actions">
          <button ref={done} className="primary" onClick={close}>
            Done
          </button>
        </div>
      </div>
    </div>
  );
}
